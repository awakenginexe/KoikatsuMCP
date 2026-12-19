using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>
    /// The browsable asset list, built lazily per category from the live ChaListControl in time-sliced chunks.
    /// Raw dictInfo strings are read directly (not GetInfoInt, which ClothingUnlocker patches). Rows are shared read-only
    /// snapshots: the game's own ListInfoBase objects are never modified.
    /// </summary>
    internal sealed class AssetCatalog
    {
        private const int SliceMs = 6;
        private const int CheckEvery = 256;

        public static readonly AssetCatalog Instance = new AssetCatalog();

        public CatalogIndex Index = new CatalogIndex();
        private readonly HashSet<int> built = new HashSet<int>();
        private readonly Dictionary<string, ModInfo> mods = new Dictionary<string, ModInfo>(StringComparer.Ordinal);
        private ChaListControl owner;

        public long LastBuildMs { get; private set; }

        public static ChaListControl ListCtrl()
        {
            Manager.Character c = Manager.Character.Instance;
            return c == null ? null : c.chaListCtrl;
        }

        public static ChaListControl RequireListCtrl()
        {
            ChaListControl lc = ListCtrl();
            if (lc == null)
                throw new CommandException(ErrorCodes.NotReady, "The game's item lists are not loaded yet.", "Wait until the title screen or the Maker is fully loaded, then retry.");
            return lc;
        }

        public void Clear()
        {
            Index = new CatalogIndex();
            built.Clear();
            mods.Clear();
            owner = null;
        }

        public bool IsBuilt(int category) { return built.Contains(category); }

        public int BuiltCategories { get { return built.Count; } }

        /// <summary>Builds the missing categories (null = all known ones). Yields between slices so the game keeps rendering.</summary>
        public IEnumerator Ensure(ICollection<int> categories, CommandContext ctx)
        {
            ChaListControl lc = RequireListCtrl();
            if (owner != lc) { Clear(); owner = lc; }

            List<int> todo = new List<int>();
            if (categories == null) { foreach (AssetCategory c in AssetCategories.All) if (!built.Contains(c.No)) todo.Add(c.No); }
            else foreach (int c in categories) if (!built.Contains(c) && !todo.Contains(c)) todo.Add(c);
            if (todo.Count == 0) yield break;

            Stopwatch total = Stopwatch.StartNew();
            Stopwatch slice = Stopwatch.StartNew();
            int sinceCheck = 0;
            CatalogIndex target = Index;
            foreach (int cat in todo)
            {
                Dictionary<int, ListInfoBase> dict = lc.GetCategoryInfo((ChaListDefine.CategoryNo)cat);
                // Rows are added only when the whole category is done, so a canceled build leaves no half-filled category behind.
                List<CatalogRow> pending = new List<CatalogRow>();
                if (dict != null)
                {
                    foreach (KeyValuePair<int, ListInfoBase> kv in dict)
                    {
                        pending.Add(MakeRow(cat, kv.Key, kv.Value));
                        if (++sinceCheck < CheckEvery) continue;
                        sinceCheck = 0;
                        if (ctx != null && ctx.Canceled) throw new CommandException(ErrorCodes.Canceled, "Canceled while building the catalog.");
                        if (slice.ElapsedMilliseconds >= SliceMs) { yield return null; slice.Reset(); slice.Start(); }
                    }
                }
                foreach (CatalogRow row in pending) target.Add(row);
                built.Add(cat);
            }
            target.Seal();
            LastBuildMs += total.ElapsedMilliseconds;
        }

        private static string Raw(ListInfoBase info, ChaListDefine.KeyType key)
        {
            string s;
            return info.dictInfo.TryGetValue((int)key, out s) ? s : null;
        }

        private CatalogRow MakeRow(int cat, int rid, ListInfoBase info)
        {
            CatalogRow row = new CatalogRow();
            row.Category = cat;
            row.Rid = rid;
            SideloaderBridge.Resolved r = SideloaderBridge.Reverse(cat, rid);
            if (r != null && !string.IsNullOrEmpty(r.Guid) && r.Slot >= 0)
            {
                ModInfo m;
                if (!mods.TryGetValue(r.Guid, out m)) { m = SideloaderBridge.Mod(r.Guid, r); mods[r.Guid] = m; }
                row.Mod = m;
                row.Slot = r.Slot;
                row.Stable = StableId.Format(r.Guid, r.Slot);
            }
            else
            {
                row.Slot = rid;
                row.Stable = rid < 100000000 ? StableId.Format(null, rid) : StableId.FormatRuntime(rid);
            }
            string name = Raw(info, ChaListDefine.KeyType.Name);
            name = CardDeps.Printable(name == null || name == "0" ? "" : name, 80);
            row.Name = name.Length == 0 ? "(unnamed)" : name;
            row.NameLower = row.Name.ToLowerInvariant();
            row.Sex = Raw(info, ChaListDefine.KeyType.Sex);
            row.Kind = Raw(info, ChaListDefine.KeyType.Kind);
            row.Parent = Raw(info, ChaListDefine.KeyType.Parent);
            row.HideHair = Raw(info, ChaListDefine.KeyType.HideHair);
            row.StateType = Raw(info, ChaListDefine.KeyType.StateType);
            row.Coordinate = Raw(info, ChaListDefine.KeyType.Coordinate);
            row.NotBra = Raw(info, ChaListDefine.KeyType.NotBra);
            row.ThumbAB = Raw(info, ChaListDefine.KeyType.ThumbAB);
            row.ThumbTex = Raw(info, ChaListDefine.KeyType.ThumbTex);
            return row;
        }

        /// <summary>Row for a live item that may predate or bypass the catalog (read-only lookup, builds the single row on demand).</summary>
        public CatalogRow Describe(int category, int rid)
        {
            CatalogRow r = Index.Get(category, rid);
            if (r != null) return r;
            ChaListControl lc = ListCtrl();
            if (lc == null) return null;
            ListInfoBase info = lc.GetListInfo((ChaListDefine.CategoryNo)category, rid);
            return info == null ? null : MakeRow(category, rid, info);
        }
    }
}
