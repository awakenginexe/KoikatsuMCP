using System;
using System.Collections.Generic;
using System.Globalization;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>The facts of a PNG file that matter before it is decoded by the game. Unity-free.</summary>
    internal sealed class PngInfo
    {
        public const int MaxSide = 8192;
        public const long MaxBytes = 96L * 1024 * 1024;

        public int Width, Height, BitDepth, ColorType;
        public bool Interlaced;
        /// <summary>Color type has an alpha channel, or a tRNS chunk makes palette/grey entries transparent.</summary>
        public bool HasAlpha;

        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        /// <summary>Reads signature + IHDR (+ chunk list up to the first IDAT for tRNS). Returns null and sets <paramref name="error"/> when it is not a usable PNG.</summary>
        public static PngInfo Parse(byte[] data, out string error)
        {
            error = null;
            if (data == null || data.Length < 33) { error = "The file is too small to be a PNG."; return null; }
            if (data.LongLength > MaxBytes) { error = "The file is larger than " + (MaxBytes / (1024 * 1024)) + " MiB."; return null; }
            for (int i = 0; i < Signature.Length; i++)
                if (data[i] != Signature[i]) { error = "The file is not a PNG (signature mismatch). Save as PNG, not JPG or a renamed file."; return null; }
            if (Be32(data, 8) != 13 || data[12] != 'I' || data[13] != 'H' || data[14] != 'D' || data[15] != 'R')
            { error = "The PNG header chunk (IHDR) is missing or damaged."; return null; }

            long w = Be32(data, 16), h = Be32(data, 20);
            if (w < 1 || h < 1) { error = "The PNG has an empty size."; return null; }
            if (w > MaxSide || h > MaxSide) { error = "The PNG is " + w + "x" + h + " px; the maximum side is " + MaxSide + " px."; return null; }

            PngInfo info = new PngInfo { Width = (int)w, Height = (int)h, BitDepth = data[24], ColorType = data[25], Interlaced = data[28] == 1 };
            if (info.ColorType != 0 && info.ColorType != 2 && info.ColorType != 3 && info.ColorType != 4 && info.ColorType != 6)
            { error = "The PNG has an invalid color type."; return null; }
            info.HasAlpha = info.ColorType == 4 || info.ColorType == 6;

            long pos = 33; // after IHDR + CRC
            while (pos + 12 <= data.LongLength)
            {
                long len = Be32(data, (int)pos);
                string type = "" + (char)data[pos + 4] + (char)data[pos + 5] + (char)data[pos + 6] + (char)data[pos + 7];
                if (type == "IDAT" || type == "IEND") break;
                if (type == "tRNS") info.HasAlpha = true;
                pos += 12 + len;
            }
            return info;
        }

        private static long Be32(byte[] d, int o)
        {
            return ((long)d[o] << 24) | ((long)d[o + 1] << 16) | ((long)d[o + 2] << 8) | d[o + 3];
        }
    }

    internal sealed class SizeVerdict
    {
        public bool Ok;
        public bool Resize;
        public int Width, Height;
        public string Reason;
        public List<string> Warnings = new List<string>();
    }

    /// <summary>The resize rule for imports, in one place. Nothing is ever resized silently.</summary>
    internal static class ImportRules
    {
        /// <summary>
        /// Same aspect ratio as the target is mandatory. Overlay mods (KSOX/KCOX) accept the base size or exactly 2x of it
        /// (their "OriginalX2" output rule); MaterialEditor replacements accept 1/4x .. 2x. Anything else is rejected, or,
        /// when <paramref name="allowResize"/> is set and the aspect matches, scaled to the base size.
        /// </summary>
        public static SizeVerdict Check(Mechanism mechanism, int baseW, int baseH, int w, int h, bool allowResize)
        {
            SizeVerdict v = new SizeVerdict { Width = w, Height = h };
            if (baseW <= 0 || baseH <= 0)
            {
                v.Ok = true;
                v.Warnings.Add("The target's base size is unknown, so the picture size was not checked.");
                return v;
            }
            if ((long)w * baseH != (long)h * baseW)
            {
                v.Reason = "The picture is " + w + "x" + h + " but the target has the aspect of " + baseW + "x" + baseH
                    + ". Paint on the canvas file of the task without cropping or stretching.";
                return v;
            }
            bool exact = w == baseW || (mechanism != Mechanism.Me && w == baseW * 2)
                || (mechanism == Mechanism.Me && w <= baseW * 2 && w * 4 >= baseW);
            if (exact)
            {
                v.Ok = true;
                if (w != baseW) v.Warnings.Add("Picture is " + w + "x" + h + " while the base is " + baseW + "x" + baseH + (w > baseW ? "; the game re-creates the composite at the larger size (more memory)." : "."));
                return v;
            }
            if (allowResize)
            {
                v.Ok = true; v.Resize = true; v.Width = baseW; v.Height = baseH;
                v.Warnings.Add("Picture was scaled from " + w + "x" + h + " to " + baseW + "x" + baseH + " (bilinear); details may blur. Paint at the canvas size to avoid this.");
                return v;
            }
            string allowed = mechanism == Mechanism.Me
                ? (baseW / 4) + "x" + (baseH / 4) + " up to " + (baseW * 2) + "x" + (baseH * 2)
                : baseW + "x" + baseH + " or " + (baseW * 2) + "x" + (baseH * 2);
            v.Reason = "The picture is " + w + "x" + h + "; allowed: " + allowed + ". Repaint at the canvas size, or pass resize=true to scale it to " + baseW + "x" + baseH + ".";
            return v;
        }
    }

    /// <summary>Order-sensitive 64-bit FNV-1a over pixel bytes, used to compare an overlay before and after a card round trip.</summary>
    internal static class PixelHash
    {
        public static string Of(byte[] rgba)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < rgba.Length; i++) { h ^= rgba[i]; h *= 1099511628211UL; }
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }
    }
}
