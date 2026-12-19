using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>texture.import / texture.restore / texture.undo: apply, remove and revert artwork on the live character through the mods that persist it.</summary>
    internal static class TextureImport
    {
        private const string Persistence = "Stored by the overlay/material mod in the character card when the card is saved (card.save); unsaved edits are lost on the next card.load.";

        private static IEnumerator Settle()
        {
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
        }

        private static CommandException Bad(string msg, string hint = null) { return new CommandException(ErrorCodes.BadArgs, msg, hint); }

        // ---------- input file ----------

        private static string ResolveInput(Plugin p, CommandContext ctx, LiveTarget t, string mode)
        {
            string file = ctx.Str("file");
            string task = ctx.Str("task");
            if ((file == null) == (task == null)) throw Bad("Give exactly one of \"file\" or \"task\".", "file = workspace path under imports/ or tasks/; task = task id (the newest painted version of this target is used).");
            if (task != null)
            {
                if (!WorkspaceLayout.IsValidTaskId(task)) throw Bad("Invalid task id \"" + task + "\".");
                string paintRel = WorkspaceLayout.Tasks + "/" + task + "/" + WorkspaceLayout.TaskPaint;
                string paintDir = p.Sandbox.ResolveRead(paintRel);
                string name = TaskDocs.PaintName(t.Id, mode);
                string latest = TaskDocs.LatestPaintFile(name, Directory.GetFiles(paintDir));
                if (latest == null)
                    throw new CommandException(ErrorCodes.NotFound, "No painted file for " + t.Id + " (mode " + mode + ") in task " + task + " yet.",
                        "The painter saves it as " + paintRel + "/" + name + ".png. Use task_status / paint_task status to see what has arrived.");
                file = paintRel + "/" + latest;
            }
            string full = p.Sandbox.ResolveRead(file, ".png");
            if (!WorkspaceLayout.ImportAllowed(p.Sandbox.WorkspaceDir, full))
                throw new CommandException(ErrorCodes.ForbiddenPath, "Imports only read from the workspace folders imports/ and tasks/.", "Copy the PNG into " + Path.Combine(p.Sandbox.WorkspaceDir, WorkspaceLayout.Imports) + " first.");
            return full;
        }

        private static string RelPath(Plugin p, string full)
        {
            return full.Substring(p.Sandbox.WorkspaceDir.TrimEnd('\\', '/').Length + 1).Replace('\\', '/');
        }

        // ---------- ME material choice ----------

        private sealed class MeChoice
        {
            public Material Material;
            public string Name, Property;
        }

        private static MeChoice ChooseMeMaterial(LiveTarget t, string material, string prop)
        {
            bool implicitProp = prop == null;
            string p = ShaderProps.Strip(prop ?? "MainTex");
            PropKind kind;
            if (!ShaderProps.TryKind(p, out kind) || kind != PropKind.Texture)
                throw Bad("\"" + p + "\" is not a known texture property.", "Known: " + string.Join(", ", new List<string>(ShaderProps.Names(PropKind.Texture)).ToArray()));
            List<Material> found = new List<Material>();
            List<string> names = new List<string>();
            foreach (Material m in t.Materials())
            {
                if (!m.HasProperty("_" + p)) continue;
                if (implicitProp && m.GetTexture("_" + p) == null) continue; // the default MainTex only counts where a picture exists (many accessories colour via ColorMask only)
                string n = OverlayMods.MeName(m);
                if (material != null && !string.Equals(material, n, StringComparison.OrdinalIgnoreCase)) continue;
                if (!names.Contains(n)) { names.Add(n); found.Add(m); }
            }
            if (found.Count == 0 && implicitProp)
            {
                List<string> have = new List<string>();
                foreach (TexSlot s in TextureTargets.Slots(t)) have.Add(s.Id);
                throw Bad(t.Id + " has no MainTex picture to replace." + (have.Count > 0 ? " Pictures it uses: " + string.Join(", ", have.ToArray()) + "." : string.Empty),
                    "Pass texture=<property> (for example ColorMask) and material=<name>, both as listed in texture.targets textures[].id.");
            }
            if (found.Count == 0)
                throw new CommandException(ErrorCodes.NotFound, "No material of " + t.Id + (material != null ? " named \"" + material + "\"" : string.Empty) + " has the texture property " + p + ".", "material.list shows the materials.");
            if (found.Count > 1)
                throw Bad(t.Id + " has several materials with " + p + ": " + string.Join(", ", names.ToArray()) + ".", "Pass material=<one of them>.");
            return new MeChoice { Material = found[0], Name = names[0], Property = p };
        }

        // ---------- ME apply / clear ----------

        private static void MeClear(ChaControl cc, TargetRef r, string materialName, string prop)
        {
            LiveTarget t = TextureTargets.Resolve(cc, r);
            if (!t.Present) throw new CommandException(ErrorCodes.NotFound, "Target " + t.Id + " is no longer present.");
            OverlayMods.MeContext me = OverlayMods.Me(cc);
            string key = OriginalTextures.Key(cc, r, materialName, prop);
            Texture original = OriginalTextures.Original(key);
            Material first = null;
            // MaterialEditor also sets matching materials on meshes outside the clothes component's renderer list.
            if (t.DirectTexture && t.MeGo != null && t.MeGo != cc.gameObject)
                t.Renderers.AddRange(t.MeGo.GetComponentsInChildren<Renderer>(true));
            foreach (Material m in t.Materials())
            {
                if (!string.Equals(OverlayMods.MeName(m), materialName, StringComparison.Ordinal) || !m.HasProperty("_" + prop)) continue;
                if (first == null) first = m;
                // ME does not put the old texture back by itself (it only says "reload to refresh"), so do it here.
                if (original != null) m.SetTexture("_" + prop, original);
            }
            if (first != null && OverlayMods.MeHasTextureOverride(me, r, t.MeGo, first, prop)) OverlayMods.MeRemoveTexture(me, r, t.MeGo, first, prop);
            OriginalTextures.Forget(key);
        }

        private static void MeSet(ChaControl cc, TargetRef r, string materialName, string prop, byte[] png)
        {
            LiveTarget t = TextureTargets.Resolve(cc, r);
            Material first = null;
            foreach (Material m in t.Materials())
                if (string.Equals(OverlayMods.MeName(m), materialName, StringComparison.Ordinal) && m.HasProperty("_" + prop)) { first = m; break; }
            if (first == null) throw new CommandException(ErrorCodes.NotFound, "Material " + materialName + " is no longer present on " + t.Id + ".");
            OverlayMods.MeSetTexture(OverlayMods.Me(cc), r, t.MeGo, first, prop, png);
            OriginalTextures.SetApplied(OriginalTextures.Key(cc, r, materialName, prop), png);
        }

        // ---------- import ----------

        public static IEnumerator Import(Plugin p, CommandContext ctx)
        {
            ChaControl cc = TextureTargets.Character();
            LiveTarget t = TextureTargets.Require(cc, ctx.ReqStr("target"));
            string modeError;
            string mode = TargetIds.ResolveMode(t.Ref.Kind, ctx.Str("mode"), out modeError, t.DirectTexture);
            if (mode == null) throw Bad(modeError);
            bool resize = ctx.Bool("resize", false);
            Mechanism mech = t.Mechanism;
            if (!OverlayMods.Installed(t.RequiredPlugin))
                throw new CommandException(ErrorCodes.Unsupported, "Missing required plugin " + t.RequiredPlugin + ".");
            if (mech == Mechanism.Ksox && t.Create == null && t.Ref.Kind != TexTargetKind.Eyebrow && t.Ref.Kind != TexTargetKind.Eyeline)
                throw new CommandException(ErrorCodes.NotReady, "The skin textures of " + t.Id + " are not built yet.", "Wait for the character to finish loading, then retry.");

            MeChoice me = null;
            int baseW = t.BaseW, baseH = t.BaseH;
            if (mech == Mechanism.Me)
            {
                me = ChooseMeMaterial(t, ctx.Str("material"), ctx.Str("texture"));
                Texture cur = me.Material.GetTexture("_" + me.Property);
                if (cur != null) { baseW = cur.width; baseH = cur.height; }
            }

            string full = ResolveInput(p, ctx, t, mode);
            FileInfo fi = new FileInfo(full);
            if (fi.Length > PngInfo.MaxBytes) throw Bad("The file is larger than " + (PngInfo.MaxBytes / (1024 * 1024)) + " MiB.");
            byte[] raw = File.ReadAllBytes(full);
            string pngError;
            PngInfo info = PngInfo.Parse(raw, out pngError);
            if (info == null) throw Bad(pngError);
            SizeVerdict verdict = ImportRules.Check(mech, baseW, baseH, info.Width, info.Height, resize);
            if (!verdict.Ok) throw Bad(verdict.Reason, "No change was made to the character.");

            Texture2D decoded = TextureIO.Decode(raw);
            if (decoded == null) throw Bad("The game could not decode this PNG.", "Re-export it as a plain 8-bit RGBA PNG.");
            byte[] png;
            Dictionary<string, object> applied;
            try
            {
                if (verdict.Resize)
                {
                    Texture2D scaled = TextureIO.Scale(decoded, verdict.Width, verdict.Height);
                    UnityEngine.Object.Destroy(decoded);
                    decoded = scaled;
                }
                png = decoded.EncodeToPNG();
                applied = TextureIO.Fingerprint(decoded);
            }
            finally { UnityEngine.Object.Destroy(decoded); }

            List<object> warnings = new List<object>();
            foreach (string w in verdict.Warnings) warnings.Add(w);
            if (!info.HasAlpha && !(mech == Mechanism.Me))
                warnings.Add("The picture has no transparency, so it covers the whole texture. Overlays are normally painted on a transparent canvas.");
            if (info.Interlaced) warnings.Add("Interlaced PNG was normalised to a plain PNG.");

            if (ctx.Command == "texture.check" || ctx.Bool("dry_run"))
            {
                ctx.Result = new Dictionary<string, object> {
                    { "compatible", true }, { "changed", false }, { "target", t.Id }, { "mode", mode },
                    { "mechanism", mech.ToString().ToUpperInvariant() }, { "requiredPlugin", t.RequiredPlugin },
                    { "material", me == null ? null : me.Name }, { "texture", me == null ? null : me.Property },
                    { "baseSize", new[] { baseW, baseH } }, { "output", applied }, { "scaled", verdict.Resize }, { "warnings", warnings }
                };
                yield break;
            }

            Action undo = null;
            Dictionary<string, object> extra = new Dictionary<string, object>();
            switch (mech)
            {
                case Mechanism.Ksox:
                    {
                        string type = TargetIds.KsoxTypeName(t.Ref.Kind, mode);
                        Texture2D prev = OverlayMods.KsoxGet(cc, type);
                        byte[] prevPng = prev != null ? TextureIO.ToPng(prev, false) : null;
                        extra["perOutfit"] = OverlayMods.KsoxPerCoord(cc);
                        OverlayMods.KsoxSet(cc, type, png);
                        undo = delegate { OverlayMods.KsoxSet(cc, type, prevPng); };
                        extra["slot"] = type;
                        break;
                    }
                case Mechanism.Kcox:
                    {
                        string id = TargetIds.KcoxId(t.Ref);
                        OverlayMods.ClothesState prev = OverlayMods.KcoxGet(cc, id);
                        OverlayMods.KcoxApply(cc, id, new OverlayMods.ClothesState { Png = png, Override = mode == "replace", Exists = true });
                        undo = delegate { OverlayMods.KcoxApply(cc, id, prev); };
                        extra["slot"] = id;
                        break;
                    }
                default:
                    {
                        OverlayMods.MeContext ctxMe = OverlayMods.Me(cc);
                        string key = OriginalTextures.Key(cc, t.Ref, me.Name, me.Property);
                        bool had = OverlayMods.MeHasTextureOverride(ctxMe, t.Ref, t.MeGo, me.Material, me.Property);
                        byte[] prevApplied = OriginalTextures.AppliedBytes(key);
                        if (!had) OriginalTextures.Remember(key, me.Material.GetTexture("_" + me.Property));
                        OverlayMods.MeSetTexture(ctxMe, t.Ref, t.MeGo, me.Material, me.Property, png);
                        OriginalTextures.SetApplied(key, png);
                        TargetRef r = t.Ref;
                        string mname = me.Name, prop = me.Property;
                        if (!had) undo = delegate { MeClear(cc, r, mname, prop); };
                        else if (prevApplied != null) undo = delegate { MeSet(cc, r, mname, prop, prevApplied); };
                        else warnings.Add("A MaterialEditor replacement made outside this tool was overwritten; undo cannot bring it back (texture.restore removes the replacement entirely).");
                        extra["slot"] = me.Name + "/" + me.Property;
                        break;
                    }
            }

            int undoId = 0;
            if (undo != null) undoId = p.Undo.Push("texture.import " + t.Id + " (" + mode + ")", p.Clock.ElapsedMilliseconds, undo);
            ctx.Written();
            yield return Settle();

            ctx.Result = new Dictionary<string, object>
            {
                { "target", t.Id }, { "mode", mode }, { "mechanism", mech.ToString().ToUpperInvariant() },
                { "file", RelPath(p, full) }, { "applied", applied }, { "scaled", verdict.Resize },
                { "extra", extra }, { "warnings", warnings }, { "undoable", undo != null }, { "undoId", undoId },
                { "persistence", Persistence },
                { "next", "Check the result with capture.shot (same views as before), then card.save to keep it." }
            };
        }

        // ---------- restore ----------

        public static IEnumerator Restore(Plugin p, CommandContext ctx)
        {
            ChaControl cc = TextureTargets.Character();
            LiveTarget t = TextureTargets.Require(cc, ctx.ReqStr("target"));
            string modeArg = ctx.Str("mode");
            string modeError = null;
            string only = modeArg == null ? null : TargetIds.ResolveMode(t.Ref.Kind, modeArg, out modeError, t.DirectTexture);
            if (modeError != null) throw Bad(modeError);

            List<Action> undos = new List<Action>();
            List<object> cleared = new List<object>();
            bool needsReload = false;
            switch (t.Mechanism)
            {
                case Mechanism.Ksox:
                    foreach (string mode in only != null ? new[] { only } : TargetIds.Modes(t.Ref.Kind))
                    {
                        string type = TargetIds.KsoxTypeName(t.Ref.Kind, mode);
                        Texture2D prev = OverlayMods.KsoxGet(cc, type);
                        if (prev == null) continue;
                        byte[] prevPng = TextureIO.ToPng(prev, false);
                        OverlayMods.KsoxSet(cc, type, null);
                        undos.Add(delegate { OverlayMods.KsoxSet(cc, type, prevPng); });
                        cleared.Add(type);
                    }
                    break;
                case Mechanism.Kcox:
                    {
                        string id = TargetIds.KcoxId(t.Ref);
                        OverlayMods.ClothesState prev = OverlayMods.KcoxGet(cc, id);
                        if (!prev.Exists || (prev.Png == null && !prev.Override)) break;
                        OverlayMods.KcoxApply(cc, id, null);
                        undos.Add(delegate { OverlayMods.KcoxApply(cc, id, prev); });
                        cleared.Add(id);
                        break;
                    }
                default:
                    foreach (TexSlot s in TextureTargets.Slots(t))
                    {
                        if (!s.Edited || s.Material == null) continue;
                        if (ctx.Has("texture") && !string.Equals(s.Id, ctx.Str("texture"), StringComparison.OrdinalIgnoreCase) && !string.Equals(s.Property, ShaderProps.Strip(ctx.Str("texture")), StringComparison.OrdinalIgnoreCase)) continue;
                        if (ctx.Has("material") && !string.Equals(s.Material, ctx.Str("material"), StringComparison.OrdinalIgnoreCase)) continue;
                        string key = OriginalTextures.Key(cc, t.Ref, s.Material, s.Property);
                        byte[] prevApplied = OriginalTextures.AppliedBytes(key);
                        if (OriginalTextures.Original(key) == null) needsReload = true;
                        MeClear(cc, t.Ref, s.Material, s.Property);
                        TargetRef r = t.Ref;
                        string mname = s.Material, prop = s.Property;
                        if (prevApplied != null) undos.Add(delegate { MeSet(cc, r, mname, prop, prevApplied); });
                        cleared.Add(s.Id);
                    }
                    break;
            }

            int undoId = 0;
            if (undos.Count > 0)
            {
                List<Action> copy = undos;
                undoId = p.Undo.Push("texture.restore " + t.Id, p.Clock.ElapsedMilliseconds, delegate { foreach (Action a in copy) a(); });
            }
            ctx.Written();
            yield return Settle();
            ctx.Result = new Dictionary<string, object>
            {
                { "target", t.Id }, { "changed", cleared.Count > 0 }, { "cleared", cleared }, { "undoId", undoId },
                { "note", needsReload ? "Replacement removed. The original texture was not cached. Save a new card and reload it to refresh the preview."
                    : cleared.Count == 0 ? "Nothing to restore: the target already shows the original texture." : "The target shows the original texture again." }
            };
        }

        // ---------- undo ----------

        public static IEnumerator Undo(Plugin p, CommandContext ctx)
        {
            UndoStack.Entry e = p.Undo.UndoLast();
            ctx.Written();
            yield return Settle();
            ctx.Result = new Dictionary<string, object>
            {
                { "undone", e == null ? null : e.Label }, { "remaining", p.Undo.Count },
                { "note", e == null ? "The undo stack is empty." : e.Notes.Count > 0 ? string.Join(" ", e.Notes.ToArray()) : "Reverted the newest edit of any module." }
            };
        }
    }
}
