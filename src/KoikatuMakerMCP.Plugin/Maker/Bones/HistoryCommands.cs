using System.Collections;
using System.Collections.Generic;
using ChaCustom;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>history.list / history.undo: drive the shared undo stack; the closures belong to whoever pushed them.</summary>
    internal static class HistoryCommands
    {
        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("history.list",
                "Recent reversible edits, newest first (id, label, age). Edits from bone.set/bone.reset and other mutating commands are recorded; card load, checkpoint restore and leaving the Maker clear the list.",
                "{}", false, ctx => HistoryOps.List(p.Undo, p.Clock.ElapsedMilliseconds));

            r.Register("history.undo",
                "Undo the newest edit(s), newest first. Stops at the first undo that fails. Reports what was undone and what remains; an empty history is a normal result, not an error.",
                "{steps?:1..50 (default 1)}", true, ctx => Undo(p, ctx));
        }

        private static IEnumerator Undo(Plugin p, CommandContext ctx)
        {
            int steps = ctx.Int("steps", 1);
            Dictionary<string, object> result = HistoryOps.Undo(p.Undo, steps);
            ctx.Written();
            if (((List<object>)result["undone"]).Count > 0)
            {
                // Undo closures restore data; ABMX and the native sliders move the bones in the next LateUpdate.
                MakerUi.Refresh(CustomBase.Instance.chaCtrl, true);
                IEnumerator settle = BonesModule.Settle(CustomBase.Instance.chaCtrl, 2, 8);
                while (settle.MoveNext()) yield return settle.Current;
            }
            ctx.Result = result;
        }
    }
}
