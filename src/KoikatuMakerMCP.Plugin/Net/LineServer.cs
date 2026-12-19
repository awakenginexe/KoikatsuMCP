using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Net
{
    /// <summary>
    /// Loopback-only, token-authenticated NDJSON server (one JSON object per line).
    /// A raw TCP protocol is deliberately used instead of WebSocket/HTTP so that web pages in the user's browser
    /// cannot talk to it; the first line must also be a "hello" carrying the per-launch secret token.
    /// Unity-free; all callbacks run on network threads.
    /// </summary>
    public sealed class LineServer
    {
        public const int MaxLineBytes = 4 * 1024 * 1024;
        public const int MaxClients = 4;
        private const int HandshakeTimeoutMs = 5000;

        private readonly string token;
        private readonly Action<string> log;
        private readonly Func<Dictionary<string, object>> helloInfo;
        private readonly Action<ClientConnection, Dictionary<string, object>> onMessage;
        private readonly List<ClientConnection> clients = new List<ClientConnection>();
        private TcpListener listener;
        private Thread acceptThread;
        private volatile bool running;
        private int nextId;

        public LineServer(string token, Func<Dictionary<string, object>> helloInfo,
            Action<ClientConnection, Dictionary<string, object>> onMessage, Action<string> log)
        {
            this.token = token;
            this.helloInfo = helloInfo;
            this.onMessage = onMessage;
            this.log = log ?? (s => { });
        }

        public int Port { get; private set; }

        public int ClientCount { get { lock (clients) return clients.Count; } }

        /// <summary>Binds 127.0.0.1 on the preferred port, trying the next ports when taken. Returns the bound port.</summary>
        public int Start(int preferredPort, int attempts)
        {
            Exception last = null;
            for (int i = 0; i < attempts; i++)
            {
                int port = preferredPort + i;
                try
                {
                    var l = new TcpListener(IPAddress.Loopback, port);
                    l.Start();
                    listener = l;
                    Port = port;
                    running = true;
                    acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "KKMCP-accept" };
                    acceptThread.Start();
                    return port;
                }
                catch (SocketException e) { last = e; }
            }
            throw new IOException("Could not bind a loopback port starting at " + preferredPort + ": " + (last == null ? "?" : last.Message));
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
            List<ClientConnection> copy;
            lock (clients) { copy = new List<ClientConnection>(clients); clients.Clear(); }
            foreach (ClientConnection c in copy) c.Close();
        }

        public void Broadcast(string line)
        {
            List<ClientConnection> copy;
            lock (clients) copy = new List<ClientConnection>(clients);
            foreach (ClientConnection c in copy)
                if (c.Authenticated) c.Send(line);
        }

        private void AcceptLoop()
        {
            while (running)
            {
                TcpClient tcp;
                try { tcp = listener.AcceptTcpClient(); }
                catch (Exception) { if (!running) return; Thread.Sleep(50); continue; }

                try
                {
                    var ep = tcp.Client.RemoteEndPoint as IPEndPoint;
                    if (ep == null || !IPAddress.IsLoopback(ep.Address)) { tcp.Close(); continue; }

                    bool full;
                    lock (clients) full = clients.Count >= MaxClients;
                    if (full) { tcp.Close(); log("Rejected connection: too many clients"); continue; }

                    tcp.NoDelay = true;
                    var conn = new ClientConnection(this, tcp, Interlocked.Increment(ref nextId));
                    lock (clients) clients.Add(conn);
                    conn.Start();
                }
                catch (Exception e) { log("Accept error: " + e.Message); try { tcp.Close(); } catch (Exception) { } }
            }
        }

        internal void Remove(ClientConnection c)
        {
            lock (clients) clients.Remove(c);
        }

        private static bool ConstantTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        /// <summary>One authenticated (or not yet) client. Reader and writer each get a thread so the game thread never blocks on a socket.</summary>
        public sealed class ClientConnection
        {
            private readonly LineServer owner;
            private readonly TcpClient tcp;
            private readonly NetworkStream stream;
            private readonly Queue<string> outbox = new Queue<string>();
            private volatile bool closed;
            private volatile bool rejected;

            public readonly int Id;
            public volatile bool Authenticated;
            public string ClientName = "?";
            internal Action<CommandContext> Prepare { get; set; }

            internal ClientConnection(LineServer owner, TcpClient tcp, int id)
            {
                this.owner = owner;
                this.tcp = tcp;
                this.stream = tcp.GetStream();
                Id = id;
            }

            public bool IsOpen { get { return !closed; } }

            internal void Start()
            {
                tcp.ReceiveTimeout = HandshakeTimeoutMs;
                new Thread(ReadLoop) { IsBackground = true, Name = "KKMCP-read-" + Id }.Start();
                new Thread(WriteLoop) { IsBackground = true, Name = "KKMCP-write-" + Id }.Start();
            }

            /// <summary>Thread-safe, never blocks. Returns false if the connection is gone.</summary>
            public bool Send(string line)
            {
                if (closed) return false;
                lock (outbox)
                {
                    outbox.Enqueue(line);
                    Monitor.Pulse(outbox);
                }
                return true;
            }

            public void Close()
            {
                if (closed) return;
                closed = true;
                lock (outbox) Monitor.PulseAll(outbox);
                try { tcp.Close(); } catch (Exception) { }
                owner.Remove(this);
            }

            private void WriteLoop()
            {
                try
                {
                    while (!closed)
                    {
                        string line;
                        lock (outbox)
                        {
                            while (outbox.Count == 0 && !closed) Monitor.Wait(outbox);
                            if (closed && outbox.Count == 0) break;
                            line = outbox.Count > 0 ? outbox.Dequeue() : null;
                        }
                        if (line == null) continue;
                        byte[] bytes = Encoding.UTF8.GetBytes(line);
                        stream.Write(bytes, 0, bytes.Length);
                        stream.WriteByte((byte)'\n');
                        stream.Flush();
                    }
                }
                catch (Exception) { }
                finally { Close(); }
            }

            private void ReadLoop()
            {
                var buf = new byte[16 * 1024];
                var line = new MemoryStream();
                try
                {
                    while (!closed)
                    {
                        int n = stream.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        for (int i = 0; i < n; i++)
                        {
                            byte b = buf[i];
                            if (b != (byte)'\n')
                            {
                                if (line.Length >= MaxLineBytes)
                                {
                                    Reject("LINE_TOO_LONG", "Message exceeds " + MaxLineBytes + " bytes.");
                                    return;
                                }
                                line.WriteByte(b);
                                continue;
                            }
                            string text = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).Trim();
                            line.SetLength(0);
                            if (text.Length == 0) continue;
                            if (!HandleLine(text)) return;
                        }
                    }
                }
                catch (Exception) { /* disconnect, timeout, reset */ }
                finally { if (!rejected) Close(); }
            }

            private bool HandleLine(string text)
            {
                Dictionary<string, object> msg;
                try { msg = Json.Parse(text) as Dictionary<string, object>; }
                catch (Exception) { msg = null; }
                if (msg == null)
                {
                    Reject("BAD_JSON", "Each line must be a JSON object.");
                    return false;
                }

                object t;
                msg.TryGetValue("t", out t);
                string type = t as string;

                if (!Authenticated)
                {
                    object tok;
                    msg.TryGetValue("token", out tok);
                    if (type != "hello" || !ConstantTimeEquals(tok as string, owner.token))
                    {
                        Reject("AUTH_FAILED", "First message must be a hello with the correct token.");
                        owner.log("Rejected unauthenticated connection #" + Id);
                        return false;
                    }
                    object name;
                    if (msg.TryGetValue("client", out name) && name is string) ClientName = (string)name;
                    Authenticated = true;
                    tcp.ReceiveTimeout = 0;
                    var ack = owner.helloInfo();
                    ack["t"] = "hello_ack";
                    ack["proto"] = Wire.ProtocolVersion;
                    ack["connection"] = Id;
                    Send(Json.Serialize(ack));
                    owner.log("Client #" + Id + " (" + ClientName + ") connected");
                    return true;
                }

                owner.onMessage(this, msg);
                return true;
            }

            private void Reject(string code, string message)
            {
                rejected = true;
                Send(Wire.Fatal(code, message));
                // give the writer thread a moment to flush the error line, then drop the connection
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(200); Close(); });
            }
        }
    }
}
