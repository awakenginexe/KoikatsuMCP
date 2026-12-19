using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using ChaCustom;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// Calibration diagnostic (probe.shape_motion): for each native face/body shape slider, set the given values, wait for the bones to move,
    /// bake the skin mesh and compare. Reports what moved, how far, which way (in the character's own axes) and which bones the game rewrote,
    /// so slider descriptions come from measurements, not guesses. Restores every value it touches. Chunked like param.sweep.
    /// Axes: x/y/z of the character root (y up, z = the direction the character faces, x = the character's right as Unity defines it); all lengths in cm.
    /// </summary>
    internal static class ShapeProbe
    {
        private sealed class Pose
        {
            public Vector3[] Mesh;
            public Vector3[] World, LocalPos, LocalScale, LocalEuler;
        }

        private static readonly string[] DefaultLandmarks =
        {
            "cf_j_head", "cf_J_FaceBase", "cf_J_Eye01_s_L", "cf_J_Eye01_s_R", "cf_J_Mayu_L", "cf_J_Mayu_R", "cf_J_Nose_tip",
            "cf_J_Mouth_L", "cf_J_Mouth_R", "cf_J_Chin_Base", "cf_J_ChinTip_Base", "cf_J_EarBase_ry_L", "cf_J_EarBase_ry_R",
            "cf_j_hips", "cf_j_spine03", "cf_j_shoulder_L", "cf_j_shoulder_R", "cf_j_arm00_L", "cf_j_thigh00_L", "cf_j_leg01_L", "cf_j_foot_L", "cf_j_waist02"
        };

        private static Vector3 To(Transform top, Transform t, Vector3 v) { return top.InverseTransformPoint(t.TransformPoint(v)); }

        private static object C(Vector3 v) { return new object[] { Math.Round(v.x * 100f, 2), Math.Round(v.y * 100f, 2), Math.Round(v.z * 100f, 2) }; }

        private static Pose Capture(Transform top, Transform[] bones, SkinnedMeshRenderer smr)
        {
            Pose p = new Pose();
            Mesh m = new Mesh();
            try
            {
                smr.BakeMesh(m);
                Vector3[] v = m.vertices;
                p.Mesh = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) p.Mesh[i] = To(top, smr.transform, v[i]);
            }
            finally { UnityEngine.Object.Destroy(m); }
            int n = bones.Length;
            p.World = new Vector3[n]; p.LocalPos = new Vector3[n]; p.LocalScale = new Vector3[n]; p.LocalEuler = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                p.World[i] = top.InverseTransformPoint(bones[i].position);
                p.LocalPos[i] = bones[i].localPosition;
                p.LocalScale[i] = bones[i].localScale;
                p.LocalEuler[i] = bones[i].localEulerAngles;
            }
            return p;
        }

        private static float Ang(float a, float b)
        {
            float d = Mathf.Abs(a - b) % 360f;
            return d > 180f ? 360f - d : d;
        }

        public static IEnumerator Run(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            string scope = ctx.Str("scope", "face");
            bool face = scope == "face";
            if (!face && scope != "body") throw new CommandException(ErrorCodes.BadArgs, "scope must be \"face\" or \"body\".");
            float[] arr = face ? cc.fileFace.shapeValueFace : cc.fileBody.shapeValueBody;
            List<object> rawValues = ctx.List("values");
            List<float> values = new List<float>();
            if (rawValues == null || rawValues.Count == 0) values.AddRange(new[] { 0f, 0.5f, 1f });
            else foreach (object o in rawValues) values.Add((float)CommandContext.ToDouble("values", o));
            if (values.Count < 2 || values.Count > 6) throw new CommandException(ErrorCodes.BadArgs, "values needs 2..6 numbers.");

            List<int> indices = new List<int>();
            List<object> rawIdx = ctx.List("indices");
            if (rawIdx == null || rawIdx.Count == 0) for (int i = 0; i < arr.Length; i++) indices.Add(i);
            else foreach (object o in rawIdx) indices.Add(CommandContext.ToInt("indices", o));
            foreach (int i in indices) if (i < 0 || i >= arr.Length) throw new CommandException(ErrorCodes.BadArgs, "index " + i + " is out of range 0.." + (arr.Length - 1) + ".");

            int offset = Math.Max(0, ctx.Int("offset", 0)), limit = Math.Max(1, Math.Min(100, ctx.Int("limit", 8)));
            long budgetMs = ctx.TimeoutMs > 0 ? ctx.TimeoutMs * 6L / 10L : 40000L;
            int frames = Math.Max(2, Math.Min(10, ctx.Int("frames", 3)));

            Transform top = cc.objTop.transform;
            SkinnedMeshRenderer smr = (face ? cc.rendFace : cc.rendBody) as SkinnedMeshRenderer;
            if (smr == null) throw new CommandException(ErrorCodes.NotReady, "The " + scope + " skin renderer is not available.");
            List<Transform> boneList = new List<Transform>();
            foreach (Transform t in cc.objTop.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("cf_", StringComparison.Ordinal)) boneList.Add(t);
            Transform[] bones = boneList.ToArray();

            Dictionary<string, object> res = new Dictionary<string, object>();
            List<object> rows = new List<object>();
            res["scope"] = scope;
            res["values"] = values;
            res["rows"] = rows;
            res["unit"] = "cm; axes of the character root (y up, z = facing direction)";

            Stopwatch clock = Stopwatch.StartNew();
            ParamRegistry reg = ParamCommands.Registry();
            int next = offset;

            // untouched twice: how much the idle animation / physics move the mesh on their own
            for (int f = 0; f < frames; f++) yield return null;
            yield return new WaitForEndOfFrame();
            Pose n0 = Capture(top, bones, smr);
            for (int f = 0; f < frames; f++) yield return null;
            yield return new WaitForEndOfFrame();
            Pose n1 = Capture(top, bones, smr);
            double noiseMax = 0;
            for (int i = 0; i < n0.Mesh.Length; i++) noiseMax = Math.Max(noiseMax, (n1.Mesh[i] - n0.Mesh[i]).magnitude);
            res["noise_max_mm"] = Math.Round(noiseMax * 1000.0, 3);
            Dictionary<string, object> lm = new Dictionary<string, object>();
            foreach (string name in DefaultLandmarks)
                for (int b = 0; b < bones.Length; b++)
                    if (bones[b].name == name) { lm[name] = C(n1.World[b]); break; }
            res["landmarks_cm"] = lm;
            res["vertices"] = n0.Mesh.Length;

            for (; next < indices.Count && rows.Count < limit; next++)
            {
                if (ctx.Canceled) throw new CommandException(ErrorCodes.Canceled, "Canceled.");
                if (rows.Count > 0 && clock.ElapsedMilliseconds > budgetMs) break;
                string why;
                if (!MakerGate.CheckReady(out why)) throw new CommandException(ErrorCodes.NotReady, "Chara Maker stopped being ready: " + why + ".");

                int idx = indices[next];
                float original = face ? cc.GetShapeFaceValue(idx) : cc.GetShapeBodyValue(idx);
                Dictionary<string, object> row = new Dictionary<string, object> { { "index", idx } };
                foreach (ParamDef d in reg.Params)
                    if (d.Kind == (face ? TargetKind.ShapeFace : TargetKind.ShapeBody) && d.ShapeIndex == idx) { row["key"] = d.Key; break; }
                rows.Add(row);

                List<Pose> poses = new List<Pose>();
                try
                {
                    foreach (float v in values)
                    {
                        if (face) cc.SetShapeFaceValue(idx, v); else cc.SetShapeBodyValue(idx, v);
                        for (int f = 0; f < frames; f++) yield return null;
                        yield return new WaitForEndOfFrame();
                        poses.Add(Capture(top, bones, smr));
                    }
                }
                finally
                {
                    if (face) cc.SetShapeFaceValue(idx, original); else cc.SetShapeBodyValue(idx, original);
                }
                for (int f = 0; f < frames; f++) yield return null;

                Summarise(row, poses, values, bones, noiseMax, !face);
                row["restored"] = Math.Round(face ? cc.GetShapeFaceValue(idx) : cc.GetShapeBodyValue(idx), 4) == Math.Round(original, 4);
            }
            if (next < indices.Count) res["next_offset"] = next;
            res["total"] = indices.Count;
            MakerUi.Refresh(cc, false);
            ctx.Result = res;
        }

        private static void Summarise(Dictionary<string, object> row, List<Pose> poses, List<float> values, Transform[] bones, double noise, bool body)
        {
            Pose a = poses[0], z = poses[poses.Count - 1];
            int n = a.Mesh.Length;
            float[] len = new float[n];
            float max = 0f;
            for (int i = 0; i < n; i++) { len[i] = (z.Mesh[i] - a.Mesh[i]).magnitude; if (len[i] > max) max = len[i]; }
            row["max_mm"] = Math.Round(max * 1000f, 2);
            row["above_noise"] = max * 1000.0 > noise * 1000.0 * 3.0 + 0.3;

            if (max > 0f)
            {
                float thr = Mathf.Max(0.0005f, 0.2f * max);
                int moved = 0;
                Vector3 centroid = Vector3.zero, meanD = Vector3.zero;
                float wsum = 0f, posSum = 0f, negSum = 0f;
                int posN = 0, negN = 0;
                Vector3 lo0 = Vector3.one * 1e9f, hi0 = Vector3.one * -1e9f, lo1 = lo0, hi1 = hi0;
                for (int i = 0; i < n; i++)
                {
                    if (len[i] < thr) continue;
                    moved++;
                    Vector3 d = z.Mesh[i] - a.Mesh[i];
                    centroid += a.Mesh[i] * len[i]; wsum += len[i];
                    meanD += d;
                    if (a.Mesh[i].x >= 0f) { posSum += d.x; posN++; } else { negSum += d.x; negN++; }
                    lo0 = Vector3.Min(lo0, a.Mesh[i]); hi0 = Vector3.Max(hi0, a.Mesh[i]);
                    lo1 = Vector3.Min(lo1, z.Mesh[i]); hi1 = Vector3.Max(hi1, z.Mesh[i]);
                }
                if (moved > 0)
                {
                    row["moved_vertices"] = moved;
                    row["centroid_cm"] = C(centroid / wsum);
                    row["mean_move_cm"] = C(meanD / moved);
                    row["side_dx_mm"] = new object[] { posN > 0 ? Math.Round(posSum / posN * 1000f, 2) : 0.0, negN > 0 ? Math.Round(negSum / negN * 1000f, 2) : 0.0 };
                    row["extent_change_cm"] = C((hi1 - lo1) - (hi0 - lo0));
                    row["region_cm"] = new object[] { C(lo0), C(hi0) };
                    // per consecutive pair: mean displacement of the moved vertices (shows range, non-linearity and clamping)
                    List<object> pairs = new List<object>();
                    for (int k = 1; k < poses.Count; k++)
                    {
                        double sum = 0; int cnt = 0;
                        for (int i = 0; i < n; i++)
                        {
                            if (len[i] < thr) continue;
                            sum += (poses[k].Mesh[i] - poses[k - 1].Mesh[i]).magnitude; cnt++;
                        }
                        pairs.Add(Math.Round(sum / Math.Max(1, cnt) * 1000.0, 2));
                    }
                    row["pair_mean_mm"] = pairs;
                }
            }
            if (body)
            {
                List<object> heights = new List<object>();
                foreach (Pose p in poses)
                {
                    float lo = 1e9f, hi = -1e9f;
                    foreach (Vector3 v in p.Mesh) { if (v.y < lo) lo = v.y; if (v.y > hi) hi = v.y; }
                    heights.Add(Math.Round((hi - lo) * 100f, 2));
                }
                row["body_mesh_height_cm"] = heights;
            }

            // bones the game rewrote locally (position, rotation or scale), strongest first
            List<KeyValuePair<float, object>> driven = new List<KeyValuePair<float, object>>();
            List<KeyValuePair<float, object>> movedBones = new List<KeyValuePair<float, object>>();
            for (int b = 0; b < bones.Length; b++)
            {
                string bn = bones[b].name;
                if (bn.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0 || bn.StartsWith("cf_t_", StringComparison.Ordinal)
                    || bn.StartsWith("cf_s_elbo", StringComparison.Ordinal) || bn.StartsWith("cf_hit", StringComparison.Ordinal)) continue; // follow-ups of other bones, not the slider's own bones
                Vector3 wm = z.World[b] - a.World[b];
                if (wm.magnitude > 0.0005f)
                    movedBones.Add(new KeyValuePair<float, object>(wm.magnitude, new object[] { bn, C(wm), C(a.World[b]) }));
                float dp = (z.LocalPos[b] - a.LocalPos[b]).magnitude;
                float dr = Mathf.Max(Ang(z.LocalEuler[b].x, a.LocalEuler[b].x), Mathf.Max(Ang(z.LocalEuler[b].y, a.LocalEuler[b].y), Ang(z.LocalEuler[b].z, a.LocalEuler[b].z)));
                float ds = (z.LocalScale[b] - a.LocalScale[b]).magnitude;
                if (dp < 0.0001f && dr < 0.05f && ds < 0.001f) continue;
                Dictionary<string, object> r = new Dictionary<string, object>
                {
                    { "bone", bones[b].name },
                    { "world_move_cm", C(z.World[b] - a.World[b]) },
                    { "local_pos_cm", C(z.LocalPos[b] - a.LocalPos[b]) },
                    { "local_rot_deg", new object[] { Math.Round(z.LocalEuler[b].x - a.LocalEuler[b].x, 1), Math.Round(z.LocalEuler[b].y - a.LocalEuler[b].y, 1), Math.Round(z.LocalEuler[b].z - a.LocalEuler[b].z, 1) } },
                    { "local_scale", new object[] { Math.Round(a.LocalScale[b].x, 3), Math.Round(z.LocalScale[b].x, 3), Math.Round(a.LocalScale[b].y, 3), Math.Round(z.LocalScale[b].y, 3), Math.Round(a.LocalScale[b].z, 3), Math.Round(z.LocalScale[b].z, 3) } }
                };
                driven.Add(new KeyValuePair<float, object>(dp * 100f + dr * 0.1f + ds, r));
            }
            movedBones.Sort(delegate (KeyValuePair<float, object> p, KeyValuePair<float, object> q) { return q.Key.CompareTo(p.Key); });
            List<object> topMoved = new List<object>();
            for (int i = 0; i < movedBones.Count && i < 12; i++) topMoved.Add(movedBones[i].Value);
            row["moved_bones_cm"] = topMoved;
            driven.Sort(delegate (KeyValuePair<float, object> p, KeyValuePair<float, object> q) { return q.Key.CompareTo(p.Key); });
            List<object> top = new List<object>();
            for (int i = 0; i < driven.Count && i < 8; i++) top.Add(driven[i].Value);
            row["driven_bones"] = top;
            row["driven_count"] = driven.Count;
        }
    }
}
