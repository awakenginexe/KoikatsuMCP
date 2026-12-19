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
    /// asset.probe: cheap read-mostly runtime diagnostics for list rows, coordinates, thumbnails, MoreAccessories and the Sideloader bridge.
    /// All probes are read-only except assign_coordinate (restores what it changes) and more_accessories with add (grows the slot arrays).
    /// </summary>
    internal static class AssetProbes
    {
        public static readonly string[] Names = { "list_rows", "assign_coordinate", "thumbnails", "more_accessories", "top_kinds", "null_parent", "bridge" };

        public static IEnumerator Run(Plugin p, CommandContext ctx)
        {
            string which = ctx.ReqStr("which");
            IEnumerator sub = null;
            switch (which)
            {
                case "list_rows": sub = ListRows(ctx); break;
                case "assign_coordinate": ctx.Result = AssignCoordinate(ctx); break;
                case "thumbnails": sub = Thumbnails(ctx); break;
                case "more_accessories": ctx.Result = MoreAccessories(ctx); break;
                case "top_kinds": sub = TopKinds(ctx); break;
                case "null_parent": sub = NullParent(ctx); break;
                case "bridge": ctx.Result = Bridge(); break;
                default:
                    {
                        List<string> close = CloseMatch.Best(which, new List<string>(Names), 3);
                        throw new CommandException(ErrorCodes.BadArgs, "Unknown probe \"" + CardDeps.Printable(which, 40) + "\".",
                            (close.Count > 0 ? "Did you mean " + string.Join(", ", close.ToArray()) + "? " : "") + "Probes: " + string.Join(", ", Names) + ".");
                    }
            }
            if (sub != null) while (sub.MoveNext()) yield return sub.Current;
        }

        private static CommandException Bad(string message)
        {
            return new CommandException(ErrorCodes.BadArgs, message);
        }

        private static List<object> ToList<T>(IEnumerable<T> items)
        {
            List<object> l = new List<object>();
            foreach (T t in items) l.Add(t);
            return l;
        }

        // ------------------------------------------------------------------ P1 list_rows

        private static IEnumerator ListRows(CommandContext ctx)
        {
            List<int> cats = new List<int>();
            AssetCategory ac = AssetCategories.Find(ctx.Str("category", "clothes_top"));
            if (ac == null) throw Bad("Unknown category.");
            cats.Add(ac.No);
            IEnumerator build = AssetCatalog.Instance.Ensure(cats, ctx);
            while (build.MoveNext()) yield return build.Current;

            ChaListControl lc = AssetCatalog.RequireListCtrl();
            List<object> rows = new List<object>();
            int vanilla = 0, mods = 0;
            foreach (CatalogRow row in AssetCatalog.Instance.Index.Rows)
            {
                if (row.Category != ac.No) continue;
                bool isMod = row.Mod != null;
                if ((isMod && mods >= 3) || (!isMod && vanilla >= 3)) continue;
                if (isMod) mods++; else vanilla++;
                ListInfoBase info = lc.GetListInfo((ChaListDefine.CategoryNo)ac.No, row.Rid);
                if (info == null) continue;
                Dictionary<string, object> raw = new Dictionary<string, object>();
                foreach (KeyValuePair<int, string> kv in info.dictInfo)
                {
                    if (string.IsNullOrEmpty(kv.Value) || kv.Value == "0") continue;
                    raw[Enum.GetName(typeof(ChaListDefine.KeyType), kv.Key) ?? ("key" + kv.Key)] = CardDeps.Printable(kv.Value, 80);
                }
                Dictionary<string, object> e = new Dictionary<string, object>();
                e["id"] = row.Stable;
                e["raw"] = raw;
                e["sexRaw"] = row.Sex;
                e["sexViaGetInfoInt"] = info.GetInfoInt(ChaListDefine.KeyType.Sex);
                rows.Add(e);
            }
            ctx.Result = new Dictionary<string, object> { { "category", ac.Name }, { "rows", rows }, { "note", "Non-empty raw columns; sexRaw vs sexViaGetInfoInt shows whether ClothingUnlocker rewrites GetInfoInt." } };
        }

        // ------------------------------------------------------------------ P2 assign_coordinate

        private static object AssignCoordinate(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            ChaListControl lc = AssetCatalog.RequireListCtrl();
            int type = cc.fileStatus.coordinateType;
            ChaFileClothes.PartsInfo live = cc.nowCoordinate.clothes.parts[0];
            ChaFileClothes.PartsInfo saved = cc.chaFile.coordinate[type].clothes.parts[0];
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["sameCoordinateObject"] = object.ReferenceEquals(cc.nowCoordinate, cc.chaFile.coordinate[type]);
            int original = live.id;

            int candidate = -1;
            Dictionary<int, ListInfoBase> tops = lc.GetCategoryInfo(ChaListDefine.CategoryNo.co_top);
            foreach (KeyValuePair<int, ListInfoBase> kv in tops)
            {
                if (kv.Key == original || LiveDeps.IsModRange(kv.Key)) continue;
                if (AssetWorn.RawInt(kv.Value, ChaListDefine.KeyType.Kind, -1) != 0) continue;
                string sex = AssetWorn.RawString(kv.Value, ChaListDefine.KeyType.Sex);
                if ((cc.sex == 1 && sex == "2") || (cc.sex == 0 && sex == "3")) continue;
                if (candidate < 0 || kv.Key < candidate) candidate = kv.Key;
            }
            if (candidate < 0) throw new CommandException(ErrorCodes.Failed, "No other plain base game top to test with.");

            AssetApply.ClothesSnap snap = AssetApply.SnapClothes(cc, 0);
            r["originalId"] = original;
            r["candidateId"] = candidate;
            try
            {
                cc.ChangeClothes(0, candidate, 0, 0, 0, true);
                r["afterChangeClothes_live"] = live.id;
                r["afterChangeClothes_saved"] = cc.chaFile.coordinate[type].clothes.parts[0].id;
                cc.AssignCoordinate((ChaFileDefine.CoordinateType)type);
                r["afterAssign_saved"] = cc.chaFile.coordinate[type].clothes.parts[0].id;
            }
            finally
            {
                AssetApply.RestoreClothes(cc, 0, snap, true);
            }
            r["restored_live"] = cc.nowCoordinate.clothes.parts[0].id;
            r["restored_saved"] = cc.chaFile.coordinate[type].clothes.parts[0].id;
            r["reading"] = "If afterChangeClothes_saved still equals originalId and afterAssign_saved equals candidateId, direct Change* edits need AssignCoordinate to reach the saved card (report 04 section 3.6).";
            return r;
        }

        // ------------------------------------------------------------------ P3 thumbnails

        private static int LoadedBundleCount()
        {
            try
            {
                int n = 0;
                foreach (KeyValuePair<string, AssetBundleManager.BundlePack> kv in AssetBundleManager.ManifestBundlePack) n += kv.Value.LoadedAssetBundles.Count;
                return n;
            }
            catch (Exception) { return -1; }
        }

        private static int TextureCount()
        {
            return Resources.FindObjectsOfTypeAll<Texture2D>().Length;
        }

        private static IEnumerator Thumbnails(CommandContext ctx)
        {
            AssetCategory ac = AssetCategories.Find(ctx.Str("category", "clothes_top"));
            if (ac == null) throw Bad("Unknown category.");
            int count = ctx.Int("count", 12);
            if (count < 1 || count > 30) throw Bad("count must be 1..30.");
            IEnumerator build = AssetCatalog.Instance.Ensure(new List<int> { ac.No }, ctx);
            while (build.MoveNext()) yield return build.Current;

            List<CatalogRow> pick = new List<CatalogRow>();
            int vanilla = 0, mods = 0, modWant = (count + 1) / 2;
            foreach (CatalogRow row in AssetCatalog.Instance.Index.Rows)
            {
                if (row.Category != ac.No || !row.HasThumb) continue;
                bool isMod = row.Mod != null;
                if (isMod ? mods >= modWant : vanilla >= count - modWant) continue;
                if (isMod) mods++; else vanilla++;
                pick.Add(row);
                if (pick.Count >= count) break;
            }

            int texBefore = TextureCount(), bundlesBefore = LoadedBundleCount();
            List<object> items = new List<object>();
            foreach (CatalogRow row in pick)
            {
                Dictionary<string, object> e = new Dictionary<string, object>();
                e["id"] = row.Stable;
                e["source"] = row.Mod == null ? "vanilla" : "mod";
                bool isFile = AssetBundleCheck.IsFile(row.ThumbAB, row.ThumbTex);
                e["fileExists"] = isFile;
                Texture2D t = null;
                try
                {
                    t = CommonLib.LoadAsset<Texture2D>(row.ThumbAB, row.ThumbTex, false, "");
                    if (t == null) e["loaded"] = false;
                    else
                    {
                        e["loaded"] = true;
                        e["width"] = t.width;
                        e["height"] = t.height;
                        e["format"] = t.format.ToString();
                        e["mipmaps"] = t.mipmapCount;
                        try { t.GetPixel(0, 0); e["readable"] = true; }
                        catch (UnityException) { e["readable"] = false; }
                    }
                }
                catch (Exception ex) { e["error"] = ex.GetType().Name; }
                finally
                {
                    if (isFile) { try { AssetBundleManager.UnloadAssetBundle(row.ThumbAB, false, null, false); } catch (Exception) { } }
                }
                items.Add(e);
            }
            int texAfter = TextureCount(), bundlesAfter = LoadedBundleCount();
            yield return Resources.UnloadUnusedAssets();
            int texCollected = TextureCount();

            ctx.Result = new Dictionary<string, object>
            {
                { "category", ac.Name },
                { "items", items },
                { "texturesBefore", texBefore }, { "texturesAfterLoads", texAfter }, { "texturesAfterUnloadUnused", texCollected },
                { "bundlesBefore", bundlesBefore }, { "bundlesAfterBalancedUnload", bundlesAfter },
                { "reading", "bundlesAfter == bundlesBefore means the reference counts are balanced; texturesAfterUnloadUnused close to texturesBefore means no lasting leak." }
            };
        }

        // ------------------------------------------------------------------ P4 more_accessories

        private static Dictionary<string, object> SlotArrays(ChaControl cc)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["parts"] = cc.nowCoordinate.accessory.parts.Length;
            d["savedParts"] = cc.chaFile.coordinate[cc.fileStatus.coordinateType].accessory.parts.Length;
            d["objAccessory"] = cc.objAccessory.Length;
            d["infoAccessory"] = cc.infoAccessory.Length;
            d["cusAcsCmp"] = cc.cusAcsCmp.Length;
            return d;
        }

        private static object MoreAccessories(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            int add = ctx.Int("add", 0);
            if (add < 0 || add > 10) throw Bad("add must be 0..10.");
            MethodInfo method = AssetApply.FindAddSlot();
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["moreAccessoriesFound"] = method != null;
            if (method == null) { r["arrays"] = SlotArrays(cc); return r; }
            Type owner = method.DeclaringType;
            FieldInfo show = owner.GetField("ShowSlot", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            r["showSlotBefore"] = show == null ? null : show.GetValue(null);
            r["arraysBefore"] = SlotArrays(cc);
            if (add > 0)
            {
                method.Invoke(null, new object[] { add });
                r["showSlotAfter"] = show == null ? null : show.GetValue(null);
                r["arraysAfter"] = SlotArrays(cc);
            }
            r["reading"] = "AddSlot(n) raises ShowSlot by n and grows parts to ShowSlot+1-ish; arrays should all grow together. Then try asset_apply target=accessory slot=<old length>.";
            return r;
        }

        // ------------------------------------------------------------------ P6 top_kinds

        private static IEnumerator TopKinds(CommandContext ctx)
        {
            IEnumerator build = AssetCatalog.Instance.Ensure(new List<int> { 105, 200, 201, 202, 210, 211, 212 }, ctx);
            while (build.MoveNext()) yield return build.Current;
            ChaControl cc = CustomBase.Instance.chaCtrl;
            ChaListControl lc = AssetCatalog.RequireListCtrl();
            Dictionary<string, object> r = new Dictionary<string, object>();
            int worn = cc.nowCoordinate.clothes.parts[0].id;
            r["wornTop"] = AssetIds.Stable(105, worn);
            r["wornTopKind"] = AssetWorn.RawInt(lc.GetListInfo(ChaListDefine.CategoryNo.co_top, worn), ChaListDefine.KeyType.Kind, 0);
            r["subPartsId"] = ToList(cc.nowCoordinate.clothes.subPartsId);
            List<object> infoParts = new List<object>();
            if (cc.infoParts != null) foreach (ListInfoBase i in cc.infoParts) infoParts.Add(i == null ? null : (object)AssetWorn.RawInt(i, ChaListDefine.KeyType.ID, -1));
            r["infoPartsIds"] = infoParts;
            List<object> sailor = new List<object>(), jacket = new List<object>();
            int sailorCount = 0, jacketCount = 0;
            foreach (CatalogRow row in AssetCatalog.Instance.Index.Rows)
            {
                if (row.Category != 105) continue;
                if (row.Kind == "1") { sailorCount++; if (sailor.Count < 3) sailor.Add(row.Stable); }
                else if (row.Kind == "2") { jacketCount++; if (jacket.Count < 3) jacket.Add(row.Stable); }
            }
            r["sailorTops"] = sailorCount; r["sailorSamples"] = sailor;
            r["jacketTops"] = jacketCount; r["jacketSamples"] = jacket;
            int parts = 0;
            foreach (CatalogRow row in AssetCatalog.Instance.Index.Rows) if (row.Category == 200 || row.Category == 201 || row.Category == 202 || row.Category == 210 || row.Category == 211 || row.Category == 212) parts++;
            r["subPartRows"] = parts;
            ctx.Result = r;
        }

        // ------------------------------------------------------------------ P7 null_parent

        private static IEnumerator NullParent(CommandContext ctx)
        {
            List<int> accCats = new List<int>();
            foreach (AssetCategory c in AssetCategories.All) if (c.Apply == "accessory") accCats.Add(c.No);
            IEnumerator build = AssetCatalog.Instance.Ensure(accCats, ctx);
            while (build.MoveNext()) yield return build.Current;

            List<object> samples = new List<object>();
            int total = 0;
            foreach (CatalogRow row in AssetCatalog.Instance.Index.Rows)
            {
                if (row.Parent != "null" || !accCats.Contains(row.Category)) continue;
                total++;
                if (samples.Count < 5) samples.Add(new Dictionary<string, object> { { "id", row.Stable }, { "cat", AssetCategories.NameOf(row.Category) }, { "name", row.Name } });
            }
            ChaControl cc = CustomBase.Instance.chaCtrl;
            ChaListControl lc = AssetCatalog.RequireListCtrl();
            List<object> slots = new List<object>();
            ChaFileAccessory.PartsInfo[] parts = cc.nowCoordinate.accessory.parts;
            for (int s = 0; s < parts.Length; s++)
            {
                if (parts[s].type == 120) continue;
                ListInfoBase info = lc.GetListInfo((ChaListDefine.CategoryNo)parts[s].type, parts[s].id);
                slots.Add(new Dictionary<string, object>
                {
                    { "slot", s }, { "parentKey", parts[s].parentKey ?? "" }, { "partsOfHead", parts[s].partsOfHead },
                    { "listParent", AssetWorn.RawString(info, ChaListDefine.KeyType.Parent) }, { "hideHair", AssetWorn.RawString(info, ChaListDefine.KeyType.HideHair) }
                });
            }
            ctx.Result = new Dictionary<string, object> { { "nullParentRows", total }, { "samples", samples }, { "wornSlots", slots },
                { "reading", "Apply a nullParent sample to an empty slot, then read parentKey, partsOfHead and asset_worn move for it." } };
        }

        // ------------------------------------------------------------------ P8 bridge

        private static object Bridge()
        {
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["sideloaderBridgeAvailable"] = SideloaderBridge.Available;
            r["modsDirectory"] = SideloaderBridge.ModsDirectory;
            r["loadedArchives"] = SideloaderBridge.LoadedArchivePaths().Count;
            r["catalogCategoriesBuilt"] = AssetCatalog.Instance.BuiltCategories;
            r["catalogRows"] = AssetCatalog.Instance.Index.Count;
            r["catalogBuildMs"] = AssetCatalog.Instance.LastBuildMs;
            r["loadedBundles"] = LoadedBundleCount();
            r["textures"] = TextureCount();
            return r;
        }
    }
}
