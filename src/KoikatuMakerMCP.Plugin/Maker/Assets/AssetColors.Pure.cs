using System;
using System.Collections.Generic;
using System.Globalization;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>RGBA colour with 0..1 float channels (no UnityEngine dependency).</summary>
    public struct Rgba
    {
        public float R, G, B, A;

        public Rgba(float r, float g, float b, float a)
        {
            R = r; G = g; B = b; A = a;
        }
    }

    public static class AssetColors
    {
        /// <summary>Accepts "#RRGGBB", "#RRGGBBAA" (or without the #). Alpha defaults to 1.</summary>
        public static bool TryParse(string text, out Rgba c)
        {
            c = new Rgba(0, 0, 0, 1);
            if (text == null) return false;
            string s = text.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 6 && s.Length != 8) return false;
            int[] v = new int[4];
            v[3] = 255;
            for (int i = 0; i < s.Length / 2; i++)
                if (!int.TryParse(s.Substring(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v[i])) return false;
            c = new Rgba(v[0] / 255f, v[1] / 255f, v[2] / 255f, v[3] / 255f);
            return true;
        }

        public static string Format(Rgba c)
        {
            string rgb = "#" + Byte(c.R).ToString("X2") + Byte(c.G).ToString("X2") + Byte(c.B).ToString("X2");
            return Byte(c.A) == 255 ? rgb : rgb + Byte(c.A).ToString("X2");
        }

        private static int Byte(float f)
        {
            return Math.Max(0, Math.Min(255, (int)Math.Round(f * 255f)));
        }

        public static void RgbToHsv(Rgba c, out float h, out float s, out float v)
        {
            float max = Math.Max(c.R, Math.Max(c.G, c.B));
            float min = Math.Min(c.R, Math.Min(c.G, c.B));
            float d = max - min;
            v = max;
            s = max <= 0f ? 0f : d / max;
            if (d <= 0f) { h = 0f; return; }
            if (max == c.R) h = (c.G - c.B) / d / 6f;
            else if (max == c.G) h = (2f + (c.B - c.R) / d) / 6f;
            else h = (4f + (c.R - c.G) / d) / 6f;
            if (h < 0f) h += 1f;
        }

        public static Rgba HsvToRgb(float h, float s, float v)
        {
            if (s <= 0f) return new Rgba(v, v, v, 1f);
            float hh = (h - (float)Math.Floor(h)) * 6f;
            int i = (int)Math.Floor(hh);
            float f = hh - i;
            float p = v * (1f - s), q = v * (1f - s * f), t = v * (1f - s * (1f - f));
            switch (i % 6)
            {
                case 0: return new Rgba(v, t, p, 1f);
                case 1: return new Rgba(q, v, p, 1f);
                case 2: return new Rgba(p, v, t, 1f);
                case 3: return new Rgba(p, q, v, 1f);
                case 4: return new Rgba(t, p, v, 1f);
                default: return new Rgba(v, p, q, 1f);
            }
        }

        /// <summary>The Maker's "auto" hair gradient (CvsHair.UpdateHairBaseColor): start is 0.3 darker, end 0.15 lighter in HSV value.</summary>
        public static void HairAutoGradient(Rgba baseColor, out Rgba start, out Rgba end)
        {
            float h, s, v;
            RgbToHsv(baseColor, out h, out s, out v);
            start = HsvToRgb(h, s, Math.Max(v - 0.3f, 0f));
            end = HsvToRgb(h, s, Math.Min(v + 0.15f, 1f));
        }
    }

    /// <summary>
    /// The value rules of ChaControl.SetAccessoryPos/Rot/Scl, reproduced so clamps can be validated and reported before anything is written.
    /// Position is in Maker units (x0.01 metres), rotation in degrees, scale is a factor.
    /// </summary>
    public static class AccessoryMath
    {
        public const float PosMax = 100f;
        public const float SclMin = 0.01f, SclMax = 100f;

        public static float Pos(float current, float value, bool add)
        {
            float v = float.Parse(((add ? current : 0f) + value).ToString("f1", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return Math.Max(-PosMax, Math.Min(PosMax, v));
        }

        public static float Rot(float current, float value, bool add)
        {
            float t = (float)(int)((add ? current : 0f) + value);
            return t - (float)Math.Floor(t / 360f) * 360f;
        }

        public static float Scl(float current, float value, bool add)
        {
            float v = float.Parse(((add ? current : 0f) + value).ToString("f2", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return Math.Max(SclMin, Math.Min(SclMax, v));
        }
    }
}
