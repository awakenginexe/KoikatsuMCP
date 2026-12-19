using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker.Assets
{
    internal sealed class Thumb
    {
        /// <summary>"cached", "loaded", "none" (the row has no thumbnail) or "failed".</summary>
        public string State = "none";
        public string Error;
        public int W, H;
        /// <summary>Top-down RGBA8; null unless State is cached or loaded.</summary>
        public byte[] Rgba;
    }

    /// <summary>
    /// Thumbnail loading with a persistent on-disk cache and the contact-sheet renderer.
    /// Leak rules (docs/technical-notes.md): every successful CommonLib.LoadAsset is paired with exactly one
    /// non-forced AssetBundleManager.UnloadAssetBundle, never with unloadAllLoadedObjects, so the reference counts of bundles a
    /// worn item uses are left as they were; textures are not destroyed (they may be shared), Resources.UnloadUnusedAssets runs once per large batch.
    /// </summary>
    internal static class ThumbService
    {
        private const int FreshPerFrame = 6;
        private const int UnloadUnusedThreshold = 12;

        public static string CacheRoot(Plugin p)
        {
            return p.Sandbox.Sub("cache");
        }

        /// <summary>Cache key signature of the file a row's thumbnail comes from: the mod archive, or the base game bundle.</summary>
        private static string Signature(Plugin p, CatalogRow row, Dictionary<string, string> memo)
        {
            string key = row.Guid ?? ("v|" + row.ThumbAB);
            string sig;
            if (memo.TryGetValue(key, out sig)) return sig;
            if (row.Guid != null) sig = SideloaderBridge.ZipSignature(row.Guid);
            else
            {
                sig = "vanilla";
                try
                {
                    string f = Path.Combine(Path.Combine(p.Sandbox.GameDir, "abdata"), (row.ThumbAB ?? "").Replace('/', Path.DirectorySeparatorChar));
                    if (CatalogRow.Usable(row.ThumbAB) && File.Exists(f))
                    {
                        FileInfo fi = new FileInfo(f);
                        sig = ThumbKey.Signature(fi.Length, fi.LastWriteTimeUtc.Ticks);
                    }
                }
                catch (IOException) { }
                catch (ArgumentException) { }
                catch (UnauthorizedAccessException) { }
            }
            memo[key] = sig;
            return sig;
        }

        public static string CachePath(Plugin p, CatalogRow row, Dictionary<string, string> memo)
        {
            string key = ThumbKey.Compute(row.Category, row.Stable, Signature(p, row, memo), ThumbKey.CacheSize);
            return Path.Combine(CacheRoot(p), ThumbKey.RelativePath(key));
        }

        /// <summary>Loads (or renders and caches) the thumbnails of rows; result[i] belongs to rows[i]. Never throws for a single bad thumbnail.</summary>
        public static IEnumerator LoadAll(Plugin p, List<CatalogRow> rows, Thumb[] result, CommandContext ctx)
        {
            Dictionary<string, string> memo = new Dictionary<string, string>(StringComparer.Ordinal);
            int fresh = 0, sinceYield = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (ctx.Canceled) throw new CommandException(ErrorCodes.Canceled, "Canceled while loading thumbnails.");
                CatalogRow row = rows[i];
                Thumb t = new Thumb();
                result[i] = t;
                if (!row.HasThumb) continue;
                string path = CachePath(p, row, memo);
                if (File.Exists(path) && TryDecodeCached(path, t)) continue;
                LoadFresh(row, path, t);
                fresh++;
                if (++sinceYield >= FreshPerFrame) { sinceYield = 0; yield return null; }
            }
            if (fresh >= UnloadUnusedThreshold) yield return Resources.UnloadUnusedAssets();
        }

        private static bool TryDecodeCached(string path, Thumb t)
        {
            Texture2D tex = null;
            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(File.ReadAllBytes(path))) return false;
                t.W = tex.width; t.H = tex.height;
                t.Rgba = ToTopDown(tex.GetPixels32(), t.W, t.H);
                t.State = "cached";
                return true;
            }
            catch (Exception) { return false; }
            finally { if (tex != null) UnityEngine.Object.Destroy(tex); }
        }

        private static void LoadFresh(CatalogRow row, string cachePath, Thumb t)
        {
            bool loaded = false;
            RenderTexture rt = null;
            RenderTexture prev = RenderTexture.active;
            Texture2D copy = null;
            try
            {
                // LoadAsset takes a bundle reference whenever the file exists, even when the asset inside is missing, so the
                // reference must be released in that case too (and only then: no reference is taken for a missing file).
                loaded = AssetBundleCheck.IsFile(row.ThumbAB, row.ThumbTex);
                Texture2D src = CommonLib.LoadAsset<Texture2D>(row.ThumbAB, row.ThumbTex, false, "");
                if (src == null) { t.State = "failed"; t.Error = "thumbnail asset not found"; return; }
                int w = src.width, h = src.height;
                if (w < 1 || h < 1) { t.State = "failed"; t.Error = "empty thumbnail"; return; }
                float s = Math.Min(1f, (float)ThumbKey.CacheSize / Math.Max(w, h));
                int cw = Math.Max(1, Mathf.RoundToInt(w * s)), ch = Math.Max(1, Mathf.RoundToInt(h * s));
                rt = RenderTexture.GetTemporary(cw, ch, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(src, rt); // GPU copy: works for unreadable textures too
                RenderTexture.active = rt;
                copy = new Texture2D(cw, ch, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, cw, ch), 0, 0, false);
                t.W = cw; t.H = ch;
                t.Rgba = ToTopDown(copy.GetPixels32(), cw, ch);
                byte[] png = copy.EncodeToPNG();
                try { Directory.CreateDirectory(Path.GetDirectoryName(cachePath)); File.WriteAllBytes(cachePath, png); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                t.State = "loaded";
            }
            catch (Exception e)
            {
                t.State = "failed";
                t.Rgba = null;
                t.Error = e.GetType().Name;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (copy != null) UnityEngine.Object.Destroy(copy);
                if (loaded)
                {
                    try { AssetBundleManager.UnloadAssetBundle(row.ThumbAB, false, null, false); }
                    catch (Exception) { }
                }
            }
        }

        /// <summary>Unity pixel arrays are bottom-up; the sheet canvas is top-down.</summary>
        public static byte[] ToTopDown(Color32[] px, int w, int h)
        {
            byte[] r = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int src = (h - 1 - y) * w, dst = y * w * 4;
                for (int x = 0; x < w; x++)
                {
                    Color32 c = px[src + x];
                    int o = dst + x * 4;
                    r[o] = c.r; r[o + 1] = c.g; r[o + 2] = c.b; r[o + 3] = c.a;
                }
            }
            return r;
        }

        /// <summary>Draws the numbered contact sheet and returns it as one JPEG image dictionary.</summary>
        public static Dictionary<string, object> RenderSheet(List<CatalogRow> rows, Thumb[] thumbs, SheetLayout layout, string label)
        {
            SheetCanvas canvas = new SheetCanvas(layout.Width, layout.Height, 32, 32, 36);
            byte[] fg = { 255, 255, 255 }, bg = { 0, 0, 0 };
            int scale = layout.Cell >= 128 ? 3 : 2;
            for (int i = 0; i < rows.Count; i++)
            {
                int x, y;
                layout.CellOrigin(i, out x, out y);
                Thumb t = thumbs[i];
                bool ok = t != null && t.Rgba != null;
                if (ok) canvas.FillRect(x, y, layout.Cell, layout.Cell, 96, 96, 100);
                else canvas.FillRect(x, y, layout.Cell, layout.Cell, 58, 40, 40);
                if (ok)
                {
                    int fw, fh, ox, oy;
                    layout.Fit(t.W, t.H, out fw, out fh, out ox, out oy);
                    canvas.BlitScaled(t.Rgba, t.W, t.H, x + ox, y + oy, fw, fh);
                }
                canvas.DrawNumber(x + 2 * scale, y + 2 * scale, i + 1, scale, fg, bg);
            }
            byte[] flipped = SheetCanvas.FlipRows(canvas.Rgba, canvas.Width, canvas.Height);
            Color32[] px = new Color32[canvas.Width * canvas.Height];
            for (int i = 0; i < px.Length; i++)
                px[i] = new Color32(flipped[i * 4], flipped[i * 4 + 1], flipped[i * 4 + 2], 255);
            Texture2D tex = new Texture2D(canvas.Width, canvas.Height, TextureFormat.RGB24, false);
            try
            {
                tex.SetPixels32(px);
                tex.Apply(false);
                byte[] jpg = tex.EncodeToJPG(88);
                Dictionary<string, object> img = new Dictionary<string, object>();
                img["mime"] = "image/jpeg";
                img["b64"] = Convert.ToBase64String(jpg);
                img["label"] = label;
                img["width"] = canvas.Width;
                img["height"] = canvas.Height;
                return img;
            }
            finally { UnityEngine.Object.Destroy(tex); }
        }
    }
}
