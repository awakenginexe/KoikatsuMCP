using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;
using ChaCustom;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Read-only runtime diagnostics: cameras, lights, layers and config.</summary>
    internal static class Probes
    {
        private delegate object Probe();

        private static object Safe(Probe f)
        {
            try { return f(); }
            catch (Exception e) { return "<error: " + e.GetType().Name + ": " + e.Message + ">"; }
        }

        private static string PathOf(Transform t)
        {
            string s = t.name;
            int guard = 0;
            while (t.parent != null && guard++ < 24) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }

        private static object Col(Color c) { return new object[] { Math.Round(c.r, 3), Math.Round(c.g, 3), Math.Round(c.b, 3), Math.Round(c.a, 3) }; }

        public static object Scene(Plugin p)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["status"] = Safe(delegate { return MakerCommands.Status(p); });
            d["app"] = Safe(delegate
            {
                return new Dictionary<string, object>
                {
                    { "runInBackground", Application.runInBackground },
                    { "targetFrameRate", Application.targetFrameRate },
                    { "screen", new object[] { Screen.width, Screen.height, Screen.fullScreen } },
                    { "antiAliasing", QualitySettings.antiAliasing },
                    { "qualityLevel", QualitySettings.GetQualityLevel() },
                    { "colorSpace", QualitySettings.activeColorSpace.ToString() },
                    { "frame", Time.frameCount },
                    { "timeScale", Time.timeScale },
                };
            });
            d["sceneNames"] = Safe(delegate
            {
                List<object> l = new List<object>();
                if (GameScenes.Scene != null && GameScenes.Scene.NowSceneNames != null)
                    foreach (string s in GameScenes.Scene.NowSceneNames) l.Add(s);
                return l;
            });
            d["cameras"] = Safe(Cameras);
            d["makerCamera"] = Safe(delegate { return CameraRig.Describe(CameraRig.Get()); });
            d["lights"] = Safe(Lights);
            d["canvases"] = Safe(Canvases);
            d["chara"] = Safe(Chara);
            d["customRender"] = Safe(delegate
            {
                CustomRender cr = UnityEngine.Object.FindObjectOfType<CustomRender>();
                if (cr == null) return null;
                return new Dictionary<string, object> { { "path", PathOf(cr.transform) }, { "update", cr.update }, { "enabled", cr.enabled } };
            });
            d["config"] = Safe(delegate { return ObjectDump.Dump(Manager.Config.EtcData, 1); });
            d["sliderUnlocker"] = Safe(SliderUnlocker);
            return d;
        }

        private static object Cameras()
        {
            List<object> list = new List<object>();
            Camera[] cams = UnityEngine.Object.FindObjectsOfType<Camera>();
            foreach (Camera c in cams)
            {
                List<object> comps = new List<object>();
                foreach (Behaviour b in c.GetComponents<Behaviour>())
                    if (b != null && !(b is Camera)) comps.Add(b.GetType().Name + (b.enabled ? "" : " (off)"));
                list.Add(new Dictionary<string, object>
                {
                    { "path", PathOf(c.transform) },
                    { "enabled", c.enabled },
                    { "tag", c.tag },
                    { "depth", c.depth },
                    { "clearFlags", c.clearFlags.ToString() },
                    { "cullingMask", c.cullingMask },
                    { "rect", new object[] { c.rect.x, c.rect.y, c.rect.width, c.rect.height } },
                    { "fov", c.fieldOfView },
                    { "orthographic", c.orthographic },
                    { "allowHDR", c.allowHDR },
                    { "renderingPath", c.renderingPath.ToString() },
                    { "targetTexture", c.targetTexture != null ? c.targetTexture.name : null },
                    { "components", comps },
                });
            }
            return list;
        }

        private static object Lights()
        {
            List<object> list = new List<object>();
            foreach (Light l in UnityEngine.Object.FindObjectsOfType<Light>())
                list.Add(new Dictionary<string, object>
                {
                    { "path", PathOf(l.transform) },
                    { "enabled", l.enabled },
                    { "type", l.type.ToString() },
                    { "euler", CameraRig.Vec(l.transform.eulerAngles) },
                    { "intensity", l.intensity },
                    { "color", Col(l.color) },
                    { "shadows", l.shadows.ToString() },
                    { "cullingMask", l.cullingMask },
                });
            return list;
        }

        private static object Canvases()
        {
            List<object> list = new List<object>();
            Canvas[] all = UnityEngine.Object.FindObjectsOfType<Canvas>();
            for (int i = 0; i < all.Length && i < 80; i++)
            {
                Canvas c = all[i];
                list.Add(new Dictionary<string, object>
                {
                    { "path", PathOf(c.transform) },
                    { "mode", c.renderMode.ToString() },
                    { "camera", c.worldCamera != null ? c.worldCamera.name : null },
                    { "active", c.gameObject.activeInHierarchy },
                    { "order", c.sortingOrder },
                });
            }
            if (all.Length > 80) list.Add("<" + (all.Length - 80) + " more canvases>");
            return list;
        }

        private static object Chara()
        {
            CustomBase cb = CustomBase.Instance;
            if (cb == null || cb.chaCtrl == null) return null;
            ChaControl cc = cb.chaCtrl;
            Bounds b = CameraRig.CharaBounds(cc);
            Manager.Character mc = Singleton<Manager.Character>.Instance;
            Dictionary<string, object> d = new Dictionary<string, object>
            {
                { "sex", cc.sex },
                { "loadEnd", cc.loadEnd },
                { "hiPoly", cc.hiPoly },
                { "rootPath", PathOf(cc.objTop.transform) },
                { "rootLayer", cc.objTop.layer },
                { "rootForward", CameraRig.Vec(cc.objTop.transform.forward) },
                { "rootPosition", CameraRig.Vec(cc.objTop.transform.position) },
                { "bodyLayer", cc.rendBody != null ? (object)cc.rendBody.gameObject.layer : null },
                { "faceLayer", cc.rendFace != null ? (object)cc.rendFace.gameObject.layer : null },
                { "boundsCenter", CameraRig.Vec(b.center) },
                { "boundsSize", CameraRig.Vec(b.size) },
                { "entryCharacters", mc != null && mc.listEntryChara != null ? (object)mc.listEntryChara.Count : null },
                { "coordinateType", cc.fileStatus.coordinateType },
                { "makeupOverride", cc.nowCoordinate != null ? (object)cc.nowCoordinate.enableMakeup : null },
            };
            return d;
        }

        private static object SliderUnlocker()
        {
            BepInEx.PluginInfo info;
            if (!Chainloader.PluginInfos.TryGetValue("com.bepis.bepinex.sliderunlocker", out info)) return "not installed";
            Dictionary<string, object> d = new Dictionary<string, object>();
            foreach (BepInEx.Configuration.ConfigDefinition key in info.Instance.Config.Keys)
                d[key.Section + "/" + key.Key] = Convert.ToString(info.Instance.Config[key].BoxedValue);
            return d;
        }
    }
}
