using System;
using System.Collections.Generic;
using ChaCustom;
using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Maker.Bones;
using MessagePack;

namespace KoikatuMakerMCP.Maker
{
    // One MCP connection, main thread only. Observations are preconditions, never input to an edit.
    internal sealed class LiveEdits
    {
        private readonly Plugin p;
        private int revision = -1, lastUndo;
        private Dictionary<string, object> parameters;
        private byte[] outfit, hair;
        private string bones, preview, textures;

        internal LiveEdits(Plugin plugin) { p = plugin; }

        private static string Bones(ChaControl cc)
        {
            string shapes, mods;
            int count;
            CheckpointCommands.Digest(cc, out shapes, out mods, out count);
            return mods;
        }

        private static byte[] Hair(ChaControl cc) { return MessagePackSerializer.Serialize(cc.fileHair); }

        internal static bool Equal(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private void Observe()
        {
            revision = -1;
            string why;
            if (!MakerGate.CheckReady(out why)) return;
            ChaControl cc = CustomBase.Instance.chaCtrl;
            parameters = new ParamApplier(cc).Snapshot(ParamCommands.Registry().Params);
            hair = Hair(cc);
            outfit = cc.nowCoordinate.SaveBytes();
            bones = Optional(() => Bones(cc));
            preview = Optional(PreviewCommands.Snapshot);
            textures = Optional(() => OverlayMods.EditStamp(cc));
            lastUndo = p.Undo.LastId;
            revision = p.Gate.Revision;
        }

        // Undo can affect several keys. Advance only values that still matched before it ran.
        private void PrepareUndo(CommandContext ctx)
        {
            CheckContext();
            if (lastUndo != p.Undo.LastId) Conflict("undo history");
            var cc = CustomBase.Instance.chaCtrl;
            var ap = new ParamApplier(cc);
            var matched = ParamCommands.Registry().Params.FindAll(d => ParamValues.Same(d, parameters[d.Key], ap.Read(d)));
            bool sameOutfit = Equal(outfit, cc.nowCoordinate.SaveBytes()), sameHair = Equal(hair, Hair(cc));
            bool sameBones = bones == Optional(() => Bones(cc)), sameTextures = textures == Optional(() => OverlayMods.EditStamp(cc));
            ctx.Succeeded = delegate
            {
                CheckContext();
                foreach (ParamDef d in matched) parameters[d.Key] = ap.Read(d);
                if (sameOutfit) outfit = cc.nowCoordinate.SaveBytes();
                if (sameHair) hair = Hair(cc);
                if (sameBones) bones = Optional(() => Bones(cc));
                if (sameTextures) textures = Optional(() => OverlayMods.EditStamp(cc));
                lastUndo = p.Undo.LastId;
            };
        }

        private static string Optional(Func<string> read)
        {
            try { return read(); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Live edit guard unavailable: " + e.Message);
                return null;
            }
        }

        private static void Conflict(string what)
        {
            throw new CommandException(ErrorCodes.Conflict, "Live Maker state changed or was not observed: " + what + ".",
                "Call maker_status and re-read the relevant live values. Reconcile the manual edit before deciding whether to write.");
        }

        private void CheckContext()
        {
            if (revision != p.Gate.Revision) Conflict("character or outfit");
        }

        private List<ParamDef> CheckParameters(CommandContext ctx, ChaControl cc)
        {
            ParamRegistry reg = ParamCommands.Registry();
            var ap = new ParamApplier(cc);
            try
            {
                var values = ctx.Obj("values");
                List<ParamDef> defs;
                if (ctx.Command == "chara.shape")
                {
                    var set = ctx.Obj("set");
                    var kind = ctx.Str("part") == "face" ? TargetKind.ShapeFace : TargetKind.ShapeBody;
                    defs = reg.Params.FindAll(d => d.Kind == kind && set.ContainsKey(d.ShapeIndex.ToString()));
                    foreach (string key in set.Keys)
                    {
                        int index;
                        if (!int.TryParse(key, out index) || key != index.ToString())
                            throw new CommandException(ErrorCodes.BadArgs, "Use canonical numeric shape indices.");
                    }
                }
                else defs = values != null ? reg.Select(new List<string>(values.Keys), null) :
                    reg.Select(ParamCommands.Strings(ctx, "keys"), ParamCommands.Strings(ctx, "groups"));
                var affected = ParamValues.RestoreSet(reg, defs);
                foreach (ParamDef d in affected)
                    if (!ParamValues.Same(d, parameters[d.Key], ap.Read(d))) Conflict(d.Key);
                return affected;
            }
            catch (ParamException e) { throw new CommandException(ErrorCodes.BadArgs, e.Message); }
        }

        internal void Prepare(CommandContext ctx)
        {
            string cmd = ctx.Command;
            if (cmd == "sys.info" || cmd == "maker.enter") { ctx.Succeeded = Observe; return; }
            bool checkHair = false, checkOutfit = false, checkBones = false, checkPreview = false;
            switch (cmd)
            {
                case "chara.shape": if (!ctx.Has("set")) return; break;
                case "chara.set": case "chara.reset":
                    if (ctx.Bool("dry_run")) return;
                    break;
                case "bone.set": case "bone.reset": checkBones = true; break;
                case "preview":
                    if (ctx.Str("action") != "set" && ctx.Str("action") != "reset") return;
                    checkPreview = true;
                    break;
                case "hair.transform":
                    if (!ctx.Has("pos") && !ctx.Has("rot") && !ctx.Has("scl")) return;
                    checkHair = true;
                    break;
                case "asset.apply": case "asset.color": case "accessory.set":
                    checkHair = ctx.Str("target", "").StartsWith("hair_", StringComparison.Ordinal);
                    checkOutfit = !checkHair;
                    break;
                case "asset.batch": checkHair = checkOutfit = true; break;
                case "texture.import": case "texture.restore": case "material.set":
                    if (ctx.Bool("dry_run")) return;
                    checkHair = checkOutfit = true;
                    break;
                case "outfit":
                    if (ctx.Str("action", "list") == "list" || ctx.Str("action") == "get") return;
                    checkOutfit = true;
                    break;
                case "maker.exit": case "card.load": case "checkpoint.restore":
                    checkHair = checkOutfit = checkBones = true;
                    break;
                case "history.undo": case "texture.undo":
                    PrepareUndo(ctx);
                    return;
                case "camera.set": case "card.save": case "checkpoint.create": CheckContext(); return;
                default: return;
            }
            CheckContext();
            ChaControl cc = CustomBase.Instance.chaCtrl;
            bool replace = cmd == "maker.exit" || cmd == "card.load" || cmd == "checkpoint.restore";
            bool checkTextures = checkOutfit || cmd == "asset.apply" || cmd == "asset.color";
            List<ParamDef> defs = replace || cmd.StartsWith("chara.", StringComparison.Ordinal) ? CheckParameters(ctx, cc) : null;
            ctx.Recheck = delegate
            {
                CheckContext();
                if (checkHair && !Equal(hair, Hair(cc))) Conflict("hair");
                if (checkOutfit && !Equal(outfit, cc.nowCoordinate.SaveBytes())) Conflict("outfit contents");
                if (checkTextures && textures != OverlayMods.EditStamp(cc)) Conflict("overlay or material edits");
                if (checkBones && bones != Bones(cc)) Conflict("ABMX modifiers");
                if (checkPreview && preview != PreviewCommands.Snapshot()) Conflict("preview");
            };
            ctx.Recheck();
            if (replace) { ctx.Succeeded = Observe; return; }
            if (cmd == "outfit")
            {
                // Switching outfits is not consent to overwrite intervening face or hair edits.
                string character = p.Gate.CharacterId;
                ctx.Succeeded = delegate
                {
                    if (character != p.Gate.CharacterId) Conflict("character");
                    revision = p.Gate.Revision;
                    outfit = cc.nowCoordinate.SaveBytes();
                    textures = Optional(() => OverlayMods.EditStamp(cc));
                    lastUndo = p.Undo.LastId;
                };
                return;
            }
            int before = p.Undo.LastId;
            ctx.Succeeded = delegate
            {
                CheckContext();
                if (defs != null)
                {
                    var ap = new ParamApplier(cc);
                    foreach (ParamDef d in defs) parameters[d.Key] = ap.Read(d);
                }
                if (checkPreview) preview = PreviewCommands.Snapshot();
                if (checkBones) bones = Bones(cc);
                if (checkTextures) textures = OverlayMods.EditStamp(cc);
                if (checkHair) hair = Hair(cc);
                if (checkOutfit) outfit = cc.nowCoordinate.SaveBytes();
                if (p.Undo.LastId == before) return;
                lastUndo = p.Undo.LastId;
                if (checkTextures && cmd != "accessory.set")
                {
                    byte[] writtenHair = hair, writtenOutfit = outfit;
                    string writtenTextures = textures;
                    p.Undo.GuardLast(() => (!checkHair || Equal(writtenHair, Hair(cc))) &&
                        (!checkOutfit || Equal(writtenOutfit, cc.nowCoordinate.SaveBytes())) &&
                        writtenTextures == OverlayMods.EditStamp(cc), "the affected hair, outfit or material data");
                }
            };
        }
    }
}
