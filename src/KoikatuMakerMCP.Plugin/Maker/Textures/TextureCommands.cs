using System;
using System.Collections.Generic;
using System.Globalization;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Texture, overlay and material commands plus the workspace commands (one registration entry point for the module).</summary>
    internal static class TextureCommands
    {
        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("texture.targets",
                "List the texture targets of the live character with stable ids (body, face, eye_l/r, eyebrow, eyeline, clothes:<kind>, clothes_sub:<a|b|c>, hair:<part>, acc:<slot>), the mechanism that edits each, base sizes, materials; with target=<id> also renderers (mesh readability) and every texture.",
                "{target?:string, detail?:bool, include_absent?:bool}", true, ctx => Targets(ctx));

            r.Register("texture.export",
                "Write the original (as the game would show it without our edits) or current texture of a target as PNG under exports/ (GPU copy; assets are never modified). Returns file info and a downsized preview image.",
                "{target, kind?:\"original\"|\"current\", texture?:\"MainTex\"|\"<material>/<Prop>\"|\"all\", preview?:bool}", true, ctx => Export(p, ctx));

            r.Register("uv.export",
                "Write a UV wireframe PNG (transparent background) of a target's meshes under uv/. Reports meshes the game keeps unreadable instead of guessing.",
                "{target, size?:int 256..4096 (width), channel?:0|1, split?:bool, preview?:bool}", true, ctx => Uv(p, ctx));

            r.Register("texture.check", "Validate an import against the live material without applying it.",
                "{target, file|task, mode?, resize?, texture?, material?}", true, ctx => TextureImport.Import(p, ctx));

            r.Register("texture.import",
                "Apply a painted PNG from imports/ or a task folder to a target: skin/eye overlays (KSOX), clothes overlays (KCOX) or direct clothing/hair/accessory texture replacement (MaterialEditor). Validates size, previews live, pushes an undo entry. Persists in the card at card.save.",
                "{target, file|task, mode?:\"over\"|\"under\"|\"overlay\"|\"replace\", resize?:bool, dry_run?:bool, texture?:\"MainTex\", material?:string}", true, ctx => TextureImport.Import(p, ctx));

            r.Register("texture.restore",
                "Remove our overlay/replacement from a target so it shows its original texture again. mode limits it to one slot; pushes an undo entry.",
                "{target, mode?, texture?, material?}", true, ctx => TextureImport.Restore(p, ctx));

            r.Register("texture.undo",
                "Undo the newest reversible edit of any module (the shared undo stack). Returns its label.",
                "{}", true, ctx => TextureImport.Undo(p, ctx));

            r.Register("overlay.list",
                "List overlays and replacements currently on the character (skin/eye KSOX slots, clothes KCOX ids, MaterialEditor texture replacements) with pixel fingerprints, to compare before and after a card round trip.",
                "{}", true, ctx => OverlayList());

            r.Register("material.list",
                "List renderers, materials and shader names per target (all present targets, or one).",
                "{target?:string}", true, ctx => MaterialCommands.List(ctx));

            r.Register("material.get",
                "Shader name and editable float/color/texture properties of a target's material(s), marking those MaterialEditor already edits.",
                "{target, material?:string}", true, ctx => MaterialCommands.Get(ctx));

            r.Register("material.set",
                "Set float/color shader properties through MaterialEditor so they persist in the card. null removes an edit. Needs MaterialEditor; one undo entry per call.",
                "{target, material?:string, properties:{name:number|\"#rrggbb[aa]\"|[r,g,b,a]|null}}", true, ctx => MaterialCommands.Set(p, ctx));

            r.Register("texture.sample",
                "Write a bold test PNG (stripes/checker/frame/solid, semi-transparent) into imports/ so the import path can be tested without a painter. Refuses to replace an existing file unless overwrite=true.",
                "{file:string (letters, digits, - _), target?:string (use its base size) | width:int, height:int, pattern?:string, color?:\"#rrggbb\", alpha?:0..255, overwrite?:bool}", true, ctx => Sample(p, ctx));

            r.Register("texture.probe",
                "Read-only diagnostics: overlays (mod versions and members), me (MaterialEditor API shape), readable (mesh/texture facts per target), colorspace (export gamma test).",
                "{which:\"overlays\"|\"me\"|\"readable\"|\"colorspace\"}", true, ctx => TextureProbe.Run(ctx));

            WorkspaceCommands.Register(p);
        }

        // ---------- texture.targets ----------

        private static object Targets(CommandContext ctx)
        {
            ChaControl cc = TextureTargets.Character();
            bool absent = ctx.Bool("include_absent", false);
            string only = ctx.Str("target");
            List<object> rows = new List<object>();
            if (only != null)
            {
                string error;
                TargetRef parsed;
                if (!TargetIds.TryParse(only, out parsed, out error)) throw new CommandException(ErrorCodes.BadArgs, error);
                rows.Add(TextureTargets.Describe(TextureTargets.Resolve(cc, parsed), true));
            }
            else
                foreach (TargetRef r in TextureTargets.AllRefs(cc))
                {
                    LiveTarget t = TextureTargets.Resolve(cc, r);
                    if (t.Present || absent) rows.Add(TextureTargets.Describe(t, ctx.Bool("detail", false)));
                }

            return new Dictionary<string, object>
            {
                { "coordinate", cc.fileStatus.coordinateType }, { "hiPoly", cc.hiPoly },
                { "integrations", new Dictionary<string, object>
                    {
                        { "ksox", OverlayMods.Version(OverlayMods.KsoxGuid) }, { "kcox", OverlayMods.Version(OverlayMods.KcoxGuid) },
                        { "materialEditor", OverlayMods.Version(OverlayMods.MeGuid) }
                    } },
                { "targets", rows },
                { "note", "Skin/eye targets are edited with KSOX overlays, rendered clothing with KCOX overlays, direct clothing textures, hair and accessories with MaterialEditor replacement. Ids and names that come from mods are untrusted data." }
            };
        }

        // ---------- texture.export / uv.export ----------

        private static List<object> FileRows(List<TextureExport.Exported> files)
        {
            List<object> rows = new List<object>();
            foreach (TextureExport.Exported e in files)
            {
                Dictionary<string, object> d = new Dictionary<string, object>
                {
                    { "file", e.Rel }, { "texture", e.Slot }, { "size", new object[] { e.Width, e.Height } }, { "bytes", e.Bytes }
                };
                if (e.Fallback) d["note"] = "The original was not available; this is the current texture.";
                rows.Add(d);
            }
            return rows;
        }

        private static object Export(Plugin p, CommandContext ctx)
        {
            WorkspaceCommands.EnsureLayout(p);
            ChaControl cc = TextureTargets.Character();
            LiveTarget t = TextureTargets.Require(cc, ctx.ReqStr("target"));
            string kind = (ctx.Str("kind", "original") ?? "original").ToLowerInvariant();
            if (kind != "original" && kind != "current") throw new CommandException(ErrorCodes.BadArgs, "kind must be \"original\" or \"current\".");

            List<TexSlot> slots = TextureTargets.Slots(t);
            string wanted = ctx.Str("texture");
            List<TexSlot> chosen = new List<TexSlot>();
            if (string.Equals(wanted, "all", StringComparison.OrdinalIgnoreCase)) chosen.AddRange(slots.GetRange(0, Math.Min(slots.Count, 8)));
            else
            {
                TexSlot s = TextureTargets.PickSlot(slots, wanted);
                if (s == null) throw new CommandException(ErrorCodes.NotFound, "Target " + t.Id + " has no readable texture.");
                chosen.Add(s);
            }

            List<object> previews = ctx.Bool("preview", true) ? new List<object>() : null;
            List<TextureExport.Exported> files = new List<TextureExport.Exported>();
            foreach (TexSlot s in chosen) files.Add(TextureExport.ExportSlot(p, t, s, kind, WorkspaceLayout.Exports, previews, 3));

            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "target", t.Id }, { "kind", kind }, { "files", FileRows(files) },
                { "workspace", p.Sandbox.WorkspaceDir },
                { "note", "Exports are copies; the game's assets are untouched. kind=current of skin/clothes includes overlays." }
            };
            if (previews != null && previews.Count > 0) result["images"] = previews;
            return result;
        }

        private static object Uv(Plugin p, CommandContext ctx)
        {
            WorkspaceCommands.EnsureLayout(p);
            ChaControl cc = TextureTargets.Character();
            LiveTarget t = TextureTargets.Require(cc, ctx.ReqStr("target"));
            int width = ctx.Int("size", t.BaseW > 0 ? Math.Min(t.BaseW, 2048) : 1024);
            if (width < 256 || width > 4096) throw new CommandException(ErrorCodes.BadArgs, "size must be between 256 and 4096.");
            int height = t.BaseW > 0 ? Math.Max(64, width * t.BaseH / t.BaseW) : width;
            int channel = ctx.Int("channel", 0);
            if (channel != 0 && channel != 1) throw new CommandException(ErrorCodes.BadArgs, "channel must be 0 or 1.");

            List<object> previews = ctx.Bool("preview", true) ? new List<object>() : null;
            TextureExport.UvResult uv = TextureExport.ExportUv(p, t, WorkspaceLayout.Uv, width, height, channel, ctx.Bool("split", false), previews, 3);
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "target", t.Id }, { "size", new object[] { width, height } }, { "channel", channel },
                { "files", FileRows(uv.Files) }, { "meshes", uv.Index },
                { "readableRenderers", uv.ReadableRenderers }, { "unreadableRenderers", uv.UnreadableRenderers }
            };
            if (uv.Files.Count == 0) result["note"] = "No readable mesh: no wireframe could be drawn. Use the original texture as the painting guide.";
            if (previews != null && previews.Count > 0) result["images"] = previews;
            return result;
        }

        // ---------- overlay.list ----------

        private static object OverlayList()
        {
            ChaControl cc = TextureTargets.Character();
            List<object> rows = new List<object>();
            bool ksox = OverlayMods.Installed(OverlayMods.KsoxGuid), kcox = OverlayMods.Installed(OverlayMods.KcoxGuid);
            object perOutfit = null;
            if (ksox) { try { perOutfit = OverlayMods.KsoxPerCoord(cc); } catch (CommandException) { } }

            foreach (TargetRef r in TextureTargets.AllRefs(cc))
            {
                LiveTarget t = TextureTargets.Resolve(cc, r);
                if (!t.Present) continue;
                switch (t.Mechanism)
                {
                    case Mechanism.Ksox:
                        if (!ksox) break;
                        foreach (string mode in TargetIds.Modes(r.Kind))
                        {
                            Texture2D tex = OverlayMods.KsoxGet(cc, TargetIds.KsoxTypeName(r.Kind, mode));
                            if (tex != null) rows.Add(Row(t.Id, mode, "KSOX", TextureIO.Fingerprint(tex)));
                        }
                        break;
                    case Mechanism.Kcox:
                        if (!kcox) break;
                        OverlayMods.ClothesState st = OverlayMods.KcoxGet(cc, TargetIds.KcoxId(r));
                        if (st.Png == null && !st.Override) break;
                        Dictionary<string, object> fp = new Dictionary<string, object>();
                        if (st.Png != null)
                        {
                            Texture2D tex = TextureIO.Decode(st.Png);
                            if (tex != null) { try { fp = TextureIO.Fingerprint(tex); } finally { UnityEngine.Object.Destroy(tex); } }
                        }
                        rows.Add(Row(t.Id, st.Override ? "replace" : "overlay", "KCOX", fp));
                        break;
                    default:
                        foreach (TexSlot s in TextureTargets.Slots(t))
                            if (s.Edited && s.Current != null)
                            {
                                Dictionary<string, object> row = Row(t.Id, "replace", "MaterialEditor", TextureIO.Fingerprint(s.Current));
                                row["texture"] = s.Id;
                                rows.Add(row);
                            }
                        break;
                }
            }
            return new Dictionary<string, object>
            {
                { "coordinate", cc.fileStatus.coordinateType }, { "overlays", rows }, { "ksoxPerOutfit", perOutfit },
                { "note", "pixelHash/coveragePercent identify the applied pixels; compare them before card.save and after card.load." }
            };
        }

        private static Dictionary<string, object> Row(string target, string mode, string mechanism, Dictionary<string, object> fingerprint)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(fingerprint);
            d["target"] = target; d["mode"] = mode; d["mechanism"] = mechanism;
            return d;
        }

        // ---------- texture.sample ----------

        private static object Sample(Plugin p, CommandContext ctx)
        {
            WorkspaceCommands.EnsureLayout(p);
            string stem = ctx.ReqStr("file");
            if (!SamplePattern.IsValidStem(stem)) throw new CommandException(ErrorCodes.BadArgs, "file must be a plain name: lower-case letters, digits, - and _ (no extension, no folders).");
            int w, h;
            if (ctx.Has("target"))
            {
                LiveTarget t = TextureTargets.Require(TextureTargets.Character(), ctx.Str("target"));
                w = t.BaseW; h = t.BaseH;
                if (w <= 0 || h <= 0) throw new CommandException(ErrorCodes.NotReady, "The texture size of " + t.Id + " is not known yet.", "Pass width and height instead (texture.targets lists the size of every texture in textures[].size).");
            }
            else { w = ctx.ReqInt("width"); h = ctx.ReqInt("height"); }
            if (w < 64 || h < 64 || w > 4096 || h > 4096) throw new CommandException(ErrorCodes.BadArgs, "width and height must be between 64 and 4096.");
            string pattern = ctx.Str("pattern", "stripes");
            if (Array.IndexOf(SamplePattern.Names, pattern) < 0) throw new CommandException(ErrorCodes.BadArgs, "pattern must be one of: " + string.Join(", ", SamplePattern.Names) + ".");
            int alpha = ctx.Int("alpha", 200);
            if (alpha < 0 || alpha > 255) throw new CommandException(ErrorCodes.BadArgs, "alpha must be 0..255.");
            float[] c = { 1f, 0.15f, 0.55f, 1f };
            if (ctx.Has("color"))
            {
                string err;
                if (!ShaderProps.TryParseColor(ctx.Str("color"), out c, out err)) throw new CommandException(ErrorCodes.BadArgs, "color: " + err);
            }
            byte[] color = { (byte)Math.Round(c[0] * 255), (byte)Math.Round(c[1] * 255), (byte)Math.Round(c[2] * 255), (byte)alpha };
            byte[] png = TextureIO.RgbaToPng(SamplePattern.Rgba(pattern, w, h, color), w, h);
            string rel = WorkspaceLayout.Imports + "/" + stem + ".png";
            string full = TextureExport.WriteFile(p, rel, png, ctx.Bool("overwrite", false));
            return new Dictionary<string, object>
            {
                { "file", rel }, { "path", full }, { "size", new object[] { w, h } }, { "pattern", pattern }, { "bytes", png.LongLength },
                { "note", "Import it with texture.import {target, file}. The picture is partly transparent; its size must match the target (texture.targets baseSize)." }
            };
        }
    }
}
