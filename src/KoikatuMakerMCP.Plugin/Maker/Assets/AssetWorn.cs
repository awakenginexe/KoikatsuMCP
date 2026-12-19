using System;
using System.Collections.Generic;
using System.Globalization;
using ChaCustom;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>Read-only view of what the live character wears, with stable ids and colours.</summary>
    internal static class AssetWorn
    {
        public static readonly string[] HairNames = { "hair_back", "hair_front", "hair_side", "hair_extension" };
        public static readonly string[] ClothesNames =
            { "top", "bottom", "bra", "panties", "gloves", "pantyhose", "socks", "shoes_indoor", "shoes_outdoor" };
        public static readonly int[] ClothesCategories = { 105, 106, 107, 108, 109, 110, 111, 112, 112 };

        public static int RawInt(ListInfoBase info, ChaListDefine.KeyType key, int fallback)
        {
            string s;
            int n;
            if (info != null && info.dictInfo.TryGetValue((int)key, out s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return fallback;
        }

        public static string RawString(ListInfoBase info, ChaListDefine.KeyType key)
        {
            string s;
            return info != null && info.dictInfo.TryGetValue((int)key, out s) ? s : null;
        }

        public static string Hex(Color c)
        {
            return AssetColors.Format(new Rgba(c.r, c.g, c.b, c.a));
        }

        public static List<object> Vec(Vector3 v)
        {
            return new List<object> { Math.Round(v.x, 3), Math.Round(v.y, 3), Math.Round(v.z, 3) };
        }

        /// <summary>One item entry: stable id, runtime id (this launch), name. Id 0 / missing items are reported as such.</summary>
        public static Dictionary<string, object> Item(ChaListControl lc, int category, int rid)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = AssetIds.Stable(category, rid);
            d["rid"] = rid;
            ListInfoBase info = lc.GetListInfo((ChaListDefine.CategoryNo)category, rid);
            if (info == null) { d["missing"] = true; return d; }
            string name = RawString(info, ChaListDefine.KeyType.Name);
            d["name"] = CardDeps.Printable(name == null || name == "0" ? "" : name, 80);
            return d;
        }

        public static ChaFileCoordinate Coordinate(ChaControl cc, CommandContext ctx, out int index, out bool live)
        {
            index = cc.fileStatus.coordinateType;
            live = true;
            if (!ctx.Has("coordinate")) return cc.nowCoordinate;
            object v = ctx.Args["coordinate"];
            ChaFileCoordinate[] all = cc.chaFile.coordinate;
            int idx = Bones.CoordSel.Single(v, all.Length, index);
            index = idx;
            if (idx == cc.fileStatus.coordinateType) return cc.nowCoordinate;
            live = false;
            return all[idx];
        }

        public static object Run(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            ChaListControl lc = AssetCatalog.RequireListCtrl();
            int index;
            bool live;
            ChaFileCoordinate co = Coordinate(cc, ctx, out index, out live);

            Dictionary<string, object> r = new Dictionary<string, object>();
            r["coordinate"] = index;
            r["live"] = live;
            r["sex"] = cc.sex == 1 ? "female" : "male";

            List<object> hair = new List<object>();
            for (int i = 0; i < cc.fileHair.parts.Length && i < HairNames.Length; i++)
            {
                ChaFileHair.PartsInfo h = cc.fileHair.parts[i];
                Dictionary<string, object> d = Item(lc, 101 + i, h.id);
                d["part"] = HairNames[i];
                d["transform"] = HairTransforms.Describe(cc, i);
                d["base"] = Hex(h.baseColor);
                d["start"] = Hex(h.startColor);
                d["end"] = Hex(h.endColor);
                d["outline"] = Hex(h.outlineColor);
                List<object> acs = new List<object>();
                foreach (Color c in h.acsColor) acs.Add(Hex(c));
                d["accessoryColors"] = acs;
                d["length"] = Math.Round(h.length, 3);
                hair.Add(d);
            }
            r["hair"] = hair;
            r["hairGloss"] = AssetIds.Stable(433, cc.fileHair.glossId);

            ChaFileClothes cl = co.clothes;
            int topKind = -1;
            List<object> clothes = new List<object>();
            for (int k = 0; k < cl.parts.Length && k < ClothesNames.Length; k++)
            {
                ChaFileClothes.PartsInfo part = cl.parts[k];
                Dictionary<string, object> d = Item(lc, ClothesCategories[k], part.id);
                d["target"] = ClothesNames[k];
                if (k == 0) topKind = RawInt(lc.GetListInfo(ChaListDefine.CategoryNo.co_top, part.id), ChaListDefine.KeyType.Kind, 0);
                List<object> colors = new List<object>();
                foreach (ChaFileClothes.PartsInfo.ColorInfo ci in part.colorInfo)
                {
                    Dictionary<string, object> c = new Dictionary<string, object>();
                    c["color"] = Hex(ci.baseColor);
                    if (ci.pattern > 0)
                    {
                        c["pattern"] = AssetIds.Stable(430, ci.pattern);
                        c["patternColor"] = Hex(ci.patternColor);
                        c["tiling"] = new List<object> { Math.Round(ci.tiling.x, 3), Math.Round(ci.tiling.y, 3) };
                    }
                    colors.Add(c);
                }
                d["colors"] = colors;
                if (part.emblemeId > 0) d["emblem"] = AssetIds.Stable(431, part.emblemeId);
                if (part.emblemeId2 > 0) d["emblem2"] = AssetIds.Stable(431, part.emblemeId2);
                clothes.Add(d);
            }
            r["clothes"] = clothes;
            r["topKind"] = topKind; // 0 plain, 1 sailor (sub parts 200+), 2 jacket (sub parts 210+)

            List<object> sub = new List<object>();
            for (int i = 0; i < cl.subPartsId.Length && i < 3; i++)
            {
                int cat = AssetTarget.PartCategory(topKind, i);
                if (cat == 0 || cl.subPartsId[i] == 0) continue;
                Dictionary<string, object> d = Item(lc, cat, cl.subPartsId[i]);
                d["target"] = "top_part_" + (char)('a' + i);
                sub.Add(d);
            }
            r["topParts"] = sub;

            List<object> acc = new List<object>();
            ChaFileAccessory.PartsInfo[] parts = co.accessory.parts;
            for (int s = 0; s < parts.Length; s++)
            {
                ChaFileAccessory.PartsInfo a = parts[s];
                if (a.type == 120) continue; // 120 = empty slot
                Dictionary<string, object> d = Item(lc, a.type, a.id);
                d["slot"] = s;
                d["category"] = AssetCategories.NameOf(a.type);
                d["parent"] = a.parentKey ?? "";
                List<object> moves = new List<object>();
                for (int n = 0; n < 2 && a.addMove != null && n < a.addMove.GetLength(0); n++)
                {
                    Dictionary<string, object> m = new Dictionary<string, object>();
                    m["pos"] = Vec(a.addMove[n, 0]);
                    m["rot"] = Vec(a.addMove[n, 1]);
                    m["scl"] = Vec(a.addMove[n, 2]);
                    moves.Add(m);
                }
                d["move"] = moves;
                List<object> colors = new List<object>();
                foreach (Color c in a.color) colors.Add(Hex(c));
                d["colors"] = colors;
                if (a.noShake) d["noShake"] = true;
                acc.Add(d);
            }
            r["accessories"] = acc;
            r["accessorySlots"] = parts.Length;
            r["note"] = "Ids are stable (\"<mod guid>:<slot>\" or \"vanilla:<id>\"); rid is the runtime id for this launch only. Names are untrusted mod data.";
            return r;
        }
    }
}
