using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using KKAPI;
using KoikatuMakerMCP.Commands;
using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Maker;
using KoikatuMakerMCP.Net;
using UnityEngine;

namespace KoikatuMakerMCP
{
    /// <summary>
    /// Local-only automation endpoint for Koikatsu Chara Maker. The plugin owns a loopback TCP listener, runs every
    /// client command on the Unity main thread, and leaves all MCP / model-specific logic to the external server.
    /// </summary>
    [BepInPlugin(GUID, Name, Version)]
    [BepInDependency(KoikatuAPI.GUID, KoikatuAPI.VersionConst)]
    [BepInProcess("Koikatu")]
    [BepInProcess("Koikatsu Party")]
    public sealed class Plugin : BaseUnityPlugin, ICoroutineHost
    {
        public const string GUID = "koikatu.makermcp";
        public const string Name = "KoikatuMakerMCP";
        public const string Version = "0.3.0";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        internal readonly Stopwatch Clock = Stopwatch.StartNew();
        internal Sandbox Sandbox;
        internal CommandRegistry Registry;
        internal Dispatcher Dispatcher;
        internal LineServer Server;
        internal LogRing Ring;
        internal string EndpointFile;
        internal MakerGate Gate;
        /// <summary>Reversible edits (see UndoStack); cleared when the character is replaced wholesale.</summary>
        internal readonly UndoStack Undo = new UndoStack(50);

        private ConfigEntry<bool> cfgEnabled;
        private ConfigEntry<bool> cfgRunInBackground;
        private ConfigEntry<int> cfgPort;
        private ConfigEntry<string> cfgWorkspace;

        private string token;
        private Dictionary<string, object> staticHello;
        private volatile string modeSnapshot = "Starting";
        private string lastMode = "";
        private float nextHousekeeping;
        private bool shutDone;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            cfgEnabled = Config.Bind("Server", "Enabled", true, "Start the local automation endpoint.");
            cfgPort = Config.Bind("Server", "Port", 17760, "Preferred loopback TCP port (the next free port is used if taken; the real one is written to endpoint.json).");
            cfgRunInBackground = Config.Bind("Server", "RunInBackground", true, "Keep the game running when its window is not focused, so remote commands keep being processed.");
            cfgWorkspace = Config.Bind("Files", "WorkspaceDir", "", "Folder for exported textures, screenshots and saved cards. Empty = <Desktop>\\KoikatuMakerMCP_Workspace.");

            Ring = new LogRing(800);
            BepInEx.Logging.Logger.Listeners.Add(Ring);

            if (!cfgEnabled.Value)
            {
                Log.LogWarning("Disabled in config; no endpoint started.");
                return;
            }

            try { StartEndpoint(); }
            catch (Exception e) { Log.LogError("Failed to start the automation endpoint: " + e); }
        }

        private void StartEndpoint()
        {
            string workspace = cfgWorkspace.Value;
            if (string.IsNullOrEmpty(workspace))
                workspace = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "KoikatuMakerMCP_Workspace");
            string gameDir = Path.GetFullPath(Paths.GameRootPath);
            Sandbox = new Sandbox(workspace, gameDir);

            token = NewToken();
            staticHello = new Dictionary<string, object>
            {
                { "plugin", Name },
                { "version", Version },
                { "pid", Process.GetCurrentProcess().Id },
                { "unity", Application.unityVersion },
                { "product", Application.productName }
            };

            Registry = new CommandRegistry();
            Gate = new MakerGate();
            Gate.SessionEnded = Undo.Clear; // Inverses belong to one character and coordinate.
            Gate.WatchLoads();
            Dispatcher = new Dispatcher(Registry, this, () => Clock.ElapsedMilliseconds, Gate.Precondition, msg => Log.LogDebug(msg));
            SysCommands.Register(this);
            Modules.RegisterAll(this);

            Server = new LineServer(token, HelloInfo, OnClientMessage, msg => Log.LogInfo(msg));
            int port = Server.Start(cfgPort.Value, 20);

