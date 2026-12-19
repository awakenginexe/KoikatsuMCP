using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Writes texture and UV exports into the workspace. Nothing is ever written back to the game.</summary>
    internal static class TextureExport
    {
        private static readonly byte[][] UvColors =
        {
            new byte[] { 0, 220, 255, 255 }, new byte[] { 255, 80, 200, 255 }, new byte[] { 255, 220, 40, 255 },
            new byte[] { 120, 255, 90, 255 }, new byte[] { 255, 140, 40, 255 }, new byte[] { 160, 140, 255, 255 }
        };

        public sealed class Exported
        {
            public string Rel;
            public string Slot;
            public string Kind;
            public int Width, Height;
            public long Bytes;
            public bool Fallback;
        }

        /// <summary>Workspace-relative path with forward slashes.</summary>
        public static string Rel(string folderRel, string file) { return folderRel.TrimEnd('/', '\\') + "/" + file; }

        public static string WriteFile(Plugin p, string rel, byte[] bytes, bool overwrite = true)
        {
            string full = p.Sandbox.ResolveWrite(rel, overwrite, ".png");
            File.WriteAllBytes(full, bytes);
            return full;
        }

        /// <summary>
        /// kind "original": the texture the game would use without our edits (KCOX item dump, the bare skin base, or the material texture ME
        /// replaced). kind "current": what is on the character now. A pixel copy is made through the GPU; the asset is untouched.
        /// </summary>
        public static Exported ExportSlot(Plugin p, LiveTarget t, TexSlot s, string kind, string folderRel, List<object> previews, int maxPreviews)
        {
            Texture2D tex = null;
            Exported e = new Exported { Slot = s.Id, Kind = kind };
            try
            {
                byte[] png = null;
                if (kind == "original")
                {
                    if (!s.OriginalKnown) e.Fallback = true;
                    if (s.OriginalPng != null)
                    {
                        png = s.OriginalPng();
                        if (png != null) tex = TextureIO.Decode(png);
                        if (tex == null) { png = null; e.Fallback = true; }
                    }
                    if (tex == null)
                    {
                        Texture src = s.Original ?? s.Current;
                        if (src == null)
                            throw new CommandException(ErrorCodes.NotFound, "The original of texture " + s.Id + " is not available.", "Try kind=\"current\".");
                        if (s.Original == null) e.Fallback = true;
                        tex = TextureIO.Read(src, s.Data);
                    }
                }
                else
                {
                    Texture src = s.Current ?? s.Original;
                    if (src == null) throw new CommandException(ErrorCodes.NotFound, "Texture " + s.Id + " is not available on the character.");
                    tex = TextureIO.Read(src, s.Data);
                }
                if (png == null) png = tex.EncodeToPNG();

                e.Width = tex.width; e.Height = tex.height; e.Bytes = png.LongLength;
                string stamp = kind == "current" ? "_" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture) : string.Empty;
                string name = TargetIds.SafeName(t.Id) + "__" + TargetIds.SafeName(s.Id) + "__" + kind + stamp + "__" + tex.width + "x" + tex.height + ".png";
                e.Rel = Rel(folderRel, name);
                WriteFile(p, e.Rel, png);
                if (previews != null && previews.Count < maxPreviews) previews.Add(TextureIO.Preview(tex, t.Id + " " + s.Id + " " + kind));
                return e;
            }
            finally { if (tex != null) UnityEngine.Object.Destroy(tex); }
        }

        public sealed class UvResult
        {
            public List<Exported> Files = new List<Exported>();
            public List<object> Index = new List<object>();
            public int ReadableRenderers, UnreadableRenderers;
        }

        /// <summary>
        /// Draws the UV wireframe (channel 0 or 1) of every readable renderer of the target. Merged: one image, one colour per renderer.
        /// Split: one image per renderer and submesh. A mesh the game keeps unreadable is reported, not guessed.
        /// </summary>
        public static UvResult ExportUv(Plugin p, LiveTarget t, string folderRel, int width, int height, int channel, bool split, List<object> previews, int maxPreviews)
        {
            UvResult res = new UvResult();
            int thickness = width >= 2048 ? 2 : 1;
            byte[] merged = split ? null : UvRaster.NewBuffer(width, height);
            int renderer = 0;

            foreach (Renderer r in t.Renderers)
            {
                Mesh m = TextureIO.MeshOf(r);
                Dictionary<string, object> row = new Dictionary<string, object> { { "renderer", r.name } };
                if (m == null || !m.isReadable)
                {
                    row["readable"] = false;
                    row["reason"] = m == null ? "no mesh" : "the game keeps this mesh unreadable";
                    res.Index.Add(row);
                    res.UnreadableRenderers++;
                    continue;
                }
                Vector2[] uvs = channel == 1 ? m.uv2 : m.uv;
                if (uvs == null || uvs.Length == 0)
                {
                    row["readable"] = false;
                    row["reason"] = "mesh has no UV set " + channel;
                    res.Index.Add(row);
                    res.UnreadableRenderers++;
                    continue;
                }
                res.ReadableRenderers++;
                float[] u = new float[uvs.Length], v = new float[uvs.Length];
                for (int i = 0; i < uvs.Length; i++) { u[i] = uvs[i].x; v[i] = uvs[i].y; }
                Material[] mats = r.sharedMaterials;
                byte[] color = UvColors[renderer % UvColors.Length];
                renderer++;

                for (int sub = 0; sub < m.subMeshCount; sub++)
                {
                    byte[] buf = split ? UvRaster.NewBuffer(width, height) : merged;
                    UvRaster.Stats st = UvRaster.DrawTriangles(buf, width, height, u, v, m.GetTriangles(sub), color, thickness);
                    Dictionary<string, object> srow = new Dictionary<string, object>
                    {
                        { "renderer", r.name }, { "submesh", sub }, { "readable", true },
                        { "material", mats.Length > 0 ? OverlayMods.MeName(mats[Math.Min(sub, mats.Length - 1)]) : null },
                        { "triangles", st.Triangles }, { "skipped", st.Skipped }
                    };
                    if (st.Triangles > 0) srow["uvBounds"] = new object[] { Math.Round(st.MinU, 3), Math.Round(st.MinV, 3), Math.Round(st.MaxU, 3), Math.Round(st.MaxV, 3) };
                    if (split && st.Triangles > 0)
                    {
                        string name = "uv__" + TargetIds.SafeName(t.Id) + "__" + TargetIds.SafeName(r.name) + "__sub" + sub + "__" + width + "x" + height + ".png";
                        res.Files.Add(Save(p, buf, width, height, folderRel, name, "sub" + sub, t, previews, maxPreviews, srow));
                    }
                    res.Index.Add(srow);
                }
            }

            if (!split && res.ReadableRenderers > 0)
            {
                string name = "uv__" + TargetIds.SafeName(t.Id) + "__" + width + "x" + height + ".png";
                res.Files.Add(Save(p, merged, width, height, folderRel, name, "all", t, previews, maxPreviews, null));
            }
            return res;
        }

        private static Exported Save(Plugin p, byte[] rgba, int w, int h, string folderRel, string name, string slot, LiveTarget t, List<object> previews, int maxPreviews, Dictionary<string, object> row)
        {
            byte[] png = TextureIO.RgbaToPng(rgba, w, h);
            Exported e = new Exported { Slot = slot, Kind = "uv", Width = w, Height = h, Bytes = png.LongLength, Rel = Rel(folderRel, name) };
            WriteFile(p, e.Rel, png);
            if (row != null) row["file"] = e.Rel;
            if (previews != null && previews.Count < maxPreviews)
            {
                Texture2D tex = TextureIO.Decode(png);
                if (tex != null)
                {
                    try { previews.Add(TextureIO.Preview(tex, t.Id + " uv")); }
                    finally { UnityEngine.Object.Destroy(tex); }
                }
            }
            return e;
        }

        public static Exported WriteBlankCanvas(Plugin p, string rel, int w, int h)
        {
            byte[] png = TextureIO.RgbaToPng(UvRaster.NewBuffer(w, h), w, h);
            WriteFile(p, rel, png);
            return new Exported { Rel = rel, Kind = "canvas", Width = w, Height = h, Bytes = png.LongLength };
        }
    }
}
