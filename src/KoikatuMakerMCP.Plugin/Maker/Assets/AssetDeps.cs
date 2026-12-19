using System;
using System.Collections.Generic;
using System.IO;
using ChaCustom;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>deps.list (live character) and deps.card (card file on disk, decoded without loading it).</summary>
    internal static class AssetDeps
    {
        private const int MaxItemsPerMod = 25;

        // ------------------------------------------------------------------ deps.list

        private sealed class Collector
        {
            public ChaListControl Lc;
            public List<LiveUse> Uses = new List<LiveUse>();
            public Dictionary<string, ModInfo> Mods = new Dictionary<string, ModInfo>(StringComparer.Ordinal);

            public void Add(string where, int category, int rid)
            {
                LiveUse u = new LiveUse();
                u.Where = where; u.Category = category; u.Rid = rid;
                Uses.Add(u);
                if (!LiveDeps.IsModRange(rid)) return; // base game ids cannot belong to a mod
                u.InList = Lc.GetListInfo((ChaListDefine.CategoryNo)category, rid) != null;
                if (!u.InList) return;
                SideloaderBridge.Resolved r = SideloaderBridge.Reverse(category, rid);
                if (r == null || string.IsNullOrEmpty(r.Guid)) return;
                u.Guid = r.Guid;
                u.Slot = r.Slot;
                ModInfo m;
                if (!Mods.TryGetValue(r.Guid, out m)) { m = SideloaderBridge.Mod(r.Guid, r); Mods[r.Guid] = m; }
                u.Mod = m;
            }
        }

        private static void AddCoordinate(Collector c, ChaFileCoordinate co, int index)
        {
            string o = "outfit " + index + " ";
            for (int k = 0; k < co.clothes.parts.Length && k < AssetWorn.ClothesNames.Length; k++)
            {
                ChaFileClothes.PartsInfo part = co.clothes.parts[k];
                c.Add(o + AssetWorn.ClothesNames[k], AssetWorn.ClothesCategories[k], part.id);
                foreach (ChaFileClothes.PartsInfo.ColorInfo ci in part.colorInfo) if (ci.pattern > 0) c.Add(o + AssetWorn.ClothesNames[k] + " pattern", 430, ci.pattern);
                if (part.emblemeId > 0) c.Add(o + AssetWorn.ClothesNames[k] + " emblem", 431, part.emblemeId);
                if (part.emblemeId2 > 0) c.Add(o + AssetWorn.ClothesNames[k] + " emblem", 431, part.emblemeId2);
            }
            int topKind = AssetWorn.RawInt(c.Lc.GetListInfo(ChaListDefine.CategoryNo.co_top, co.clothes.parts[0].id), ChaListDefine.KeyType.Kind, 0);
            for (int i = 0; i < co.clothes.subPartsId.Length && i < 3; i++)
            {
                int cat = AssetTarget.PartCategory(topKind, i);
                if (cat != 0) c.Add(o + "top_part_" + (char)('a' + i), cat, co.clothes.subPartsId[i]);
            }
            ChaFileAccessory.PartsInfo[] acc = co.accessory.parts;
            for (int s = 0; s < acc.Length; s++)
                if (acc[s].type != 120) c.Add(o + "accessory slot " + s, acc[s].type, acc[s].id);
            ChaFileMakeup mk = co.makeup;
            c.Add(o + "makeup eyeshadow", 401, mk.eyeshadowId);
            c.Add(o + "makeup cheek", 402, mk.cheekId);
            c.Add(o + "makeup lip", 403, mk.lipId);
            for (int i = 0; i < mk.paintId.Length; i++) c.Add(o + "makeup paint " + (i + 1), 405, mk.paintId[i]);
        }

        public static object List(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            ChaListControl lc = AssetCatalog.RequireListCtrl();
            Collector c = new Collector();
            c.Lc = lc;

            ChaFileFace f = cc.fileFace;
            c.Add("face head", 100, f.headId);
            c.Add("face skin detail", 400, f.detailId);
            c.Add("face eyebrow", 406, f.eyebrowId);
            c.Add("face nose", 414, f.noseId);
            c.Add("face highlight up", 410, f.hlUpId);
            c.Add("face highlight down", 411, f.hlDownId);
            c.Add("face eye white", 407, f.whiteId);
            c.Add("face eyeline up", 412, f.eyelineUpId);
            c.Add("face eyeline down", 413, f.eyelineDownId);
            c.Add("face mole", 415, f.moleId);
            c.Add("face lipline", 404, f.lipLineId);
            for (int i = 0; i < f.pupil.Length; i++)
            {
                c.Add("face pupil " + (i + 1), 408, f.pupil[i].id);
                c.Add("face pupil gradient " + (i + 1), 409, f.pupil[i].gradMaskId);
            }
            ChaFileBody b = cc.fileBody;
            c.Add("body skin detail", 420, b.detailId);
            c.Add("body sunburn", 422, b.sunburnId);
            c.Add("body nipple", 423, b.nipId);
            c.Add("body underhair", 424, b.underhairId);
            for (int i = 0; i < b.paintId.Length; i++)
            {
                c.Add("body paint " + (i + 1), 421, b.paintId[i]);
                c.Add("body paint layout " + (i + 1), 3, b.paintLayoutId[i]);
            }
            for (int i = 0; i < cc.fileHair.parts.Length && i < AssetWorn.HairNames.Length; i++) c.Add("hair " + AssetWorn.HairNames[i], 101 + i, cc.fileHair.parts[i].id);
            c.Add("hair gloss", 433, cc.fileHair.glossId);

            List<object> coords = new List<object>();
            int current = cc.fileStatus.coordinateType;
            ChaFileCoordinate[] all = cc.chaFile.coordinate;
            List<int> which = new List<int>();
            if (!ctx.Has("coordinate") || (ctx.Args["coordinate"] is string && (string)ctx.Args["coordinate"] == "current")) which.Add(current);
            else if (ctx.Args["coordinate"] is string && (string)ctx.Args["coordinate"] == "all") for (int i = 0; i < all.Length; i++) which.Add(i);
            else
            {
                which.Add(Bones.CoordSel.Single(ctx.Args["coordinate"], all.Length, current));
            }
            foreach (int i in which)
            {
                // The live (possibly unsaved) outfit is nowCoordinate; the other six are the saved copies.
                AddCoordinate(c, i == current ? cc.nowCoordinate : all[i], i);
                coords.Add(i);
            }

            LiveDepsResult g = LiveDeps.Group(c.Uses);
            List<object> mods = new List<object>();
            foreach (LiveDepMod m in g.Mods)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["guid"] = CardDeps.Printable(m.Mod.Guid, 100);
                if (m.Mod.Name.Length > 0) d["name"] = m.Mod.Name;
                if (m.Mod.Version.Length > 0) d["version"] = m.Mod.Version;
                if (m.Mod.Author.Length > 0) d["author"] = m.Mod.Author;
                d["installed"] = SideloaderBridge.IsInstalled(m.Mod.Guid);
                d["itemCount"] = m.Uses.Count;
                List<object> items = new List<object>();
                foreach (LiveUse u in m.Uses)
                {
                    if (items.Count >= MaxItemsPerMod) break;
                    items.Add(new Dictionary<string, object> { { "id", StableId.Format(u.Guid, u.Slot) }, { "cat", AssetCategories.NameOf(u.Category) }, { "where", u.Where } });
                }
                d["items"] = items;
                mods.Add(d);
            }
            List<object> unresolved = new List<object>();
            foreach (LiveUse u in g.Unresolved)
                unresolved.Add(new Dictionary<string, object> { { "where", u.Where }, { "cat", AssetCategories.NameOf(u.Category) }, { "rid", u.Rid }, { "reason", u.InList ? "no Sideloader mapping" : "not in the item list" } });

            Dictionary<string, object> r = new Dictionary<string, object>();
            r["coordinates"] = coords;
            r["mods"] = mods;
            r["vanillaItems"] = g.VanillaItems;
            if (unresolved.Count > 0) r["unresolved"] = unresolved;
            r["note"] = "Lists mods behind the items the character has right now. Items of a mod that was missing when a card was loaded were already replaced by defaults; run deps card on the card file to see missing mods. Names are untrusted mod text.";
            return r;
        }

        // ------------------------------------------------------------------ deps.card

        public static object Card(Plugin p, CommandContext ctx)
        {
            string full = p.Sandbox.ResolveRead(ctx.ReqStr("path"), ".png");
            FileInfo fi = new FileInfo(full);
            if (fi.Length > CardDeps.MaxCardBytes)
                throw new CommandException(ErrorCodes.BadArgs, "The card file is larger than " + (CardDeps.MaxCardBytes / (1024 * 1024)) + " MB.");
            CardDepsResult res;
            try { res = CardDeps.Decode(File.ReadAllBytes(full)); }
            catch (CardFormatException e)
            {
                throw new CommandException(ErrorCodes.BadArgs, "Cannot read this card: " + CardDeps.Printable(e.Message, 120) + ".",
                    "Only Koikatsu character cards (PNG) are supported.");
            }

            List<object> mods = new List<object>();
            List<object> missing = new List<object>();
            foreach (DepGroup g in CardDeps.Group(res.Rows))
            {
                bool installed = SideloaderBridge.IsInstalled(g.Guid);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["guid"] = CardDeps.Printable(g.Guid, 100);
                if (!string.IsNullOrEmpty(g.Name)) d["name"] = CardDeps.Printable(g.Name, 80);
                if (!string.IsNullOrEmpty(g.Author)) d["author"] = CardDeps.Printable(g.Author, 60);
                if (!string.IsNullOrEmpty(g.Website)) d["website"] = CardDeps.Printable(g.Website, 120);
                d["installed"] = installed;
                d["itemCount"] = g.Slots.Count;
                List<object> uses = new List<object>();
                foreach (string u in g.Uses) { if (uses.Count >= MaxItemsPerMod) break; uses.Add(CardDeps.Printable(u, 80)); }
                d["uses"] = uses;
                mods.Add(d);
                if (!installed) missing.Add(CardDeps.Printable(g.Guid, 100));
            }
            List<object> ext = new List<object>();
            foreach (ExtSummary e in res.ExtData)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["id"] = e.Id;
                d["version"] = e.Version;
                if (e.Hidden) d["hidden"] = true;
                ext.Add(d);
            }
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["path"] = full;
            r["cardVersion"] = res.CardVersion;
            r["mods"] = mods;
            r["missing"] = missing;
            r["extData"] = ext;
            if (res.Rows.Count == 0) r["note"] = "The card has no Sideloader resolve info: it uses only base game items, or it was saved without Sideloader.";
            else r["note"] = "installed is checked against the mods Sideloader loaded in this game launch. Names are untrusted card/mod text.";
            return r;
        }
    }
}
