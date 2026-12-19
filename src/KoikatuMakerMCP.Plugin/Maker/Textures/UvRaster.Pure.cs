using System;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// CPU wireframe rasterizer for UV maps: triangle edges as 1-n pixel lines into an RGBA buffer. Row 0 is the BOTTOM row
    /// (Unity texture space, v = 0), the same order as Texture2D.LoadRawTextureData, so the PNG comes out upright.
    /// </summary>
    internal static class UvRaster
    {
        public sealed class Stats
        {
            public int Triangles, Edges;
            public float MinU = float.MaxValue, MinV = float.MaxValue, MaxU = float.MinValue, MaxV = float.MinValue;
            public int Skipped;
        }

        public static byte[] NewBuffer(int w, int h)
        {
            return new byte[checked(w * h * 4)];
        }

        /// <summary>
        /// Draws every triangle of <paramref name="tris"/> (indices into <paramref name="u"/>/<paramref name="v"/>).
        /// An island that lies outside 0..1 is shifted back by whole tiles so tiled UVs still show up; triangles with
        /// non-finite or out-of-range indices are skipped and counted.
        /// </summary>
        public static Stats DrawTriangles(byte[] rgba, int w, int h, float[] u, float[] v, int[] tris, byte[] color, int thickness)
        {
            Stats st = new Stats();
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                if (a < 0 || b < 0 || c < 0 || a >= u.Length || b >= u.Length || c >= u.Length || !Finite(u[a], v[a]) || !Finite(u[b], v[b]) || !Finite(u[c], v[c]))
                { st.Skipped++; continue; }

                float su = (float)Math.Floor(Math.Min(u[a], Math.Min(u[b], u[c])));
                float sv = (float)Math.Floor(Math.Min(v[a], Math.Min(v[b], v[c])));
                // A triangle spanning dozens of tiles is garbage data; drawing it would only waste time.
                if (Math.Max(u[a], Math.Max(u[b], u[c])) - su > 64f || Math.Max(v[a], Math.Max(v[b], v[c])) - sv > 64f) { st.Skipped++; continue; }
                Track(st, u[a] - su, v[a] - sv); Track(st, u[b] - su, v[b] - sv); Track(st, u[c] - su, v[c] - sv);
                Line(rgba, w, h, u[a] - su, v[a] - sv, u[b] - su, v[b] - sv, color, thickness);
                Line(rgba, w, h, u[b] - su, v[b] - sv, u[c] - su, v[c] - sv, color, thickness);
                Line(rgba, w, h, u[c] - su, v[c] - sv, u[a] - su, v[a] - sv, color, thickness);
                st.Triangles++;
                st.Edges += 3;
            }
            return st;
        }

        private static bool Finite(float x, float y)
        {
            return !(float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y));
        }

        private static void Track(Stats s, float u, float v)
        {
            if (u < s.MinU) s.MinU = u;
            if (v < s.MinV) s.MinV = v;
            if (u > s.MaxU) s.MaxU = u;
            if (v > s.MaxV) s.MaxV = v;
        }

        /// <summary>Bresenham between two UV points (0..1 maps to pixel 0..size-1); pixels outside the buffer are clipped.</summary>
        public static void Line(byte[] rgba, int w, int h, float u0, float v0, float u1, float v1, byte[] color, int thickness)
        {
            int x0 = (int)Math.Round(u0 * (w - 1)), y0 = (int)Math.Round(v0 * (h - 1));
            int x1 = (int)Math.Round(u1 * (w - 1)), y1 = (int)Math.Round(v1 * (h - 1));
            int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            int reach = Math.Max(0, thickness - 1);
            long guard = (long)dx - dy + 2; // one step per pixel of the longer axis, plus slack
            while (guard-- > 0)
            {
                Plot(rgba, w, h, x0, y0, color, reach);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        private static void Plot(byte[] rgba, int w, int h, int x, int y, byte[] c, int reach)
        {
            for (int oy = 0; oy <= reach; oy++)
                for (int ox = 0; ox <= reach; ox++)
                {
                    int px = x + ox, py = y + oy;
                    if (px < 0 || py < 0 || px >= w || py >= h) continue;
                    int i = (py * w + px) * 4;
                    rgba[i] = c[0]; rgba[i + 1] = c[1]; rgba[i + 2] = c[2]; rgba[i + 3] = c[3];
                }
        }

        public static int CountDrawn(byte[] rgba)
        {
            int n = 0;
            for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] != 0) n++;
            return n;
        }
    }
}
