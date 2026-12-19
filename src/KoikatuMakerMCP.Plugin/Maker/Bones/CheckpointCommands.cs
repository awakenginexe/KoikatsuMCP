using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using ChaCustom;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>
    /// Whole-character rollback points: a card PNG per checkpoint in &lt;workspace&gt;/checkpoints plus index.json.
    /// Create goes through CardIO.SaveFile and restore through CardIO.LoadFile, so KKAPI/ExtensibleSaveFormat hooks run and
    /// plugin data (ABMX, overlays, ...) travels with the card exactly as with card.save / card.load.
    /// </summary>
    internal static class CheckpointCommands
    {
        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("checkpoint.create",
                "Save the whole character (every slider, bone modifier, outfit, plugin data) as a checkpoint card in the workspace so it can be restored later. " +
                "At most " + CheckpointIndex.DefaultLimit + " are kept: the oldest ones created by this plugin are pruned and listed in the result.",
                "{name?:string (unique, <=" + CheckpointIndex.MaxNameLength + " chars; auto 'cp<id>'), note?:string}",
                true, ctx => Create(p, ctx));

            r.Register("checkpoint.list",
                "List checkpoints (id, name, time, note, ABMX modifier count) and the remaining capacity.",
                "{}", false, ctx => List(p));

            r.Register("checkpoint.restore",
                "Roll the whole character back to a checkpoint (same path as card.load, so ABMX and other plugin data are restored). Clears the undo history and verifies the result against what was saved.",
                "{name?|id?}  (exactly one)", true, ctx => Restore(p, ctx));

            r.Register("checkpoint.delete",
                "Delete a checkpoint created by this plugin (its card file and index entry).",
                "{name?|id?}  (exactly one)", false, ctx => Delete(p, ctx));
        }

        internal static void Digest(ChaControl cc, out string shapes, out string abmx, out int count)
        {
            if (BonesModule.AbmxInstalled) { AbmxOps.Digest(cc, out shapes, out abmx, out count); return; }
            shapes = Fingerprint.Shapes(cc.fileFace.shapeValueFace, cc.fileBody.shapeValueBody);
            abmx = Fingerprint.Modifiers(new List<ModLine>(), out count);
        }

        private static Dictionary<string, object> Row(CheckpointStore store, CheckpointEntry e)
        {
            var d = new Dictionary<string, object>
            {
                { "id", e.Id }, { "name", e.Name }, { "createdUtc", e.CreatedUtc }, { "abmxModifiers", e.AbmxCount },
                { "bytes", e.Bytes }, { "sex", e.Sex }, { "fileExists", store.CardExists(e.File) }
            };
            if (e.Note != null) d["note"] = e.Note;
            return d;
        }

        // ----- create -----

        private static IEnumerator Create(Plugin p, CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            CheckpointStore store = new CheckpointStore(p.Sandbox);
            string indexWarning;
            CheckpointIndex idx = store.Load(out indexWarning);
            string name = idx.ChooseName(ctx.Str("name"));
            string note = CheckpointIndex.CleanNote(ctx.Str("note"));
            string slug = CheckpointIndex.Slugify(name);
            string file = CheckpointIndex.MakeFileName(DateTime.UtcNow, slug, store.CardExists);
            string path = store.NewCardPath(file);

            // ABMX drops modifiers whose bone it has not resolved yet when it writes the card.
            IEnumerator settle = BonesModule.Settle(cc, 0, 60);
            while (settle.MoveNext()) yield return settle.Current;

            string shapes, abmx;
            int abmxCount;
            Digest(cc, out shapes, out abmx, out abmxCount);

            object saved = null;
            IEnumerator save = CardIO.SaveFile(p, path, delegate(object r) { saved = r; });
            while (save.MoveNext()) yield return save.Current;

            if (!File.Exists(path))
                throw new CommandException(ErrorCodes.Failed, "The Maker did not write the checkpoint card.", "Check sys.log; nothing was added to the checkpoint list.");
            FileInfo fi = new FileInfo(path);
            CheckpointEntry e = idx.Add(new CheckpointEntry
            {
                Name = name, Slug = slug, File = file, CreatedUtc = DateTime.UtcNow.ToString("o"), Note = note, Bytes = fi.Length,
                Sex = cc.sex == 1 ? "female" : "male", ShapesHash = shapes, AbmxHash = abmx, AbmxCount = abmxCount
            });
            List<CheckpointEntry> pruned = idx.Prune();
            store.Save(idx);

            var prunedRows = new List<object>();
            foreach (CheckpointEntry old in pruned)
            {
                store.DeleteCard(old);
                prunedRows.Add(new Dictionary<string, object> { { "id", old.Id }, { "name", old.Name } });
            }

            Dictionary<string, object> savedInfo = saved as Dictionary<string, object>;
            var d = new Dictionary<string, object>
            {
                { "created", Row(store, e) }, { "file", file },
                { "capacity", new Dictionary<string, object> { { "count", idx.Entries.Count }, { "limit", idx.Limit } } },
                { "pruned", prunedRows }
            };
            if (savedInfo != null && savedInfo.ContainsKey("extendedDataIds")) d["dataBlocks"] = savedInfo["extendedDataIds"];
            if (pruned.Count > 0) d["message"] = "The checkpoint limit (" + idx.Limit + ") was reached, so the oldest checkpoint(s) listed in 'pruned' were deleted.";
            if (indexWarning != null) d["warning"] = indexWarning;
            ctx.Result = d;
        }

        // ----- list -----

        private static object List(Plugin p)
        {
            CheckpointStore store = new CheckpointStore(p.Sandbox);
            string warning;
            CheckpointIndex idx = store.Load(out warning);
            var rows = new List<object>();
            for (int i = idx.Entries.Count - 1; i >= 0; i--) rows.Add(Row(store, idx.Entries[i]));
            var d = new Dictionary<string, object>
            {
                { "count", rows.Count }, { "limit", idx.Limit }, { "folder", store.Folder }, { "checkpoints", rows }
            };
            if (warning != null) d["warning"] = warning;
            return d;
        }

        // ----- restore -----

        private static IEnumerator Restore(Plugin p, CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            CheckpointStore store = new CheckpointStore(p.Sandbox);
            string warning;
            CheckpointIndex idx = store.Load(out warning);
            CheckpointEntry e = idx.Find(ctx.Str("name"), ctx.Has("id") ? (int?)ctx.Int("id") : null);
            string path = store.ExistingCardPath(e);

            // CardIO.LoadFile validates the card, clears the undo history and runs the Maker's own load sequence.
            object loaded = null;
            IEnumerator load = CardIO.LoadFile(p, path, delegate(object r) { loaded = r; });
            while (load.MoveNext()) yield return load.Current;

            IEnumerator settle = BonesModule.Settle(cc, 2, 90);
            while (settle.MoveNext()) yield return settle.Current;

            string shapes, abmx;
            int abmxCount;
            Digest(cc, out shapes, out abmx, out abmxCount);
            List<string> diffs = e.ShapesHash == null ? null : Fingerprint.Compare(e.ShapesHash, shapes, e.AbmxHash, e.AbmxCount, abmx, abmxCount);

            var d = new Dictionary<string, object>
            {
                { "restored", new Dictionary<string, object> { { "id", e.Id }, { "name", e.Name } } },
                { "undoHistoryCleared", true },
                { "abmxModifiers", abmxCount }
            };
            Dictionary<string, object> info = loaded as Dictionary<string, object>;
            if (info != null && info.ContainsKey("extendedDataIds")) d["dataBlocks"] = info["extendedDataIds"];
            if (diffs == null) d["verified"] = null;
            else
            {
                d["verified"] = diffs.Count == 0;
                if (diffs.Count > 0)
                {
                    d["differences"] = diffs;
                    d["hint"] = "ABMX only restores its data when the Maker's Load-window toggles for body, face and clothes are all on; check them, or call checkpoint.restore again.";
                }
            }
            if (warning != null) d["warning"] = warning;
            ctx.Result = d;
        }

        // ----- delete -----

        private static object Delete(Plugin p, CommandContext ctx)
        {
            CheckpointStore store = new CheckpointStore(p.Sandbox);
            string warning;
            CheckpointIndex idx = store.Load(out warning);
            CheckpointEntry e = idx.Find(ctx.Str("name"), ctx.Has("id") ? (int?)ctx.Int("id") : null);
            bool fileDeleted = store.DeleteCard(e);
            idx.Entries.Remove(e);
            store.Save(idx);
            var d = new Dictionary<string, object>
            {
                { "deleted", new Dictionary<string, object> { { "id", e.Id }, { "name", e.Name } } },
                { "fileDeleted", fileDeleted }, { "remaining", idx.Entries.Count }
            };
            if (warning != null) d["warning"] = warning;
            return d;
        }
    }
}
