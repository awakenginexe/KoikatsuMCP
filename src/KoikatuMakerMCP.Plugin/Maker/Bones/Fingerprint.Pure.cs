using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>One non-empty ABMX modifier as it is written into a checkpoint fingerprint.</summary>
    internal sealed class ModLine
    {
        public string Name;
        /// <summary>BoneLocation value; 0 (Unknown) and 1 (BodyTop) are the same place and are normalised.</summary>
        public int Location;
        public List<BoneValues> Slots = new List<BoneValues>();
    }

    /// <summary>
    /// Compact digest of what a checkpoint must reproduce: the 96 native shape values and every ABMX modifier.
    /// Stored in the checkpoint index when it is created and recomputed after a restore, so a restore that silently
    /// skipped data (for example ABMX with the Maker's Load toggles off) is reported instead of assumed.
    /// </summary>
    internal static class Fingerprint
    {
        public static string Hash(string canonical)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(canonical));
                StringBuilder sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        public static string Shapes(float[] face, float[] body)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("face:");
            Append(sb, face);
            sb.Append("|body:");
            Append(sb, body);
            return Hash(sb.ToString());
        }

        private static void Append(StringBuilder sb, float[] values)
        {
            if (values == null) { sb.Append("null"); return; }
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Math.Round(values[i], 4).ToString("R", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Order-independent digest of the non-empty modifiers; the count is returned separately for readable reports.</summary>
        public static string Modifiers(IEnumerable<ModLine> lines, out int count)
        {
            List<string> parts = new List<string>();
            foreach (ModLine m in lines)
            {
                bool any = false;
                foreach (BoneValues v in m.Slots) if (!v.IsDefault) { any = true; break; }
                if (!any) continue;
                StringBuilder sb = new StringBuilder();
                sb.Append(m.Name).Append('@').Append(m.Location <= 1 ? 1 : m.Location);
                foreach (BoneValues v in m.Slots)
                {
                    sb.Append(';');
                    Append(sb, v.Scale); sb.Append('/');
                    sb.Append(Math.Round(v.Length, 4).ToString("R", CultureInfo.InvariantCulture)).Append('/');
                    Append(sb, v.Position); sb.Append('/');
                    Append(sb, v.Rotation);
                }
                parts.Add(sb.ToString());
            }
            parts.Sort(StringComparer.Ordinal);
            count = parts.Count;
            return Hash(string.Join("\n", parts.ToArray()));
        }

        private static void Append(StringBuilder sb, V3 v)
        {
            sb.Append(Math.Round(v.X, 4).ToString("R", CultureInfo.InvariantCulture)).Append(',')
              .Append(Math.Round(v.Y, 4).ToString("R", CultureInfo.InvariantCulture)).Append(',')
              .Append(Math.Round(v.Z, 4).ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>Human-readable differences between a stored and a live fingerprint; empty = identical.</summary>
        public static List<string> Compare(string expectedShapes, string actualShapes, string expectedAbmx, int expectedAbmxCount, string actualAbmx, int actualAbmxCount)
        {
            List<string> d = new List<string>();
            if (expectedShapes != actualShapes) d.Add("native face/body shape values differ from the checkpoint");
            if (expectedAbmx != actualAbmx)
                d.Add("ABMX modifiers differ from the checkpoint (checkpoint had " + expectedAbmxCount + " non-empty, live has " + actualAbmxCount + ")");
            return d;
        }
    }
}
