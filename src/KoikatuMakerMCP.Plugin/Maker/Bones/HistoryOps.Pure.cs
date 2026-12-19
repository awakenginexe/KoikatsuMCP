using System;
using System.Collections.Generic;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>history.list / history.undo over the shared UndoStack. The closures belong to the modules that pushed them.</summary>
    internal static class HistoryOps
    {
        public const int MaxSteps = 50;

        public static Dictionary<string, object> List(UndoStack stack, long nowMs)
        {
            List<object> rows = new List<object>();
            foreach (UndoStack.Entry e in stack.List())
                rows.Add(new Dictionary<string, object> { { "id", e.Id }, { "label", e.Label }, { "ageSeconds", Math.Max(0, (nowMs - e.TimeMs) / 1000) } });
            Dictionary<string, object> d = new Dictionary<string, object> { { "count", stack.Count }, { "entries", rows } };
            if (stack.Count == 0) d["message"] = EmptyMessage;
            return d;
        }

        private const string EmptyMessage =
            "Nothing to undo: the history is empty. It is cleared by outfit switches, card.load, checkpoint restore and leaving Chara Maker; use checkpoint restore to go further back.";

        /// <summary>
        /// Undo the newest <paramref name="steps"/> entries. Stops at the first failing undo: after a failure the state is unknown,
        /// so older entries are left alone and reported as remaining.
        /// </summary>
        public static Dictionary<string, object> Undo(UndoStack stack, int steps)
        {
            if (steps < 1 || steps > MaxSteps)
                throw new CommandException(ErrorCodes.BadArgs, "steps must be 1.." + MaxSteps + ".");

            List<object> undone = new List<object>();
            Dictionary<string, object> failed = null;
            int todo = Math.Min(steps, stack.Count);
            for (int i = 0; i < todo; i++)
            {
                List<UndoStack.Entry> top = stack.List();
                UndoStack.Entry next = top[0];
                try
                {
                    stack.UndoLast();
                    Dictionary<string, object> row = new Dictionary<string, object> { { "id", next.Id }, { "label", next.Label } };
                    if (next.Notes.Count > 0) row["notes"] = new List<string>(next.Notes);
                    undone.Add(row);
                }
                catch (Exception e)
                {
                    failed = new Dictionary<string, object>
                    {
                        { "id", next.Id }, { "label", next.Label }, { "error", e.GetType().Name + ": " + e.Message }
                    };
                    break;
                }
            }

            Dictionary<string, object> d = new Dictionary<string, object>
            {
                { "requested", steps }, { "undone", undone }, { "remaining", stack.Count }
            };
            if (failed != null)
            {
                d["failed"] = failed;
                d["message"] = "An undo step failed and was dropped from the history; the state of that edit is unknown. Re-read it, or restore a checkpoint.";
            }
            else if (todo == 0) d["message"] = EmptyMessage;
            else if (todo < steps) d["message"] = "Only " + todo + " entries were available.";
            return d;
        }
    }
}
