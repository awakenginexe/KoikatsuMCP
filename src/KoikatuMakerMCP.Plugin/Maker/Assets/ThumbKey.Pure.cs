using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>
    /// Cache key of a thumbnail. The same stable id can exist in several categories, so the category is part of the key,
    /// and the source file signature (size + last write ticks of the zipmod, or of the game's abdata bundle for vanilla)
    /// invalidates the entry when a mod is updated. Version bumps invalidate everything (change in size or format).
    /// </summary>
    public static class ThumbKey
    {
        public const int Version = 1;
        public const int CacheSize = 192;

        public static string Compute(int category, string stableId, string sourceSignature, int size)
        {
            string raw = Version.ToString(CultureInfo.InvariantCulture) + "|" + category.ToString(CultureInfo.InvariantCulture)
                + "|" + stableId + "|" + (sourceSignature ?? "") + "|" + size.ToString(CultureInfo.InvariantCulture);
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                StringBuilder sb = new StringBuilder(40);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static string Signature(long sizeBytes, long lastWriteTicksUtc)
        {
            return sizeBytes.ToString(CultureInfo.InvariantCulture) + "@" + lastWriteTicksUtc.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Relative path under the cache folder: two-level fan-out so no directory gets 36k files.</summary>
        public static string RelativePath(string key)
        {
            if (key == null || key.Length < 3) throw new ArgumentException("bad key");
            return "thumbs/" + key.Substring(0, 2) + "/" + key + ".png";
        }
    }
}
