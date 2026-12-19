using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using ChaCustom;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Character-only screenshots: the Maker camera is rendered into our own RenderTexture, so no UI is ever drawn.</summary>
    internal static class Capture
    {
        // Image effects whose output depends on resolution or the background; switched off for the render and restored after.
        private static readonly string[] EffectWords =
        {
            "bloom", "vignette", "depthoffield", "dof", "sunshafts", "fog", "blur", "chromatic", "noise", "grain", "flare"
        };

        internal sealed class Options
        {
            public int Width = 640;
            public int Height = 853;
            public Color Background = new Color32(140, 140, 140, 255);
            public string BackgroundText = "#8c8c8c";
            public bool Transparent;
            public bool Png;
            public int Quality = 88;
            public int Supersample = 1;
            public bool Grid;
            public bool Grading = true;

            public static Options Default() { return new Options(); }

            public Options WithoutGrading() { Options c = (Options)MemberwiseClone(); c.Grading = false; return c; }

            public static Options From(CommandContext ctx)
            {
                Options o = new Options();
                o.Width = ctx.Int("width", o.Width);
                o.Height = ctx.Int("height", o.Height);
                if (o.Width < 64 || o.Height < 64 || o.Width > 2048 || o.Height > 2048)
                    throw new CommandException(ErrorCodes.BadArgs, "width and height must be between 64 and 2048.");
                o.Supersample = ctx.Int("supersample", 1);
                if (o.Supersample < 1 || o.Supersample > 2)
                    throw new CommandException(ErrorCodes.BadArgs, "supersample must be 1 or 2.");
                if ((long)o.Width * o.Height * o.Supersample * o.Supersample > 16L * 1024 * 1024)
                    throw new CommandException(ErrorCodes.BadArgs, "Image too large (more than 16 megapixels including supersampling).");

                string bg = (ctx.Str("background", "#8c8c8c") ?? "#8c8c8c").Trim();
                if (bg.ToLowerInvariant() == "transparent") { o.Transparent = true; o.BackgroundText = "transparent"; }
                else
                {
                    int r, g, b;
                    if (bg.Length != 7 || bg[0] != '#'
                        || !int.TryParse(bg.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
                        || !int.TryParse(bg.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
                        || !int.TryParse(bg.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                        throw new CommandException(ErrorCodes.BadArgs, "background must be \"transparent\" or a colour like \"#808080\".");
                    o.Background = new Color32((byte)r, (byte)g, (byte)b, 255);
                    o.BackgroundText = bg.ToLowerInvariant();
                }

                string fmt = (ctx.Str("format", o.Transparent ? "png" : "jpg") ?? "jpg").ToLowerInvariant();
                if (fmt != "png" && fmt != "jpg") throw new CommandException(ErrorCodes.BadArgs, "format must be \"jpg\" or \"png\".");
                if (o.Transparent && fmt != "png") throw new CommandException(ErrorCodes.BadArgs, "A transparent background needs format \"png\".");
                o.Png = fmt == "png";
                o.Quality = Math.Max(40, Math.Min(100, ctx.Int("quality", 88)));
                o.Grid = (ctx.Str("layout", "separate") ?? "separate") == "grid";
                string look = ctx.Str("look", "game") ?? "game";
                if (look != "game" && look != "neutral") throw new CommandException(ErrorCodes.BadArgs, "look must be \"game\" or \"neutral\".");
                o.Grading = look == "game";
                return o;
            }
        }

        public static IEnumerator Shot(Plugin p, CommandContext ctx)
        {
            Options o = Options.From(ctx);
            List<object> specs = ctx.List("views");
            if (specs == null || specs.Count == 0) specs = new List<object> { "front" };
            if (specs.Count > 9) throw new CommandException(ErrorCodes.BadArgs, "At most 9 views per call.");
            List<CameraRig.ViewSpec> views = new List<CameraRig.ViewSpec>();
            foreach (object s in specs) views.Add(CameraRig.ParseView(s));

            ChaControl cc = CustomBase.Instance.chaCtrl;
            CameraControl_Ver2 cam = CameraRig.Get();
            BaseCameraControl_Ver2.CameraData saved = cam.GetCameraData();

            List<Texture2D> tiles = new List<Texture2D>();
            List<object> meta = new List<object>();
            List<object> disabledTypes = null;
            List<Renderer> hidden = CameraRig.HideHelpers(cc);
            try
            {
                for (int i = 0; i < views.Count; i++)
                {
                    if (ctx.Canceled) throw new CommandException(ErrorCodes.Canceled, "Canceled.");
                    string why;
                    if (!MakerGate.CheckReady(out why))
                        throw new CommandException(ErrorCodes.NotReady, "Chara Maker stopped being ready during capture: " + why + ".");

                    CameraRig.Own(cam);
                    Dictionary<string, object> pose = CameraRig.Place(cam, cc, views[i]);
                    // Bones driven by shape values move in LateUpdate; dynamic bones need a moment to settle.
                    yield return null;
                    yield return null;
                    yield return new WaitForEndOfFrame();

                    List<object> disabled;
                    Texture2D tex = RenderTile(cam.thisCmaera, o, out disabled);
                    if (disabledTypes == null) disabledTypes = disabled;
                    tiles.Add(tex);
                    meta.Add(new Dictionary<string, object> { { "label", views[i].Label }, { "camera", pose } });
                }
            }
            finally
            {
                CameraRig.Restore(hidden);
                cam.SetCameraData(saved);
            }

            List<object> images = new List<object>();
            if (o.Grid && tiles.Count > 1) images.Add(Image(Compose(tiles, o), o, "grid: " + string.Join(", ", Labels(views))));
            else
                for (int i = 0; i < tiles.Count; i++) images.Add(Image(tiles[i], o, views[i].Label));
            foreach (Texture2D t in tiles) UnityEngine.Object.Destroy(t);

            ctx.Result = new Dictionary<string, object>
            {
                { "images", images },
                { "views", meta },
                { "width", o.Width },
                { "height", o.Height },
                { "background", o.BackgroundText },
                { "look", o.Grading ? "game" : "neutral" },
                { "effectsDisabled", disabledTypes ?? new List<object>() },
                { "note", "Framing uses fixed metric frames (full body 1.75 m tall), so size and height changes are visible between shots. Yaw is measured from the character's front; positive = camera toward the character's right. look=game applies the Maker's colour grading (backgrounds and colours are shifted); look=neutral is ungraded; transparent captures keep the game look unless look=neutral." },
            };
        }

        private static string[] Labels(List<CameraRig.ViewSpec> v)
        {
            string[] l = new string[v.Count];
            for (int i = 0; i < l.Length; i++) l[i] = v[i].Label;
            return l;
        }

        private static Dictionary<string, object> Image(Texture2D tex, Options o, string label)
        {
            byte[] bytes = o.Png ? tex.EncodeToPNG() : tex.EncodeToJPG(o.Quality);
            return new Dictionary<string, object>
            {
                { "mime", o.Png ? "image/png" : "image/jpeg" },
                { "b64", Convert.ToBase64String(bytes) },
                { "label", label },
                { "width", tex.width },
                { "height", tex.height },
            };
        }

        private static Texture2D Compose(List<Texture2D> tiles, Options o)
        {
            int cols = tiles.Count <= 2 ? tiles.Count : (tiles.Count <= 4 ? 2 : 3);
            int rows = (tiles.Count + cols - 1) / cols;
            int w = tiles[0].width, h = tiles[0].height;
            Texture2D sheet = new Texture2D(cols * w, rows * h, o.Transparent ? TextureFormat.ARGB32 : TextureFormat.RGB24, false);
            Color32[] clear = new Color32[sheet.width * sheet.height];
            Color32 fill = o.Transparent ? new Color32(0, 0, 0, 0) : (Color32)o.Background;
            for (int i = 0; i < clear.Length; i++) clear[i] = fill;
            sheet.SetPixels32(clear);
            for (int i = 0; i < tiles.Count; i++)
            {
                int col = i % cols, row = i / cols;
                sheet.SetPixels(col * w, (rows - 1 - row) * h, w, h, tiles[i].GetPixels());
            }
            sheet.Apply(false);
            return sheet;
        }

        /// <summary>Renders the camera once (or twice for the transparency matte). Must run after WaitForEndOfFrame.</summary>
        internal static Texture2D RenderTile(Camera cam, Options o, out List<object> disabledTypes)
        {
            Rect rect = cam.rect;
            RenderTexture oldTarget = cam.targetTexture;
            CameraClearFlags flags = cam.clearFlags;
            Color bg = cam.backgroundColor;
            bool hdr = cam.allowHDR;
            RenderTexture oldActive = RenderTexture.active;
            List<Behaviour> off = DisableEffects(cam, !o.Grading);
            disabledTypes = new List<object>();
            foreach (Behaviour b in off) disabledTypes.Add(b.GetType().Name);
            try
            {
                cam.rect = new Rect(0f, 0f, 1f, 1f);
                cam.allowHDR = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                if (!o.Transparent) return Flat(cam, o, o.Background, TextureFormat.RGB24, o.Supersample);
                Texture2D m = Matte(cam, o);
                if (m == null)
                {
                    // Graded matte needs a visible background pixel on the border to calibrate; without one, render ungraded.
                    foreach (Behaviour b in DisableEffects(cam, true)) { off.Add(b); disabledTypes.Add(b.GetType().Name); }
                    o = o.WithoutGrading();
                    m = Matte(cam, o);
                }
                return m;
            }
            finally
            {
                foreach (Behaviour b in off) if (b != null) b.enabled = true;
                cam.rect = rect;
                cam.targetTexture = oldTarget;
                cam.clearFlags = flags;
                cam.backgroundColor = bg;
                cam.allowHDR = hdr;
                RenderTexture.active = oldActive;
            }
        }

        private static List<Behaviour> DisableEffects(Camera cam, bool alsoGrading)
        {
            List<Behaviour> off = new List<Behaviour>();
            Behaviour[] all = cam.GetComponents<Behaviour>();
            for (int i = 0; i < all.Length; i++)
            {
                Behaviour b = all[i];
                if (b == null || !b.enabled || b is Camera) continue;
                string n = b.GetType().Name.ToLowerInvariant();
                bool hit = alsoGrading && n.Contains("amplifycolor");
                for (int k = 0; k < EffectWords.Length && !hit; k++) if (n.Contains(EffectWords[k])) hit = true;
                if (hit) { b.enabled = false; off.Add(b); }
            }
            return off;
        }

        private static Texture2D Flat(Camera cam, Options o, Color bg, TextureFormat fmt, int ss)
        {
            int w = o.Width * ss, h = o.Height * ss;
            int aa = Mathf.Max(1, QualitySettings.antiAliasing);
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, aa);
            RenderTexture fin = null;
            try
            {
                cam.backgroundColor = bg;
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = null;

                RenderTexture src = rt;
                if (ss > 1)
                {
                    fin = RenderTexture.GetTemporary(o.Width, o.Height, 0, RenderTextureFormat.ARGB32);
                    rt.filterMode = FilterMode.Bilinear;
                    Graphics.Blit(rt, fin);
                    src = fin;
                }
                RenderTexture.active = src;
                Texture2D tex = new Texture2D(o.Width, o.Height, fmt, false);
                tex.ReadPixels(new Rect(0, 0, o.Width, o.Height), 0, 0);
                tex.Apply(false);
                return tex;
            }
            finally
            {
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
                if (fin != null) RenderTexture.ReleaseTemporary(fin);
            }
        }

        /// <summary>
        /// Two renders (black, white background) in one frame give per-pixel alpha without a custom shader. With the game's
        /// colour grading on, the graded black/white values are read from the emptiest border pixel and used to normalise,
        /// so opaque pixels keep their exact graded colour. Returns null when no empty border pixel exists and grading is on.
        /// </summary>
        private static Texture2D Matte(Camera cam, Options o)
        {
            Texture2D t0 = Flat(cam, o, Color.black, TextureFormat.RGB24, 1);
            Texture2D t1 = Flat(cam, o, Color.white, TextureFormat.RGB24, 1);
            try
            {
                int w = t0.width, h = t0.height;
                Color32[] c0 = t0.GetPixels32();
                Color32[] c1 = t1.GetPixels32();
                float[] g0 = { 0f, 0f, 0f }, g1 = { 255f, 255f, 255f };
                if (o.Grading)
                {
                    int[] xs = { 0, w / 2, w - 1 };
                    int[] ys = { 0, h / 2, h - 1 };
                    float best = -1f; int bi = -1;
                    for (int yi = 0; yi < 3; yi++)
                        for (int xi = 0; xi < 3; xi++)
                        {
                            if (xi == 1 && yi == 1) continue;
                            int i = ys[yi] * w + xs[xi];
                            float span = (c1[i].r - c0[i].r) + (c1[i].g - c0[i].g) + (c1[i].b - c0[i].b);
                            if (span > best) { best = span; bi = i; }
                        }
                    if (bi < 0 || best < 3f * 60f) return null;
                    g0 = new float[] { c0[bi].r, c0[bi].g, c0[bi].b };
                    g1 = new float[] { c1[bi].r, c1[bi].g, c1[bi].b };
                }
                float sr = Mathf.Max(1f, g1[0] - g0[0]), sg = Mathf.Max(1f, g1[1] - g0[1]), sb = Mathf.Max(1f, g1[2] - g0[2]);
                Color32[] res = new Color32[c0.Length];
                for (int i = 0; i < res.Length; i++)
                {
                    float a = 1f - (((c1[i].r - c0[i].r) / sr + (c1[i].g - c0[i].g) / sg + (c1[i].b - c0[i].b) / sb) / 3f);
                    if (a > 1f) a = 1f;
                    if (a < 0.004f) { res[i] = new Color32(0, 0, 0, 0); continue; }
                    float inv = 1f / a;
                    res[i] = new Color32(To8((c0[i].r - (1f - a) * g0[0]) * inv), To8((c0[i].g - (1f - a) * g0[1]) * inv), To8((c0[i].b - (1f - a) * g0[2]) * inv), To8(a * 255f));
                }
                Texture2D tex = new Texture2D(o.Width, o.Height, TextureFormat.ARGB32, false);
                tex.SetPixels32(res);
                tex.Apply(false);
                return tex;
            }
            finally
            {
                UnityEngine.Object.Destroy(t0);
                UnityEngine.Object.Destroy(t1);
            }
        }

        private static byte To8(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)(v + 0.5f);
        }
    }
}
