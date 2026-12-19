using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>The card is malformed or not a Koikatsu card. Message is safe to show (never contains card text).</summary>
    public sealed class CardFormatException : Exception
    {
        public CardFormatException(string message) : base(message) { }
    }

    public sealed class MpExt
    {
        public int Code;
        public byte[] Data;
    }

    /// <summary>A bin payload larger than the stub threshold: only its length is kept.</summary>
    public sealed class MpBlob
    {
        public int Length;
    }

    /// <summary>
    /// Minimal, bounds-checked MessagePack reader (port of the decoder in tools/card_deps.py). Untrusted input: depth is limited, element counts
    /// are checked against the bytes left, bins above MaxBin are stubbed and LZ4 output is capped.
    /// Values: null, bool, long, double, string, byte[], MpBlob, MpExt, List&lt;object&gt;, Dictionary&lt;string,object&gt;.
    /// </summary>
    public sealed class MpReader
    {
        public const int MaxDepth = 24;
        public const int MaxBin = 64 * 1024;
        public const int MaxLz4Output = 16 * 1024 * 1024;

        private readonly byte[] buf;
        private int pos;

        public MpReader(byte[] buffer, int start)
        {
            buf = buffer; pos = start;
        }

        public int Position { get { return pos; } }

        public void Seek(int position)
        {
            if (position < 0 || position > buf.Length) throw new CardFormatException("bad position");
            pos = position;
        }

        private void Need(long n)
        {
            if (n < 0 || n > buf.Length - pos) throw new CardFormatException("truncated MessagePack data");
        }

        private int ReadLen(int width)
        {
            Need(width);
            long n = 0;
            for (int i = 0; i < width; i++) n = (n << 8) | buf[pos + i];
            pos += width;
            if (n > int.MaxValue) throw new CardFormatException("MessagePack length too large");
            return (int)n;
        }

        private long ReadBE(int width)
        {
            Need(width);
            ulong n = 0;
            for (int i = 0; i < width; i++) n = (n << 8) | buf[pos + i];
            pos += width;
            return unchecked((long)n);
        }

        private string ReadStr(int n)
        {
            Need(n);
            string s = Encoding.UTF8.GetString(buf, pos, n);
            pos += n;
            return s;
        }

        private object ReadBin(int n)
        {
            Need(n);
            if (n > MaxBin) { pos += n; return new MpBlob { Length = n }; }
            byte[] b = new byte[n];
            Buffer.BlockCopy(buf, pos, b, 0, n);
            pos += n;
            return b;
        }

        private MpExt ReadExt(int n)
        {
            Need(n + 1L);
            int code = unchecked((sbyte)buf[pos]);
            pos++;
            Need(n);
            byte[] d = new byte[n];
            Buffer.BlockCopy(buf, pos, d, 0, n);
            pos += n;
            return new MpExt { Code = code, Data = d };
        }

        private List<object> ReadArray(int n, int depth)
        {
            if (n > buf.Length - pos) throw new CardFormatException("MessagePack array larger than data");
            List<object> l = new List<object>(n);
            for (int i = 0; i < n; i++) l.Add(Read(depth + 1));
            return l;
        }

        private Dictionary<string, object> ReadMap(int n, int depth)
        {
            if (n > (buf.Length - pos) / 2 + 1) throw new CardFormatException("MessagePack map larger than data");
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
            {
                object k = Read(depth + 1);
                object v = Read(depth + 1);
                string ks = k as string ?? (k == null ? "null" : Convert.ToString(k, CultureInfo.InvariantCulture));
                d[ks] = v;
            }
            return d;
        }

        public object Read() { return Read(0); }

        private object Read(int depth)
        {
            if (depth > MaxDepth) throw new CardFormatException("MessagePack nested too deeply");
            Need(1);
            int b = buf[pos++];
            if (b <= 0x7f) return (long)b;
            if (b >= 0xe0) return (long)(b - 256);
            if (b <= 0x8f) return ReadMap(b & 15, depth);
            if (b <= 0x9f) return ReadArray(b & 15, depth);
            if (b <= 0xbf) return ReadStr(b & 31);
            switch (b)
            {
                case 0xc0: return null;
                case 0xc2: return false;
                case 0xc3: return true;
                case 0xc4: return ReadBin(ReadLen(1));
                case 0xc5: return ReadBin(ReadLen(2));
                case 0xc6: return ReadBin(ReadLen(4));
                case 0xc7: return ReadExt(ReadLen(1));
                case 0xc8: return ReadExt(ReadLen(2));
                case 0xc9: return ReadExt(ReadLen(4));
                case 0xca:
                    {
                        Need(4);
                        byte[] f = { buf[pos + 3], buf[pos + 2], buf[pos + 1], buf[pos] };
                        pos += 4;
                        return (double)BitConverter.ToSingle(f, 0);
                    }
                case 0xcb:
                    {
                        Need(8);
                        byte[] f = new byte[8];
                        for (int i = 0; i < 8; i++) f[i] = buf[pos + 7 - i];
                        pos += 8;
                        return BitConverter.ToDouble(f, 0);
                    }
                case 0xcc: return ReadBE(1);
                case 0xcd: return ReadBE(2);
                case 0xce: return ReadBE(4);
                case 0xcf: return ReadBE(8);
                case 0xd0: return (long)unchecked((sbyte)ReadBE(1));
                case 0xd1: return (long)unchecked((short)ReadBE(2));
                case 0xd2: return (long)unchecked((int)ReadBE(4));
                case 0xd3: return ReadBE(8);
                case 0xd4: return ReadExt(1);
                case 0xd5: return ReadExt(2);
                case 0xd6: return ReadExt(4);
                case 0xd7: return ReadExt(8);
                case 0xd8: return ReadExt(16);
                case 0xd9: return ReadStr(ReadLen(1));
                case 0xda: return ReadStr(ReadLen(2));
                case 0xdb: return ReadStr(ReadLen(4));
                case 0xdc: return ReadArray(ReadLen(2), depth);
                case 0xdd: return ReadArray(ReadLen(4), depth);
                case 0xde: return ReadMap(ReadLen(2), depth);
                case 0xdf: return ReadMap(ReadLen(4), depth);
            }
            throw new CardFormatException("bad MessagePack byte 0x" + b.ToString("x2"));
        }

        /// <summary>Advances over one value without building it (used for data that must not be decoded).</summary>
        public void Skip() { Skip(0); }

        private void Skip(int depth)
        {
            if (depth > MaxDepth) throw new CardFormatException("MessagePack nested too deeply");
            Need(1);
            int b = buf[pos++];
            if (b <= 0x7f || b >= 0xe0 || b == 0xc0 || b == 0xc2 || b == 0xc3) return;
            if (b <= 0x8f) { SkipN((b & 15) * 2, depth); return; }
            if (b <= 0x9f) { SkipN(b & 15, depth); return; }
            if (b <= 0xbf) { Advance(b & 31); return; }
            switch (b)
            {
                case 0xc4: case 0xd9: Advance(ReadLen(1)); return;
                case 0xc5: case 0xda: Advance(ReadLen(2)); return;
                case 0xc6: case 0xdb: Advance(ReadLen(4)); return;
                case 0xc7: Advance(ReadLen(1) + 1L); return;
                case 0xc8: Advance(ReadLen(2) + 1L); return;
                case 0xc9: Advance(ReadLen(4) + 1L); return;
                case 0xca: case 0xce: case 0xd2: Advance(4); return;
                case 0xcb: case 0xcf: case 0xd3: Advance(8); return;
                case 0xcc: case 0xd0: Advance(1); return;
                case 0xcd: case 0xd1: Advance(2); return;
                case 0xd4: Advance(2); return;
                case 0xd5: Advance(3); return;
                case 0xd6: Advance(5); return;
                case 0xd7: Advance(9); return;
                case 0xd8: Advance(17); return;
                case 0xdc: SkipN(ReadLen(2), depth); return;
                case 0xdd: SkipN(ReadLen(4), depth); return;
                case 0xde: SkipN(ReadLen(2) * 2L, depth); return;
                case 0xdf: SkipN(ReadLen(4) * 2L, depth); return;
            }
            throw new CardFormatException("bad MessagePack byte 0x" + b.ToString("x2"));
        }

        private void Advance(long n)
        {
            Need(n);
            pos += (int)n;
        }

        private void SkipN(long count, int depth)
        {
            if (count > buf.Length - pos) throw new CardFormatException("MessagePack container larger than data");
            for (long i = 0; i < count; i++) Skip(depth + 1);
        }

        /// <summary>Decodes a whole buffer, transparently unwrapping MessagePack-CSharp LZ4 (ext type 99: size int + LZ4 block).</summary>
        public static object Loads(byte[] data)
        {
            object v = new MpReader(data, 0).Read();
            MpExt e = v as MpExt;
            if (e != null && e.Code == 99)
            {
                MpReader r = new MpReader(e.Data, 0);
                object size = r.Read();
                if (!(size is long)) throw new CardFormatException("bad LZ4 size header");
                long usize = (long)size;
                if (usize < 0 || usize > MaxLz4Output) throw new CardFormatException("LZ4 output too large");
                byte[] block = new byte[e.Data.Length - r.Position];
                Buffer.BlockCopy(e.Data, r.Position, block, 0, block.Length);
                return Loads(Lz4Block(block, (int)usize));
            }
            return v;
        }

        public static byte[] Lz4Block(byte[] src, int usize)
        {
            byte[] outb = new byte[usize];
            int o = 0, i = 0, n = src.Length;
            while (i < n)
            {
                int tok = src[i++];
                int lit = tok >> 4;
                if (lit == 15)
                {
                    int x;
                    do
                    {
                        if (i >= n) throw new CardFormatException("bad LZ4 block");
                        x = src[i++]; lit += x;
                    } while (x == 255);
                }
                if (lit > n - i || lit > usize - o) throw new CardFormatException("bad LZ4 literal run");
                Buffer.BlockCopy(src, i, outb, o, lit);
                i += lit; o += lit;
                if (i >= n) break;
                if (i + 2 > n) throw new CardFormatException("bad LZ4 block");
                int off = src[i] | (src[i + 1] << 8);
                i += 2;
                int ml = tok & 15;
                if (ml == 15)
                {
                    int x;
                    do
                    {
                        if (i >= n) throw new CardFormatException("bad LZ4 block");
                        x = src[i++]; ml += x;
                    } while (x == 255);
                }
                ml += 4;
                if (off <= 0 || off > o || ml > usize - o) throw new CardFormatException("bad LZ4 match");
                for (int k = 0; k < ml; k++) { outb[o] = outb[o - off]; o++; }
            }
            if (o != usize) throw new CardFormatException("LZ4 size mismatch");
            return outb;
        }
    }

    /// <summary>One UniversalAutoResolver ResolveInfo stored in a card (ExtData "info" entry).</summary>
    public sealed class ResolveRow
    {
        public string ModId, Property, Author, Website, Name;
        public int Slot, LocalSlot, CategoryNo;

        public string Where { get { return CardDeps.DescribeProperty(Property); } }
    }

    public sealed class ExtSummary
    {
        public string Id;
        public int Version;
        public bool Hidden;
        public Dictionary<string, string> Keys = new Dictionary<string, string>();
    }

    public sealed class BlockInfo
    {
        public string Name, Version;
        public long Size;
    }

    public sealed class CardDepsResult
    {
        public string Marker, CardVersion;
        public List<BlockInfo> Blocks = new List<BlockInfo>();
        public List<ExtSummary> ExtData = new List<ExtSummary>();
        public List<ResolveRow> Rows = new List<ResolveRow>();
    }

    /// <summary>A mod the character needs: all rows of one GUID.</summary>
    public sealed class DepGroup
    {
        public string Guid, Name, Author, Website;
        public List<string> Uses = new List<string>();
        public List<int> Slots = new List<int>();
    }

    /// <summary>
    /// Decodes dependency info from a card file without loading it (port of tools/card_deps.py).
    /// Layout: optional PNG, int32 product, BinaryWriter strings (marker, version), int32 face length + bytes,
    /// int32 header length + MessagePack header {lstInfo:[{name,version,pos,size}]}, int64 total, data blocks at dataStart+pos.
    /// The "KKEx" block (version 3) holds Dictionary&lt;string, PluginData&gt; where PluginData = [int version, map] or nil.
    /// </summary>
    public static class CardDeps
    {
        public const string UarId = "com.bepis.sideloader.universalautoresolver";
        public const string UarIdLegacy = "EC.Core.Sideloader.UniversalAutoResolver";
        /// <summary>ExtData whose payload holds names of the card's author: only its size is ever reported.</summary>
        public static readonly string[] PrivateIds = { "marco.authordata" };
        public const long MaxCardBytes = 64L * 1024 * 1024;

        private static readonly byte[] PngSig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        public static CardDepsResult Decode(byte[] card)
        {
            if (card == null || card.Length < 16) throw new CardFormatException("file too small to be a card");
            if (card.Length > MaxCardBytes) throw new CardFormatException("card larger than 64 MB");
            int p = PngEnd(card);
            p += 4; // product id (int32)
            string marker = ReadBwString(card, ref p);
            if (!marker.StartsWith((char)0x3010 + "KoiKatu", StringComparison.Ordinal))
                throw new CardFormatException("not a Koikatsu card");
            CardDepsResult res = new CardDepsResult();
            res.Marker = Printable(marker, 40);
            res.CardVersion = Printable(ReadBwString(card, ref p), 20);
            int faceLen = ReadInt32(card, ref p);
            if (faceLen < 0 || faceLen > card.Length - p) throw new CardFormatException("bad face image length");
            p += faceLen;
            int hdrLen = ReadInt32(card, ref p);
            if (hdrLen <= 0 || hdrLen > card.Length - p) throw new CardFormatException("bad header length");
            MpReader hr = new MpReader(card, p);
            Dictionary<string, object> hdr = hr.Read() as Dictionary<string, object>;
            p += hdrLen;
            if (hdr == null) throw new CardFormatException("bad card header");
            if (card.Length - p < 8) throw new CardFormatException("truncated card");
            p += 8; // total data length (int64)
            int dataStart = p;

            List<object> blocks = Dict(hdr, "lstInfo") as List<object>;
            if (blocks == null) throw new CardFormatException("card header has no block list");
            long kkexPos = -1;
            foreach (object bo in blocks)
            {
                Dictionary<string, object> b = bo as Dictionary<string, object>;
                if (b == null) continue;
                BlockInfo bi = new BlockInfo
                {
                    Name = Printable(Str(Dict(b, "name")), 40),
                    Version = Printable(Str(Dict(b, "version")), 20),
                    Size = Num(Dict(b, "size"), -1)
                };
                res.Blocks.Add(bi);
                // The block order is not fixed (the real card lists KKEx first): always use pos.
                if (Str(Dict(b, "name")) == "KKEx" && Str(Dict(b, "version")) == "3") kkexPos = Num(Dict(b, "pos"), -1);
            }
            if (kkexPos < 0) return res;
            if (kkexPos >= card.Length - dataStart) throw new CardFormatException("bad KKEx block position");
            ReadExtData(card, dataStart + (int)kkexPos, res);
            return res;
        }

        private static void ReadExtData(byte[] card, int at, CardDepsResult res)
        {
            MpReader r = new MpReader(card, at);
            int count = ReadMapHeader(card, r);
            for (int i = 0; i < count; i++)
            {
                string id = r.Read() as string;
                if (id == null) throw new CardFormatException("bad ExtData key");
                ExtSummary s = new ExtSummary { Id = Printable(id, 80) };
                if (Array.IndexOf(PrivateIds, id) >= 0)
                {
                    int before = r.Position;
                    r.Skip();
                    s.Hidden = true;
                    s.Keys["size"] = "hidden " + (r.Position - before) + "B";
                    res.ExtData.Add(s);
                    continue;
                }
                List<object> pd = r.Read() as List<object>;
                res.ExtData.Add(s);
                if (pd == null || pd.Count < 2) continue; // PluginData may be nil
                s.Version = (int)Num(pd[0], 0);
                Dictionary<string, object> data = pd[1] as Dictionary<string, object>;
                if (data == null) continue;
                foreach (KeyValuePair<string, object> kv in data) s.Keys[Printable(kv.Key, 60)] = Describe(kv.Value);
                if (id == UarId || id == UarIdLegacy)
                    CollectRows(Dict(data, "info"), res.Rows);
            }
        }

        // The ExtData map header is read by hand so that private entries can be skipped instead of decoded.
        private static int ReadMapHeader(byte[] buf, MpReader r)
        {
            int p = r.Position;
            if (p >= buf.Length) throw new CardFormatException("truncated ExtData");
            int b = buf[p];
            long n;
            int adv;
            if (b >= 0x80 && b <= 0x8f) { n = b & 15; adv = 1; }
            else if (b == 0xde && p + 3 <= buf.Length) { n = (buf[p + 1] << 8) | buf[p + 2]; adv = 3; }
            else if (b == 0xdf && p + 5 <= buf.Length) { n = ((long)buf[p + 1] << 24) | ((long)buf[p + 2] << 16) | ((long)buf[p + 3] << 8) | buf[p + 4]; adv = 5; }
            else throw new CardFormatException("ExtData is not a map");
            if (n > buf.Length - p) throw new CardFormatException("ExtData map larger than data");
            r.Seek(p + adv);
            return (int)n;
        }

        private static void CollectRows(object info, List<ResolveRow> rows)
        {
            List<object> list = info as List<object>;
            if (list == null) return;
            foreach (object o in list)
            {
                object v = o;
                byte[] bin = o as byte[];
                if (bin != null) v = MpReader.Loads(bin);
                Dictionary<string, object> m = v as Dictionary<string, object>;
                if (m == null) continue;
                ResolveRow row = new ResolveRow();
                row.ModId = Str(Dict(m, "ModID"));
                row.Property = Str(Dict(m, "Property"));
                row.Author = Str(Dict(m, "Author"));
                row.Website = Str(Dict(m, "Website"));
                row.Name = Str(Dict(m, "Name"));
                row.Slot = (int)Num(Dict(m, "Slot"), -1);
                row.LocalSlot = (int)Num(Dict(m, "LocalSlot"), -1);
                row.CategoryNo = CategoryOf(Dict(m, "CategoryNo"));
                if (row.ModId == null) continue;
                rows.Add(row);
            }
        }

        private static int CategoryOf(object v)
        {
            if (v is long) return (int)(long)v;
            string s = v as string;
            if (s != null)
            {
                int n;
                if (int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return n;
                foreach (AssetCategory c in AssetCategories.All)
                    if (c.Name == s) return c.No;
            }
            return -1;
        }

        private static string Describe(object v)
        {
            if (v == null) return "nil";
            if (v is byte[]) return "bin " + ((byte[])v).Length + "B";
            if (v is MpBlob) return "bin " + ((MpBlob)v).Length + "B";
            if (v is string) return "str " + ((string)v).Length;
            if (v is List<object>) return "array[" + ((List<object>)v).Count + "]";
            if (v is Dictionary<string, object>) return "map[" + ((Dictionary<string, object>)v).Count + "]";
            if (v is MpExt) return "ext " + ((MpExt)v).Code;
            return v.GetType().Name.ToLowerInvariant();
        }

        public static List<DepGroup> Group(IEnumerable<ResolveRow> rows)
        {
            List<DepGroup> groups = new List<DepGroup>();
            Dictionary<string, DepGroup> byGuid = new Dictionary<string, DepGroup>(StringComparer.Ordinal);
            foreach (ResolveRow r in rows)
            {
                DepGroup g;
                if (!byGuid.TryGetValue(r.ModId, out g))
                {
                    g = new DepGroup { Guid = r.ModId, Name = r.Name, Author = r.Author, Website = r.Website };
                    byGuid[r.ModId] = g;
                    groups.Add(g);
                }
                string use = r.Where;
                if (!g.Uses.Contains(use)) g.Uses.Add(use);
                if (!g.Slots.Contains(r.LocalSlot)) g.Slots.Add(r.LocalSlot);
            }
            return groups;
        }

        private static readonly Dictionary<string, string> ClothesParts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ClothesTop", "top" }, { "ClothesBot", "bottom" }, { "ClothesBra", "bra" }, { "ClothesShorts", "panties" },
            { "ClothesGloves", "gloves" }, { "ClothesPants", "pantyhose" }, { "ClothesSocks", "socks" },
            { "ClothesShoesInner", "shoes_indoor" }, { "ClothesShoesOuter", "shoes_outdoor" },
            { "ClothesJacketSubA", "top_part_a (jacket)" }, { "ClothesJacketSubB", "top_part_b (jacket)" }, { "ClothesJacketSubC", "top_part_c (jacket)" },
            { "ClothesSailorSubA", "top_part_a (sailor)" }, { "ClothesSailorSubB", "top_part_b (sailor)" }, { "ClothesSailorSubC", "top_part_c (sailor)" },
        };

        /// <summary>Human text for a ResolveInfo property ("outfit1.ChaFileClothes.ClothesTop" -> "outfit 1 top"). Property is untrusted.</summary>
        public static string DescribeProperty(string property)
        {
            if (string.IsNullOrEmpty(property)) return "unknown";
            string s = property;
            string outfit = null;
            if (s.StartsWith("outfit", StringComparison.Ordinal))
            {
                int dot = s.IndexOf('.');
                if (dot > 0)
                {
                    string num = s.Substring(6, dot - 6);
                    outfit = num.Length == 0 ? "outfit" : "outfit " + Printable(num, 4);
                    s = s.Substring(dot + 1);
                }
            }
            string text;
            if (s.StartsWith("accessory", StringComparison.Ordinal) && s.IndexOf('.') > 9)
            {
                int dot = s.IndexOf('.');
                text = "accessory slot " + Printable(s.Substring(9, dot - 9), 4);
            }
            else if (s.StartsWith("ChaFileClothes.", StringComparison.Ordinal))
            {
                string part = s.Substring("ChaFileClothes.".Length);
                string label;
                if (ClothesParts.TryGetValue(part, out label)) text = label;
                else if (part.EndsWith("Emblem", StringComparison.Ordinal)) text = "emblem";
                else if (part.StartsWith("Pattern", StringComparison.Ordinal)) text = "clothes pattern";
                else text = "clothes " + Printable(part, 40);
            }
            else if (s.StartsWith("ChaFileFace.", StringComparison.Ordinal)) text = "face " + Printable(s.Substring(12), 40);
            else if (s.StartsWith("ChaFileBody.", StringComparison.Ordinal)) text = "body " + Printable(s.Substring(12), 40);
            else if (s.StartsWith("ChaFileHair.", StringComparison.Ordinal)) text = "hair " + Printable(s.Substring(12), 40);
            else if (s.StartsWith("ChaFileMakeup.", StringComparison.Ordinal)) text = "makeup " + Printable(s.Substring(14), 40);
            else text = Printable(s, 60);
            return outfit == null ? text : outfit + " " + text;
        }

        /// <summary>Strips control characters and caps the length: strings come from untrusted card or mod data.</summary>
        public static string Printable(string s, int max)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(Math.Min(s.Length, max));
            foreach (char c in s)
            {
                if (sb.Length >= max) break;
                sb.Append(c < ' ' || c == (char)0x2028 || c == (char)0x2029 || c == (char)0x7f ? ' ' : c);
            }
            return sb.ToString();
        }

        private static object Dict(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v : null;
        }

        private static object Dict(object d, string key)
        {
            Dictionary<string, object> m = d as Dictionary<string, object>;
            return m == null ? null : Dict(m, key);
        }

        private static string Str(object v)
        {
            return v as string;
        }

        private static long Num(object v, long fallback)
        {
            return v is long ? (long)v : fallback;
        }

        // ---- container helpers

        private static int PngEnd(byte[] b)
        {
            for (int i = 0; i < PngSig.Length; i++)
                if (b[i] != PngSig[i]) return 0;
            int p = 8;
            while (p + 12 <= b.Length)
            {
                long len = ((long)b[p] << 24) | ((long)b[p + 1] << 16) | ((long)b[p + 2] << 8) | b[p + 3];
                bool iend = b[p + 4] == 'I' && b[p + 5] == 'E' && b[p + 6] == 'N' && b[p + 7] == 'D';
                long next = p + 12L + len;
                if (next > b.Length) break;
                p = (int)next;
                if (iend) return p;
            }
            throw new CardFormatException("PNG without IEND");
        }

        private static int ReadInt32(byte[] b, ref int p)
        {
            if (b.Length - p < 4) throw new CardFormatException("truncated card");
            int v = b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24);
            p += 4;
            return v;
        }

        // .NET BinaryWriter string: 7-bit encoded byte length + UTF-8.
        private static string ReadBwString(byte[] b, ref int p)
        {
            long n = 0;
            int shift = 0;
            while (true)
            {
                if (p >= b.Length || shift > 28) throw new CardFormatException("bad string length");
                int x = b[p++];
                n |= (long)(x & 0x7f) << shift;
                shift += 7;
                if ((x & 0x80) == 0) break;
            }
            if (n > b.Length - p) throw new CardFormatException("bad string length");
            string s = Encoding.UTF8.GetString(b, p, (int)n);
            p += (int)n;
            return s;
        }
    }
}