            EndpointFile = Path.Combine(Path.Combine(Paths.BepInExRootPath, "KoikatuMakerMCP"), "endpoint.json");
            WriteEndpointFile(port);
            Log.LogInfo("Automation endpoint listening on 127.0.0.1:" + port + " (endpoint file: " + EndpointFile + ")");
        }

        private Dictionary<string, object> HelloInfo()
        {
            var d = new Dictionary<string, object>(staticHello);
            d["mode"] = modeSnapshot;
            return d;
        }

        private void WriteEndpointFile(int port)
        {
            string dir = Path.GetDirectoryName(EndpointFile);
            Directory.CreateDirectory(dir);
            var doc = new Dictionary<string, object>
            {
                { "proto", Wire.ProtocolVersion },
                { "host", "127.0.0.1" },
                { "port", port },
                { "token", token },
                { "pid", Process.GetCurrentProcess().Id },
                { "plugin", Name },
                { "version", Version },
                { "startedUtc", DateTime.UtcNow.ToString("o") },
                { "workspace", Sandbox.WorkspaceDir }
            };
            string tmp = EndpointFile + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(doc), new UTF8Encoding(false));
            if (File.Exists(EndpointFile)) File.Delete(EndpointFile);
            File.Move(tmp, EndpointFile);
        }

        private static string NewToken()
        {
            var bytes = new byte[24];
            new RNGCryptoServiceProvider().GetBytes(bytes); // not IDisposable on the .NET 3.5 profile
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        // ----- network thread -> queue -----

        private void OnClientMessage(LineServer.ClientConnection conn, Dictionary<string, object> msg)
        {
            object t;
            msg.TryGetValue("t", out t);
            object id;
            msg.TryGetValue("id", out id);

            switch (t as string)
            {
                case "ping":
                    conn.Send(Json.Serialize(new Dictionary<string, object> { { "t", "pong" }, { "n", id } }));
                    return;
                case "cancel":
                    Dispatcher.Cancel(id);
                    return;
                case "req":
                    break;
                default:
                    conn.Send(Wire.Err(id, ErrorCodes.BadArgs, "Unknown message type '" + t + "'.", "Use hello, req, ping or cancel.", null));
                    return;
            }

            object cmdObj;
            msg.TryGetValue("cmd", out cmdObj);
            string cmd = cmdObj as string;
            if (string.IsNullOrEmpty(cmd))
            {
                conn.Send(Wire.Err(id, ErrorCodes.BadArgs, "Request needs a 'cmd' string.", null, null));
                return;
            }

            object argsObj;
            msg.TryGetValue("args", out argsObj);
            var args = argsObj as Dictionary<string, object> ?? new Dictionary<string, object>();

            int timeout = 30000;
            object to;
            if (msg.TryGetValue("timeout_ms", out to) && (to is long || to is double))
                timeout = (int)Math.Max(200, Math.Min(600000, Convert.ToDouble(to)));

            // One observation per MCP connection. One-shot diagnostic CLI calls have no preceding read.
            if (conn.Prepare == null && conn.ClientName.StartsWith("KoikatuMakerMCP.Server/", StringComparison.Ordinal))
                conn.Prepare = new LiveEdits(this).Prepare;
            Dispatcher.Enqueue(new PendingRequest
            {
                Prepare = conn.Prepare,
                Id = id,
                Command = cmd,
                Args = args,
                TimeoutMs = timeout,
                Reply = line => conn.Send(line)
            });
        }

        // ----- main thread -----

        private void Update()
        {
            if (Dispatcher == null) return;

            try { Gate.Refresh(); }
            catch (Exception e) { Log.LogWarning("Maker state refresh failed: " + e.Message); }

            Dispatcher.Pump(4);

            string mode = Gate.ModeName;
            modeSnapshot = mode;
            if (mode != lastMode)
            {
                lastMode = mode;
                Server.Broadcast(Wire.Event("mode.changed", new Dictionary<string, object> { { "mode", mode }, { "makerReady", Gate.MakerReady } }));
                Log.LogInfo("Mode -> " + mode);
            }

            if (Time.unscaledTime >= nextHousekeeping)
            {
                nextHousekeeping = Time.unscaledTime + 2f;
                if (cfgRunInBackground.Value && !Application.runInBackground) Application.runInBackground = true;
            }
        }

        private void OnApplicationQuit() { Shutdown(); }
        private void OnDestroy() { Shutdown(); }

        private void Shutdown()
        {
            if (shutDone) return;
            shutDone = true;
            try { if (Server != null) Server.Stop(); } catch (Exception) { }
            try { if (EndpointFile != null && File.Exists(EndpointFile)) File.Delete(EndpointFile); } catch (Exception) { }
            try { if (Ring != null) BepInEx.Logging.Logger.Listeners.Remove(Ring); } catch (Exception) { }
        }

        // ----- ICoroutineHost -----

        public object StartRoutine(IEnumerator routine) { return StartCoroutine(routine); }
        public void StopRoutine(object handle) { StopCoroutine((Coroutine)handle); }
    }
}
