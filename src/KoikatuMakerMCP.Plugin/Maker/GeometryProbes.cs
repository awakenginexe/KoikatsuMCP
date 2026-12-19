using System;
using System.Collections.Generic;
using ChaCustom;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Read-only geometry diagnostics used to calibrate camera framing (bones, baked mesh bounds, scene renderers).</summary>
    internal static class GeometryProbes
    {
        private static object[] V(Vector3 v) { return new object[] { Math.Round(v.x, 4), Math.Round(v.y, 4), Math.Round(v.z, 4) }; }

        private static string PathOf(Transform t, Transform stop)
        {
            string s = t.name;
            int guard = 0;
            while (t.parent != null && t.parent != stop && guard++ < 30) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }

        /// <summary>probe.bones {filter?, limit?}: transforms under the character root with world positions.</summary>
        public static object Bones(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            string filter = ctx.Str("filter", "");
            string[] words = string.IsNullOrEmpty(filter) ? new string[0] : filter.ToLowerInvariant().Split(',');
            int limit = Math.Max(1, Math.Min(2000, ctx.Int("limit", 400)));
            Transform[] all = cc.objTop.GetComponentsInChildren<Transform>(true);
            List<object> rows = new List<object>();
            int total = 0;
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                if (words.Length > 0)
                {
                    string ln = n.ToLowerInvariant();
                    bool hit = false;
                    for (int k = 0; k < words.Length; k++) if (words[k].Length > 0 && ln.IndexOf(words[k]) >= 0) hit = true;
                    if (!hit) continue;
                }
                total++;
                if (rows.Count >= limit) continue;
                rows.Add(new Dictionary<string, object>
                {
                    { "name", n },
                    { "parent", all[i].parent != null ? all[i].parent.name : null },
                    { "pos", V(all[i].position) },
                    { "lossyScale", V(all[i].lossyScale) },
                    { "active", all[i].gameObject.activeInHierarchy },
                });
            }
            return new Dictionary<string, object> { { "transformsTotal", all.Length }, { "matching", total }, { "rows", rows } };
        }

        private static Dictionary<string, object> RendererInfo(Renderer r)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            if (r == null) return d;
            d["type"] = r.GetType().Name;
            d["path"] = PathOf(r.transform, null);
            d["layer"] = r.gameObject.layer;
            d["enabled"] = r.enabled;
            d["boundsCenter"] = V(r.bounds.center);
            d["boundsSize"] = V(r.bounds.size);
            d["lossyScale"] = V(r.transform.lossyScale);
            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            if (smr != null)
            {
                d["updateWhenOffscreen"] = smr.updateWhenOffscreen;
                d["rootBone"] = smr.rootBone != null ? smr.rootBone.name : null;
                d["localBoundsSize"] = V(smr.localBounds.size);
                try
                {
                    Mesh m = new Mesh();
                    smr.BakeMesh(m);
                    Vector3[] v = m.vertices;
                    d["bakedVertexCount"] = v.Length;
                    d["bakedLocalBoundsCenter"] = V(m.bounds.center);
                    d["bakedLocalBoundsSize"] = V(m.bounds.size);
                    if (v.Length > 0)
                    {
                        Vector3 p0 = smr.transform.TransformPoint(v[0]);
                        Bounds wb = new Bounds(p0, Vector3.zero);
                        Vector3 s = smr.transform.lossyScale;
                        Vector3 p1 = smr.transform.position + smr.transform.rotation * Vector3.Scale(v[0], s);
                        Bounds wb2 = new Bounds(p1, Vector3.zero);
                        for (int i = 1; i < v.Length; i++)
                        {
                            wb.Encapsulate(smr.transform.TransformPoint(v[i]));
                            wb2.Encapsulate(smr.transform.position + smr.transform.rotation * Vector3.Scale(v[i], s));
                        }
                        d["bakedWorldTransformPoint"] = new Dictionary<string, object> { { "center", V(wb.center) }, { "size", V(wb.size) } };
                        d["bakedWorldScaled"] = new Dictionary<string, object> { { "center", V(wb2.center) }, { "size", V(wb2.size) } };
                    }
                    UnityEngine.Object.Destroy(m);
                }
                catch (Exception e) { d["bakeError"] = e.GetType().Name + ": " + e.Message; }
            }
            return d;
        }

        /// <summary>probe.bounds: renderer bounds versus baked mesh bounds for the face/body, head bone, character renderers by layer, and scene renderers outside the character.</summary>
        public static object Bounds(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["objTop"] = V(cc.objTop.transform.position);
            d["objHeadBone"] = cc.objHeadBone != null ? (object)V(cc.objHeadBone.transform.position) : null;
            d["objHeadBoneName"] = cc.objHeadBone != null ? cc.objHeadBone.name : null;
            d["objHeadBoneScale"] = cc.objHeadBone != null ? (object)V(cc.objHeadBone.transform.lossyScale) : null;
            d["rendFace"] = RendererInfo(cc.rendFace);
            d["rendBody"] = RendererInfo(cc.rendBody);

            Dictionary<int, int> byLayer = new Dictionary<int, int>();
            Renderer[] mine = cc.objTop.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < mine.Length; i++)
            {
                int l = mine[i].gameObject.layer;
                int c; byLayer.TryGetValue(l, out c); byLayer[l] = c + 1;
            }
            Dictionary<string, object> layers = new Dictionary<string, object>();
            foreach (KeyValuePair<int, int> kv in byLayer) layers[kv.Key.ToString()] = kv.Value;
            d["characterRenderersByLayer"] = layers;

            List<object> others = new List<object>();
            Renderer[] world = UnityEngine.Object.FindObjectsOfType<Renderer>();
            for (int i = 0; i < world.Length && others.Count < 80; i++)
            {
                Renderer r = world[i];
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.transform.IsChildOf(cc.objTop.transform)) continue;
                others.Add(new Dictionary<string, object>
                {
                    { "type", r.GetType().Name },
                    { "path", PathOf(r.transform, null) },
                    { "layer", r.gameObject.layer },
                    { "center", V(r.bounds.center) },
                    { "size", V(r.bounds.size) },
                    { "material", r.sharedMaterial != null ? r.sharedMaterial.name : null },
                });
            }
            d["renderersOutsideCharacter"] = others;
            return d;
        }
    }
}
