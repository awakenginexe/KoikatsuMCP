using System;
using System.Collections.Generic;
using System.Globalization;

namespace KoikatuMakerMCP.Maker
{
    internal enum PropKind { Texture, Color, Float }

    /// <summary>
    /// The shader property names Koikatsu's character shaders use (taken from MaterialEditor's
    /// default shader table as data), their type, and whether a texture holds data rather than colors. Unity 5.6 cannot
    /// enumerate shader properties at runtime, so the live material is only asked HasProperty() for names in this table.
    /// </summary>
    internal static class ShaderProps
    {
        private static readonly Dictionary<string, PropKind> Known = new Dictionary<string, PropKind>(StringComparer.Ordinal);
        // Textures that carry data (masks, normals, ramps) and must be exported without sRGB conversion.
        private static readonly Dictionary<string, bool> Data = new Dictionary<string, bool>(StringComparer.Ordinal);

        static ShaderProps()
        {
            foreach (string n in new[] { "MainTex", "Texture2", "Texture3", "Texture4", "Texture5", "Texture6", "Texture7", "overtex1", "overtex2", "overtex3" })
                Known[n] = PropKind.Texture;
            foreach (string n in new[] { "ColorMask", "DetailMask", "LineMask", "NormalMap", "NormalMapDetail", "NormalMask", "AlphaMask", "AnotherRamp", "HairGloss", "PatternMask1", "PatternMask2", "PatternMask3", "PatternMask4", "liquidmask" })
            {
                Known[n] = PropKind.Texture;
                Data[n] = true;
            }
            foreach (string n in new[] { "Color", "Color2", "Color3", "Color4", "Color5", "Color6", "Color7", "ShadowColor", "SpecularColor", "LineColor", "overcolor1", "overcolor2", "overcolor3", "LiquidTiling" })
                Known[n] = PropKind.Color;
            foreach (string n in new[]
            {
                "rimpower", "rimV", "ShadowExtend", "ShadowExtendAnother", "SpeclarHeight", "SpecularPower", "SpecularPowerNail",
                "DetailBLineG", "DetailRLineR", "DetailBLineGA", "AnotherRampFull", "LineWidthS", "notusetexspecular", "alpha_a", "alpha_b",
                "outline", "nipsize", "nip_specular", "linetexon", "DetailNormalMapScale", "tex1mask", "AlphaMaskuv", "alphamaskuv1",
                "liquidbbot", "liquidbtop", "liquidface", "liquidfbot", "liquidftop"
            })
                Known[n] = PropKind.Float;
        }

        public static string Strip(string name)
        {
            return name != null && name.StartsWith("_", StringComparison.Ordinal) ? name.Substring(1) : name;
        }

        public static bool TryKind(string name, out PropKind kind)
        {
            return Known.TryGetValue(Strip(name) ?? string.Empty, out kind);
        }

        public static bool IsDataMap(string name)
        {
            return Data.ContainsKey(Strip(name) ?? string.Empty);
        }

        public static IEnumerable<string> Names(PropKind kind)
        {
            foreach (KeyValuePair<string, PropKind> kv in Known)
                if (kv.Value == kind) yield return kv.Key;
        }

        /// <summary>"#rgb", "#rrggbb", "#rrggbbaa" or an array of 3-4 numbers 0..1. Returns r,g,b,a in 0..1.</summary>
        public static bool TryParseColor(object value, out float[] rgba, out string error)
        {
            rgba = null;
            error = null;
            string s = value as string;
            if (s != null)
            {
                string h = s.Trim().TrimStart('#');
                if (h.Length == 3) h = "" + h[0] + h[0] + h[1] + h[1] + h[2] + h[2];
                if (h.Length != 6 && h.Length != 8) { error = "color \"" + s + "\" must look like #rrggbb or #rrggbbaa."; return false; }
                float[] c = { 0, 0, 0, 1 };
                for (int i = 0; i < h.Length / 2; i++)
                {
                    int b;
                    if (!int.TryParse(h.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) { error = "color \"" + s + "\" is not hexadecimal."; return false; }
                    c[i] = b / 255f;
                }
                rgba = c;
                return true;
            }
            List<object> list = value as List<object>;
            if (list != null && (list.Count == 3 || list.Count == 4))
            {
                float[] c = { 0, 0, 0, 1 };
                for (int i = 0; i < list.Count; i++)
                {
                    double d;
                    if (list[i] is long) d = (long)list[i];
                    else if (list[i] is double) d = (double)list[i];
                    else if (list[i] is int) d = (int)list[i];
                    else { error = "color array entries must be numbers 0..1."; return false; }
                    if (double.IsNaN(d) || d < 0 || d > 1) { error = "color array entries must be between 0 and 1 (got " + d.ToString(CultureInfo.InvariantCulture) + ")."; return false; }
                    c[i] = (float)d;
                }
                rgba = c;
                return true;
            }
            error = "a color is \"#rrggbb\", \"#rrggbbaa\" or [r,g,b(,a)] with values 0..1.";
            return false;
        }

        public static string FormatColor(float r, float g, float b, float a)
        {
            return "#" + Hex(r) + Hex(g) + Hex(b) + Hex(a);
        }

        private static string Hex(float v)
        {
            int i = (int)Math.Round(Math.Max(0f, Math.Min(1f, v)) * 255f);
            return i.ToString("x2", CultureInfo.InvariantCulture);
        }
    }
}
