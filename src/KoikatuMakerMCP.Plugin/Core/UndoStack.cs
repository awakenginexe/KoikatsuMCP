using System;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Core
{
    /// <summary>
    /// Bounded LIFO of reversible edits. Mutating commands push {label, undo closure} AFTER they succeed; the closure must
    /// restore the state captured before the edit. Runs on the main thread only (commands are serialized by the dispatcher).
    /// The stack is cleared whenever the character is replaced wholesale (card load, checkpoint restore, Maker exit).
    /// </summary>
    internal sealed class UndoStack
    {
        internal sealed class Entry
        {
            public int Id;
            public string Label;
            public long TimeMs;
            public Action Undo;
            /// <summary>Filled by the undo closure while it runs (e.g. "key X was changed by hand since, left alone"); reported by history.undo.</summary>
            public readonly List<string> Notes = new List<string>();
        }

        private List<Entry> entries = new List<Entry>();
        private readonly int max;
        private bool grouping;
        private int nextId = 1;

        public UndoStack(int max) { this.max = Math.Max(1, max); }

        public int Count { get { return entries.Count; } }
        internal int LastId { get { return Count == 0 ? 0 : entries[Count - 1].Id; } }

        // Whole-item inverses cannot merge a later manual edit. Skip the entire inverse in that case.
        internal void GuardLast(Func<bool> unchanged, string scope)
        {
            Entry e = entries[Count - 1];
            Action restore = e.Undo;
            e.Undo = delegate
            {
                if (unchanged()) restore();
                else e.Notes.Add("Skipped undo because " + scope + " changed after this edit.");
            };
        }

        public int Push(string label, long timeMs, Action undo)
        {
            if (undo == null) throw new ArgumentNullException("undo");
            Entry e = new Entry { Id = nextId++, Label = label ?? "edit", TimeMs = timeMs, Undo = undo };
            entries.Add(e);
            if (!grouping && entries.Count > max) entries.RemoveAt(0);
            return e.Id;
        }

        /// <summary>Like <see cref="Push"/>, for an undo that can skip parts of the edit; it receives the entry's note list to explain what it left alone.</summary>
        public int PushNoted(string label, long timeMs, Action<List<string>> undo)
        {
            if (undo == null) throw new ArgumentNullException("undo");
            Entry e = new Entry { Id = nextId++, Label = label ?? "edit", TimeMs = timeMs };
            e.Undo = delegate { undo(e.Notes); };
            entries.Add(e);
            if (!grouping && entries.Count > max) entries.RemoveAt(0);
            return e.Id;
        }

        /// <summary>Newest first.</summary>
        public List<Entry> List()
        {
            List<Entry> l = new List<Entry>(entries);
            l.Reverse();
            return l;
        }

        /// <summary>Runs and removes the newest entry; null when empty. A failing undo stays removed (the state is unknown).</summary>
        public Entry UndoLast()
        {
            if (entries.Count == 0) return null;
            Entry e = entries[entries.Count - 1];
            entries.RemoveAt(entries.Count - 1);
            e.Undo();
            return e;
        }

        // Synchronous asset edits only. Keep the existing bounded history intact even on rollback.
        public int Group(string label, long timeMs, Action edits, Action commit, Action restore = null)
        {
            if (grouping) throw new InvalidOperationException("Nested groups are not supported.");
            List<Entry> history = entries;
            List<Entry> group = new List<Entry>();
            Action reverse = restore ?? delegate
            {
                for (int i = group.Count - 1; i >= 0; i--) group[i].Undo();
            };
            grouping = true;
            entries = group;
            try { edits(); commit(); }
            catch { if (group.Count > 0) reverse(); throw; }
            finally { entries = history; grouping = false; }
            return Push(label, timeMs, delegate { reverse(); commit(); });
        }

        public void Clear() { entries.Clear(); }
    }
}
