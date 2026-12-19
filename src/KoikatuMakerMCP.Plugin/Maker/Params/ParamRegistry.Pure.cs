#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>A problem with a parameter key or value. The commands turn it into BAD_ARGS; the message names the key and the valid range / options.</summary>
    internal sealed class ParamException : Exception
    {
        public readonly string Hint;
        public ParamException(string message, string hint = null) : base(message) { Hint = hint; }
    }

    internal enum ParamType { Float, Int, Bool, Enum, Color, AssetId }

    internal enum TargetKind { ShapeFace, ShapeBody, Field }

    internal sealed class EnumOption
    {
        public long Value;
        public string Name;
    }

    /// <summary>One row of data/params.json. Immutable after load.</summary>
    internal sealed class ParamDef
    {
        public string Key, Group, Label, Desc, Note, SweepView;
        public ParamType Type;
        public double Min, Max, Step, ExtMin, ExtMax;
        public bool Unlockable, ZeroOk, DirectionVerified = true;
        /// <summary>double (float), long (int/enum/asset_id), bool, or float[4] RGBA (color).</summary>
        public object Default;
        public int Category;
        public int Order;
        public List<EnumOption> Enum = new List<EnumOption>();
        public List<string> Apply = new List<string>();
        public List<ApplyOp> Ops = new List<ApplyOp>();
        public List<string> Masks = new List<string>();
        public List<string> Tags = new List<string>();
        public string Target;
        public TargetKind Kind;
        public int ShapeIndex;
        /// <summary>F, B or M for field targets (face file, body file, makeup).</summary>
        public char Root;
        public string Path;
        public int Index;

        public EnumOption FindOption(long value)
        {
            foreach (EnumOption o in Enum) if (o.Value == value) return o;
            return null;
        }

        public string TypeName
        {
            get
            {
                switch (Type)
                {
                    case ParamType.Float: return "float";
                    case ParamType.Int: return "int";
                    case ParamType.Bool: return "bool";
                    case ParamType.Enum: return "enum";
                    case ParamType.Color: return "color";
                    default: return "asset_id";
                }
            }
        }
    }

    internal sealed class ParamGroup
    {
        public string Id, Label, View;
    }

    internal enum ApplyKind { Method, Eye, White, FaceTex, FaceColor, FaceLayout, BodyTex, BodyColor, BodyLayout, ShapeUpdate, Head, LayoutPreset }

    /// <summary>One parsed apply step. The interpreter (ParamApply) knows what each kind calls on ChaControl.</summary>
    internal sealed class ApplyOp
    {
        public ApplyKind Kind;
        public string Method;
        /// <summary>Eye: 0 left, 1 right. LayoutPreset: slot 0/1.</summary>
        public int Slot;
        /// <summary>Eye: base texture, mask texture, colour+offset. White: texture, colour.</summary>
        public bool A, B, C;
        /// <summary>Composite-texture kind bit index (face: base 0 sub 1 paint1 2 paint2 3 cheek 4 lipline 5 mole 6; body: base 0 sub 1 paint1 2 paint2 3 sunburn 4 nail 5).</summary>
        public int Bit;
    }

    internal static class ApplyTokens
    {
        /// <summary>Parameterless ChaControl methods a row may call. ParamApply maps every name here to a real call (checked at start).</summary>
        public static readonly string[] Methods =
        {
            "ChangeSettingFaceDetail", "ChangeSettingFaceDetailPower", "ChangeSettingCheekGlossPower", "ChangeSettingEyebrow",
            "ChangeSettingEyebrowColor", "ChangeSettingNose", "ChangeSettingEyeHiUp", "ChangeSettingEyeHiUpColor",
            "ChangeSettingEyeHiDown", "ChangeSettingEyeHiDownColor", "ChangeSettingEyeHLUpPosY", "ChangeSettingEyeHLDownPosY",
            "ChangeSettingEyePosX", "ChangeSettingEyePosY", "ChangeSettingEyeScaleWidth", "ChangeSettingEyeScaleHeight",
            "ChangeSettingEyelineUp", "ChangeSettingEyelineDown", "ChangeSettingEyelineColor", "VisibleDoubleTooth",
            "ChangeSettingEyeShadow", "ChangeSettingEyeShadowColor", "ChangeSettingLip", "ChangeSettingLipColor",
            "ChangeSettingLipGlossPower", "ChangeSettingNip", "ChangeSettingNipColor", "ChangeSettingNipGlossPower",
            "ChangeSettingAreolaSize", "ChangeSettingUnderhair", "ChangeSettingUnderhairColor", "VisibleAddBodyLine",
            "ChangeSettingBodyDetail", "ChangeSettingBodyDetailPower", "ChangeSettingSkinGlossPower", "ChangeSettingNailGlossPower",
            "UpdateBustSoftness", "UpdateBustGravity", "SetForegroundEyesAndEyebrow",
        };

        public static readonly string[] FaceKinds = { "base", "sub", "paint1", "paint2", "cheek", "lipline", "mole" };
        public static readonly string[] BodyKinds = { "base", "sub", "paint1", "paint2", "sunburn", "nail" };

        /// <summary>Runtime conditions that can hide or alter the effect of a row (ParamApply evaluates them).</summary>
        public static readonly string[] Masks = { "makeup_coordinate", "skin_gloss_status", "nip_stand_status", "mouth_mask", "highlight_hidden", "blush_status" };

        public static ApplyOp Parse(string token)
        {
            string[] p = token.Split(':');
            ApplyOp op = new ApplyOp();
            switch (p[0])
            {
                case "m":
                    Need(token, p.Length == 2 && Array.IndexOf(Methods, p[1]) >= 0);
                    op.Kind = ApplyKind.Method; op.Method = p[1];
                    break;
                case "eye":
                    Need(token, p.Length == 5 && (p[1] == "0" || p[1] == "1") && Bit01(p[2]) && Bit01(p[3]) && Bit01(p[4]));
                    op.Kind = ApplyKind.Eye; op.Slot = p[1][0] - '0'; op.A = p[2] == "1"; op.B = p[3] == "1"; op.C = p[4] == "1";
                    break;
                case "white":
                    Need(token, p.Length == 3 && Bit01(p[1]) && Bit01(p[2]));
                    op.Kind = ApplyKind.White; op.A = p[1] == "1"; op.B = p[2] == "1";
                    break;
                case "ftex": op = Kind(token, p, ApplyKind.FaceTex, FaceKinds, FaceKinds); break;
                case "fcol": op = Kind(token, p, ApplyKind.FaceColor, FaceKinds, FaceKinds); break;
                case "flay": op = Kind(token, p, ApplyKind.FaceLayout, FaceKinds, new[] { "paint1", "paint2", "mole" }); break;
                case "btex": op = Kind(token, p, ApplyKind.BodyTex, BodyKinds, new[] { "base", "sub", "paint1", "paint2", "sunburn" }); break;
                case "bcol": op = Kind(token, p, ApplyKind.BodyColor, BodyKinds, BodyKinds); break;
                case "blay": op = Kind(token, p, ApplyKind.BodyLayout, BodyKinds, new[] { "paint1", "paint2" }); break;
                case "layout_preset":
                    Need(token, p.Length == 2 && (p[1] == "0" || p[1] == "1"));
                    op.Kind = ApplyKind.LayoutPreset; op.Slot = p[1][0] - '0';
                    break;
                case "head":
                    Need(token, p.Length == 1);
                    op.Kind = ApplyKind.Head;
                    break;
                case "shape_update":
                    Need(token, p.Length == 1);
                    op.Kind = ApplyKind.ShapeUpdate;
                    break;
                default:
                    Need(token, false);
                    break;
            }
            return op;
        }

        private static ApplyOp Kind(string token, string[] p, ApplyKind kind, string[] all, string[] allowed)
        {
            Need(token, p.Length == 2 && Array.IndexOf(allowed, p[1]) >= 0);
            return new ApplyOp { Kind = kind, Bit = Array.IndexOf(all, p[1]) };
        }

        private static bool Bit01(string s) { return s == "0" || s == "1"; }

        private static void Need(string token, bool ok)
        {
            if (!ok) throw new ParamException("Invalid apply token \"" + token + "\".");
        }
    }

    /// <summary>The parameter table (data/params.json): lookup, selection by key or group, search, validation of the data itself.</summary>
    internal sealed class ParamRegistry
    {
        public const string ResourceName = "params.json";

        private static readonly Regex KeyRx = new Regex("^[a-z][a-z0-9_]*(\\.[a-z0-9_]+)+$");
        private static readonly Regex TargetRx = new Regex("^(?:shape\\.(face|body)\\[(\\d+)\\]|([FBM])\\.([A-Za-z]\\w*(?:\\[\\d+\\])?(?:\\.[A-Za-z]\\w*)?))$");

        public readonly List<ParamDef> Params = new List<ParamDef>();
        public readonly List<ParamGroup> Groups = new List<ParamGroup>();
        public int FaceShapeCount, BodyShapeCount;
        public double UnlockMin = -1, UnlockMax = 2;
        private readonly Dictionary<string, ParamDef> byKey = new Dictionary<string, ParamDef>(StringComparer.Ordinal);

        /// <summary>Loads the embedded params.json of <paramref name="asm"/>.</summary>
        public static ParamRegistry LoadEmbedded(Assembly asm)
        {
            using (Stream s = asm.GetManifestResourceStream(ResourceName))
            {
                if (s == null) throw new ParamException("Embedded resource " + ResourceName + " is missing from " + asm.GetName().Name + ".");
                using (StreamReader r = new StreamReader(s, new UTF8Encoding(false)))
                    return Parse(r.ReadToEnd());
            }
        }

        public static ParamRegistry Parse(string json)
        {
            Dictionary<string, object> root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new ParamException("params.json: the root must be an object.");
            ParamRegistry reg = new ParamRegistry();
            reg.FaceShapeCount = (int)Num(root, "face_shape_count", "root");
            reg.BodyShapeCount = (int)Num(root, "body_shape_count", "root");
            Dictionary<string, object> su = Obj(root, "slider_unlocker", "root");
            reg.UnlockMin = Num(su, "min", "slider_unlocker");
            reg.UnlockMax = Num(su, "max", "slider_unlocker");

            Dictionary<string, bool> groupIds = new Dictionary<string, bool>();
            foreach (object g in List(root, "groups", "root"))
            {
                Dictionary<string, object> go = g as Dictionary<string, object>;
                if (go == null) throw new ParamException("params.json: a group is not an object.");
                ParamGroup pg = new ParamGroup { Id = Str(go, "id", "group"), Label = Str(go, "label", "group"), View = OptStr(go, "view") };
                if (groupIds.ContainsKey(pg.Id)) throw new ParamException("params.json: duplicate group " + pg.Id + ".");
                groupIds[pg.Id] = true;
                reg.Groups.Add(pg);
            }

            int index = 0;
            foreach (object o in List(root, "params", "root"))
            {
                Dictionary<string, object> po = o as Dictionary<string, object>;
                if (po == null) throw new ParamException("params.json: a param row is not an object.");
                ParamDef d = ParseRow(po, groupIds);
                d.Index = index++;
                if (reg.byKey.ContainsKey(d.Key)) throw new ParamException("params.json: duplicate key " + d.Key + ".");
                reg.byKey[d.Key] = d;
                reg.Params.Add(d);
            }
            reg.CheckShapeCoverage();
            return reg;
        }

        private static ParamDef ParseRow(Dictionary<string, object> r, Dictionary<string, bool> groupIds)
        {
            string key = Str(r, "key", "row");
            if (!KeyRx.IsMatch(key)) throw new ParamException("params.json: bad key \"" + key + "\" (lower snake dotted expected).");
            ParamDef d = new ParamDef { Key = key };
            d.Group = Str(r, "group", key);
            if (!groupIds.ContainsKey(d.Group)) throw new ParamException(key + ": unknown group " + d.Group + ".");
            d.Label = Str(r, "label", key);
            d.Desc = Str(r, "desc", key);
            d.Note = OptStr(r, "note");
            d.SweepView = OptStr(r, "sweep_view");
            d.Order = (int)Num(r, "order", key);
            d.Unlockable = Flag(r, "unlockable", false);
            d.ZeroOk = Flag(r, "zero_ok", false);
            d.DirectionVerified = Flag(r, "direction_verified", true);
            foreach (object t in OptList(r, "tags")) d.Tags.Add(Convert.ToString(t, CultureInfo.InvariantCulture));
            foreach (object m in OptList(r, "masks"))
            {
                string ms = Convert.ToString(m, CultureInfo.InvariantCulture);
                if (Array.IndexOf(ApplyTokens.Masks, ms) < 0) throw new ParamException(key + ": unknown mask " + ms + ".");
                d.Masks.Add(ms);
            }
            foreach (object a in OptList(r, "apply"))
            {
                string tok = Convert.ToString(a, CultureInfo.InvariantCulture);
                try { d.Ops.Add(ApplyTokens.Parse(tok)); }
                catch (ParamException e) { throw new ParamException(key + ": " + e.Message); }
                d.Apply.Add(tok);
            }

            string type = Str(r, "type", key);
            object def = r.ContainsKey("default") ? r["default"] : null;
            switch (type)
            {
                case "float":
                    d.Type = ParamType.Float;
                    d.Min = Num(r, "min", key); d.Max = Num(r, "max", key); d.Step = Num(r, "step", key);
                    if (d.Min >= d.Max) throw new ParamException(key + ": min must be below max.");
                    d.Default = ToDouble(key, def);
                    if (d.Unlockable)
                    {
                        d.ExtMin = Num(r, "ext_min", key); d.ExtMax = Num(r, "ext_max", key);
                        if (d.ExtMin > d.Min || d.ExtMax < d.Max) throw new ParamException(key + ": the unlocked range must contain the normal range.");
                    }
                    else { d.ExtMin = d.Min; d.ExtMax = d.Max; }
                    if ((double)d.Default < d.Min || (double)d.Default > d.Max) throw new ParamException(key + ": default is outside min..max.");
                    break;
                case "int":
                    d.Type = ParamType.Int;
                    d.Min = Num(r, "min", key); d.Max = Num(r, "max", key);
                    d.Default = ToLong(key, def);
                    if ((long)d.Default < d.Min || (long)d.Default > d.Max) throw new ParamException(key + ": default is outside min..max.");
                    break;
                case "bool":
                    d.Type = ParamType.Bool;
                    if (!(def is bool)) throw new ParamException(key + ": default must be true or false.");
                    d.Default = (bool)def;
                    break;
                case "enum":
                    d.Type = ParamType.Enum;
                    foreach (object eo in List(r, "enum", key))
                    {
                        Dictionary<string, object> e = eo as Dictionary<string, object>;
                        if (e == null) throw new ParamException(key + ": bad enum option.");
                        d.Enum.Add(new EnumOption { Value = (long)Num(e, "v", key), Name = Str(e, "name", key) });
                    }
                    if (d.Enum.Count == 0) throw new ParamException(key + ": enum has no options.");
                    d.Default = ToLong(key, def);
                    if (d.FindOption((long)d.Default) == null) throw new ParamException(key + ": default is not one of the options.");
                    break;
                case "color":
                    d.Type = ParamType.Color;
                    float[] c;
                    string err;
                    if (!Colors.TryParse(def, out c, out err)) throw new ParamException(key + ": default colour: " + err);
                    d.Default = c;
                    break;
                case "asset_id":
                    d.Type = ParamType.AssetId;
                    d.Category = (int)Num(r, "category", key);
                    if (d.Category <= 0) throw new ParamException(key + ": category must be a ChaListDefine.CategoryNo value.");
                    d.Default = ToLong(key, def);
                    break;
                default:
                    throw new ParamException(key + ": unknown type \"" + type + "\".");
            }

            string target = Str(r, "target", key);
            d.Target = target;
            Match tm = TargetRx.Match(target);
            if (!tm.Success) throw new ParamException(key + ": bad target \"" + target + "\".");
            if (tm.Groups[1].Success)
            {
                d.Kind = tm.Groups[1].Value == "face" ? TargetKind.ShapeFace : TargetKind.ShapeBody;
                d.ShapeIndex = int.Parse(tm.Groups[2].Value, CultureInfo.InvariantCulture);
                if (d.Type != ParamType.Float) throw new ParamException(key + ": shape targets must be float.");
            }
            else
            {
                d.Kind = TargetKind.Field;
                d.Root = tm.Groups[3].Value[0];
                d.Path = tm.Groups[4].Value;
            }
            foreach (ApplyOp op in d.Ops)
                if (op.Kind == ApplyKind.Head && d.Type != ParamType.AssetId) throw new ParamException(key + ": the head step needs an asset_id row.");
            return d;
        }

        private void CheckShapeCoverage()
        {
            bool[] face = new bool[FaceShapeCount], body = new bool[BodyShapeCount];
            foreach (ParamDef d in Params)
            {
                if (d.Kind == TargetKind.ShapeFace)
                {
                    if (d.ShapeIndex >= FaceShapeCount || face[d.ShapeIndex]) throw new ParamException(d.Key + ": face shape index " + d.ShapeIndex + " is out of range or used twice.");
                    face[d.ShapeIndex] = true;
                }
                else if (d.Kind == TargetKind.ShapeBody)
                {
                    if (d.ShapeIndex >= BodyShapeCount || body[d.ShapeIndex]) throw new ParamException(d.Key + ": body shape index " + d.ShapeIndex + " is out of range or used twice.");
                    body[d.ShapeIndex] = true;
                }
            }
            for (int i = 0; i < face.Length; i++) if (!face[i]) throw new ParamException("params.json: face shape index " + i + " has no row.");
            for (int i = 0; i < body.Length; i++) if (!body[i]) throw new ParamException("params.json: body shape index " + i + " has no row.");
        }

        // ------------------------------------------------------------------ lookup

        public bool TryGet(string key, out ParamDef d) { return byKey.TryGetValue(key ?? "", out d); }

        public ParamDef Get(string key)
        {
            ParamDef d;
            if (TryGet(key, out d)) return d;
            List<string> near = Suggest(key, 4);
            throw new ParamException("Unknown parameter \"" + key + "\".",
                near.Count > 0 ? "Did you mean: " + string.Join(", ", near.ToArray()) + "? Use param_list to browse keys." : "Use param_list to browse keys.");
        }

        public ParamGroup FindGroup(string id)
        {
            foreach (ParamGroup g in Groups) if (g.Id == id) return g;
            return null;
        }

        /// <summary>A group spec matches a row when it equals its group id or is a dotted prefix of it ("face" matches every face.* group).</summary>
        public static bool InGroup(ParamDef d, string spec)
        {
            return d.Group == spec || d.Group.StartsWith(spec + ".", StringComparison.Ordinal);
        }

        public bool GroupExists(string spec)
        {
            foreach (ParamGroup g in Groups)
                if (g.Id == spec || g.Id.StartsWith(spec + ".", StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Rows named by keys and/or groups, registry order, no duplicates. Null/empty keys AND groups = every row.</summary>
        public List<ParamDef> Select(IList<string> keys, IList<string> groups)
        {
            bool none = (keys == null || keys.Count == 0) && (groups == null || groups.Count == 0);
            List<ParamDef> res = new List<ParamDef>();
            Dictionary<string, bool> seen = new Dictionary<string, bool>();
            if (none)
            {
                res.AddRange(Params);
                return res;
            }
            if (keys != null)
                foreach (string k in keys)
                {
                    ParamDef d = Get(k);
                    if (!seen.ContainsKey(d.Key)) { seen[d.Key] = true; res.Add(d); }
                }
            if (groups != null)
                foreach (string g in groups)
                {
                    if (!GroupExists(g))
                        throw new ParamException("Unknown group \"" + g + "\".", "Groups: " + GroupIds() + " (a prefix such as \"face\" selects all groups below it).");
                    foreach (ParamDef d in Params)
                        if (InGroup(d, g) && !seen.ContainsKey(d.Key)) { seen[d.Key] = true; res.Add(d); }
                }
            res.Sort(delegate (ParamDef a, ParamDef b) { return a.Index.CompareTo(b.Index); });
            return res;
        }

        public string GroupIds()
        {
            List<string> ids = new List<string>();
            foreach (ParamGroup g in Groups) ids.Add(g.Id);
            return string.Join(", ", ids.ToArray());
        }

        /// <summary>Case-insensitive AND search over key, label, description and tags.</summary>
        public List<ParamDef> Search(string query, string group)
        {
            string[] words = (query ?? "").ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            List<ParamDef> res = new List<ParamDef>();
            foreach (ParamDef d in Params)
            {
                if (!string.IsNullOrEmpty(group) && !InGroup(d, group)) continue;
                string hay = (d.Key + " " + d.Label + " " + d.Desc + " " + string.Join(" ", d.Tags.ToArray())).ToLowerInvariant();
                bool all = true;
                foreach (string w in words) if (hay.IndexOf(w, StringComparison.Ordinal) < 0) { all = false; break; }
                if (all) res.Add(d);
            }
            return res;
        }

        /// <summary>Up to <paramref name="max"/> keys that look like a mistyped <paramref name="key"/>.</summary>
        public List<string> Suggest(string key, int max)
        {
            key = (key ?? "").ToLowerInvariant();
            List<KeyValuePair<int, string>> scored = new List<KeyValuePair<int, string>>();
            string last = key.Substring(key.LastIndexOf('.') + 1);
            foreach (ParamDef d in Params)
            {
                int dist = Levenshtein(key, d.Key);
                int score = dist;
                if (key.Length >= 3 && d.Key.IndexOf(key, StringComparison.Ordinal) >= 0) score = Math.Min(score, 1);
                else if (last.Length >= 3 && d.Key.EndsWith("." + last, StringComparison.Ordinal)) score = Math.Min(score, 2);
                else if (last.Length >= 4 && d.Key.IndexOf(last, StringComparison.Ordinal) >= 0) score = Math.Min(score, 3);
                if (score <= Math.Max(3, key.Length / 4)) scored.Add(new KeyValuePair<int, string>(score, d.Key));
            }
            scored.Sort(delegate (KeyValuePair<int, string> a, KeyValuePair<int, string> b) { return a.Key != b.Key ? a.Key.CompareTo(b.Key) : string.CompareOrdinal(a.Value, b.Value); });
            List<string> res = new List<string>();
            for (int i = 0; i < scored.Count && i < max; i++) res.Add(scored[i].Value);
            return res;
        }

        private static int Levenshtein(string a, string b)
        {
            int[] prev = new int[b.Length + 1], cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                int[] t = prev; prev = cur; cur = t;
            }
            return prev[b.Length];
        }

        // ------------------------------------------------------------------ JSON tree helpers

        private static object Req(Dictionary<string, object> o, string k, string where)
        {
            object v;
            if (!o.TryGetValue(k, out v) || v == null) throw new ParamException("params.json: " + where + " is missing \"" + k + "\".");
            return v;
        }

        private static string Str(Dictionary<string, object> o, string k, string where)
        {
            string s = Req(o, k, where) as string;
            if (s == null) throw new ParamException("params.json: " + where + "." + k + " must be a string.");
            return s;
        }

        private static string OptStr(Dictionary<string, object> o, string k)
        {
            object v;
            return o.TryGetValue(k, out v) ? v as string : null;
        }

        private static double Num(Dictionary<string, object> o, string k, string where)
        {
            return ToDouble(where + "." + k, Req(o, k, where));
        }

        private static bool Flag(Dictionary<string, object> o, string k, bool def)
        {
            object v;
            return o.TryGetValue(k, out v) && v is bool ? (bool)v : def;
        }

        private static List<object> List(Dictionary<string, object> o, string k, string where)
        {
            List<object> l = Req(o, k, where) as List<object>;
            if (l == null) throw new ParamException("params.json: " + where + "." + k + " must be an array.");
            return l;
        }

        private static List<object> OptList(Dictionary<string, object> o, string k)
        {
            object v;
            return (o.TryGetValue(k, out v) ? v as List<object> : null) ?? new List<object>();
        }

        private static Dictionary<string, object> Obj(Dictionary<string, object> o, string k, string where)
        {
            Dictionary<string, object> d = Req(o, k, where) as Dictionary<string, object>;
            if (d == null) throw new ParamException("params.json: " + where + "." + k + " must be an object.");
            return d;
        }

        internal static double ToDouble(string where, object v)
        {
            if (v is long) return (long)v;
            if (v is double) return (double)v;
            throw new ParamException("params.json: " + where + " must be a number.");
        }

        internal static long ToLong(string where, object v)
        {
            if (v is long) return (long)v;
            if (v is double && Math.Floor((double)v) == (double)v) return (long)(double)v;
            throw new ParamException("params.json: " + where + " must be an integer.");
        }
    }
}
