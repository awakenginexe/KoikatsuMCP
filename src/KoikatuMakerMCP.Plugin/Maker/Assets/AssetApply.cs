using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ChaCustom;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>
    /// asset.apply / asset.color / accessory.set. Every command validates all arguments before touching the character, reads the
    /// effective id back after each Change* call (the game silently falls back on failure; a fallback is rolled back and reported),
    /// syncs the saved coordinate copy with ChaControl.AssignCoordinate and pushes one undo entry after success.
    /// </summary>
    internal static class AssetApply
    {
        // ------------------------------------------------------------------ shared helpers

        private static ChaControl Chara()
        {
            return CustomBase.Instance.chaCtrl;
        }

        private static ChaFileDefine.CoordinateType CoordType(ChaControl cc)
        {
            return (ChaFileDefine.CoordinateType)cc.fileStatus.coordinateType;
        }

        private static void Persist(ChaControl cc, bool persist)
        {
            if (persist) cc.AssignCoordinate(CoordType(cc));
        }

        private static Color ToColor(Rgba c)
        {
            return new Color(c.R, c.G, c.B, c.A);
        }

        private static void RefreshUi(string kind, int index)
        {
            try
            {
                CustomBase cb = CustomBase.Instance;
                switch (kind)
                {
                    case "hair":
                        if (index == 0) cb.updateCvsHairBack = true;
                        else if (index == 1) cb.updateCvsHairFront = true;
                        else if (index == 2) cb.updateCvsHairSide = true;
                        else cb.updateCvsHairExtension = true;
                        break;
                    case "clothes":
                        switch (index)
                        {
                            case 0: cb.updateCvsCosTop = true; cb.updateCvsCosBot = true; break;
                            case 1: cb.updateCvsCosBot = true; break;
                            case 2: cb.updateCvsCosBra = true; cb.updateCvsCosShorts = true; break;
                            case 3: cb.updateCvsCosShorts = true; break;
                            case 4: cb.updateCvsCosGloves = true; break;
                            case 5: cb.updateCvsCosPanst = true; break;
                            case 6: cb.updateCvsCosSocks = true; break;
                            case 7: cb.updateCvsCosInnerShoes = true; break;
                            default: cb.updateCvsCosOuterShoes = true; break;
                        }
                        break;
                    case "accessory":
                        if (index >= 0 && index < 20) cb.SetUpdateCvsAccessory(index, true);
                        cb.updateCvsAccessoryChange = true;
                        break;
                }
                cb.updateCustomUI = true;
                MakerUi.CloseColorPicker();
            }
            catch (Exception) { /* the UI panel is cosmetic; the character state is already correct */ }
        }

        private static CommandException Bad(string message, string hint)
        {
            return new CommandException(ErrorCodes.BadArgs, message, hint);
        }

        internal static AssetTarget RequireTarget(CommandContext ctx)
        {
            string name = ctx.ReqStr("target");
            AssetTarget t = AssetTarget.Find(name);
            if (t != null) return t;
            List<string> names = new List<string>();
            foreach (AssetTarget a in AssetTarget.All) names.Add(a.Name);
            List<string> close = CloseMatch.Best(name, names, 3);
            throw Bad("Unknown target \"" + CardDeps.Printable(name, 40) + "\".",
                (close.Count > 0 ? "Did you mean " + string.Join(", ", close.ToArray()) + "? " : "") + "Targets: " + AssetTarget.KnownNames() + ".");
        }

        /// <summary>Validates that an item exists in the live list; the NotFound error carries close matches from the catalog when it is built.</summary>
        private static ListInfoBase RequireItem(ChaListControl lc, int category, int rid, string given)
        {
            Dictionary<int, ListInfoBase> d = lc.GetCategoryInfo((ChaListDefine.CategoryNo)category);
            ListInfoBase info;
            if (d != null && d.TryGetValue(rid, out info)) return info;

            string hint = "Find ids with asset_search category=" + AssetCategories.NameOf(category) + ".";
            AssetCatalog cat = AssetCatalog.Instance;
            if (cat.IsBuilt(category))
            {
                List<string> stables = new List<string>();
                Dictionary<string, string> nameOf = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (CatalogRow r in cat.Index.Rows)
                {
                    if (r.Category != category) continue;
                    stables.Add(r.Stable);
                    nameOf[r.Stable] = r.Name;
                }
                List<string> close = CloseMatch.Best(given, stables, 3);
                if (close.Count > 0)
                {
                    List<string> shown = new List<string>();
                    foreach (string s in close) shown.Add(s + " (" + nameOf[s] + ")");
                    hint = "Closest ids: " + string.Join("; ", shown.ToArray()) + ". " + hint;
                }
            }
            throw new CommandException(ErrorCodes.NotFound,
                "No item \"" + CardDeps.Printable(given, 80) + "\" in category " + AssetCategories.NameOf(category) + " (runtime id " + rid + ").", hint);
        }

        /// <summary>The game applies the Sex column to tops (105) and bras (107) only (ChaControl.LoadCharaFbxDataAsync, CustomSelectKind).</summary>
        private static void CheckSex(ChaControl cc, int category, ListInfoBase info, bool force)
        {
            if (force || (category != 105 && category != 107)) return;
            string sex = AssetWorn.RawString(info, ChaListDefine.KeyType.Sex);
            bool female = cc.sex == 1;
            if ((female && sex == "2") || (!female && sex == "3"))
                throw new CommandException(ErrorCodes.Conflict, "This item is for " + (female ? "male" : "female") + " characters only; the live character is " + (female ? "female" : "male") + ".",
                    "Pick an item whose usableBy includes the character's sex. force:true tries anyway, but the game usually substitutes a default item, and then the apply is rolled back with an error.");
        }

        private static string StableOf(int category, int rid)
        {
            return AssetIds.Stable(category, rid);
        }

        private static int ReqIntRange(CommandContext ctx, string key, int min, int max)
        {
            int v = ctx.ReqInt(key);
            if (v < min || v > max) throw Bad("Argument '" + key + "' must be " + min + ".." + max + ".", null);
            return v;
        }

        // ------------------------------------------------------------------ colour argument parsing (validate before mutate)

        private static Rgba?[] ParseColors(CommandContext ctx, string key, int max)
        {
            List<object> l = ctx.List(key);
            if (l == null) return null;
            if (l.Count > max) throw Bad("'" + key + "' takes at most " + max + " entries.", null);
            Rgba?[] r = new Rgba?[max];
            for (int i = 0; i < l.Count; i++)
            {
                if (l[i] == null) continue;
                Rgba c;
                string s = l[i] as string;
                if (s == null || !AssetColors.TryParse(s, out c))
                    throw Bad("'" + key + "'[" + i + "] must be a colour like \"#RRGGBB\" (or \"#RRGGBBAA\"), or null to keep the current one.", null);
                r[i] = c;
            }
            return r;
        }

        private static bool AnySet(Rgba?[] a)
        {
            if (a == null) return false;
            foreach (Rgba? c in a) if (c.HasValue) return true;
            return false;
        }

        // ------------------------------------------------------------------ snapshots (undo and rollback)

        private sealed class HairSnap
        {
            public int Id;
            public Color Base, Start, End, Outline;
            public Color[] Acs;
            public float Length;
            public Vector3 Pos, Rot, Scl;
        }

        private static HairSnap SnapHair(ChaControl cc, int k)
        {
            ChaFileHair.PartsInfo h = cc.fileHair.parts[k];
            HairSnap s = new HairSnap();
            s.Pos = h.pos; s.Rot = h.rot; s.Scl = h.scl;
            s.Id = h.id; s.Base = h.baseColor; s.Start = h.startColor; s.End = h.endColor; s.Outline = h.outlineColor; s.Length = h.length;
            s.Acs = (Color[])h.acsColor.Clone();
            return s;
        }

        private static void RestoreHair(ChaControl cc, int k, HairSnap s)
        {
            ChaFileHair.PartsInfo h = cc.fileHair.parts[k];
            cc.ChangeHair(k, s.Id, true);
            HairTransforms.Set(cc, k, s.Pos, s.Rot, s.Scl);
            h.id = s.Id; h.baseColor = s.Base; h.startColor = s.Start; h.endColor = s.End; h.outlineColor = s.Outline; h.length = s.Length;
            for (int i = 0; i < s.Acs.Length && i < h.acsColor.Length; i++) h.acsColor[i] = s.Acs[i];
            cc.ChangeSettingHairColor(k, true, true, true);
            cc.ChangeSettingHairOutlineColor(k);
            cc.ChangeSettingHairAcsColor(k);
            RefreshUi("hair", k);
        }

        internal sealed class ClothesSnap
        {
            public int Id, Sleeves, Emblem, Emblem2;
            public int[] Sub;
            public bool[] HideOpt;
            public Color[] Base, PatternColor;
            public int[] Pattern;
            public Vector2[] Tiling;
        }

        internal static ClothesSnap SnapClothes(ChaControl cc, int kind)
        {
            ChaFileClothes cl = cc.nowCoordinate.clothes;
            ChaFileClothes.PartsInfo p = cl.parts[kind];
            ClothesSnap s = new ClothesSnap();
            s.Id = p.id; s.Sleeves = p.sleevesType; s.Emblem = p.emblemeId; s.Emblem2 = p.emblemeId2;
            s.Sub = (int[])cl.subPartsId.Clone();
            s.HideOpt = p.hideOpt == null ? null : (bool[])p.hideOpt.Clone();
            int n = p.colorInfo.Length;
            s.Base = new Color[n]; s.PatternColor = new Color[n]; s.Pattern = new int[n]; s.Tiling = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                s.Base[i] = p.colorInfo[i].baseColor; s.PatternColor[i] = p.colorInfo[i].patternColor;
                s.Pattern[i] = p.colorInfo[i].pattern; s.Tiling[i] = p.colorInfo[i].tiling;
            }
            return s;
        }

        internal static void RestoreClothes(ChaControl cc, int kind, ClothesSnap s, bool persist, bool reload = true)
        {
            ChaFileClothes cl = cc.nowCoordinate.clothes;
            ChaFileClothes.PartsInfo p = cl.parts[kind];
            p.id = s.Id; p.sleevesType = s.Sleeves; p.emblemeId = s.Emblem; p.emblemeId2 = s.Emblem2;
            for (int i = 0; i < s.Sub.Length && i < cl.subPartsId.Length; i++) cl.subPartsId[i] = s.Sub[i];
            if (s.HideOpt != null && p.hideOpt != null) for (int i = 0; i < s.HideOpt.Length && i < p.hideOpt.Length; i++) p.hideOpt[i] = s.HideOpt[i];
            for (int i = 0; i < s.Base.Length && i < p.colorInfo.Length; i++)
            {
                p.colorInfo[i].baseColor = s.Base[i]; p.colorInfo[i].patternColor = s.PatternColor[i];
                p.colorInfo[i].pattern = s.Pattern[i]; p.colorInfo[i].tiling = s.Tiling[i];
            }
            if (reload) cc.ChangeClothes(kind, s.Id, s.Sub[0], s.Sub[1], s.Sub[2], true);
            RefreshClothes(cc, kind);
            Persist(cc, persist);
            RefreshUi("clothes", kind);
        }

        private sealed class AccSnap
        {
            public int Type, Id;
            public string Parent;
            public bool NoShake, PartsOfHead;
            public int HideCategory;
            public Vector3[,] Move;
            public Color[] Colors;
        }

        private static AccSnap SnapAcc(ChaControl cc, int slot)
        {
            ChaFileAccessory.PartsInfo a = cc.nowCoordinate.accessory.parts[slot];
            AccSnap s = new AccSnap();
            s.Type = a.type; s.Id = a.id; s.Parent = a.parentKey; s.NoShake = a.noShake; s.PartsOfHead = a.partsOfHead; s.HideCategory = a.hideCategory;
            s.Move = (Vector3[,])a.addMove.Clone();
            s.Colors = (Color[])a.color.Clone();
            return s;
        }

        private static void RestoreAcc(ChaControl cc, int slot, AccSnap s, bool persist)
        {
            ChaFileAccessory.PartsInfo a = cc.nowCoordinate.accessory.parts[slot];
            a.type = s.Type; a.id = s.Id; a.parentKey = s.Parent;
            cc.ChangeAccessory(slot, s.Type, s.Id, s.Parent, true);
            a.noShake = s.NoShake; a.partsOfHead = s.PartsOfHead; a.hideCategory = s.HideCategory;
            a.addMove = (Vector3[,])s.Move.Clone();
            for (int i = 0; i < s.Colors.Length && i < a.color.Length; i++) a.color[i] = s.Colors[i];
            if (s.Type != 120)
            {
                cc.UpdateAccessoryMoveFromInfo(slot);
                cc.ChangeAccessoryColor(slot);
            }
            Persist(cc, persist);
            RefreshUi("accessory", slot);
        }

        // ------------------------------------------------------------------ clothes colour recipe

        private static void RefreshClothes(ChaControl cc, int kind)
        {
            int topKind = kind == 0 ? AssetWorn.RawInt(cc.infoClothes[0], ChaListDefine.KeyType.Kind, 0) : 0;
            if (kind == 0 && (topKind == 1 || topKind == 2))
            {
                // Tops with sub parts: the Maker refreshes parts 0 and 1 fully and part 2 only for the accessory colour.
                cc.ChangeCustomClothes(false, 0, true, true, true, true, false);
                cc.ChangeCustomClothes(false, 1, true, true, true, true, false);
                cc.ChangeCustomClothes(false, 2, true, false, false, false, true);
            }
            else
            {
                cc.ChangeCustomClothes(true, kind, true, true, true, true, true);
            }
        }

        // ------------------------------------------------------------------ asset.apply

        private static readonly string[] BatchKeys = { "target", "id", "slot", "category", "parent", "keep_transform",
            "colors", "accessory_colors", "patterns", "pattern_colors", "tiling", "length", "auto_gradient", "force" };

        public static IEnumerator Batch(Plugin p, CommandContext ctx)
        {
            CommandException failure = null;
            try { ctx.Result = ApplyBatch(p, ctx); }
            catch (CommandException e) { failure = e; }
            // MaterialEditor restores overrides on later frames, including on rollback.
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            if (failure != null) throw failure;
        }

        private static object ApplyBatch(Plugin p, CommandContext ctx)
        {
            List<object> items = ctx.List("items");
            if (items == null || items.Count < 1 || items.Count > 32) throw Bad("Expected 1..32 items.", null);
            ChaControl cc = Chara();
            int slot = cc.fileStatus.coordinateType;
            var rows = new List<CommandContext>();
            bool swapping = false, hair = false;
            foreach (object raw in items)
            {
                var args = raw as Dictionary<string, object>;
                if (args == null) throw Bad("items[" + rows.Count + "] must be an asset_apply object.", null);
                foreach (string key in args.Keys)
                    if (Array.IndexOf(BatchKeys, key) < 0) throw Bad("items[" + rows.Count + "] unknown field " + key + ".", null);
                var item = new CommandContext("asset.apply", args, ctx.TimeoutMs);
                if (RequireTarget(item).Kind == "hair") hair = true;
                else if (item.Has("id")) swapping = true;
                args["persist"] = false;
                rows.Add(item);
            }
            Action restore = swapping ? OutfitUndo(p, cc) : null;
            List<object> results = new List<object>();
            int id = p.Undo.Group("asset.batch (" + items.Count + ")", p.Clock.ElapsedMilliseconds, delegate
            {
                // Mixed batches also need the individual hair undo closures.
                if (hair && restore != null) p.Undo.Push("outfit", p.Clock.ElapsedMilliseconds, restore);
                foreach (CommandContext item in rows)
                {
                    try
                    {
                        var row = (Dictionary<string, object>)(item.Has("id") ? Apply(p, item) : SetColor(p, item));
                        row["persisted"] = true;
                        results.Add(row);
                    }
                    catch (CommandException e)
                    {
                        throw new CommandException(e.Code, "items[" + results.Count + "] " + e.Message, e.Hint, e.Payload);
                    }
                }
            }, delegate
            {
                if (!cc.AssignCoordinate((ChaFileDefine.CoordinateType)slot))
                    throw new CommandException(ErrorCodes.Failed, "Failed to commit the batch.");
            }, hair ? null : restore);
            return new Dictionary<string, object> { { "coordinate", slot }, { "items", results }, { "undoId", id } };
        }

        private static Action OutfitUndo(Plugin p, ChaControl cc)
        {
            byte[] original = OutfitCommands.Snapshot(p, cc);
            return delegate { OutfitCommands.Restore(cc, original); };
        }

        public static object Single(Plugin p, CommandContext ctx)
        {
            if (RequireTarget(ctx).Kind == "hair") return Apply(p, ctx);
            ChaControl cc = Chara();
            bool persist = ctx.Bool("persist", true);
            object result = null;
            Action restore = OutfitUndo(p, cc);
            p.Undo.Group("asset.apply " + ctx.ReqStr("target"), p.Clock.ElapsedMilliseconds,
                delegate { result = Apply(p, ctx); }, delegate { },
                delegate { restore(); Persist(cc, persist); });
            return result;
        }

        private static object Apply(Plugin p, CommandContext ctx)
        {
            ChaControl cc = Chara();
            ChaListControl lc = AssetCatalog.RequireListCtrl();
            AssetTarget t = RequireTarget(ctx);
            if (!ctx.Has("id")) throw Bad("Argument 'id' is required.", "Use a stable id from asset_search, e.g. \"vanilla:12\" or \"<mod guid>:<slot>\".");
            object idArg = ctx.Args["id"];
            bool persist = ctx.Bool("persist", true);
            bool force = ctx.Bool("force", false);
            string given = Convert.ToString(idArg, System.Globalization.CultureInfo.InvariantCulture);
            switch (t.Kind)
            {
                case "hair": return ApplyHair(p, cc, lc, ctx, t, idArg, given, force);
                case "clothes": return ApplyClothes(p, cc, lc, ctx, t.Index, t.Category, t.Name, idArg, given, persist, force, false);
                case "part":
                    {
                        int topKind = AssetWorn.RawInt(lc.GetListInfo(ChaListDefine.CategoryNo.co_top, cc.nowCoordinate.clothes.parts[0].id), ChaListDefine.KeyType.Kind, 0);
                        int cat = AssetTarget.PartCategory(topKind, t.Index);
                        if (cat == 0)
                            throw new CommandException(ErrorCodes.Conflict, "The worn top has no sub parts (its kind is " + topKind + ").",
                                "Sub parts exist only for sailor-type (kind 1) and jacket-type (kind 2) tops. Apply such a top first (asset_search clothes_top, then asset_worn topKind).");
                        return ApplyClothes(p, cc, lc, ctx, t.Index, cat, t.Name, idArg, given, persist, force, true);
                    }
                default: return ApplyAccessory(p, cc, lc, ctx, idArg, given, persist, force);
            }
        }

        private static object ApplyHair(Plugin p, ChaControl cc, ChaListControl lc, CommandContext ctx, AssetTarget t, object idArg, string given, bool force)
        {
            int k = t.Index;
            int rid = AssetIds.Resolve(t.Category, idArg);
            ListInfoBase info = RequireItem(lc, t.Category, rid, given);
            CheckSex(cc, t.Category, info, force);
            Rgba?[] colors = ParseColors(ctx, "colors", 4);
            Rgba?[] acsColors = ParseColors(ctx, "accessory_colors", 4);
            bool auto = ctx.Bool("auto_gradient", true);

            HairSnap before = SnapHair(cc, k);
            cc.ChangeHair(k, rid, true);
            int effective = cc.fileHair.parts[k].id;
            bool loaded = cc.objHair[k] != null || rid == 0;
            if (effective != rid || !loaded)
            {
                RestoreHair(cc, k, before);
                throw new CommandException(ErrorCodes.Failed, "The game did not load hair item " + StableOf(t.Category, rid) + " into " + t.Name + " (it kept " + StableOf(t.Category, before.Id) + ").",
                    "The item may need another mod or be broken. The previous hair was restored. Try another item.",
                    new Dictionary<string, object> { { "requested", StableOf(t.Category, rid) }, { "effective", StableOf(t.Category, effective) } });
            }
            if (before.Id == rid) HairTransforms.Set(cc, k, before.Pos, before.Rot, before.Scl);
            else HairTransforms.Set(cc, k, Vector3.zero, Vector3.zero, Vector3.one);
            bool colored = ApplyHairColors(cc, k, colors, acsColors, auto);
            RefreshUi("hair", k);
            int kk = k;
            p.Undo.Push("asset.apply " + t.Name, p.Clock.ElapsedMilliseconds, delegate { RestoreHair(cc, kk, before); });
            Dictionary<string, object> r = Result(t.Name, StableOf(t.Category, rid), rid, effective, t.Category, info, true);
            r["colorsApplied"] = colored;
            return r;
        }

        private static bool ApplyHairColors(ChaControl cc, int k, Rgba?[] colors, Rgba?[] acs, bool auto)
        {
            bool any = false;
            ChaFileHair.PartsInfo h = cc.fileHair.parts[k];
            if (AnySet(colors))
            {
                any = true;
                if (colors[0].HasValue)
                {
                    h.baseColor = ToColor(colors[0].Value);
                    if (auto && !colors[1].HasValue && !colors[2].HasValue)
                    {
                        Rgba s, e;
                        AssetColors.HairAutoGradient(colors[0].Value, out s, out e);
                        h.startColor = ToColor(s);
                        h.endColor = ToColor(e);
                    }
                }
                if (colors[1].HasValue) h.startColor = ToColor(colors[1].Value);
                if (colors[2].HasValue) h.endColor = ToColor(colors[2].Value);
                if (colors[3].HasValue) h.outlineColor = ToColor(colors[3].Value);
                cc.ChangeSettingHairColor(k, true, true, true);
                if (colors[3].HasValue) cc.ChangeSettingHairOutlineColor(k);
            }
            if (AnySet(acs))
            {
                any = true;
                for (int i = 0; i < acs.Length && i < h.acsColor.Length; i++)
                    if (acs[i].HasValue) h.acsColor[i] = ToColor(acs[i].Value);
                cc.ChangeSettingHairAcsColor(k);
            }
            return any;
        }

        private static object ApplyClothes(Plugin p, ChaControl cc, ChaListControl lc, CommandContext ctx, int kind, int category, string targetName,
            object idArg, string given, bool persist, bool force, bool subPart)
        {
            int rid = AssetIds.Resolve(category, idArg);
            ListInfoBase info = RequireItem(lc, category, rid, given);
            CheckSex(cc, category, info, force);
            ColorSpec cs = ColorSpec.Parse(ctx, lc);

            ChaFileClothes cl = cc.nowCoordinate.clothes;
            int snapKind = subPart ? 0 : kind;
            ClothesSnap before = SnapClothes(cc, snapKind);
            int effective;
            if (subPart)
            {
                cl.subPartsId[kind] = rid;
                cc.ChangeClothesTopParts(kind, rid, true);
                effective = cc.infoParts[kind] != null ? AssetWorn.RawInt(cc.infoParts[kind], ChaListDefine.KeyType.ID, -1) : -1;
            }
            else
            {
                ChaFileClothes.PartsInfo part = cl.parts[kind];
                part.id = rid;
                if (kind == 0) part.sleevesType = 0;
                cc.ChangeClothes(kind, rid, cl.subPartsId[0], cl.subPartsId[1], cl.subPartsId[2], true);
                ListInfoBase loaded = cc.infoClothes[kind];
                effective = loaded != null ? AssetWorn.RawInt(loaded, ChaListDefine.KeyType.ID, -1) : -1;
            }
            if (effective != rid)
            {
                RestoreClothes(cc, snapKind, before, persist);
                throw new CommandException(ErrorCodes.Failed, "The game did not load " + StableOf(category, rid) + " into " + targetName + " (loaded id was " + (effective < 0 ? "none" : StableOf(category, effective)) + ").",
                    "The previous item was restored. The item may need another mod or belong to another top type.",
                    new Dictionary<string, object> { { "requested", StableOf(category, rid) }, { "effective", effective < 0 ? null : StableOf(category, effective) } });
            }
            bool colored = cs.HasAny;
            if (colored) cs.Write(cc, snapKind);
            RefreshClothes(cc, snapKind);
            Persist(cc, persist);
            RefreshUi("clothes", snapKind);
            int sk = snapKind;
            p.Undo.Push("asset.apply " + targetName, p.Clock.ElapsedMilliseconds, delegate { RestoreClothes(cc, sk, before, persist); });
            Dictionary<string, object> r = Result(targetName, StableOf(category, rid), rid, effective, category, info, persist);
            r["colorsApplied"] = colored;
            if (kind == 0 && !subPart)
            {
                int topKind = AssetWorn.RawInt(info, ChaListDefine.KeyType.Kind, 0);
                r["topKind"] = topKind;
                if (topKind == 1 || topKind == 2) r["note"] = "This top has sub parts: set them with targets top_part_a, top_part_b, top_part_c (categories " + (topKind == 1 ? "top_part_sailor_*" : "top_part_jacket_*") + ").";
            }
            return r;
        }

        private static Dictionary<string, object> Result(string target, string id, int rid, int effective, int category, ListInfoBase info, bool persisted)
        {
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["target"] = target;
            r["id"] = id;
            r["rid"] = rid;
            r["effective"] = StableOf(category, effective);
            r["name"] = CardDeps.Printable(AssetWorn.RawString(info, ChaListDefine.KeyType.Name) ?? "", 80);
            r["applied"] = true;
            r["persisted"] = persisted;
            r["next"] = "Capture the character and compare it with the reference; asset_worn shows the full state.";
            return r;
        }

        // ------------------------------------------------------------------ accessories

        /// <summary>MoreAccessoriesKOI.Accessories.AddSlot(int), or null when MoreAccessories is not loaded.</summary>
        internal static MethodInfo FindAddSlot()
        {
            if (SimulatedMissing.Has("moreaccessories")) return null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type acc = null;
                try { acc = a.GetType("MoreAccessoriesKOI.Accessories", false); }
                catch (Exception) { }
                if (acc != null) return acc.GetMethod("AddSlot", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int) }, null);
            }
            return null;
        }

        /// <summary>Makes sure the coordinate has a slot number <paramref name="slot"/>; slots above 19 need MoreAccessories (AddSlot recipe, verified by reading the arrays back).</summary>
        private static void EnsureSlot(ChaControl cc, int slot)
        {
            if (slot < 0) throw Bad("slot must be >= 0.", null);
            if (slot < cc.nowCoordinate.accessory.parts.Length) return;
            if (slot < 20) throw new CommandException(ErrorCodes.Failed, "Accessory slot " + slot + " does not exist on this character.");

            MethodInfo add = FindAddSlot();
            if (add == null)
                throw new CommandException(ErrorCodes.Unsupported, "Accessory slot " + slot + " needs the MoreAccessories mod, which is not available here.",
                    "Use slots 0-19, or install MoreAccessories.");
            // AddSlot(n) raises MoreAccessories' ShowSlot by n and grows parts to ShowSlot + n (Accessories.cs): ask for exactly the missing
            // count; the loop covers the case that ShowSlot lags behind an array that a loaded card already extended.
            for (int guard = 0; guard < 50 && slot >= cc.nowCoordinate.accessory.parts.Length; guard++)
            {
                try { add.Invoke(null, new object[] { slot + 1 - cc.nowCoordinate.accessory.parts.Length }); }
                catch (TargetInvocationException e)
                {
                    throw new CommandException(ErrorCodes.Unsupported, "MoreAccessories could not add slot " + slot + ": " + (e.InnerException != null ? e.InnerException.GetType().Name : e.GetType().Name) + ".", "Use slots 0-19.");
                }
            }
            if (slot >= cc.nowCoordinate.accessory.parts.Length || slot >= cc.objAccessory.Length || slot >= cc.infoAccessory.Length)
                throw new CommandException(ErrorCodes.Unsupported, "Accessory slot " + slot + " could not be created (the arrays did not grow).", "Use slots 0-19. Run asset_probe which=more_accessories to see how this install behaves.");
        }

        private static List<ChaListDefine.CategoryNo> AccessoryCategories(CommandContext ctx)
        {
            List<ChaListDefine.CategoryNo> r = new List<ChaListDefine.CategoryNo>();
            if (ctx.Has("category"))
            {
                AssetCategory c = AssetCategories.Find(ctx.ReqStr("category"));
                if (c == null || c.Apply != "accessory")
                    throw Bad("category must be one of the accessory categories (acc_hair, acc_head, acc_face, acc_neck, acc_body, acc_waist, acc_leg, acc_arm, acc_hand, acc_groin).", null);
                r.Add((ChaListDefine.CategoryNo)c.No);
                return r;
            }
            foreach (AssetCategory c in AssetCategories.All) if (c.Apply == "accessory") r.Add((ChaListDefine.CategoryNo)c.No);
            return r;
        }

        private static object ApplyAccessory(Plugin p, ChaControl cc, ChaListControl lc, CommandContext ctx, object idArg, string given, bool persist, bool force)
        {
            int slot = ReqIntRange(ctx, "slot", 0, 999);
            string parent = ctx.Str("parent", "");
            ValidateParent(parent);
            Rgba?[] colors = ParseColors(ctx, "colors", 4);
            bool keepTransform = ctx.Bool("keep_transform", false);
            bool release = given.Trim().ToLowerInvariant() == "none";

            int category = 120, rid = 0;
            ListInfoBase info = null;
            if (!release)
            {
                // "vanilla:12" and bare numbers exist in every accessory category; only mod ids and runtime ids are unique across categories.
                StableKind kind = StableId.Parse(given).Kind;
                if (!ctx.Has("category") && (kind == StableKind.Vanilla || kind == StableKind.Numeric))
                    throw Bad("Accessory id \"" + CardDeps.Printable(given, 80) + "\" is ambiguous without a category.",
                        "Pass category (acc_hair, acc_head, acc_face, acc_neck, acc_body, acc_waist, acc_leg, acc_arm, acc_hand or acc_groin); asset_search rows show it as cat.");
                List<ChaListDefine.CategoryNo> cats = AccessoryCategories(ctx);
                List<int> matches = new List<int>();
                int matchRid = 0;
                string error = null;
                foreach (ChaListDefine.CategoryNo c in cats)
                {
                    try { matchRid = AssetIds.Resolve((int)c, idArg); }
                    catch (CommandException e) { error = e.Message; continue; }
                    Dictionary<int, ListInfoBase> d = lc.GetCategoryInfo(c);
                    if (d != null && d.ContainsKey(matchRid)) { matches.Add((int)c); rid = matchRid; }
                }
                if (matches.Count == 0)
                {
                    if (cats.Count == 1) RequireItem(lc, (int)cats[0], AssetIds.Resolve((int)cats[0], idArg), given);
                    throw new CommandException(ErrorCodes.NotFound, "No accessory item \"" + CardDeps.Printable(given, 80) + "\" in any accessory category.",
                        (error != null ? error + " " : "") + "Find ids with asset_search category=acc_neck (or another acc_* category).");
                }
                if (matches.Count > 1)
                {
                    List<string> names = new List<string>();
                    foreach (int m in matches) names.Add(AssetCategories.NameOf(m));
                    throw Bad("Id \"" + CardDeps.Printable(given, 80) + "\" exists in several accessory categories (" + string.Join(", ", names.ToArray()) + ").", "Pass category to say which one.");
                }
                category = matches[0];
                rid = AssetIds.Resolve(category, idArg);
                info = RequireItem(lc, category, rid, given);
                CheckSex(cc, category, info, force);
            }
            EnsureSlot(cc, slot);

            ChaFileAccessory.PartsInfo a = cc.nowCoordinate.accessory.parts[slot];
            AccSnap before = SnapAcc(cc, slot);
            a.type = category;
            a.id = rid;
            a.parentKey = release ? "" : parent;
            cc.ChangeAccessory(slot, category, rid, a.parentKey, true);

            if (release)
            {
                if (a.type != 120 || cc.objAccessory[slot] != null) { RestoreAcc(cc, slot, before, persist); throw new CommandException(ErrorCodes.Failed, "Slot " + slot + " could not be emptied."); }
                Persist(cc, persist);
                RefreshUi("accessory", slot);
                p.Undo.Push("asset.apply accessory " + slot + " (clear)", p.Clock.ElapsedMilliseconds, delegate { RestoreAcc(cc, slot, before, persist); });
                Dictionary<string, object> cleared = new Dictionary<string, object>();
                cleared["target"] = "accessory";
                cleared["slot"] = slot;
                cleared["cleared"] = true;
                cleared["persisted"] = persist;
                return cleared;
            }

            // type/id were written before the call, so they prove nothing: the loaded object and its list row do.
            ChaFileAccessory.PartsInfo now = cc.nowCoordinate.accessory.parts[slot];
            ListInfoBase loadedInfo = cc.infoAccessory[slot];
            if (cc.objAccessory[slot] == null || loadedInfo == null
                || AssetWorn.RawInt(loadedInfo, ChaListDefine.KeyType.Category, -1) != category || AssetWorn.RawInt(loadedInfo, ChaListDefine.KeyType.ID, -1) != rid)
            {
                RestoreAcc(cc, slot, before, persist);
                throw new CommandException(ErrorCodes.Failed, "The game did not load accessory " + StableOf(category, rid) + " into slot " + slot + ".",
                    "The item may need another mod or be broken. The previous slot content was restored.",
                    new Dictionary<string, object> { { "requested", StableOf(category, rid) }, { "effectiveType", now.type }, { "effective", now.type == 120 ? null : StableOf(now.type, now.id) } });
            }

            if (!keepTransform) ResetMove(now);
            // Same as the Maker UI after an item change: take the item's default colours for all four channels.
            for (int i = 0; i < 4 && i < now.color.Length; i++)
            {
                Color c = Color.white;
                cc.GetAccessoryDefaultColor(ref c, slot, i);
                now.color[i] = c;
            }
            if (colors != null)
                for (int i = 0; i < colors.Length && i < now.color.Length; i++)
                    if (colors[i].HasValue) now.color[i] = ToColor(colors[i].Value);
            bool movedLive = cc.UpdateAccessoryMoveFromInfo(slot);
            cc.ChangeAccessoryColor(slot);
            Persist(cc, persist);
            RefreshUi("accessory", slot);
            p.Undo.Push("asset.apply accessory " + slot, p.Clock.ElapsedMilliseconds, delegate { RestoreAcc(cc, slot, before, persist); });

            Dictionary<string, object> r = Result("accessory", StableOf(category, rid), rid, rid, category, info, persist);
            r["slot"] = slot;
            r["category"] = AssetCategories.NameOf(category);
            r["parent"] = now.parentKey ?? "";
            r["colors"] = ColorList(now.color);
            if (!movedLive) r["note"] = "The transform could not be applied live for this slot (slots above 19 depend on MoreAccessories); it is stored and shows after a save and reload.";
            return r;
        }

        private static List<object> ColorList(Color[] cs)
        {
            List<object> l = new List<object>();
            foreach (Color c in cs) l.Add(AssetWorn.Hex(c));
            return l;
        }

        private static void ResetMove(ChaFileAccessory.PartsInfo a)
        {
            for (int n = 0; n < 2; n++)
            {
                a.addMove[n, 0] = Vector3.zero;
                a.addMove[n, 1] = Vector3.zero;
                a.addMove[n, 2] = Vector3.one;
            }
        }

        private static void ValidateParent(string parent)
        {
            if (string.IsNullOrEmpty(parent)) return;
            string[] names = Enum.GetNames(typeof(ChaAccessoryDefine.AccessoryParentKey));
            if (Array.IndexOf(names, parent) >= 0) return;
            List<string> close = CloseMatch.Best(parent, names, 4);
            throw Bad("Unknown accessory parent \"" + CardDeps.Printable(parent, 40) + "\".",
                (close.Count > 0 ? "Did you mean " + string.Join(", ", close.ToArray()) + "? " : "") + "Valid parents: " + string.Join(", ", names) + ".");
        }

        // ------------------------------------------------------------------ colour spec for clothes

        /// <summary>Validated clothes colour request: base colours, pattern ids, pattern colours and tiling per colour layer.</summary>
        private sealed class ColorSpec
        {
            public Rgba?[] Colors;
            public int?[] Patterns;
            public Rgba?[] PatternColors;
            public Vector2?[] Tilings;

            public bool HasAny
            {
                get
                {
                    if (AnySet(Colors) || AnySet(PatternColors)) return true;
                    if (Patterns != null) foreach (int? v in Patterns) if (v.HasValue) return true;
                    if (Tilings != null) foreach (Vector2? v in Tilings) if (v.HasValue) return true;
                    return false;
                }
            }

            public static ColorSpec Parse(CommandContext ctx, ChaListControl lc)
            {
                ColorSpec s = new ColorSpec();
                s.Colors = ParseColors(ctx, "colors", 4);
                s.PatternColors = ParseColors(ctx, "pattern_colors", 4);
                List<object> pats = ctx.List("patterns");
                if (pats != null)
                {
                    if (pats.Count > 4) throw Bad("'patterns' takes at most 4 entries.", null);
                    s.Patterns = new int?[4];
                    for (int i = 0; i < pats.Count; i++)
                    {
                        if (pats[i] == null) continue;
                        string text = Convert.ToString(pats[i], System.Globalization.CultureInfo.InvariantCulture);
                        if (text.Trim().ToLowerInvariant() == "none") { s.Patterns[i] = 0; continue; }
                        int rid = AssetIds.Resolve(430, pats[i]);
                        if (rid != 0) RequireItem(lc, 430, rid, text);
                        s.Patterns[i] = rid;
                    }
                }
                List<object> tl = ctx.List("tiling");
                if (tl != null)
                {
                    if (tl.Count > 4) throw Bad("'tiling' takes at most 4 entries.", null);
                    s.Tilings = new Vector2?[4];
                    for (int i = 0; i < tl.Count; i++)
                    {
                        if (tl[i] == null) continue;
                        List<object> xy = tl[i] as List<object>;
                        if (xy == null || xy.Count != 2) throw Bad("'tiling'[" + i + "] must be [x, y] or null.", null);
                        s.Tilings[i] = new Vector2((float)CommandContext.ToDouble("tiling x", xy[0]), (float)CommandContext.ToDouble("tiling y", xy[1]));
                    }
                }
                return s;
            }

            public void Write(ChaControl cc, int kind)
            {
                ChaFileClothes.PartsInfo p = cc.nowCoordinate.clothes.parts[kind];
                for (int i = 0; i < p.colorInfo.Length; i++)
                {
                    ChaFileClothes.PartsInfo.ColorInfo ci = p.colorInfo[i];
                    if (Colors != null && i < Colors.Length && Colors[i].HasValue) ci.baseColor = ToColor(Colors[i].Value);
                    if (Patterns != null && i < Patterns.Length && Patterns[i].HasValue) ci.pattern = Patterns[i].Value;
                    if (PatternColors != null && i < PatternColors.Length && PatternColors[i].HasValue) ci.patternColor = ToColor(PatternColors[i].Value);
                    if (Tilings != null && i < Tilings.Length && Tilings[i].HasValue) ci.tiling = Tilings[i].Value;
                }
            }
        }

        // ------------------------------------------------------------------ asset.color

        public static object SetColor(Plugin p, CommandContext ctx)
        {
            ChaControl cc = Chara();
            ChaListControl lc = AssetCatalog.RequireListCtrl();
            AssetTarget t = RequireTarget(ctx);
            bool persist = ctx.Bool("persist", true);
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["target"] = t.Name;
            switch (t.Kind)
            {
                case "hair":
                    {
                        Rgba?[] colors = ParseColors(ctx, "colors", 4);
                        Rgba?[] acs = ParseColors(ctx, "accessory_colors", 4);
                        bool auto = ctx.Bool("auto_gradient", true);
                        double len = ctx.Has("length") ? ctx.Dbl("length") : -1;
                        if (ctx.Has("length") && (len < 0 || len > 1)) throw Bad("'length' must be 0..1.", null);
                        if (!AnySet(colors) && !AnySet(acs) && !ctx.Has("length")) throw Bad("Nothing to change: pass colors, accessory_colors or length.", null);
                        HairSnap before = SnapHair(cc, t.Index);
                        ApplyHairColors(cc, t.Index, colors, acs, auto);
                        if (ctx.Has("length"))
                        {
                            cc.fileHair.parts[t.Index].length = (float)len;
                            cc.ChangeSettingHairLength(t.Index);
                        }
                        RefreshUi("hair", t.Index);
                        int k = t.Index;
                        p.Undo.Push("asset.color " + t.Name, p.Clock.ElapsedMilliseconds, delegate { RestoreHair(cc, k, before); });
                        ChaFileHair.PartsInfo h = cc.fileHair.parts[k];
                        r["base"] = AssetWorn.Hex(h.baseColor);
                        r["start"] = AssetWorn.Hex(h.startColor);
                        r["end"] = AssetWorn.Hex(h.endColor);
                        r["outline"] = AssetWorn.Hex(h.outlineColor);
                        r["length"] = Math.Round(h.length, 3);
                        return r;
                    }
                case "clothes":
                case "part":
                    {
                        int kind = t.Kind == "part" ? 0 : t.Index;
                        ColorSpec cs = ColorSpec.Parse(ctx, lc);
                        if (!cs.HasAny) throw Bad("Nothing to change: pass colors, patterns, pattern_colors or tiling.", null);
                        if (kind == 0 && AssetWorn.RawInt(cc.infoClothes[0], ChaListDefine.KeyType.Kind, 0) == 0 && t.Kind == "part")
                            throw new CommandException(ErrorCodes.Conflict, "The worn top has no sub parts.", "Colour the top with target=top.");
                        ClothesSnap before = SnapClothes(cc, kind);
                        cs.Write(cc, kind);
                        RefreshClothes(cc, kind);
                        Persist(cc, persist);
                        RefreshUi("clothes", kind);
                        p.Undo.Push("asset.color " + t.Name, p.Clock.ElapsedMilliseconds, delegate { RestoreClothes(cc, kind, before, persist, false); });
                        List<object> layers = new List<object>();
                        foreach (ChaFileClothes.PartsInfo.ColorInfo ci in cc.nowCoordinate.clothes.parts[kind].colorInfo)
                        {
                            Dictionary<string, object> l = new Dictionary<string, object>();
                            l["color"] = AssetWorn.Hex(ci.baseColor);
                            if (ci.pattern > 0) { l["pattern"] = StableOf(430, ci.pattern); l["patternColor"] = AssetWorn.Hex(ci.patternColor); }
                            layers.Add(l);
                        }
                        r["layers"] = layers;
                        r["persisted"] = persist;
                        r["note"] = "Layer i is colorInfo[i]. Tops with sub parts spread their layers over the parts; verify with a capture.";
                        return r;
                    }
                default:
                    {
                        int slot = ReqIntRange(ctx, "slot", 0, 999);
                        Rgba?[] colors = ParseColors(ctx, "colors", 4);
                        if (!AnySet(colors)) throw Bad("Nothing to change: pass colors (up to 4 channels).", null);
                        if (slot >= cc.nowCoordinate.accessory.parts.Length || cc.nowCoordinate.accessory.parts[slot].type == 120)
                            throw new CommandException(ErrorCodes.Conflict, "Accessory slot " + slot + " is empty.", "Apply an accessory first (asset_apply target=accessory slot=" + slot + ").");
                        AccSnap before = SnapAcc(cc, slot);
                        ChaFileAccessory.PartsInfo a = cc.nowCoordinate.accessory.parts[slot];
                        for (int i = 0; i < colors.Length && i < a.color.Length; i++)
                            if (colors[i].HasValue) a.color[i] = ToColor(colors[i].Value);
                        cc.ChangeAccessoryColor(slot);
                        Persist(cc, persist);
                        RefreshUi("accessory", slot);
                        p.Undo.Push("asset.color accessory " + slot, p.Clock.ElapsedMilliseconds, delegate { RestoreAcc(cc, slot, before, persist); });
                        r["slot"] = slot;
                        r["colors"] = ColorList(a.color);
                        r["persisted"] = persist;
                        return r;
                    }
            }
        }

        // ------------------------------------------------------------------ accessory.set

        public static object AccessorySet(Plugin p, CommandContext ctx)
        {
            ChaControl cc = Chara();
            int slot = ReqIntRange(ctx, "slot", 0, 999);
            bool persist = ctx.Bool("persist", true);
            if (slot >= cc.nowCoordinate.accessory.parts.Length || cc.nowCoordinate.accessory.parts[slot].type == 120)
                throw new CommandException(ErrorCodes.Conflict, "Accessory slot " + slot + " is empty.", "Apply an accessory first (asset_apply target=accessory slot=" + slot + ").");
            int node = ctx.Has("node") ? ReqIntRange(ctx, "node", 0, 1) : 0;
            bool add = ctx.Bool("add", false);
            string parent = ctx.Str("parent", null);
            if (parent != null) ValidateParent(parent);
            float[] pos = Vec3(ctx, "pos"), rot = Vec3(ctx, "rot"), scl = Vec3(ctx, "scl");
            if (parent == null && pos == null && rot == null && scl == null)
                throw Bad("Nothing to change: pass parent, pos, rot or scl.", "pos is in 0.01 m units (clamped +-100), rot in degrees (whole degrees, wrapped to 0-360), scl is a factor (0.01-100).");

            ChaFileAccessory.PartsInfo a = cc.nowCoordinate.accessory.parts[slot];
            ListInfoBase info = cc.lstCtrl.GetListInfo((ChaListDefine.CategoryNo)a.type, a.id);
            if (info == null)
                throw new CommandException(ErrorCodes.Conflict, "The item in slot " + slot + " is not in the item list any more.", "Re-apply the accessory.");
            bool hidesHair = AssetWorn.RawInt(info, ChaListDefine.KeyType.HideHair, 0) == 1;

            AccSnap before = SnapAcc(cc, slot);
            List<object> clamped = new List<object>();
            if (parent != null)
            {
                if (!cc.ChangeAccessoryParent(slot, parent))
                    throw new CommandException(ErrorCodes.Conflict, "Slot " + slot + " cannot be attached to \"" + parent + "\".",
                        "The item has a fixed parent (its list Parent is 0) or the character lacks that bone. Try another parent.");
            }
            if (pos != null) WriteMove(a, node, 0, pos, add, AccessoryMath.Pos, clamped, "pos");
            if (rot != null) WriteMove(a, node, 1, rot, add, AccessoryMath.Rot, clamped, "rot");
            if (scl != null) WriteMove(a, node, 2, scl, add, AccessoryMath.Scl, clamped, "scl");
            bool live = cc.UpdateAccessoryMoveFromInfo(slot);
            Persist(cc, persist);
            RefreshUi("accessory", slot);
            AccSnap written = SnapAcc(cc, slot);
            p.Undo.PushNoted("accessory.set " + slot, p.Clock.ElapsedMilliseconds, delegate(List<string> notes)
            {
                var parts = cc.nowCoordinate.accessory.parts;
                if (slot >= parts.Length || parts[slot].type != written.Type || parts[slot].id != written.Id ||
                    parts[slot].parentKey != written.Parent)
                {
                    notes.Add("Kept the changed accessory or parent in slot " + slot + ".");
                    return;
                }
                var current = parts[slot];
                if (written.Parent != before.Parent && !cc.ChangeAccessoryParent(slot, before.Parent))
                    throw new CommandException(ErrorCodes.Conflict, "Could not restore the previous accessory parent.");
                for (int axis = 0; axis < 3; axis++)
                {
                    if (before.Move[node, axis] == written.Move[node, axis]) continue;
                    if (current.addMove[node, axis] == written.Move[node, axis]) current.addMove[node, axis] = before.Move[node, axis];
                    else notes.Add("Kept a later accessory transform in slot " + slot + ".");
                }
                cc.UpdateAccessoryMoveFromInfo(slot);
                Persist(cc, persist);
                RefreshUi("accessory", slot);
            });

            Dictionary<string, object> r = new Dictionary<string, object>();
            r["slot"] = slot;
            r["node"] = node;
            r["parent"] = a.parentKey ?? "";
            r["pos"] = AssetWorn.Vec(a.addMove[node, 0]);
            r["rot"] = AssetWorn.Vec(a.addMove[node, 1]);
            r["scl"] = AssetWorn.Vec(a.addMove[node, 2]);
            if (clamped.Count > 0) r["adjusted"] = clamped;
            if (hidesHair) r["note"] = "This item hides hair, so the game ignores its transform (it stays at the default placement).";
            else if (!live) r["note"] = "The transform could not be applied live for this slot (slots above 19 depend on MoreAccessories); it is stored and shows after a save and reload.";
            r["persisted"] = persist;
            return r;
        }

        private delegate float Rule(float current, float value, bool add);

        private static void WriteMove(ChaFileAccessory.PartsInfo a, int node, int kind, float[] v, bool add, Rule rule, List<object> clamped, string label)
        {
            Vector3 cur = a.addMove[node, kind];
            Vector3 next = new Vector3(rule(cur.x, v[0], add), rule(cur.y, v[1], add), rule(cur.z, v[2], add));
            if (!add)
            {
                if (Math.Abs(next.x - v[0]) > 0.0001f || Math.Abs(next.y - v[1]) > 0.0001f || Math.Abs(next.z - v[2]) > 0.0001f)
                    clamped.Add(new Dictionary<string, object> { { "field", label }, { "requested", AssetWorn.Vec(new Vector3(v[0], v[1], v[2])) }, { "applied", AssetWorn.Vec(next) } });
            }
            a.addMove[node, kind] = next;
        }

        internal static float[] Vec3(CommandContext ctx, string key)
        {
            List<object> l = ctx.List(key);
            if (l == null) return null;
            if (l.Count != 3) throw Bad("'" + key + "' must be [x, y, z].", null);
            float[] v = new float[3];
            for (int i = 0; i < 3; i++)
            {
                double d = CommandContext.ToDouble(key, l[i]);
                if (double.IsNaN(d) || double.IsInfinity(d)) throw Bad("'" + key + "' must contain finite numbers.", null);
                v[i] = (float)d;
            }
            return v;
        }
    }
}
