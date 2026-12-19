using System;
using System.Collections;
using System.Collections.Generic;
using ChaCustom;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>
    /// bone.status / bone.list / bone.get / bone.set / bone.reset: fine proportion edits through ABMX.
    /// This class never touches ABMX types; everything ABMX goes through <see cref="AbmxOps"/> after <see cref="BonesModule.RequireAbmx"/>.
    /// </summary>
    internal static class BoneCommands
    {
        private const int DefaultListLimit = 25, MaxListLimit = 100;

        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("bone.status",
                "ABMX (Advanced Bonemod) availability and the live controller state: modifier counts, baseline state, outfit.",
                "{}", false, ctx => Status());

            r.Register("bone.list",
                "Curated catalog of bones that fine-tune proportions (name, label, group, effect, allowed scale/length range, whether native sliders also drive it), " +
                "plus modifiers already on the character. L/R pairs are listed once as <name>_LR. Works without the Maker; 'modified' flags need it.",
                "{query?, group?:" + string.Join("|", BoneCatalog.Groups) + "|other, only_modified?:bool, limit?:1..100 (25), offset?}",
                false, ctx => ListBones(ctx));

            r.Register("bone.get",
                "Current ABMX values of bones for one outfit: by names and/or group, or every modified bone when neither is given. Unmodified bones report modified:false.",
                "{names?:[string], group?:string, coordinate?:\"current\"|0..6|outfit name}",
                true, ctx => Get(ctx));

            r.Register("bone.set",
                "Set ABMX scale/length/position/rotation on several bones at once (validated as a whole, then applied). Waits 2 frames so the result is visible. One undo step.",
                "{bones:{\"<bone>|<bone>_LR\":{scale?:number|[x,y,z], length?:number, position?:[x,y,z], rotation?:[x,y,z]}}, relative?:bool, coordinate?:\"all\"(default)|\"current\"|0..6|outfit name}",
                true, ctx => Set(p, ctx));

            r.Register("bone.reset",
                "Clear ABMX modifiers (all outfits): named bones, a group, or all body bones. Accessory bone modifiers are never touched. One undo step.",
                "{names?:[string], group?:string, all?:true}", true, ctx => Reset(p, ctx));
        }

        // ----- shared helpers -----

        private static ChaControl Chara() { return CustomBase.Instance.chaCtrl; }

        private static bool MakerReady()
        {
            string why;
            return MakerGate.CheckReady(out why);
        }

        private static Dictionary<string, object> AbmxInfo()
        {
            var d = new Dictionary<string, object> { { "installed", BonesModule.AbmxInstalled }, { "guid", BonesModule.AbmxGuid } };
            if (BonesModule.AbmxInstalled) d["version"] = BonesModule.AbmxVersion();
            else d["hint"] = "Install Advanced Bonemod (KKABMX) to edit bones; chara.shape still drives the native sliders.";
            return d;
        }

        /// <summary>Body-side modifiers by bone name (empty ones too: they are legitimate edit targets).</summary>
        private static Dictionary<string, ModInfo> BodyModifiers(ChaControl cc)
        {
            var d = new Dictionary<string, ModInfo>(StringComparer.Ordinal);
            foreach (ModInfo m in AbmxOps.All(cc)) if (m.Location <= 1) d[m.Name] = m;
            return d;
        }

        private static int Outfit(ChaControl cc) { return cc.fileStatus.coordinateType; }

        // ----- bone.status -----

        private static object Status()
        {
            var d = new Dictionary<string, object>
            {
                { "abmx", AbmxInfo() },
                { "catalogBones", BoneCatalog.All.Count },
                { "makerReady", MakerReady() }
            };
            if (BonesModule.AbmxInstalled && MakerReady())
            {
                ChaControl cc = Chara();
                try
                {
                    d["controller"] = AbmxOps.Status(cc);
                    d["currentOutfit"] = Outfit(cc);
                    d["outfitCount"] = cc.chaFile.coordinate.Length;
                }
                catch (CommandException e) { d["controllerNote"] = e.Message; }
            }
            return d;
        }

        // ----- bone.list -----

        private static object ListBones(CommandContext ctx)
        {
            string query = ctx.Str("query");
            string group = ctx.Str("group");
            if (!string.IsNullOrEmpty(group) && group != "other" && !BoneCatalog.IsGroup(group))
                throw new CommandException(ErrorCodes.BadArgs, "Unknown group \"" + group + "\".", "Groups: " + string.Join(", ", BoneCatalog.Groups) + ", other.");
            bool onlyModified = ctx.Bool("only_modified");
            int limit = ctx.Has("limit") ? ctx.Int("limit") : DefaultListLimit;
            int offset = ctx.Int("offset", 0);
            if (limit < 1 || limit > MaxListLimit) throw new CommandException(ErrorCodes.BadArgs, "limit must be 1.." + MaxListLimit + ".");
            if (offset < 0) throw new CommandException(ErrorCodes.BadArgs, "offset must be 0 or more.");

            bool live = BonesModule.AbmxInstalled && MakerReady();
            Dictionary<string, ModInfo> mods = live ? BodyModifiers(Chara()) : new Dictionary<string, ModInfo>();
            int outfit = live ? Outfit(Chara()) : 0;
            if (onlyModified && !live)
                throw new CommandException(ErrorCodes.NotReady, "only_modified needs ABMX and an open, ready Chara Maker.", "Check bone.status.");

            var rows = new List<object>();
            var curated = new HashSet<string>(StringComparer.Ordinal);
            foreach (BoneEntry e in BoneCatalog.All)
            {
                foreach (string n in e.Names()) curated.Add(n);
                if (!string.IsNullOrEmpty(group) && e.Group != group) continue;
                if (!BoneCatalog.Matches(e, query)) continue;
                Dictionary<string, object> current = new Dictionary<string, object>();
                foreach (string n in e.Names())
                {
                    ModInfo m;
                    if (mods.TryGetValue(n, out m) && !m.IsEmpty) current[n] = m.For(outfit).ToJson();
                }
                if (onlyModified && current.Count == 0) continue;
                rows.Add(CatalogRow(e, live, current));
            }
            if (string.IsNullOrEmpty(group) || group == "other")
            {
                foreach (ModInfo m in mods.Values)
                {
                    if (curated.Contains(m.Name) || m.IsEmpty) continue;
                    if (!string.IsNullOrEmpty(query) && m.Name.ToLowerInvariant().IndexOf(query.ToLowerInvariant().Trim(), StringComparison.Ordinal) < 0) continue;
                    rows.Add(new Dictionary<string, object>
                    {
                        { "name", m.Name }, { "group", "other" }, { "effect", "Not in the curated catalog; the character already carries this modifier." },
                        { "modified", true }, { "current", new Dictionary<string, object> { { m.Name, m.For(outfit).ToJson() } } }
                    });
                }
            }

            int total = rows.Count;
            var page = new List<object>();
            for (int i = offset; i < total && page.Count < limit; i++) page.Add(rows[i]);
            var d = new Dictionary<string, object>
            {
                { "abmx", AbmxInfo() }, { "total", total }, { "offset", offset }, { "count", page.Count }, { "bones", page }
            };
            if (offset + page.Count < total) d["nextOffset"] = offset + page.Count;
            if (offset == 0) d["groups"] = new List<string>(BoneCatalog.Groups);
            if (!live) d["note"] = "Modified-state is omitted: " + (BonesModule.AbmxInstalled ? "Chara Maker is not ready." : "ABMX is not installed.");
            return d;
        }

        private static Dictionary<string, object> CatalogRow(BoneEntry e, bool live, Dictionary<string, object> current)
        {
            var d = new Dictionary<string, object>
            {
                { "name", e.ListName }, { "label", e.Label }, { "group", e.Group }, { "effect", e.Effect },
                { "scale", new List<object> { e.ScaleMin, e.ScaleMax } }
            };
            if (e.LengthMax > 0) d["maxLength"] = e.LengthMax;
            if (e.Driver != null) d["nativeDriven"] = e.Driver;
            if (e.Vanilla != null) d["vanilla"] = e.Vanilla;
            if (live) d["modified"] = current.Count > 0;
            if (current.Count > 0) d["current"] = current;
            return d;
        }

        // ----- bone.get -----

        private static object Get(CommandContext ctx)
        {
            BonesModule.RequireAbmx();
            ChaControl cc = Chara();
            int outfitCount = cc.chaFile.coordinate.Length;
            CoordSel sel = ctx.Has("coordinate") ? CoordSel.Parse(ctx.Args["coordinate"], outfitCount) : new CoordSel { Mode = CoordSel.Kind.Current };
            if (sel.Mode == CoordSel.Kind.All)
                throw new CommandException(ErrorCodes.BadArgs, "bone.get reports one outfit at a time: use \"current\", an index 0.." + (outfitCount - 1) + " or an outfit name.");
            int outfit = sel.Mode == CoordSel.Kind.Current ? Outfit(cc) : sel.Index;

            Dictionary<string, ModInfo> mods = BodyModifiers(cc);
            List<string> names = BoneArgs.ParseSelector(ctx.List("names"), ctx.Str("group"), mods.Keys);
            if (names == null)
            {
                names = new List<string>();
                foreach (ModInfo m in mods.Values) if (!m.IsEmpty) names.Add(m.Name);
                names.Sort(StringComparer.Ordinal);
            }
            if (names.Count > BoneArgs.MaxBonesPerCall * 2)
                throw new CommandException(ErrorCodes.BadArgs, "Too many bones selected (" + names.Count + "); narrow the group or give names.");

            List<string> missing = AbmxOps.MissingBones(cc, names);
            var rows = new List<object>();
            foreach (string n in names)
            {
                ResolvedBone rb = BoneCatalog.Find(n);
                var row = new Dictionary<string, object> { { "name", n } };
                if (rb != null) { row["label"] = rb.Entry.Label; row["group"] = rb.Entry.Group; }
                ModInfo m;
                bool has = mods.TryGetValue(n, out m) && !m.IsEmpty;
                row["modified"] = has;
                if (has)
                {
                    foreach (KeyValuePair<string, object> kv in m.For(outfit).ToJson()) row[kv.Key] = kv.Value;
                    if (m.Slots.Length > 1) row["perOutfit"] = true;
                    if (!m.BoneFound) row["warning"] = "the bone is not on this body, so the modifier has no effect";
                }
                if (missing.Contains(n)) row["onBody"] = false;
                rows.Add(row);
            }
            return new Dictionary<string, object> { { "outfit", outfit }, { "count", rows.Count }, { "bones", rows } };
        }

        // ----- bone.set -----

        private static IEnumerator Set(Plugin p, CommandContext ctx)
        {
            BonesModule.RequireAbmx();
            ChaControl cc = Chara();
            bool relative = ctx.Bool("relative");
            object rawCoordinate;
            ctx.Args.TryGetValue("coordinate", out rawCoordinate);
            CoordSel sel = CoordSel.Parse(rawCoordinate, cc.chaFile.coordinate.Length);

            List<BoneEdit> edits = BoneArgs.ParseSet(ctx.Obj("bones"), BodyModifiers(cc).Keys);

            // A card that was just loaded is still being measured by ABMX; a bone added now would get a wrong baseline.
            IEnumerator ready = BonesModule.Settle(cc, 0, 60);
            while (ready.MoveNext()) yield return ready.Current;
            if (ctx.Recheck != null) ctx.Recheck();
            bool baselineKnown = AbmxOps.BaselineKnown(cc);

            List<SetItem> plan = AbmxOps.Plan(cc, edits, relative, sel);

            List<string> names = new List<string>();
            foreach (SetItem it in plan) names.Add(it.Edit.Name);
            Action<List<string>> undo;
            Action seal;
            AbmxOps.CaptureUndo(cc, names, out undo, out seal);
            try { AbmxOps.Apply(cc, plan); }
            catch (Exception)
            {
                undo(new List<string>());
                throw;
            }
            p.Undo.PushNoted("bone.set " + Summary(names), p.Clock.ElapsedMilliseconds, undo);
            seal();
            ctx.Written();
            MakerUi.Refresh(cc, true);

            IEnumerator settle = BonesModule.Settle(cc, 2, 8);
            while (settle.MoveNext()) yield return settle.Current;

            var rows = new List<object>();
            var warnings = new List<object>();
            foreach (SetItem it in plan)
            {
                Dictionary<string, object> now = AbmxOps.Describe(cc, it.Edit.Name);
                now["name"] = it.Edit.Name;
                rows.Add(now);
                foreach (string w in BoneRules.Warnings(it.Edit.Name, it.Edit.Entry, it.NewValues[0])) warnings.Add(w);
            }
            var d = new Dictionary<string, object>
            {
                { "applied", plan.Count }, { "coordinate", sel.ToString() }, { "relative", relative }, { "bones", rows },
                { "undoDepth", p.Undo.Count }, { "settledFrames", 2 }
            };
            if (!baselineKnown) warnings.Add("ABMX had not finished measuring its baselines after 60 frames; verify the result with a capture.");
            if (warnings.Count > 0) d["warnings"] = warnings;
            ctx.Result = d;
        }

        private static string Summary(List<string> names)
        {
            int show = Math.Min(3, names.Count);
            string s = string.Join(", ", names.GetRange(0, show).ToArray());
            return names.Count > show ? s + " +" + (names.Count - show) + " more" : s;
        }

        // ----- bone.reset -----

        private static IEnumerator Reset(Plugin p, CommandContext ctx)
        {
            BonesModule.RequireAbmx();
            ChaControl cc = Chara();
            bool all = ctx.Bool("all");
            bool byNames = ctx.Has("names"), byGroup = ctx.Has("group");
            if ((all ? 1 : 0) + (byNames ? 1 : 0) + (byGroup ? 1 : 0) != 1)
                throw new CommandException(ErrorCodes.BadArgs, "Give exactly one of names, group or all:true.");

            List<string> selected = all ? null : BoneArgs.ParseSelector(ctx.List("names"), ctx.Str("group"), BodyModifiers(cc).Keys);
            Action<List<string>> undo;
            Action seal;
            List<string> reset = AbmxOps.Reset(cc, selected, out undo, out seal);
            if (undo != null) p.Undo.PushNoted("bone.reset " + (all ? "all" : Summary(selected)), p.Clock.ElapsedMilliseconds, undo);
            if (seal != null) seal();
            ctx.Written();
            MakerUi.Refresh(cc, true);

            IEnumerator settle = BonesModule.Settle(cc, 2, 8);
            while (settle.MoveNext()) yield return settle.Current;
            var d = new Dictionary<string, object> { { "reset", reset }, { "count", reset.Count }, { "undoDepth", p.Undo.Count }, { "settledFrames", 2 } };
            if (reset.Count == 0) d["message"] = "Nothing to reset: none of the selected bones carried a modifier.";
            ctx.Result = d;
        }
    }
}
