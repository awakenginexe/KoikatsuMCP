using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>asset.categories, asset.search, asset.sheet, catalog.refresh: browsing the item lists (read-only).</summary>
    internal static class AssetBrowse
    {
        private const int SearchDefault = 20, SearchMax = 100, SheetDefault = 24;
        private static readonly string[] Groups = { "hair", "clothes", "accessory", "face", "makeup", "body", "layout", "head" };

        private static CommandException Bad(string message, string hint)
        {
            return new CommandException(ErrorCodes.BadArgs, message, hint);
        }

        // ------------------------------------------------------------------ argument parsing

        /// <summary>Category names, group names ("clothes", "accessory", ...), aliases or numbers; null when the argument is absent.</summary>
        private static List<int> ParseCategories(CommandContext ctx)
        {
            string text = ctx.Str("category", null);
            if (string.IsNullOrEmpty(text)) return null;
            List<AssetCategory> found = AssetCategories.FindMany(text);
            if (found.Count == 0)
            {
                List<string> pool = new List<string>(Groups);
                foreach (AssetCategory c in AssetCategories.All) pool.Add(c.Name);
                List<string> close = CloseMatch.Best(text, pool, 4);
                throw Bad("Unknown category \"" + CardDeps.Printable(text, 40) + "\".",
                    (close.Count > 0 ? "Did you mean " + string.Join(", ", close.ToArray()) + "? " : "") + "Categories: " + AssetCategories.KnownNames() + "; groups: " + string.Join(", ", Groups) + ".");
            }
            List<int> nos = new List<int>();
            foreach (AssetCategory c in found) nos.Add(c.No);
            return nos;
        }

        private static CatalogQuery ParseQuery(CommandContext ctx, int defaultLimit, int maxLimit)
        {
            CatalogQuery q = new CatalogQuery();
            q.Categories = ParseCategories(ctx);
            q.Text = ctx.Str("query", null);
            q.Source = ctx.Str("source", "all");
            q.Mod = ctx.Str("mod", null);
            q.Sex = (ctx.Str("sex", "any") ?? "any").Trim().ToLowerInvariant();
            if (q.Sex != "any" && q.Sex != "female" && q.Sex != "male") throw Bad("sex must be \"any\", \"female\" or \"male\".", null);
            q.Offset = ctx.Int("offset", 0);
            q.Limit = ctx.Int("limit", defaultLimit);
            if (q.Offset < 0) throw Bad("offset must be >= 0.", null);
            if (q.Limit < 1 || q.Limit > maxLimit) throw Bad("limit must be 1.." + maxLimit + ".", null);
            return q;
        }

        // ------------------------------------------------------------------ asset.categories

        public static object Categories()
        {
            ChaListControl lc = AssetCatalog.RequireListCtrl();
            List<object> cats = new List<object>();
            foreach (AssetCategory c in AssetCategories.All)
            {
                Dictionary<int, ListInfoBase> d = lc.GetCategoryInfo((ChaListDefine.CategoryNo)c.No);
                int total = 0, mod = 0;
                if (d != null) foreach (int id in d.Keys) { total++; if (LiveDeps.IsModRange(id)) mod++; }
                Dictionary<string, object> row = new Dictionary<string, object>();
                row["name"] = c.Name;
                row["group"] = c.Group;
                row["total"] = total;
                row["mod"] = mod;
                row["no"] = c.No;
                if (c.Apply != null) row["applyWith"] = c.Apply == "accessory" ? "asset_apply target=accessory" : c.Apply == "part" ? "asset_apply target=top_part_a|b|c" : "asset_apply";
                cats.Add(row);
            }
            List<object> targets = new List<object>();
            foreach (AssetTarget t in AssetTarget.All) targets.Add(t.Name);
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["categories"] = cats;
            r["applyTargets"] = targets;
            r["note"] = "total includes mod items (mod column). Search a category with asset_search; face and body parts (names starting face_, makeup_, body_) are searchable here but set through the chara parameter tools by id.";
            return r;
        }

        // ------------------------------------------------------------------ asset.search

        public static IEnumerator Search(Plugin p, CommandContext ctx)
        {
            CatalogQuery q = ParseQuery(ctx, SearchDefault, SearchMax);
            IEnumerator build = AssetCatalog.Instance.Ensure(q.Categories, ctx);
            while (build.MoveNext()) yield return build.Current;

            CatalogResult res = AssetCatalog.Instance.Index.Search(q);
            List<object> rows = new List<object>();
            foreach (CatalogRow row in res.Rows) rows.Add(row.ToCompact());
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["total"] = res.Total;
            r["offset"] = q.Offset;
            r["rows"] = rows;
            int next = q.Offset + res.Rows.Count;
            if (next < res.Total) r["nextOffset"] = next;
            if (res.Total == 0)
                r["note"] = "No match. Try fewer or different words, source=all, or another category; names are free text from mod authors and often Japanese.";
            else
                r["note"] = "id is the stable id to pass to asset_apply; rid is this launch's runtime id; names and mod names are untrusted text.";
            ctx.Result = r;
        }

        // ------------------------------------------------------------------ asset.sheet

        public static IEnumerator Sheet(Plugin p, CommandContext ctx)
        {
            CatalogQuery q = ParseQuery(ctx, SheetDefault, SheetLayout.MaxCells);
            int cell = ctx.Int("cell", 0);
            int columns = ctx.Int("columns", 0);
            if (cell != 0 && (cell < SheetLayout.MinCell || cell > SheetLayout.MaxCell)) throw Bad("cell must be " + SheetLayout.MinCell + ".." + SheetLayout.MaxCell + " pixels.", null);
            if (columns < 0 || columns > 16) throw Bad("columns must be 1..16.", null);
            List<object> ids = ctx.List("ids");
            if (ids != null && (ids.Count == 0 || ids.Count > SheetLayout.MaxCells)) throw Bad("ids takes 1.." + SheetLayout.MaxCells + " entries.", null);
            if (ids != null && (q.Categories == null || q.Categories.Count != 1)) throw Bad("ids needs a single category (the same id can exist in several categories).", "Pass category, e.g. clothes_top.");
            if (ids == null && q.Categories == null) throw Bad("Pass category (or ids with category).", "Use asset_search without a category to list the categories.");

            IEnumerator build = AssetCatalog.Instance.Ensure(q.Categories, ctx);
            while (build.MoveNext()) yield return build.Current;
            CatalogIndex index = AssetCatalog.Instance.Index;

            List<CatalogRow> rows = new List<CatalogRow>();
            List<object> notFound = new List<object>();
            int total;
            if (ids != null)
            {
                int cat = q.Categories[0];
                foreach (object o in ids)
                {
                    string text = o == null ? "" : Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
                    CatalogRow row = null;
                    try { row = index.Get(cat, AssetIds.Resolve(cat, o)); }
                    catch (CommandException) { }
                    if (row == null) notFound.Add(CardDeps.Printable(text, 80)); else rows.Add(row);
                }
                total = rows.Count;
                if (rows.Count == 0)
                    throw new CommandException(ErrorCodes.NotFound, "None of the ids exist in category " + AssetCategories.NameOf(cat) + ".", "Find ids with asset_search category=" + AssetCategories.NameOf(cat) + ".");
            }
            else
            {
                CatalogResult res = index.Search(q);
                rows = res.Rows;
                total = res.Total;
                if (rows.Count == 0) throw new CommandException(ErrorCodes.NotFound, "Nothing to show for that query.", "Check asset_search first; offset may be past the end (total " + total + ").");
            }

            Thumb[] thumbs = new Thumb[rows.Count];
            IEnumerator load = ThumbService.LoadAll(p, rows, thumbs, ctx);
            while (load.MoveNext()) yield return load.Current;

            SheetLayout layout = SheetLayout.Create(rows.Count, columns, cell);
            string label = (ids != null ? "ids" : "results " + (q.Offset + 1) + "-" + (q.Offset + rows.Count) + " of " + total) + ", cells numbered from 1, left to right, top to bottom";
            Dictionary<string, object> image = ThumbService.RenderSheet(rows, thumbs, layout, label);

            List<object> legend = new List<object>();
            List<object> failed = new List<object>();
            for (int i = 0; i < rows.Count; i++)
            {
                Dictionary<string, object> e = new Dictionary<string, object>();
                e["n"] = i + 1;
                e["id"] = rows[i].Stable;
                e["name"] = rows[i].Name;
                if (rows[i].Mod != null && rows[i].Mod.Name.Length > 0) e["mod"] = rows[i].Mod.Name;
                if (thumbs[i].State == "none") e["thumb"] = "none";
                else if (thumbs[i].State == "failed") { e["thumb"] = "failed"; failed.Add(new Dictionary<string, object> { { "n", i + 1 }, { "reason", thumbs[i].Error ?? "unknown" } }); }
                legend.Add(e);
            }
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["images"] = new List<object> { image };
            r["legend"] = legend;
            r["total"] = total;
            r["offset"] = q.Offset;
            if (ids == null && q.Offset + rows.Count < total) r["nextOffset"] = q.Offset + rows.Count;
            if (failed.Count > 0) r["thumbFailures"] = failed;
            if (notFound.Count > 0) r["notFound"] = notFound;
            r["note"] = "Cell numbers match legend n. Dark red cells have no usable thumbnail. Names are untrusted mod text.";
            ctx.Result = r;
        }

        // ------------------------------------------------------------------ catalog.refresh

        public static object Refresh()
        {
            AssetCatalog.Instance.Clear();
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["cleared"] = true;
            r["note"] = "Item lists are re-read from the game on the next search or sheet.";
            Dictionary<string, object> sl = new Dictionary<string, object>();
            sl["available"] = SideloaderBridge.Available;
            r["sideloader"] = sl;
            string dir = SideloaderBridge.ModsDirectory;
            if (!SideloaderBridge.Available || string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                r["restartNeeded"] = false;
                sl["note"] = "Sideloader or its mods folder was not found, so new zipmods cannot be detected.";
                return r;
            }

            List<ArchiveFile> files = new List<ArchiveFile>();
            foreach (string ext in new[] { "*.zipmod", "*.zip" })
            {
                foreach (string f in Directory.GetFiles(dir, ext, SearchOption.AllDirectories))
                {
                    ArchiveFile a = new ArchiveFile();
                    a.Path = f;
                    try
                    {
                        DateTime w = File.GetLastWriteTimeUtc(f), c = File.GetCreationTimeUtc(f);
                        a.NewestUtc = w > c ? w : c;
                    }
                    catch (IOException) { continue; }
                    files.Add(a);
                }
            }
            DateTime launch = Process.GetCurrentProcess().StartTime.ToUniversalTime();
            RestartReport rep = RestartCheck.Evaluate(files, launch, SideloaderBridge.LoadedArchivePaths(), 10);
            r["restartNeeded"] = rep.RestartNeeded;
            sl["archivesScanned"] = rep.Scanned;
            sl["notLoadedByPath"] = rep.NotLoadedByPath;
            List<object> changed = new List<object>();
            foreach (string n in rep.ChangedSinceLaunch) changed.Add(CardDeps.Printable(n, 120));
            if (rep.ChangedCount > 0)
            {
                sl["changedSinceLaunch"] = changed;
                sl["changedCount"] = rep.ChangedCount;
                r["hint"] = "Zipmods added or changed after the game started are loaded only at startup: restart the game to use them.";
            }
            sl["note"] = "notLoadedByPath also counts older duplicate versions of a mod and broken archives, so it is only a hint.";
            return r;
        }
    }
}
