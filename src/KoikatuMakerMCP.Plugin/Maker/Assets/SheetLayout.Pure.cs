using System;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>Grid geometry of a contact sheet. Rows are numbered top-down; cell i is 1-based in the legend.</summary>
    public sealed class SheetLayout
    {
        public const int MaxCells = 48;
        public const int MinCell = 48;
        public const int MaxCell = 256;
        public const int DefaultCell = 128;
        public const int Pad = 4;
        public const int MaxSide = 2048;

        public readonly int Count, Columns, Rows, Cell, Width, Height;

        private SheetLayout(int count, int columns, int rows, int cell)
        {
            Count = count; Columns = columns; Rows = rows; Cell = cell;
            Width = Pad + columns * (cell + Pad);
            Height = Pad + rows * (cell + Pad);
        }

        /// <summary>columns/cell of 0 mean "choose". Counts above MaxCells are the caller's error (paginate first).</summary>
        public static SheetLayout Create(int count, int columns, int cell)
        {
            if (count < 1) throw new ArgumentException("count must be >= 1");
            if (count > MaxCells) throw new ArgumentException("at most " + MaxCells + " cells per sheet");
            int c = cell <= 0 ? DefaultCell : Math.Max(MinCell, Math.Min(MaxCell, cell));
            int maxCols = Math.Max(1, (MaxSide - Pad) / (c + Pad));
            int cols = columns > 0 ? columns : (int)Math.Ceiling(Math.Sqrt(count * 1.5));
            cols = Math.Max(1, Math.Min(Math.Min(cols, count), maxCols));
            int rows = (count + cols - 1) / cols;
            while (Pad + rows * (c + Pad) > MaxSide && c > MinCell)
                c = Math.Max(MinCell, c - 8);
            return new SheetLayout(count, cols, rows, c);
        }

        /// <summary>Top-left pixel of cell index (0-based), measured from the top-left of the sheet.</summary>
        public void CellOrigin(int index, out int x, out int y)
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException("index");
            x = Pad + (index % Columns) * (Cell + Pad);
            y = Pad + (index / Columns) * (Cell + Pad);
        }

        /// <summary>Largest size of a w x h picture that fits the cell without stretching; offsets centre it.</summary>
        public void Fit(int w, int h, out int fw, out int fh, out int ox, out int oy)
        {
            if (w < 1 || h < 1) { fw = 0; fh = 0; ox = 0; oy = 0; return; }
            double s = Math.Min((double)Cell / w, (double)Cell / h);
            fw = Math.Max(1, (int)Math.Round(w * s));
            fh = Math.Max(1, (int)Math.Round(h * s));
            ox = (Cell - fw) / 2;
            oy = (Cell - fh) / 2;
        }
    }

    /// <summary>
    /// Top-down RGBA8 canvas used to compose the sheet without Unity's text rendering.
    /// Unity textures are bottom-up: FlipRows converts before SetPixels32/EncodeToPNG.
    /// </summary>
    public sealed class SheetCanvas
    {
        public readonly int Width, Height;
        public readonly byte[] Rgba;

        public SheetCanvas(int w, int h, byte r, byte g, byte b)
        {
            Width = w; Height = h;
            Rgba = new byte[w * h * 4];
            FillRect(0, 0, w, h, r, g, b);
        }

        public void FillRect(int x, int y, int w, int h, byte r, byte g, byte b)
        {
            for (int yy = Math.Max(0, y); yy < Math.Min(Height, y + h); yy++)
                for (int xx = Math.Max(0, x); xx < Math.Min(Width, x + w); xx++)
                    Put(xx, yy, r, g, b, 255);
        }

        private void Put(int x, int y, byte r, byte g, byte b, byte a)
        {
            int i = (y * Width + x) * 4;
            Rgba[i] = r; Rgba[i + 1] = g; Rgba[i + 2] = b; Rgba[i + 3] = a;
        }

        public void Pixel(int x, int y, out byte r, out byte g, out byte b)
        {
            int i = (y * Width + x) * 4;
            r = Rgba[i]; g = Rgba[i + 1]; b = Rgba[i + 2];
        }

        /// <summary>
        /// Draws a source picture (top-down RGBA, alpha-blended over what is there) scaled into the box with
        /// nearest-neighbour sampling; the source is already thumbnail sized so quality is not a concern.
        /// </summary>
        public void BlitScaled(byte[] src, int sw, int sh, int dx, int dy, int dw, int dh)
        {
            if (src == null || sw < 1 || sh < 1 || dw < 1 || dh < 1) return;
            for (int y = 0; y < dh; y++)
            {
                int py = dy + y;
                if (py < 0 || py >= Height) continue;
                int sy = Math.Min(sh - 1, y * sh / dh);
                for (int x = 0; x < dw; x++)
                {
                    int px = dx + x;
                    if (px < 0 || px >= Width) continue;
                    int sx = Math.Min(sw - 1, x * sw / dw);
                    int si = (sy * sw + sx) * 4;
                    int a = src[si + 3];
                    int di = (py * Width + px) * 4;
                    Rgba[di] = (byte)((src[si] * a + Rgba[di] * (255 - a)) / 255);
                    Rgba[di + 1] = (byte)((src[si + 1] * a + Rgba[di + 1] * (255 - a)) / 255);
                    Rgba[di + 2] = (byte)((src[si + 2] * a + Rgba[di + 2] * (255 - a)) / 255);
                    Rgba[di + 3] = 255;
                }
            }
        }

        /// <summary>Draws a non-negative integer with the 3x5 font; returns the pixel width used.</summary>
        public int DrawNumber(int x, int y, int number, int scale, byte[] fg, byte[] bg)
        {
            string s = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int w = TextWidth(s.Length, scale);
            int h = 5 * scale;
            FillRect(x - scale, y - scale, w + 2 * scale, h + 2 * scale, bg[0], bg[1], bg[2]);
            for (int i = 0; i < s.Length; i++)
            {
                int d = s[i] - '0';
                int ox = x + i * 4 * scale;
                for (int row = 0; row < 5; row++)
                    for (int col = 0; col < 3; col++)
                        if (DigitBit(d, row, col))
                            FillRect(ox + col * scale, y + row * scale, scale, scale, fg[0], fg[1], fg[2]);
            }
            return w + 2 * scale;
        }

        public static int TextWidth(int digits, int scale)
        {
            return digits <= 0 ? 0 : (digits * 4 - 1) * scale;
        }

        // 3x5 digits, one string of 15 bits per digit (row-major, '#' = on).
        private static readonly string[] Font =
        {
            "###" + "#.#" + "#.#" + "#.#" + "###",
            ".#." + "##." + ".#." + ".#." + "###",
            "###" + "..#" + "###" + "#.." + "###",
            "###" + "..#" + "###" + "..#" + "###",
            "#.#" + "#.#" + "###" + "..#" + "..#",
            "###" + "#.." + "###" + "..#" + "###",
            "###" + "#.." + "###" + "#.#" + "###",
            "###" + "..#" + "..#" + "..#" + "..#",
            "###" + "#.#" + "###" + "#.#" + "###",
            "###" + "#.#" + "###" + "..#" + "###",
        };

        public static bool DigitBit(int digit, int row, int col)
        {
            if (digit < 0 || digit > 9 || row < 0 || row > 4 || col < 0 || col > 2) return false;
            return Font[digit][row * 3 + col] == '#';
        }

        /// <summary>Reverses row order (top-down &lt;-&gt; bottom-up) of an RGBA buffer into a new array.</summary>
        public static byte[] FlipRows(byte[] rgba, int width, int height)
        {
            byte[] r = new byte[rgba.Length];
            int stride = width * 4;
            for (int y = 0; y < height; y++)
                Buffer.BlockCopy(rgba, y * stride, r, (height - 1 - y) * stride, stride);
            return r;
        }
    }
}
