using System;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Bold test pictures for exercising the import path without a human painter. Row 0 is the bottom row.</summary>
    internal static class SamplePattern
    {
        public static readonly string[] Names = { "stripes", "checker", "frame", "solid" };

        public static byte[] Rgba(string pattern, int w, int h, byte[] color)
        {
            byte[] px = new byte[checked(w * h * 4)];
            int period = Math.Max(8, Math.Min(w, h) / 16);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool on;
                    switch (pattern)
                    {
                        case "stripes": on = ((x + y) / period) % 2 == 0; break;
                        case "checker": on = ((x / period) + (y / period)) % 2 == 0; break;
                        case "frame": on = x < period || y < period || x >= w - period || y >= h - period || Math.Abs(x * h - y * w) < period * Math.Max(w, h) / 2; break;
                        case "solid": on = true; break;
                        default: throw new ArgumentException("Unknown pattern " + pattern);
                    }
                    if (!on) continue;
                    int i = (y * w + x) * 4;
                    px[i] = color[0]; px[i + 1] = color[1]; px[i + 2] = color[2]; px[i + 3] = color[3];
                }
            return px;
        }

        /// <summary>A file stem the sample command may write: lower-case letters, digits, dash, underscore.</summary>
        public static bool IsValidStem(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 60) return false;
            foreach (char c in s)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) return false;
            return true;
        }
    }
}
