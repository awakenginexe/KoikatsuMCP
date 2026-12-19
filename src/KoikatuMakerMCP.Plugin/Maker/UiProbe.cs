using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ChaCustom;
using KoikatuMakerMCP.Core;
using UnityEngine;
using UnityEngine.UI;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// probe.ui: checks the Maker's own sliders against the character data. {refresh?:bool, desync?:{part,index,value}, touch?:{part:"face"|"body", index:int, value:number}, abmx?:bool, frames?:int}
    /// 1. counts native shape sliders whose on-screen value differs from the card value (stale widgets),
    /// 2. with refresh=true runs the same refresh the write commands use and checks that no registry value changed (a refresh must not write anything back),
    /// 3. with touch moves one real slider from code, which fires the same onValueChanged a drag fires, and reports every registry value that changed.
    /// </summary>
    internal static class UiProbe
    {
        private sealed class ShapeUi
        {
            public bool Face;
            public Slider[] Sliders;
            public int[] Index;
            public bool Active;
        }

        private static ShapeUi Make(bool face, object cvs)
        {
            Type t = cvs.GetType();
            BindingFlags f = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            FieldInfo fs = t.GetField("sliders", f), fi = t.GetField("arrIndex", f);
            if (fs == null || fi == null) return null;
            return new ShapeUi { Face = face, Sliders = (Slider[])fs.GetValue(cvs), Index = (int[])fi.GetValue(cvs), Active = ((Component)cvs).gameObject.activeInHierarchy };
        }

        private static List<ShapeUi> Collect()
        {
            List<ShapeUi> l = new List<ShapeUi>();
            foreach (CvsFaceShapeAll c in Resources.FindObjectsOfTypeAll<CvsFaceShapeAll>()) { ShapeUi u = Make(true, c); if (u != null) l.Add(u); }
            foreach (CvsBodyShapeAll c in Resources.FindObjectsOfTypeAll<CvsBodyShapeAll>()) { ShapeUi u = Make(false, c); if (u != null) l.Add(u); }
            return l;
        }

        private static Dictionary<string, object> Stale(ChaControl cc, List<ShapeUi> uis)
        {
            int total = 0, stale = 0;
            List<object> first = new List<object>();
            foreach (ShapeUi u in uis)
                for (int i = 0; i < u.Sliders.Length; i++)
                {
                    if (u.Sliders[i] == null) continue;
                    total++;
                    float file = u.Face ? cc.GetShapeFaceValue(u.Index[i]) : cc.GetShapeBodyValue(u.Index[i]);
                    float ui = u.Sliders[i].value;
                    if (Mathf.Abs(file - ui) <= 0.002f) continue;
                    stale++;
                    if (first.Count < 6)
                        first.Add(new Dictionary<string, object> { { "part", u.Face ? "face" : "body" }, { "index", u.Index[i] }, { "slider", Math.Round(ui, 4) }, { "card", Math.Round(file, 4) } });
                }
            return new Dictionary<string, object> { { "sliders", total }, { "stale", stale }, { "examples", first } };
        }

        private static List<object> Diff(ParamRegistry reg, Dictionary<string, object> a, Dictionary<string, object> b)
        {
            List<object> changed = new List<object>();
            foreach (ParamDef d in reg.Params)
            {
                if (ParamValues.Same(d, a[d.Key], b[d.Key])) continue;
                changed.Add(new Dictionary<string, object> { { "key", d.Key }, { "was", ParamValues.ToJson(d, a[d.Key]) }, { "now", ParamValues.ToJson(d, b[d.Key]) } });
            }
            return changed;
        }

        public static IEnumerator Run(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            ParamRegistry reg = ParamCommands.Registry();
            ParamApplier ap = new ParamApplier(cc);
            List<ParamDef> all = new List<ParamDef>(reg.Params);
            int frames = Math.Max(2, Math.Min(20, ctx.Int("frames", 6)));
            Dictionary<string, object> res = new Dictionary<string, object>();

            List<ShapeUi> uis = Collect();
            res["shape_panels"] = uis.Count;
            Dictionary<string, object> start = ap.Snapshot(all);
            res["before_refresh"] = Stale(cc, uis);

            Dictionary<string, object> desync = ctx.Obj("desync");
            if (desync != null)
            {
                // writes the card value without refreshing the widgets, like an external tool that forgot to: proves the stale detector works
                bool dface = Convert.ToString(desync["part"]) == "face";
                int di = CommandContext.ToInt("desync.index", desync["index"]);
                float dv = (float)CommandContext.ToDouble("desync.value", desync["value"]);
                if (dface) cc.SetShapeFaceValue(di, dv); else cc.SetShapeBodyValue(di, dv);
                start = ap.Snapshot(all);
                res["after_desync"] = Stale(cc, uis);
            }

            if (ctx.Bool("refresh"))
            {
                MakerUi.Refresh(cc, true);
                for (int f = 0; f < frames; f++) yield return null;
                res["after_refresh"] = Stale(cc, uis);
                res["registry_changed_by_refresh"] = Diff(reg, start, ap.Snapshot(all));
            }

            Dictionary<string, object> touch = ctx.Obj("touch");
            if (touch != null)
            {
                string part = Convert.ToString(touch.ContainsKey("part") ? touch["part"] : null);
                int index = CommandContext.ToInt("touch.index", touch["index"]);
                float value = (float)CommandContext.ToDouble("touch.value", touch["value"]);
                bool face = part == "face";
                Slider target = null;
                foreach (ShapeUi u in uis)
                {
                    if (u.Face != face) continue;
                    for (int i = 0; i < u.Sliders.Length; i++) if (u.Sliders[i] != null && u.Index[i] == index) target = u.Sliders[i];
                }
                if (target == null) throw new CommandException(ErrorCodes.NotFound, "No native slider for " + part + " shape index " + index + ".");
                Dictionary<string, object> pre = ap.Snapshot(all);
                target.value = value; // same path as a mouse drag: onValueChanged -> SetShape*Value
                for (int f = 0; f < frames; f++) yield return null;
                float now = face ? cc.GetShapeFaceValue(index) : cc.GetShapeBodyValue(index);
                res["touch"] = new Dictionary<string, object>
                {
                    { "slider_value", Math.Round(target.value, 4) }, { "card_value", Math.Round(now, 4) },
                    { "registry_changed", Diff(reg, pre, ap.Snapshot(all)) }
                };
            }
            Dictionary<string, object> at = ctx.Obj("abmx_touch");
            if (at != null)
            {
                if (!Bones.BonesModule.AbmxInstalled) throw new CommandException(ErrorCodes.Unsupported, "ABMX is not installed.");
                res["abmx_touch"] = AbmxTouch(Convert.ToString(at["bone"]), (float)CommandContext.ToDouble("abmx_touch.value", at["value"])) ?? "ok";
                for (int f = 0; f < frames; f++) yield return null;
            }
            if (ctx.Bool("abmx") && Bones.BonesModule.AbmxInstalled) res["abmx_panels"] = AbmxPanels(cc);
            ctx.Result = res;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string AbmxTouch(string bone, float value)
        {
            try { return Bones.AbmxOps.TouchSlider(bone, value); }
            catch (Exception e) { return "failed: " + e.GetType().Name + ": " + e.Message; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static object AbmxPanels(ChaControl cc)
        {
            try { return Bones.AbmxOps.UiCheck(cc); }
            catch (Exception e) { return "unavailable: " + e.GetType().Name + ": " + e.Message; }
        }
    }
}
