using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;
using ChaCustom;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Raw access to the live character: full data dump and per-index shape values.</summary>
    internal static class CharaCommands
    {
        public static object Dump(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            int depth = Math.Max(1, Math.Min(10, ctx.Int("depth", 6)));
            List<object> sections = ctx.List("sections");
            if (sections == null || sections.Count == 0) sections = new List<object> { "custom", "parameter" };

            Dictionary<string, object> d = new Dictionary<string, object>();
            int current = cc.fileStatus.coordinateType;
            d["coordinateType"] = current;
            foreach (object s in sections)
            {
                switch (Convert.ToString(s))
                {
                    case "custom": d["custom"] = ObjectDump.Dump(cc.chaFile.custom, depth); break;
                    case "parameter": d["parameter"] = ObjectDump.Dump(cc.chaFile.parameter, depth); break;
                    case "status": d["status"] = ObjectDump.Dump(cc.chaFile.status, depth); break;
                    case "coordinate":
                        {
                            string which = Convert.ToString(ctx.Has("coordinate") ? ctx.Args["coordinate"] : "current");
                            ChaFileCoordinate[] all = cc.chaFile.coordinate;
                            if (which == "all") d["coordinate"] = ObjectDump.Dump(all, depth);
                            else
                            {
                                int idx = which == "current" ? current : CommandContext.ToInt("coordinate", ctx.Args["coordinate"]);
                                if (idx < 0 || idx >= all.Length)
                                    throw new CommandException(ErrorCodes.BadArgs, "coordinate must be 'current', 'all' or 0.." + (all.Length - 1) + ".");
                                d["coordinate"] = ObjectDump.Dump(all[idx], depth);
                            }
                            break;
                        }
                    default:
                        throw new CommandException(ErrorCodes.BadArgs, "Unknown section \"" + s + "\".", "Use custom, parameter, status, coordinate.");
                }
            }
            return d;
        }

        public static object Shape(CommandContext ctx)
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            string part = ctx.ReqStr("part");
            bool face = part == "face";
            if (!face && part != "body") throw new CommandException(ErrorCodes.BadArgs, "part must be \"face\" or \"body\".");
            float[] arr = face ? cc.fileFace.shapeValueFace : cc.fileBody.shapeValueBody;

            // Without SliderUnlocker the game throws inside ChangeValue for values outside 0..1 (after storing the value).
            bool unlocked = !SimulatedMissing.Has("sliderunlocker") && Chainloader.PluginInfos.ContainsKey("com.bepis.bepinex.sliderunlocker");
            double lo = unlocked ? -1.0 : 0.0, hi = unlocked ? 2.0 : 1.0;

            int applied = 0;
            Dictionary<string, object> set = ctx.Obj("set");
            if (set != null)
            {
                List<KeyValuePair<int, float>> todo = new List<KeyValuePair<int, float>>();
                foreach (KeyValuePair<string, object> kv in set)
                {
                    int idx;
                    if (!int.TryParse(kv.Key, out idx) || idx < 0 || idx >= arr.Length)
                        throw new CommandException(ErrorCodes.BadArgs, "Shape index \"" + kv.Key + "\" is out of range 0.." + (arr.Length - 1) + ".");
                    double v = CommandContext.ToDouble("shape " + kv.Key, kv.Value);
                    if (double.IsNaN(v) || v < lo || v > hi)
                        throw new CommandException(ErrorCodes.BadArgs, "Shape value " + v + " for index " + idx + " is outside " + lo + ".." + hi + ".",
                            unlocked ? null : "SliderUnlocker is not installed, so only 0..1 is safe.");
                    todo.Add(new KeyValuePair<int, float>(idx, (float)v));
                }
                foreach (KeyValuePair<int, float> t in todo)
                {
                    // Per-index setters write the card array, move the bones next LateUpdate and notify ABMX.
                    if (face) cc.SetShapeFaceValue(t.Key, t.Value); else cc.SetShapeBodyValue(t.Key, t.Value);
                    applied++;
                }
                if (applied > 0) MakerUi.Refresh(cc, false);
            }

            List<object> values = new List<object>();
            for (int i = 0; i < arr.Length; i++) values.Add(Math.Round(face ? cc.GetShapeFaceValue(i) : cc.GetShapeBodyValue(i), 4));
            return new Dictionary<string, object>
            {
                { "part", part },
                { "count", arr.Length },
                { "applied", applied },
                { "range", new object[] { lo, hi } },
                { "values", values },
            };
        }
    }
}
