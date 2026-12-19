using System;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>One browsable list category: the AI-facing name plus the game's ChaListDefine.CategoryNo number.</summary>
    public sealed class AssetCategory
    {
        public readonly string Name;
        public readonly int No;
        public readonly string Group;
        /// <summary>How asset.apply can use it: "hair", "clothes", "part", "accessory", or null (searchable only; face/body parts are set through chara params).</summary>
        public readonly string Apply;

        public AssetCategory(string name, int no, string group, string apply)
        {
            Name = name; No = no; Group = group; Apply = apply;
        }
    }

    /// <summary>Category table (numbers verified against ChaListDefine.CategoryNo). Pure: usable without the game.</summary>
    public static class AssetCategories
    {
        public static readonly AssetCategory[] All =
        {
            new AssetCategory("head", 100, "head", null),
            new AssetCategory("hair_back", 101, "hair", "hair"),
            new AssetCategory("hair_front", 102, "hair", "hair"),
            new AssetCategory("hair_side", 103, "hair", "hair"),
            new AssetCategory("hair_extension", 104, "hair", "hair"),
            new AssetCategory("hair_gloss", 433, "hair", null),
            new AssetCategory("clothes_top", 105, "clothes", "clothes"),
            new AssetCategory("clothes_bottom", 106, "clothes", "clothes"),
            new AssetCategory("clothes_bra", 107, "clothes", "clothes"),
            new AssetCategory("clothes_panties", 108, "clothes", "clothes"),
            new AssetCategory("clothes_gloves", 109, "clothes", "clothes"),
            new AssetCategory("clothes_pantyhose", 110, "clothes", "clothes"),
            new AssetCategory("clothes_socks", 111, "clothes", "clothes"),
            new AssetCategory("clothes_shoes", 112, "clothes", "clothes"),
            new AssetCategory("top_part_sailor_a", 200, "clothes", "part"),
            new AssetCategory("top_part_sailor_b", 201, "clothes", "part"),
            new AssetCategory("top_part_sailor_c", 202, "clothes", "part"),
            new AssetCategory("top_part_jacket_a", 210, "clothes", "part"),
            new AssetCategory("top_part_jacket_b", 211, "clothes", "part"),
            new AssetCategory("top_part_jacket_c", 212, "clothes", "part"),
            new AssetCategory("clothes_pattern", 430, "clothes", null),
            new AssetCategory("clothes_emblem", 431, "clothes", null),
            new AssetCategory("acc_hair", 121, "accessory", "accessory"),
            new AssetCategory("acc_head", 122, "accessory", "accessory"),
            new AssetCategory("acc_face", 123, "accessory", "accessory"),
            new AssetCategory("acc_neck", 124, "accessory", "accessory"),
            new AssetCategory("acc_body", 125, "accessory", "accessory"),
            new AssetCategory("acc_waist", 126, "accessory", "accessory"),
            new AssetCategory("acc_leg", 127, "accessory", "accessory"),
            new AssetCategory("acc_arm", 128, "accessory", "accessory"),
            new AssetCategory("acc_hand", 129, "accessory", "accessory"),
            new AssetCategory("acc_groin", 130, "accessory", "accessory"),
            new AssetCategory("face_skin_detail", 400, "face", null),
            new AssetCategory("makeup_eyeshadow", 401, "makeup", null),
            new AssetCategory("makeup_cheek", 402, "makeup", null),
            new AssetCategory("makeup_lip", 403, "makeup", null),
            new AssetCategory("face_lipline", 404, "face", null),
            new AssetCategory("makeup_face_paint", 405, "makeup", null),
            new AssetCategory("face_eyebrow", 406, "face", null),
            new AssetCategory("face_eye_white", 407, "face", null),
            new AssetCategory("face_pupil", 408, "face", null),
            new AssetCategory("face_pupil_gradient", 409, "face", null),
            new AssetCategory("face_highlight_up", 410, "face", null),
            new AssetCategory("face_highlight_down", 411, "face", null),
            new AssetCategory("face_eyeline_up", 412, "face", null),
            new AssetCategory("face_eyeline_down", 413, "face", null),
            new AssetCategory("face_nose", 414, "face", null),
            new AssetCategory("face_mole", 415, "face", null),
            new AssetCategory("body_skin_detail", 420, "body", null),
            new AssetCategory("body_paint", 421, "body", null),
            new AssetCategory("body_sunburn", 422, "body", null),
            new AssetCategory("body_nipple", 423, "body", null),
            new AssetCategory("body_underhair", 424, "body", null),
            new AssetCategory("body_paint_layout", 3, "layout", null),
            new AssetCategory("face_paint_layout", 7, "layout", null),
            new AssetCategory("mole_layout", 8, "layout", null),
        };

        private static readonly Dictionary<string, AssetCategory> byName = BuildNameMap();
        private static readonly Dictionary<int, AssetCategory> byNo = BuildNoMap();

        // Extra spellings accepted on input (all map to a single category).
        private static readonly string[][] Aliases =
        {
            new[] { "hair_option", "hair_extension" },
            new[] { "top", "clothes_top" }, new[] { "bottom", "clothes_bottom" }, new[] { "bra", "clothes_bra" },
            new[] { "panties", "clothes_panties" }, new[] { "gloves", "clothes_gloves" }, new[] { "pantyhose", "clothes_pantyhose" },
            new[] { "socks", "clothes_socks" }, new[] { "shoes", "clothes_shoes" },
            new[] { "shoes_indoor", "clothes_shoes" }, new[] { "shoes_outdoor", "clothes_shoes" },
        };

        private static Dictionary<string, AssetCategory> BuildNameMap()
        {
            Dictionary<string, AssetCategory> d = new Dictionary<string, AssetCategory>(StringComparer.Ordinal);
            foreach (AssetCategory c in All) d[c.Name] = c;
            return d;
        }

        private static Dictionary<int, AssetCategory> BuildNoMap()
        {
            Dictionary<int, AssetCategory> d = new Dictionary<int, AssetCategory>();
            foreach (AssetCategory c in All) d[c.No] = c;
            return d;
        }

        public static AssetCategory ByNo(int no)
        {
            AssetCategory c;
            return byNo.TryGetValue(no, out c) ? c : null;
        }

        public static string NameOf(int no)
        {
            AssetCategory c = ByNo(no);
            return c != null ? c.Name : "category_" + no;
        }

        /// <summary>Single category by AI name, alias or number; null when unknown.</summary>
        public static AssetCategory Find(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string s = text.Trim().ToLowerInvariant();
            AssetCategory c;
            if (byName.TryGetValue(s, out c)) return c;
            foreach (string[] a in Aliases)
                if (a[0] == s) return byName[a[1]];
            int n;
            if (int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n)) return ByNo(n);
            return null;
        }

        /// <summary>A category, or every category of a group ("hair", "clothes", "accessory", "face", "makeup", "body", "layout").</summary>
        public static List<AssetCategory> FindMany(string text)
        {
            List<AssetCategory> r = new List<AssetCategory>();
            AssetCategory one = Find(text);
            if (one != null) { r.Add(one); return r; }
            string s = (text ?? "").Trim().ToLowerInvariant();
            if (s == "acc" || s == "accessories") s = "accessory";
            foreach (AssetCategory c in All)
                if (c.Group == s && !r.Contains(c)) r.Add(c);
            return r;
        }

        public static string KnownNames()
        {
            List<string> n = new List<string>();
            foreach (AssetCategory c in All) n.Add(c.Name);
            return string.Join(", ", n.ToArray());
        }
    }

    /// <summary>A place an asset can be applied to (asset.apply target).</summary>
    public sealed class AssetTarget
    {
        /// <summary>"hair", "clothes", "part" (top sub part) or "accessory".</summary>
        public readonly string Kind;
        /// <summary>Hair kind 0..3, ChaFileDefine.ClothesKind 0..8, or top part 0..2.</summary>
        public readonly int Index;
        /// <summary>List category of the target; 0 when it depends on the item (accessory) or the worn top (part).</summary>
        public readonly int Category;
        public readonly string Name;

        public AssetTarget(string name, string kind, int index, int category)
        {
            Name = name; Kind = kind; Index = index; Category = category;
        }

        public static readonly AssetTarget[] All =
        {
            new AssetTarget("hair_back", "hair", 0, 101),
            new AssetTarget("hair_front", "hair", 1, 102),
            new AssetTarget("hair_side", "hair", 2, 103),
            new AssetTarget("hair_extension", "hair", 3, 104),
            new AssetTarget("top", "clothes", 0, 105),
            new AssetTarget("bottom", "clothes", 1, 106),
            new AssetTarget("bra", "clothes", 2, 107),
            new AssetTarget("panties", "clothes", 3, 108),
            new AssetTarget("gloves", "clothes", 4, 109),
            new AssetTarget("pantyhose", "clothes", 5, 110),
            new AssetTarget("socks", "clothes", 6, 111),
            new AssetTarget("shoes_indoor", "clothes", 7, 112),
            new AssetTarget("shoes_outdoor", "clothes", 8, 112),
            new AssetTarget("top_part_a", "part", 0, 0),
            new AssetTarget("top_part_b", "part", 1, 0),
            new AssetTarget("top_part_c", "part", 2, 0),
            new AssetTarget("accessory", "accessory", -1, 0),
        };

        public static AssetTarget Find(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string s = text.Trim().ToLowerInvariant();
            if (s == "hair_option") s = "hair_extension";
            foreach (AssetTarget t in All) if (t.Name == s) return t;
            return null;
        }

        public static string KnownNames()
        {
            List<string> n = new List<string>();
            foreach (AssetTarget t in All) n.Add(t.Name);
            return string.Join(", ", n.ToArray());
        }

        /// <summary>Category of a top sub part for a top whose list Kind is 1 (sailor) or 2 (jacket); 0 for other tops.</summary>
        public static int PartCategory(int topKind, int partIndex)
        {
            if (partIndex < 0 || partIndex > 2) return 0;
            if (topKind == 1) return 200 + partIndex;
            if (topKind == 2) return 210 + partIndex;
            return 0;
        }
    }
}
