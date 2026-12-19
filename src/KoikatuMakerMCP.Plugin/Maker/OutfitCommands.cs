using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using ChaCustom;
using HarmonyLib;
using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Maker.Assets;
using KoikatuMakerMCP.Maker.Bones;
using TMPro;
using UnityEngine;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace KoikatuMakerMCP.Maker
{
    internal static class OutfitCommands
    {
        public static void Register(Plugin p)
        {
            p.Registry.Register("outfit", "Native Maker outfits and coordinate PNGs.",
                "{action:list|get|switch|copy|save|load, coordinate?, source?, path?}", true, ctx => Run(p, ctx));
        }

        private static object Worn(int index)
        {
            return AssetWorn.Run(new CommandContext("asset.worn", new Row { { "coordinate", index } }, 0));
        }

        private static void Select(Plugin p, CustomBase cb, int index)
        {
            ChaControl cc = cb.chaCtrl;
            if (cc.fileStatus.coordinateType == index) return;
            p.Undo.Clear(); // Outfit undo closures point at nowCoordinate, not at the old slot.
            TMP_Dropdown dd = PreviewCommands.Field<TMP_Dropdown>(cb.customCtrl, "ddCoordinate");
            if (dd.value != index) dd.value = index; // Maker calls ChangeCoordinateTypeAndReload and refreshes its UI.
            else cc.ChangeCoordinateTypeAndReload((ChaFileDefine.CoordinateType)index, true);
            if (cc.fileStatus.coordinateType != index)
                throw new CommandException(ErrorCodes.Failed, "Maker did not select outfit " + index + ".");
            cb.updateCustomUI = true;
        }

        private static void RequireSlot(ChaControl cc, int slot)
        {
            if (cc.fileStatus.coordinateType != slot) throw new CommandException(ErrorCodes.Conflict, "Outfit changed while processing.");
        }

        private static void Assign(ChaControl cc)
        {
            if (!cc.AssignCoordinate((ChaFileDefine.CoordinateType)cc.fileStatus.coordinateType))
                throw new CommandException(ErrorCodes.Failed, "Could not assign the live outfit.");
        }

        // BrowserFolders rewrites even absolute paths. Restrict the final prefix to our own synchronous save.
        [ThreadStatic] private static string exportPath;
        [ThreadStatic] private static ChaFileCoordinate exporting;
        private static bool guarded;

        private static void KeepWorkspacePath(ChaFileCoordinate __instance, ref string path)
        {
            if (exportPath != null && __instance == exporting) path = exportPath;
        }

        // SaveBytes omits extended data. A native file invokes KKAPI, Sideloader and MaterialEditor.
        internal static byte[] Snapshot(Plugin p, ChaControl cc)
        {
            var co = new ChaFileCoordinate();
            if (!co.LoadBytes(cc.nowCoordinate.SaveBytes(), cc.nowCoordinate.loadVersion))
                throw new CommandException(ErrorCodes.Failed, "Could not snapshot the live outfit.");
            co.coordinateName = cc.nowCoordinate.coordinateName;
            string path = p.Sandbox.ResolveWrite("cache/coordinate-" + Guid.NewGuid().ToString("N") + ".png", false, ".png");
            return Write(co, path, null);
        }

        internal static void Restore(ChaControl cc, byte[] bytes)
        {
            using (var input = new MemoryStream(bytes, false))
            {
                if (!cc.nowCoordinate.LoadFile(input))
                {
                    cc.ChangeCoordinateTypeAndReload(true);
                    throw new CommandException(ErrorCodes.Failed, "Maker could not load the outfit.");
                }
            }
            cc.Reload(false, true, true, true);
            CustomBase.Instance.updateCustomUI = true;
        }

        private static byte[] Write(ChaFileCoordinate co, string path, byte[] thumbnail)
        {
            if (!guarded)
            {
                var prefix = new HarmonyMethod(typeof(OutfitCommands), nameof(KeepWorkspacePath)) { priority = Priority.Last };
                new Harmony(Plugin.GUID).Patch(AccessTools.Method(typeof(ChaFileCoordinate), "SaveFile", new[] { typeof(string) }), prefix);
                guarded = true;
            }
            string temp = Path.Combine(Path.GetDirectoryName(path), "kkmcp-" + Guid.NewGuid().ToString("N") + ".png");
            byte[] previous = co.pngData;
            try
            {
                co.pngData = thumbnail;
                exportPath = temp;
                exporting = co;
                co.SaveFile(temp);
                if (!File.Exists(temp) || !new ChaFileCoordinate().LoadFile(temp))
                    throw new CommandException(ErrorCodes.Failed, "The saved coordinate did not pass native readback.");
                if (thumbnail == null) return File.ReadAllBytes(temp);
                File.Move(temp, path); // Never overwrite an existing export, even if created during capture.
            }
            finally
            {
                exporting = null;
                exportPath = null;
                co.pngData = previous;
                if (File.Exists(temp)) File.Delete(temp);
            }
            return null;
        }

        private static IEnumerator Run(Plugin p, CommandContext ctx)
        {
            CustomBase cb = CustomBase.Instance;
            ChaControl cc = cb.chaCtrl;
            int current = cc.fileStatus.coordinateType;
            int count = Math.Min(cc.chaFile.coordinate.Length, CoordSel.OutfitNames.Length);
            string action = ctx.Str("action", "list");
            if (action != "copy" && ctx.Has("source") || action != "save" && action != "load" && ctx.Has("path"))
                throw new CommandException(ErrorCodes.BadArgs, "source is for copy. path is for save or load.");
            if (action == "list")
            {
                List<object> rows = new List<object>();
                for (int i = 0; i < count; i++)
                {
                    Row worn = (Row)Worn(i);
                    rows.Add(new Row { { "coordinate", i }, { "name", CoordSel.OutfitNames[i] }, { "live", i == current },
                        { "topParts", worn["topParts"] }, { "clothes", worn["clothes"] }, { "accessories", worn["accessories"] } });
                }
                ctx.Result = new Row { { "active", current }, { "outfits", rows } };
                yield break;
            }
            int slot = ctx.Has("coordinate") ? CoordSel.Single(ctx.Args["coordinate"], count, current) : current;
            if (action == "get") { ctx.Result = Worn(slot); yield break; }
            if (action != "save" && action != "switch" && action != "copy" && action != "load")
                throw new CommandException(ErrorCodes.BadArgs, "Use list, get, switch, copy, save or load.");
            if ((action == "switch" || action == "copy") && !ctx.Has("coordinate"))
                throw new CommandException(ErrorCodes.BadArgs, "Specify a destination coordinate.");
            int source = ctx.Has("source") ? CoordSel.Single(ctx.Args["source"], count, current) : current;
            string path = null;
            byte[] input = null;
            if (action == "load")
            {
                path = p.Sandbox.ResolveRead(ctx.ReqStr("path"), ".png");
                if (new FileInfo(path).Length > 64L * 1024 * 1024)
                    throw new CommandException(ErrorCodes.BadArgs, "Outfit exceeds 64 MiB.");
                input = File.ReadAllBytes(path);
                using (var probe = new MemoryStream(input, false))
                    if (!new ChaFileCoordinate().LoadFile(probe))
                        throw new CommandException(ErrorCodes.BadArgs, "Expected a readable Koikatsu outfit PNG.");
            }
            if (action == "save" && ctx.Has("path")) path = p.Sandbox.ResolveWrite(ctx.ReqStr("path"), false, ".png");
            if (action == "copy" && source == slot)
                throw new CommandException(ErrorCodes.BadArgs, "Source and destination must differ.");
            Select(p, cb, action == "copy" ? source : slot);
            string character = p.Gate.CharacterId;
            byte[] expected = action == "load" || action == "copy" ? cc.nowCoordinate.SaveBytes() : null;
            yield return null;
            yield return null;
            if (character != p.Gate.CharacterId) throw new CommandException(ErrorCodes.Conflict, "Character changed during outfit selection.");
            RequireSlot(cc, action == "copy" ? source : slot);
            Row result = new Row { { "coordinate", slot }, { "name", CoordSel.OutfitNames[slot] } };
            if (action == "save" && path == null) Assign(cc);
            else if (action == "save")
            {
                CameraControl_Ver2 cam = CameraRig.Get();
                BaseCameraControl_Ver2.CameraData data = cam.GetCameraData();
                List<Renderer> hidden = CameraRig.HideHelpers(cc);
                try
                {
                    CameraRig.Own(cam);
                    CameraRig.Place(cam, cc, CameraRig.ParseView("front:full"));
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    byte[] png = cb.customCtrl.customCap.CapCoordinateCard(true, cb.saveFrameAssist, cam.thisCmaera);
                    if (png == null) throw new CommandException(ErrorCodes.Failed, "Coordinate thumbnail failed.");
                    RequireSlot(cc, slot);
                    Assign(cc);
                    Write(cc.chaFile.coordinate[slot], path, png);
                    result["saved"] = path;
                }
                finally { CameraRig.Restore(hidden); cam.SetCameraData(data); }
            }
            else if (action == "load" || action == "copy")
            {
                if (!LiveEdits.Equal(expected, cc.nowCoordinate.SaveBytes()))
                    throw new CommandException(ErrorCodes.Conflict, "Outfit changed during selection.");
                if (action == "copy")
                {
                    input = Snapshot(p, cc);
                    result["source"] = source;
                    Select(p, cb, slot);
                }
                p.Gate.Invalidate(false);
                Restore(cc, input);
                Assign(cc);
            }
            yield return null;
            yield return new WaitForEndOfFrame();
            RequireSlot(cc, slot);
            result["worn"] = Worn(slot);
            ctx.Result = result;
        }
    }
}
