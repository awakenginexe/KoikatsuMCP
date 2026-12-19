using System;
using System.Collections.Generic;
using System.Globalization;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>A zipmod as far as the catalog needs it. All text is untrusted author data.</summary>
    public sealed class ModInfo
    {
        public readonly string Guid;
        public readonly string Name;
        public readonly string Version;
        public readonly string Author;
        public readonly string GuidLower, NameLower, AuthorLower;

        public ModInfo(string guid, string name, string version, string author)
        {
            Guid = guid ?? ""; Name = name ?? ""; Version = version ?? ""; Author = author ?? "";
            GuidLower = Guid.ToLowerInvariant(); NameLower = Name.ToLowerInvariant(); AuthorLower = Author.ToLowerInvariant();
        }
    }

    /// <summary>One list row (raw strings from ListInfoBase.dictInfo, never GetInfoInt: ClothingUnlocker patches that).</summary>
    public sealed class CatalogRow
    {
        public int Category;
        /// <summary>Runtime list id (valid this launch only).</summary>
        public int Rid;
        /// <summary>Null for vanilla rows.</summary>
        public ModInfo Mod;
        /// <summary>Slot in the mod's CSV (or the list id for vanilla rows).</summary>
        public int Slot;
        public string Stable;
        public string Name;
        public string NameLower;
        public string Sex, Kind, Parent, HideHair, StateType, Coordinate, NotBra, ThumbAB, ThumbTex;

        public string Guid { get { return Mod == null ? null : Mod.Guid; } }

        public bool HasThumb { get { return Usable(ThumbAB) && Usable(ThumbTex); } }

        public static bool Usable(string v) { return !string.IsNullOrEmpty(v) && v != "0"; }

        /// <summary>"female" (card sex 1 only), "male" (card sex 0 only) or "both", from the raw Sex column (3 = female only, 2 = male only).</summary>
        public string UsableBy
        {
            get { return Sex == "3" ? "female" : Sex == "2" ? "male" : "both"; }
        }

        /// <summary>Compact JSON row for search results and legends.</summary>
        public Dictionary<string, object> ToCompact()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = Stable;
            d["cat"] = AssetCategories.NameOf(Category);
            d["name"] = Name;
            if (Mod != null && Mod.Name.Length > 0) d["mod"] = Mod.Name;
            d["rid"] = Rid;
            if (Usable(Parent) && Parent != "none") d["parent"] = Parent;
            if (UsableBy != "both") d["usableBy"] = UsableBy;
            if (!HasThumb) d["thumb"] = false;
            return d;
        }
    }

    public sealed class CatalogQuery
    {
        /// <summary>Category numbers to search; null = every category.</summary>
        public List<int> Categories;
        public string Text;
        /// <summary>"all" (default), "vanilla", "mod", or a mod GUID.</summary>
        public string Source;
        /// <summary>Substring of mod name, GUID or author.</summary>
        public string Mod;
        /// <summary>"female", "male" or "any" (default): hides rows the card sex cannot use.</summary>
        public string Sex;
        public int Offset;
        public int Limit = 20;
    }

    public sealed class CatalogResult
    {
        public int Total;
        public List<CatalogRow> Rows = new List<CatalogRow>();
    }

    /// <summary>In-memory row store with filter, ranking and paging (pure logic; the game fills it).</summary>
    public sealed class CatalogIndex
    {
        private readonly List<CatalogRow> rows = new List<CatalogRow>();
        private readonly Dictionary<long, CatalogRow> byKey = new Dictionary<long, CatalogRow>();
        private readonly Dictionary<string, CatalogRow> byStable = new Dictionary<string, CatalogRow>(StringComparer.Ordinal);

        public int Count { get { return rows.Count; } }

        public IList<CatalogRow> Rows { get { return rows; } }

        private static long Key(int cat, int rid) { return ((long)cat << 32) | (uint)rid; }

        public void Add(CatalogRow r)
        {
            rows.Add(r);
            byKey[Key(r.Category, r.Rid)] = r;
            byStable[r.Category.ToString(CultureInfo.InvariantCulture) + "|" + r.Stable] = r;
        }

        /// <summary>Stable order: category, vanilla before mods, then GUID and slot.</summary>
        public void Seal()
        {
            rows.Sort(delegate(CatalogRow a, CatalogRow b)
            {
                int c = a.Category.CompareTo(b.Category);
                if (c != 0) return c;
                bool av = a.Mod == null, bv = b.Mod == null;
                if (av != bv) return av ? -1 : 1;
                if (!av)
                {
                    c = string.CompareOrdinal(a.Mod.Guid, b.Mod.Guid);
                    if (c != 0) return c;
                }
                return a.Slot.CompareTo(b.Slot);
            });
        }

        public CatalogRow Get(int category, int rid)
        {
            CatalogRow r;
            return byKey.TryGetValue(Key(category, rid), out r) ? r : null;
        }

        public CatalogRow GetByStable(int category, string stable)
        {
            CatalogRow r;
            return byStable.TryGetValue(category.ToString(CultureInfo.InvariantCulture) + "|" + stable, out r) ? r : null;
        }

        public int CountIn(int category, bool? modRows)
        {
            int n = 0;
            foreach (CatalogRow r in rows)
            {
                if (r.Category != category) continue;
                if (modRows.HasValue && (r.Mod != null) != modRows.Value) continue;
                n++;
            }
            return n;
        }

        public CatalogResult Search(CatalogQuery q)
        {
            HashSet<int> cats = null;
            if (q.Categories != null) cats = new HashSet<int>(q.Categories);
            string[] tokens = Tokens(q.Text);
            string whole = string.Join(" ", tokens);
            string source = (q.Source ?? "all").Trim();
            string mod = string.IsNullOrEmpty(q.Mod) ? null : q.Mod.Trim().ToLowerInvariant();
            string sex = (q.Sex ?? "any").Trim().ToLowerInvariant();

            List<KeyValuePair<int, CatalogRow>> hits = new List<KeyValuePair<int, CatalogRow>>();
            foreach (CatalogRow r in rows)
            {
                if (cats != null && !cats.Contains(r.Category)) continue;
                if (!SourceMatches(r, source)) continue;
                if (mod != null && (r.Mod == null || !(r.Mod.NameLower.Contains(mod) || r.Mod.GuidLower.Contains(mod) || r.Mod.AuthorLower.Contains(mod)))) continue;
                if (sex == "female" && r.Sex == "2") continue;
                if (sex == "male" && r.Sex == "3") continue;
                int score = tokens.Length == 0 ? 0 : Rank(r, tokens, whole);
                if (score < 0) continue;
                hits.Add(new KeyValuePair<int, CatalogRow>(score, r));
            }

            if (tokens.Length > 0)
            {
                // List.Sort is unstable; the original index breaks ties so equal scores keep the stable catalog order.
                Dictionary<CatalogRow, int> order = new Dictionary<CatalogRow, int>();
                for (int i = 0; i < hits.Count; i++) order[hits[i].Value] = i;
                hits.Sort(delegate(KeyValuePair<int, CatalogRow> a, KeyValuePair<int, CatalogRow> b)
                {
                    int c = b.Key.CompareTo(a.Key);
                    return c != 0 ? c : order[a.Value].CompareTo(order[b.Value]);
                });
            }

            CatalogResult res = new CatalogResult();
            res.Total = hits.Count;
            int off = Math.Max(0, q.Offset), lim = Math.Max(0, q.Limit);
            for (int i = off; i < hits.Count && res.Rows.Count < lim; i++) res.Rows.Add(hits[i].Value);
            return res;
        }

        private static bool SourceMatches(CatalogRow r, string source)
        {
            if (source.Length == 0 || string.Equals(source, "all", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(source, "vanilla", StringComparison.OrdinalIgnoreCase)) return r.Mod == null;
            if (string.Equals(source, "mod", StringComparison.OrdinalIgnoreCase)) return r.Mod != null;
            return r.Mod != null && string.Equals(r.Mod.Guid, source, StringComparison.OrdinalIgnoreCase);
        }

        public static string[] Tokens(string text)
        {
            if (string.IsNullOrEmpty(text)) return new string[0];
            return text.Trim().ToLowerInvariant().Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Every token must hit some field; the score favours name hits over mod and id hits. -1 = no match.</summary>
        public static int Rank(CatalogRow r, string[] tokens, string whole)
        {
            int score = 0;
            if (r.NameLower == whole) score += 100;
            else if (r.NameLower.StartsWith(whole, StringComparison.Ordinal)) score += 50;
            string stableLower = r.Stable.ToLowerInvariant();
            foreach (string t in tokens)
            {
                int best = 0;
                if (r.NameLower.Contains(t)) best = WordStart(r.NameLower, t) ? 40 : 30;
                if (stableLower == t) best = Math.Max(best, 60);
                else if (stableLower.Contains(t)) best = Math.Max(best, 20);
                if (r.Mod != null)
                {
                    if (r.Mod.NameLower.Contains(t)) best = Math.Max(best, 15);
                    if (r.Mod.GuidLower.Contains(t)) best = Math.Max(best, 12);
                    if (r.Mod.AuthorLower.Contains(t)) best = Math.Max(best, 8);
                }
                if (r.Parent != null && r.Parent.Contains(t)) best = Math.Max(best, 10);
                if (best == 0) return -1;
                score += best;
            }
            return score;
        }

        private static bool WordStart(string haystack, string token)
        {
            int i = haystack.IndexOf(token, StringComparison.Ordinal);
            while (i >= 0)
            {
                if (i == 0 || !char.IsLetterOrDigit(haystack[i - 1])) return true;
                i = haystack.IndexOf(token, i + 1, StringComparison.Ordinal);
            }
            return false;
        }
    }

    /// <summary>"Did you mean" support for ids and names that do not exist.</summary>
    public static class CloseMatch
    {
        public static List<string> Best(string input, IEnumerable<string> candidates, int max)
        {
            string a = (input ?? "").ToLowerInvariant();
            List<KeyValuePair<int, string>> scored = new List<KeyValuePair<int, string>>();
            foreach (string c in candidates)
            {
                if (c == null) continue;
                string b = c.ToLowerInvariant();
                int d = Distance(a, b);
                // Substring relations are the typical typo class ("eyebrow" vs "face_eyebrow"): rank them first.
                if (a.Length > 0 && (b.Contains(a) || a.Contains(b))) d = Math.Min(d, 1 + Math.Abs(a.Length - b.Length) / 4);
                if (d <= Math.Max(2, a.Length / 2)) scored.Add(new KeyValuePair<int, string>(d, c));
            }
            scored.Sort(delegate(KeyValuePair<int, string> x, KeyValuePair<int, string> y)
            {
                int cmp = x.Key.CompareTo(y.Key);
                return cmp != 0 ? cmp : string.CompareOrdinal(x.Value, y.Value);
            });
            List<string> res = new List<string>();
            for (int i = 0; i < scored.Count && res.Count < max; i++) res.Add(scored[i].Value);
            return res;
        }

        public static int Distance(string a, string b)
        {
            if (a.Length == 0) return b.Length;
            if (b.Length == 0) return a.Length;
            int[] prev = new int[b.Length + 1], cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }
                int[] t = prev; prev = cur; cur = t;
            }
            return prev[b.Length];
        }
    }
}
