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
    /// Diagnostic: for each parameter set the low then the high test value, render a tiny character-only image from a fixed view,
    /// measure how much the picture changed against an untouched baseline, restore the value. Tells which rows have a visible effect
    /// on this character. Chunked: it stops starting new rows once 60% of the command timeout is used and returns next_offset.
    /// </summary>
    internal static class ParamSweep
    {
        private const int DefaultLimit = 12;
        private const double NoiseFactor = 3.0, MinDiffPercent = 0.02;

        private sealed class Baseline
        {
            public Color32[] Pixels;
            public double Noise;
        }

        public static IEnumerator Run(CommandContext ctx)
        {
            ParamRegistry reg;
            List<ParamDef> defs;
            try
            {
                reg = ParamCommands.Registry();
                List<string> keys = ParamCommands.Strings(ctx, "keys"), groups = ParamCommands.Strings(ctx, "groups");
                if ((keys == null || keys.Count == 0) && (groups == null || groups.Count == 0))
                    throw new CommandException(ErrorCodes.BadArgs, "param.sweep needs keys and/or groups.", "Example: {\"groups\":[\"face.eye\"],\"size\":96}.");
                defs = reg.Select(keys, groups);
            }
            catch (ParamException e) { throw new CommandException(ErrorCodes.BadArgs, e.Message, e.Hint); }

            int size = ctx.Int("size", 96);
            if (size < 32 || size > 256) throw new CommandException(ErrorCodes.BadArgs, "size must be 32..256.");
            int offset = Math.Max(0, ctx.Int("offset", 0)), limit = Math.Max(1, Math.Min(200, ctx.Int("limit", DefaultLimit)));
            long budgetMs = ctx.TimeoutMs > 0 ? ctx.TimeoutMs * 6L / 10L : 30000L;

            Capture.Options o = Capture.Options.Default();
            o.Width = size;
            o.Height = size * 4 / 3;
            o.Grading = false;

            ChaControl cc = CustomBase.Instance.chaCtrl;
            CameraControl_Ver2 cam = CameraRig.Get();
            BaseCameraControl_Ver2.CameraData savedCamera = cam.GetCameraData();
            ParamApplier ap = new ParamApplier(cc);
            Dictionary<string, Baseline> baselines = new Dictionary<string, Baseline>();
            List<object> rows = new List<object>();
            Stopwatch clock = Stopwatch.StartNew();
            int index = offset;
            string placedView = null;

            try
            {
                for (; index < defs.Count && rows.Count < limit; index++)
                {
                    if (ctx.Canceled) throw new CommandException(ErrorCodes.Canceled, "Canceled.");
                    if (rows.Count > 0 && clock.ElapsedMilliseconds > budgetMs) break;
                    string why;
                    if (!MakerGate.CheckReady(out why))
                        throw new CommandException(ErrorCodes.NotReady, "Chara Maker stopped being ready during the sweep: " + why + ".");

                    ParamDef d = defs[index];
                    Dictionary<string, object> row = new Dictionary<string, object> { { "key", d.Key } };
                    rows.Add(row);
                    string view = string.IsNullOrEmpty(d.SweepView) ? "front" : d.SweepView;
                    row["view"] = view;

                    object lo, hi;
                    string err = TestValues(cc, d, out lo, out hi);
                    if (err != null) { row["error"] = err; continue; }

                    CameraRig.Own(cam);
                    if (placedView != view)
                    {
                        CameraRig.Place(cam, cc, CameraRig.ParseView(view));
                        placedView = view;
                    }
                    if (!baselines.ContainsKey(view))
                    {
                        yield return null;
                        yield return null;
                        yield return new WaitForEndOfFrame();
                        Baseline b = new Baseline();
                        Texture2D t1 = Render(cam, o, out err);
                        yield return null;
                        yield return new WaitForEndOfFrame();
                        Texture2D t2 = err == null ? Render(cam, o, out err) : null;
                        if (err == null)
                        {
                            b.Pixels = t1.GetPixels32();
                            b.Noise = Diff(b.Pixels, t2.GetPixels32());
                        }
                        Destroy(t1); Destroy(t2);
                        baselines[view] = b;
                    }
                    Baseline baseline = baselines[view];
                    if (baseline.Pixels == null) { row["error"] = "baseline render failed"; continue; }

                    List<ParamDef> restoreDefs = ParamValues.RestoreSet(reg, new List<ParamDef> { d });
                    Dictionary<string, object> before = ap.Snapshot(restoreDefs);
                    double[] diffs = new double[2];
                    try
                    {
                        object[] values = { lo, hi };
                        for (int k = 0; k < 2 && err == null; k++)
                        {
                            err = Set(ap, d, values[k]);
                            if (err != null) break;
                            yield return null;
                            yield return null;
                            yield return new WaitForEndOfFrame();
                            Texture2D t = Render(cam, o, out err);
                            if (t != null)
                            {
                                diffs[k] = Diff(baseline.Pixels, t.GetPixels32());
                                Destroy(t);
                            }
                        }
                    }
                    finally
                    {
                        ap.Apply(ParamValues.PlanFromSnapshot(restoreDefs, before), new List<PlanItem>());
                    }
                    row["diff_low"] = Math.Round(diffs[0], 3);
                    row["diff_high"] = Math.Round(diffs[1], 3);
                    row["visible"] = Math.Max(diffs[0], diffs[1]) > baseline.Noise * NoiseFactor + MinDiffPercent;
                    if (err != null) row["error"] = err;
                }
            }
            finally
            {
                cam.SetCameraData(savedCamera);
                MakerUi.Refresh(cc, false);
            }

            Dictionary<string, object> noise = new Dictionary<string, object>();
            foreach (KeyValuePair<string, Baseline> kv in baselines) noise[kv.Key] = Math.Round(kv.Value.Noise, 4);
            Dictionary<string, object> res = new Dictionary<string, object>
            {
                { "rows", rows },
                { "total", defs.Count },
                { "size", size },
                { "noise_by_view", noise },
                { "note", "diff_* = mean absolute pixel change in percent against an untouched render; visible = above 3x render noise + 0.02. Rows whose pattern id is 0 (paint, tattoo, mole colours) show no change by design." }
            };
            if (index < defs.Count) res["next_offset"] = index;
            ctx.Result = res;
        }

        private static string TestValues(ChaControl cc, ParamDef d, out object lo, out object hi)
        {
            lo = hi = null;
            switch (d.Type)
            {
                case ParamType.Float: lo = d.Min; hi = d.Max; return null;
                case ParamType.Int: lo = (long)d.Min; hi = (long)d.Max; return null;
                case ParamType.Bool: lo = false; hi = true; return null;
                case ParamType.Enum: lo = d.Enum[0].Value; hi = d.Enum[d.Enum.Count - 1].Value; return null;
                case ParamType.Color:
                    lo = new[] { 0f, 0f, 0f, 1f };
                    hi = new[] { 1f, 1f, 1f, 1f };
                    return null;
                default:
                    List<int> ids = new List<int>(cc.lstCtrl.GetCategoryInfo((ChaListDefine.CategoryNo)d.Category).Keys);
                    if (ids.Count < 2) return "list category " + d.Category + " has fewer than 2 ids";
                    ids.Sort();
                    lo = (long)ids[0];
                    hi = (long)ids[ids.Count - 1];
                    return null;
            }
        }

        private static string Set(ParamApplier ap, ParamDef d, object value)
        {
            try
            {
                ap.Apply(new List<PlanItem> { new PlanItem { Def = d, Value = value } }, new List<PlanItem>());
                return null;
            }
            catch (Exception e)
            {
                return e.GetType().Name + ": " + e.Message;
            }
        }

        private static Texture2D Render(CameraControl_Ver2 cam, Capture.Options o, out string err)
        {
            try
            {
                List<object> disabled;
                err = null;
                return Capture.RenderTile(cam.thisCmaera, o, out disabled);
            }
            catch (Exception e)
            {
                err = "render failed: " + e.Message;
                return null;
            }
        }

        private static void Destroy(Texture2D t)
        {
            if (t != null) UnityEngine.Object.Destroy(t);
        }

        private static double Diff(Color32[] a, Color32[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            if (n == 0) return 0;
            long sum = 0;
            for (int i = 0; i < n; i++)
                sum += Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
            return sum * 100.0 / (3.0 * 255.0 * n);
        }
    }
}
