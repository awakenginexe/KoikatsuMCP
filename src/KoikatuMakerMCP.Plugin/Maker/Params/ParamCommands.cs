using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Bootstrap;
using ChaCustom;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// chara.get / chara.set / chara.reset: every non-asset, non-bone appearance parameter of the live Maker character,
    /// driven by the embedded registry (data/params.json). Validation is all-or-nothing and happens before anything changes.
    /// </summary>
    internal static class ParamCommands
    {
        private const string SliderUnlockerGuid = "com.bepis.bepinex.sliderunlocker";
        private const int MaxKeys = 300;

        private static ParamRegistry registry;

        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("chara.get",
                "Read parameter values of the live character by key and/or group (no args = all). Values only; colours as #RRGGBBAA, ids as list ids (stable ids for zipmod items). Use param_list/params.json for meaning and ranges.",
                "{keys?:[string], groups?:[string]}", true, ctx => Guard(() => Get(ctx)));

            r.Register("chara.set",
                "Set parameters {key:value} atomically: every value is validated first (out of range = error naming the key and valid range, nothing changes). Returns per-key {old,new,clamped?}, warnings, one undo entry. dry_run=true only validates.",
                "{values:{key:value}, dry_run?:bool}", true, ctx => Guard(() => Set(p, ctx)));

            r.Register("chara.reset",
                "Reset parameters to the registry defaults (new-character values) for the given keys and/or groups. Requires keys or groups. One undo entry.",
                "{keys?:[string], groups?:[string]}", true, ctx => Guard(() => Reset(p, ctx)));

            r.Register("param.sweep",
                "Diagnostic: per parameter, render tiny character-only images at the low and high test value and report how much the picture changed {key,view,diff_low,diff_high,visible,error?}. Restores every value. Paged: pass next_offset back as offset.",
                "{keys?:[string], groups?:[string], size?:32..256, limit?:int, offset?:int}", true, ctx => ParamSweep.Run(ctx));
        }

        // ------------------------------------------------------------------ plumbing

        private static object Guard(Func<object> body)
        {
            try { return body(); }
            catch (ParamException e) { throw new CommandException(ErrorCodes.BadArgs, e.Message, e.Hint); }
        }

        private static bool Unlocked()
        {
            return !SimulatedMissing.Has("sliderunlocker") && Chainloader.PluginInfos.ContainsKey(SliderUnlockerGuid);
        }

        internal static ParamRegistry Registry()
        {
            if (registry != null) return registry;
            ParamRegistry reg;
            try
            {
                reg = ParamRegistry.LoadEmbedded(typeof(ParamCommands).Assembly);
                CheckTargets(reg);
            }
            catch (ParamException e)
            {
                throw new CommandException(ErrorCodes.Internal, "Parameter registry is invalid: " + e.Message, "The plugin build and data/params.json are out of sync; rebuild the plugin.");
            }
            registry = reg;
            return reg;
        }

        /// <summary>Every field target must exist on the card classes with a type that fits the row type, or the plugin was built against other game code.</summary>
        private static void CheckTargets(ParamRegistry reg)
        {
            foreach (ParamDef d in reg.Params)
            {
                if (d.Kind != TargetKind.Field) continue;
                Type root = d.Root == 'F' ? typeof(ChaFileFace) : d.Root == 'B' ? typeof(ChaFileBody) : typeof(ChaFileMakeup);
                Type leaf = FieldPath.LeafType(root, d.Path);
                bool ok;
                switch (d.Type)
                {
                    case ParamType.Float: ok = leaf == typeof(float); break;
                    case ParamType.Bool: ok = leaf == typeof(bool); break;
                    case ParamType.Color: ok = leaf == typeof(Color); break;
                    default: ok = leaf == typeof(int) || leaf == typeof(byte); break;
                }
                if (!ok) throw new ParamException(d.Key + ": target " + d.Target + " has type " + leaf.Name + ", which does not fit " + d.TypeName + ".");
            }
        }

        internal static List<string> Strings(CommandContext ctx, string key)
        {
            List<object> raw = ctx.List(key);
            if (raw == null) return null;
            List<string> res = new List<string>();
            foreach (object o in raw)
            {
                string s = o as string;
                if (s == null) throw new CommandException(ErrorCodes.BadArgs, "Argument '" + key + "' must be an array of strings.");
                res.Add(s);
            }
            return res;
        }

        private static long ResolveAsset(ChaControl cc, ParamDef d, object raw)
        {
            int id;
            try { id = AssetIds.Resolve(d.Category, raw); }
            catch (CommandException e) { throw new ParamException(d.Key + ": " + e.Message, e.Hint); }
            if (id == 0 && d.ZeroOk) return 0;
            ChaListDefine.CategoryNo cat = (ChaListDefine.CategoryNo)d.Category;
            if (cc.lstCtrl.GetListInfo(cat, id) != null) return id;

            List<int> ids = new List<int>(cc.lstCtrl.GetCategoryInfo(cat).Keys);
            ids.Sort();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < ids.Count && i < 12; i++) sb.Append(i > 0 ? ", " : "").Append(ids[i]);
            throw new ParamException(d.Key + ": id " + id + " does not exist in list category " + cat + " (" + ids.Count + " ids" + (ids.Count > 0 ? ", first: " + sb : "") + ").",
                "Find valid ids with the asset search tool; zipmod ids change on every game start.");
        }

        // ------------------------------------------------------------------ chara.get

        private static object Get(CommandContext ctx)
        {
            ParamRegistry reg = Registry();
            List<ParamDef> defs = reg.Select(Strings(ctx, "keys"), Strings(ctx, "groups"));
            ParamApplier ap = new ParamApplier(CustomBase.Instance.chaCtrl);

            Dictionary<string, object> values = new Dictionary<string, object>();
            Dictionary<string, object> stable = new Dictionary<string, object>();
            foreach (ParamDef d in defs)
            {
                object v = ap.Read(d);
                values[d.Key] = ParamValues.ToJson(d, v);
                if (d.Type == ParamType.AssetId && (long)v >= 100000000L) stable[d.Key] = AssetIds.Stable(d.Category, (int)(long)v);
            }
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["count"] = values.Count;
            res["values"] = values;
            res["slider_unlocker"] = Unlocked();
            if (stable.Count > 0) res["stable_ids"] = stable;
            return res;
        }

        // ------------------------------------------------------------------ chara.set / chara.reset

        private static object Set(Plugin p, CommandContext ctx)
        {
            ParamRegistry reg = Registry();
            Dictionary<string, object> values = ctx.Obj("values");
            if (values == null || values.Count == 0) throw new CommandException(ErrorCodes.BadArgs, "Argument 'values' must be a non-empty object {key: value}.");
            if (values.Count > MaxKeys) throw new CommandException(ErrorCodes.BadArgs, "At most " + MaxKeys + " values per call, got " + values.Count + ".");
            ChaControl cc = CustomBase.Instance.chaCtrl;
            List<PlanItem> plan = ParamValues.BuildPlan(reg, values, Unlocked(), (d, raw) => ResolveAsset(cc, d, raw));
            return Execute(p, reg, cc, plan, "chara.set (" + plan.Count + ")", ctx.Bool("dry_run"));
        }

        private static object Reset(Plugin p, CommandContext ctx)
        {
            ParamRegistry reg = Registry();
            List<string> keys = Strings(ctx, "keys"), groups = Strings(ctx, "groups");
            if ((keys == null || keys.Count == 0) && (groups == null || groups.Count == 0))
                throw new CommandException(ErrorCodes.BadArgs, "chara.reset needs keys and/or groups.", "Example: {\"groups\":[\"face.eye\"]}. Resetting everything: {\"groups\":[\"face\",\"body\"]}.");
            ChaControl cc = CustomBase.Instance.chaCtrl;
            ParamApplier ap = new ParamApplier(cc);

            Dictionary<string, object> defaults = new Dictionary<string, object>();
            foreach (ParamDef d in reg.Select(keys, groups))
                if (!ParamValues.Same(d, ap.Read(d), d.Default)) defaults[d.Key] = ParamValues.ToJson(d, d.Default);
            List<PlanItem> plan = ParamValues.BuildPlan(reg, defaults, Unlocked(), (d, raw) => ResolveAsset(cc, d, raw));
            return Execute(p, reg, cc, plan, "chara.reset (" + plan.Count + ")", false);
        }

        private static object Execute(Plugin p, ParamRegistry reg, ChaControl cc, List<PlanItem> plan, string label, bool dryRun)
        {
            ParamApplier ap = new ParamApplier(cc);
            List<ParamDef> requested = new List<ParamDef>();
            foreach (PlanItem i in plan) requested.Add(i.Def);
            List<ParamDef> restore = ParamValues.RestoreSet(reg, requested);
            Dictionary<string, object> before = ap.Snapshot(restore);

            Dictionary<string, object> res = new Dictionary<string, object>();
            Dictionary<string, object> changes = new Dictionary<string, object>();
            res["changes"] = changes;
            res["warnings"] = ap.Warnings(requested);

            if (dryRun)
            {
                foreach (PlanItem i in plan) changes[i.Def.Key] = Change(i.Def, before[i.Def.Key], i.Value, false);
                res["dry_run"] = true;
                return res;
            }
            if (plan.Count == 0)
            {
                res["changed"] = 0;
                return res;
            }

            ap.Apply(plan, ParamValues.PlanFromSnapshot(restore, before));
            MakerUi.Refresh(cc, false);
            Dictionary<string, object> after = ap.Snapshot(restore);

            int changed = 0;
            foreach (PlanItem i in plan)
            {
                string key = i.Def.Key;
                bool clamped = !ParamValues.Same(i.Def, i.Value, after[key]);
                if (!ParamValues.Same(i.Def, before[key], after[key])) changed++;
                changes[key] = Change(i.Def, before[key], after[key], clamped);
            }
            // rows written as a side effect of a request, e.g. a tattoo placement preset resets its x/y/rotation/size
            Dictionary<string, object> side = new Dictionary<string, object>();
            foreach (ParamDef d in restore)
                if (!changes.ContainsKey(d.Key) && !ParamValues.Same(d, before[d.Key], after[d.Key])) side[d.Key] = Change(d, before[d.Key], after[d.Key], false);
            if (side.Count > 0) res["side_effects"] = side;
            res["changed"] = changed;

            if (changed > 0 || side.Count > 0)
                p.Undo.PushNoted(label, p.Clock.ElapsedMilliseconds, notes => Undo(restore, before, after, notes));
            return res;
        }

        /// <summary>
        /// Puts back the values an edit replaced. A row that a person has moved in the Maker since the edit (current value is neither the
        /// written one nor the original) is left alone and reported, so undo never erases a manual change.
        /// </summary>
        private static void Undo(List<ParamDef> restore, Dictionary<string, object> before, Dictionary<string, object> written, List<string> notes)
        {
            ParamApplier ap = new ParamApplier(CustomBase.Instance.chaCtrl);
            Dictionary<string, object> now = ap.Snapshot(restore);
            List<ParamDef> keep = new List<ParamDef>();
            foreach (ParamDef d in restore)
            {
                if (ParamValues.Same(d, before[d.Key], now[d.Key])) continue;
                if (!ParamValues.Same(d, written[d.Key], now[d.Key]))
                {
                    notes.Add(d.Key + " was changed after this edit (now " + ParamValues.ToJson(d, now[d.Key]) + "), so undo left it alone.");
                    continue;
                }
                keep.Add(d);
            }
            if (keep.Count == 0) return;
            ap.Apply(ParamValues.PlanFromSnapshot(keep, before), new List<PlanItem>());
        }

        private static Dictionary<string, object> Change(ParamDef d, object oldValue, object newValue, bool clamped)
        {
            Dictionary<string, object> c = new Dictionary<string, object>();
            c["old"] = ParamValues.ToJson(d, oldValue);
            c["new"] = ParamValues.ToJson(d, newValue);
            if (clamped) c["clamped"] = true;
            return c;
        }
    }
}
