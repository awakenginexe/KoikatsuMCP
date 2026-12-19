using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ChaCustom;
using ExtensibleSaveFormat;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Load a card into the live Maker character and save it, mimicking what the Maker's own buttons do.</summary>
    internal static class CardIO
    {
        private static readonly byte[] Marker = Encoding.UTF8.GetBytes("【KoiKatuChara】");
        private const long MaxCardBytes = 64L * 1024 * 1024;

        private static bool Contains(byte[] data, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= data.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && data[i + j] == needle[j]) j++;
                if (j == needle.Length) return true;
            }
            return false;
        }

        public static IEnumerator Load(Plugin p, CommandContext ctx)
        {
            string path = p.Sandbox.ResolveRead(ctx.ReqStr("path"), ".png");
            return LoadFile(p, path, delegate(object r) { ctx.Result = r; });
        }

        /// <summary>Load an already sandbox-checked card path into the live Maker character; <paramref name="done"/> receives the result object.</summary>
        internal static IEnumerator LoadFile(Plugin p, string path, Action<object> done)
        {
            FileInfo fi = new FileInfo(path);
            if (fi.Length > MaxCardBytes) throw new CommandException(ErrorCodes.BadArgs, "File is too large to be a character card.");
            if (!Contains(File.ReadAllBytes(path), Marker))
                throw new CommandException(ErrorCodes.BadArgs, "The file is not a Koikatsu character card (marker missing).",
                    "Pass a card PNG saved by Koikatsu, for example one written by card.save.");

            CustomBase cb = CustomBase.Instance;
            ChaControl cc = cb.chaCtrl;

            // Throwaway read first: LoadFileLimited silently ignores bad files and does not check the sex.
            ChaFileControl probe = new ChaFileControl();
            if (!probe.LoadCharaFile(path, 255, true, true))
                throw new CommandException(ErrorCodes.BadArgs, "The card could not be read (corrupt or from an incompatible version).");
            if (probe.parameter.sex != cc.sex)
                throw new CommandException(ErrorCodes.Conflict,
                    "The card is " + (probe.parameter.sex == 1 ? "female" : "male") + " but Chara Maker is open for a " + (cc.sex == 1 ? "female" : "male") + " character.",
                    "Call maker.exit, then maker.enter with the matching sex, then load the card.");

            p.Undo.Clear();
            // Same sequence as the Maker's Load button; KKAPI's postfix on LoadFileLimited reloads the plugin controllers.
            cc.chaFile.LoadFileLimited(path, cc.sex, true, true, true, true, true);
            cc.ChangeCoordinateType(true);
            cc.Reload(false, false, false, false);
            cb.updateCustomUI = true;

            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();

            done(new Dictionary<string, object>
            {
                { "loaded", Path.GetFileName(path) },
                { "bytes", fi.Length },
                { "extendedDataIds", ExtDataIds(cc.chaFile) },
            });
        }

        public static IEnumerator Save(Plugin p, CommandContext ctx)
        {
            bool overwrite = ctx.Bool("overwrite", false);
            string path = p.Sandbox.ResolveWrite(ctx.ReqStr("path"), overwrite, ".png");
            return SaveFile(p, path, delegate(object r) { ctx.Result = r; });
        }

        /// <summary>Save the live Maker character to an already sandbox-checked path (renders the card thumbnails itself).</summary>
        internal static IEnumerator SaveFile(Plugin p, string path, Action<object> done)
        {
            CustomBase cb = CustomBase.Instance;
            ChaControl cc = cb.chaCtrl;
            CameraControl_Ver2 cam = CameraRig.Get();
            CustomCapture cap = cb.customCtrl.customCap;
            BaseCameraControl_Ver2.CameraData saved = cam.GetCameraData();

            byte[] card;
            byte[] face;
            List<Renderer> hidden = CameraRig.HideHelpers(cc);
            try
            {
                CameraRig.Own(cam);
                CameraRig.Place(cam, cc, CameraRig.ParseView("front:full"));
                yield return null;
                yield return new WaitForEndOfFrame();
                card = cap.CapCharaCard(true, cb.saveFrameAssist);

                CameraRig.Place(cam, cc, CameraRig.ParseView("front:head"));
                yield return null;
                yield return new WaitForEndOfFrame();
                face = cap.CapCharaFace(true);
            }
            finally
            {
                CameraRig.Restore(hidden);
                cam.SetCameraData(saved);
            }

            if (card == null || face == null)
                throw new CommandException(ErrorCodes.Failed, "The Maker could not render the card thumbnails.");
            cc.chaFile.pngData = card;
            cc.chaFile.facePngData = face;

            // Always the live ChaFile: KKAPI feeds plugin data (ABMX, overlays...) only into the Maker character's file.
            bool ok = cc.chaFile.SaveCharaFile(path, 255, false);
            FileInfo fi = new FileInfo(path);
            if (!ok || !fi.Exists || fi.Length == 0)
                throw new CommandException(ErrorCodes.Failed, "SaveCharaFile did not produce a card file.");

            // Read it back to report which plugin data blocks really made it into the file.
            ChaFileControl check = new ChaFileControl();
            bool readable = check.LoadCharaFile(path, 255, true, true);

            done(new Dictionary<string, object>
            {
                { "saved", path },
                { "bytes", fi.Length },
                { "readableAfterSave", readable },
                { "extendedDataIds", readable ? ExtDataIds(check) : new List<object>() },
            });
        }

        private static List<object> ExtDataIds(ChaFile file)
        {
            List<object> ids = new List<object>();
            try
            {
                Dictionary<string, PluginData> all = ExtendedSave.GetAllExtendedData(file);
                if (all != null) foreach (KeyValuePair<string, PluginData> kv in all) ids.Add(kv.Key);
            }
            catch (Exception e) { ids.Add("<error: " + e.Message + ">"); }
            return ids;
        }
    }
}
