using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KoikatuMakerMCP.Maker
{
    internal enum TexTargetKind { Body, Face, EyeL, EyeR, Eyebrow, Eyeline, Clothes, ClothesSub, Hair, Accessory }

    /// <summary>Which mod stores the edit (and therefore the card data).</summary>
    internal enum Mechanism { Ksox, Kcox, Me }

    /// <summary>A parsed texture target id such as "body", "clothes:top", "hair:front" or "acc:3".</summary>
    internal struct TargetRef
    {
        public TexTargetKind Kind;
        public int Index;

        public string Id { get { return TargetIds.Format(this); } }
    }

    /// <summary>Stable target ids and the fixed mapping from a target to the mod operation that edits it. Unity-free.</summary>
    internal static class TargetIds
    {
        // Order is the ChaFileDefine.ClothesKind / ClothesSubKind / HairKind enum order (KCOX and ME slots are these indices).
        public static readonly string[] ClothesNames = { "top", "bot", "bra", "shorts", "gloves", "panst", "socks", "shoes_inner", "shoes_outer" };
        public static readonly string[] ClothesSubNames = { "a", "b", "c" };
        public static readonly string[] HairNames = { "back", "front", "side", "option" };
        private static readonly string[] KcoxIds =
        {
            "ct_clothesTop", "ct_clothesBot", "ct_bra", "ct_shorts", "ct_gloves", "ct_panst", "ct_socks", "ct_shoes_inner", "ct_shoes_outer"
        };
        private static readonly string[] KcoxSubIds = { "ct_top_parts_A", "ct_top_parts_B", "ct_top_parts_C" };

        public const string Syntax = "body | face | eye_l | eye_r | eyebrow | eyeline | clothes:<top|bot|bra|shorts|gloves|panst|socks|shoes_inner|shoes_outer> | clothes_sub:<a|b|c> | hair:<back|front|side|option> | acc:<slot number>";

        public static bool TryParse(string text, out TargetRef r, out string error)
        {
            r = new TargetRef();
            error = null;
            string t = (text ?? string.Empty).Trim().ToLowerInvariant();
            string head = t, arg = null;
            int colon = t.IndexOf(':');
            if (colon >= 0) { head = t.Substring(0, colon); arg = t.Substring(colon + 1); }

            switch (head)
            {
                case "body": return Plain(t, TexTargetKind.Body, arg, out r, out error);
                case "face": return Plain(t, TexTargetKind.Face, arg, out r, out error);
                case "eye_l": return Plain(t, TexTargetKind.EyeL, arg, out r, out error);
                case "eye_r": return Plain(t, TexTargetKind.EyeR, arg, out r, out error);
                case "eyebrow": return Plain(t, TexTargetKind.Eyebrow, arg, out r, out error);
                case "eyeline": return Plain(t, TexTargetKind.Eyeline, arg, out r, out error);
                case "clothes": return Indexed(TexTargetKind.Clothes, arg, ClothesNames, out r, out error);
                case "clothes_sub": return Indexed(TexTargetKind.ClothesSub, arg, ClothesSubNames, out r, out error);
                case "hair": return Indexed(TexTargetKind.Hair, arg, HairNames, out r, out error);
                case "acc":
                case "accessory":
                    {
                        int n;
                        if (arg == null || !int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n > 99)
                        {
                            error = "Accessory targets look like \"acc:0\" (slot number, 0-based).";
                            return false;
                        }
                        r = new TargetRef { Kind = TexTargetKind.Accessory, Index = n };
                        return true;
                    }
            }
            error = "Unknown target \"" + text + "\". Valid forms: " + Syntax + ".";
            return false;
        }

        private static bool Plain(string full, TexTargetKind kind, string arg, out TargetRef r, out string error)
        {
            r = new TargetRef { Kind = kind };
            error = null;
            if (arg == null) return true;
            error = "Target \"" + full + "\" takes no \":\" part.";
            return false;
        }

        private static bool Indexed(TexTargetKind kind, string arg, string[] names, out TargetRef r, out string error)
        {
            r = new TargetRef { Kind = kind };
            error = null;
            if (arg != null)
            {
                int n = Array.IndexOf(names, arg);
                int parsed;
                if (n < 0 && int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) && parsed < names.Length) n = parsed;
                if (n >= 0) { r.Index = n; return true; }
            }
            error = "Target needs one of: " + string.Join(", ", names) + " (for example \"" + Format(new TargetRef { Kind = kind, Index = 0 }) + "\").";
            return false;
        }

        public static TargetRef Parse(string text)
        {
            TargetRef r;
            string error;
            if (!TryParse(text, out r, out error))
                throw new ArgumentException(error);
            return r;
        }

        public static string Format(TargetRef r)
        {
            switch (r.Kind)
            {
                case TexTargetKind.Body: return "body";
                case TexTargetKind.Face: return "face";
                case TexTargetKind.EyeL: return "eye_l";
                case TexTargetKind.EyeR: return "eye_r";
                case TexTargetKind.Eyebrow: return "eyebrow";
                case TexTargetKind.Eyeline: return "eyeline";
                case TexTargetKind.Clothes: return "clothes:" + ClothesNames[r.Index];
                case TexTargetKind.ClothesSub: return "clothes_sub:" + ClothesSubNames[r.Index];
                case TexTargetKind.Hair: return "hair:" + HairNames[r.Index];
                default: return "acc:" + r.Index.ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string SafeName(string targetId)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in targetId.ToLowerInvariant())
                sb.Append((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ? c : '-');
            return sb.ToString();
        }

        public static string Label(TargetRef r)
        {
            switch (r.Kind)
            {
                case TexTargetKind.Body: return "Body skin";
                case TexTargetKind.Face: return "Face skin";
                case TexTargetKind.EyeL: return "Left iris";
                case TexTargetKind.EyeR: return "Right iris";
                case TexTargetKind.Eyebrow: return "Eyebrows";
                case TexTargetKind.Eyeline: return "Eyeliner / lashes";
                case TexTargetKind.Clothes: return "Clothing: " + ClothesNames[r.Index];
                case TexTargetKind.ClothesSub: return "Clothing sub part " + ClothesSubNames[r.Index].ToUpperInvariant() + " (top)";
                case TexTargetKind.Hair: return "Hair: " + HairNames[r.Index];
                default: return "Accessory slot " + r.Index;
            }
        }

        public static Mechanism MechanismOf(TexTargetKind kind, bool directTexture = false)
        {
            switch (kind)
            {
                case TexTargetKind.Clothes:
                case TexTargetKind.ClothesSub: return directTexture ? Mechanism.Me : Mechanism.Kcox;
                case TexTargetKind.Hair:
                case TexTargetKind.Accessory: return Mechanism.Me;
                default: return Mechanism.Ksox;
            }
        }

        /// <summary>Import modes a target accepts; the first one is the default.</summary>
        public static string[] Modes(TexTargetKind kind, bool directTexture = false)
        {
            if (MechanismOf(kind, directTexture) == Mechanism.Me) return new[] { "replace" };
            switch (kind)
            {
                case TexTargetKind.Eyebrow:
                case TexTargetKind.Eyeline: return new[] { "under" };
                case TexTargetKind.Clothes:
                case TexTargetKind.ClothesSub: return new[] { "overlay", "replace" };
                default: return new[] { "over", "under" };
            }
        }

        public static string DefaultMode(string targetId)
        {
            return Modes(Parse(targetId).Kind)[0];
        }

        /// <summary>Validates <paramref name="mode"/> (null = default) and returns the effective mode, or null with an error text.</summary>
        public static string ResolveMode(TexTargetKind kind, string mode, out string error, bool directTexture = false)
        {
            error = null;
            string[] ok = Modes(kind, directTexture);
            if (string.IsNullOrEmpty(mode)) return ok[0];
            string m = mode.Trim().ToLowerInvariant();
            if (Array.IndexOf(ok, m) >= 0) return m;
            error = "mode \"" + mode + "\" does not apply to this target. Use: " + string.Join(", ", ok) + ".";
            return null;
        }

        /// <summary>KSOX TexType member name for a skin target and mode ("over"/"under").</summary>
        public static string KsoxTypeName(TexTargetKind kind, string mode)
        {
            string side = mode == "under" ? "Under" : "Over";
            switch (kind)
            {
                case TexTargetKind.Body: return "Body" + side;
                case TexTargetKind.Face: return "Face" + side;
                case TexTargetKind.EyeL: return "Eye" + side + "L";
                case TexTargetKind.EyeR: return "Eye" + side + "R";
                case TexTargetKind.Eyebrow: return "EyebrowUnder";
                case TexTargetKind.Eyeline: return "EyelineUnder";
            }
            throw new ArgumentException("Not a skin target: " + kind);
        }

        /// <summary>KCOX clothes id (the clothes GameObject name) for a clothing target.</summary>
        public static string KcoxId(TargetRef r)
        {
            if (r.Kind == TexTargetKind.Clothes) return KcoxIds[r.Index];
            if (r.Kind == TexTargetKind.ClothesSub) return KcoxSubIds[r.Index];
            throw new ArgumentException("Not a clothing target: " + r.Kind);
        }

        /// <summary>MaterialEditor ObjectType member name ("Clothing", "Accessory", "Hair", "Character") and slot for a target.</summary>
        public static string MeObjectType(TexTargetKind kind)
        {
            switch (kind)
            {
                case TexTargetKind.Clothes:
                case TexTargetKind.ClothesSub: return "Clothing";
                case TexTargetKind.Hair: return "Hair";
                case TexTargetKind.Accessory: return "Accessory";
                default: return "Character";
            }
        }

        /// <summary>Sub parts of the top hang below the top's GameObject, so ME edits them as clothing slot 0.</summary>
        public static int MeSlot(TargetRef r)
        {
            switch (r.Kind)
            {
                case TexTargetKind.Clothes:
                case TexTargetKind.Hair:
                case TexTargetKind.Accessory: return r.Index;
                default: return 0;
            }
        }
    }
}
