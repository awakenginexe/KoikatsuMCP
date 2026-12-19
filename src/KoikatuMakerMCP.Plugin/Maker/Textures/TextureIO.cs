using System;
using System.Collections.Generic;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>GPU-based texture reading and PNG encoding. Game textures are usually not CPU-readable, so everything goes through a RenderTexture blit; assets are never modified.</summary>
    internal static class TextureIO
    {
        public const int PreviewSide = 768;

        /// <summary>Copies any texture into a new readable ARGB32 Texture2D. Data maps use a Linear target so values are not gamma-shifted (colour space handling is UNVERIFIED, see texture.probe colorspace).</summary>
        public static Texture2D Read(Texture src, bool data)
        {
            if (src == null) throw new ArgumentNullException("src");
            int w = src.width, h = src.height;
            if (w < 1 || h < 1 || w > PngInfo.MaxSide || h > PngInfo.MaxSide)
                throw new CommandException(ErrorCodes.Unsupported, "The texture is " + w + "x" + h + " px, outside 1.." + PngInfo.MaxSide + ".");
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, data ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.Default);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                Texture2D t = new Texture2D(w, h, TextureFormat.ARGB32, false);
                t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                t.Apply(false);
                return t;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        public static byte[] ToPng(Texture src, bool data)
        {
            Texture2D t = Read(src, data);
            try { return t.EncodeToPNG(); }
            finally { UnityEngine.Object.Destroy(t); }
        }

        /// <summary>Decodes a PNG with the game's own loader. Returns null when the bytes cannot be decoded.</summary>
        public static Texture2D Decode(byte[] png)
        {
            Texture2D t = new Texture2D(2, 2, TextureFormat.ARGB32, false);
            if (t.LoadImage(png)) return t;
            UnityEngine.Object.Destroy(t);
            return null;
        }

        /// <summary>Scales a texture to w x h with bilinear filtering (used for the resize option and for previews).</summary>
        public static Texture2D Scale(Texture2D src, int w, int h)
        {
            FilterMode oldMode = src.filterMode;
            src.filterMode = FilterMode.Bilinear; // our own decoded copy, never a game asset
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                Texture2D t = new Texture2D(w, h, TextureFormat.ARGB32, false);
                t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                t.Apply(false);
                return t;
            }
            finally
            {
                src.filterMode = oldMode;
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        public static byte[] Rgba(Texture2D t)
        {
            Color32[] px = t.GetPixels32();
            byte[] b = new byte[px.Length * 4];
            for (int i = 0; i < px.Length; i++) { b[i * 4] = px[i].r; b[i * 4 + 1] = px[i].g; b[i * 4 + 2] = px[i].b; b[i * 4 + 3] = px[i].a; }
            return b;
        }

        /// <summary>Pixel statistics used to tell overlays apart across a card round trip: hash of the pixels, share of non-transparent pixels, size.</summary>
        public static Dictionary<string, object> Fingerprint(Texture src)
        {
            Texture2D t = Read(src, false);
            try
            {
                byte[] rgba = Rgba(t);
                long opaque = 0;
                for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] > 0) opaque++;
                return new Dictionary<string, object>
                {
                    { "size", new object[] { t.width, t.height } },
                    { "pixelHash", PixelHash.Of(rgba) },
                    { "coveragePercent", Math.Round(100.0 * opaque / (rgba.Length / 4), 2) }
                };
            }
            finally { UnityEngine.Object.Destroy(t); }
        }

        /// <summary>Raw RGBA (row 0 = bottom) to a PNG file's bytes through a Texture2D.</summary>
        public static byte[] RgbaToPng(byte[] rgba, int w, int h)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try
            {
                t.LoadRawTextureData(rgba);
                t.Apply(false);
                return t.EncodeToPNG();
            }
            finally { UnityEngine.Object.Destroy(t); }
        }

        /// <summary>A small PNG (longest side PreviewSide) flattened onto grey so transparent textures stay readable, as an images[] entry.</summary>
        public static Dictionary<string, object> Preview(Texture2D full, string label)
        {
            int w = full.width, h = full.height;
            float s = Math.Min(1f, (float)PreviewSide / Math.Max(w, h));
            Texture2D small = s < 1f ? Scale(full, Math.Max(1, (int)(w * s)), Math.Max(1, (int)(h * s))) : full;
            try
            {
                Color32[] px = small.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    int a = px[i].a;
                    px[i] = new Color32((byte)((px[i].r * a + 128 * (255 - a)) / 255), (byte)((px[i].g * a + 128 * (255 - a)) / 255), (byte)((px[i].b * a + 128 * (255 - a)) / 255), 255);
                }
                Texture2D flat = new Texture2D(small.width, small.height, TextureFormat.RGB24, false);
                try
                {
                    flat.SetPixels32(px);
                    flat.Apply(false);
                    return new Dictionary<string, object>
                    {
                        { "mime", "image/png" }, { "b64", Convert.ToBase64String(flat.EncodeToPNG()) }, { "label", label }, { "width", flat.width }, { "height", flat.height }
                    };
                }
                finally { UnityEngine.Object.Destroy(flat); }
            }
            finally { if (small != full) UnityEngine.Object.Destroy(small); }
        }

        // ---------- meshes ----------

        public static Mesh MeshOf(Renderer r)
        {
            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            if (smr != null) return smr.sharedMesh;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            return mf != null ? mf.sharedMesh : null;
        }

        public static Dictionary<string, object> MeshFacts(Renderer r)
        {
            Mesh m = MeshOf(r);
            if (m == null) return new Dictionary<string, object> { { "readable", false }, { "note", "no mesh" } };
            bool readable = m.isReadable;
            Dictionary<string, object> d = new Dictionary<string, object>
            {
                { "readable", readable }, { "vertices", m.vertexCount }, { "submeshes", m.subMeshCount }
            };
            if (readable) d["triangles"] = m.triangles.Length / 3;
            return d;
        }
    }
}
