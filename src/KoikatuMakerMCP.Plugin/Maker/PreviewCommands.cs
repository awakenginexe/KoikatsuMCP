using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ChaCustom;
using KoikatuMakerMCP.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace KoikatuMakerMCP.Maker
{
    internal static class PreviewCommands
    {
        public static void Register(Plugin p)
        {
            p.Registry.Register("preview", "Read and set Maker pose, gaze and expression controls.",
                "{action:get|list|set|reset, pose?, eyes?, brow?, mouth?, gaze?, neck?, eye_open?, mouth_open?, gaze_rate?, blink?, time?, paused?}",
                true, Run);
        }

        internal static T Field<T>(object owner, string name) where T : UnityEngine.Object
        {
            FieldInfo f = owner.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            T value = f == null ? null : f.GetValue(owner) as T;
            if (value == null) throw new CommandException(ErrorCodes.Unsupported, "Missing Maker control " + name + ".");
            return value;
        }

        internal static string Snapshot()
        {
            CommandContext ctx = new CommandContext("preview", null, 0);
            Run(ctx).MoveNext(); // get is synchronous
            Row state = (Row)ctx.Result;
            if (!(bool)state["paused"]) state.Remove("time");
            return Json.Serialize(state);
        }

        private static IEnumerator Run(CommandContext ctx)
        {
            CustomBase cb = CustomBase.Instance;
            CvsDrawCtrl draw = cb.customCtrl.cmpDrawCtrl;
            ChaControl cc = cb.chaCtrl;
            string action = ctx.Str("action", "get");
            bool reset = action == "reset";
            if (!reset && action != "get" && action != "list" && action != "set")
                throw new CommandException(ErrorCodes.BadArgs, "Use get, list, set or reset.");
            if (action != "set" && ctx.Args.Count > 1)
                throw new CommandException(ErrorCodes.BadArgs, "Preview changes require action=set.");
            var menus = new Dictionary<string, TMP_Dropdown> {
                { "pose", draw.ddPose }, { "eyes", Field<TMP_Dropdown>(draw, "ddEyesPtn") },
                { "brow", Field<TMP_Dropdown>(draw, "ddEyebrowPtn") }, { "mouth", Field<TMP_Dropdown>(draw, "ddMouthPtn") },
                { "gaze", Field<TMP_Dropdown>(draw, "ddEyesLook") }, { "neck", Field<TMP_Dropdown>(draw, "ddNeckLook") }
            };
            var sliders = new Dictionary<string, Slider> {
                { "eye_open", Field<Slider>(draw, "sldEyesOpen") }, { "mouth_open", Field<Slider>(draw, "sldMouthOpen") },
                { "gaze_rate", Field<Slider>(draw, "sldEyesLookRate") }
            };
            Toggle noBlink = Field<Toggle>(draw, "tglBlink");
            bool blink = ctx.Bool("blink", true), paused = ctx.Bool("paused", ctx.Has("time"));
            foreach (var m in menus)
                if (ctx.Has(m.Key) && (ctx.Int(m.Key) < 0 || ctx.Int(m.Key) >= m.Value.options.Count))
                    throw new CommandException(ErrorCodes.BadArgs, m.Key + " must be 0.." + (m.Value.options.Count - 1) + ". See preview action=list.");
            foreach (string key in new[] { "eye_open", "mouth_open", "gaze_rate", "time" })
                if (ctx.Has(key) && !(ctx.Dbl(key) >= 0 && ctx.Dbl(key) <= 1))
                    throw new CommandException(ErrorCodes.BadArgs, key + " must be 0..1.");
            if (reset || action == "set")
            {
                // Maker maps dropdown indices to non-contiguous game IDs and updates IK, gaze targets and UI.
                foreach (var m in menus)
                    if (reset || ctx.Has(m.Key)) m.Value.value = reset ? 0 : ctx.Int(m.Key);
                foreach (var s in sliders)
                    if (reset || ctx.Has(s.Key)) s.Value.value = reset ? (s.Key == "mouth_open" ? 0f : 1f) : (float)ctx.Dbl(s.Key);
                if (reset || ctx.Has("blink")) noBlink.isOn = !blink;
                if (ctx.Has("time")) draw.ChangeAnimationForce(draw.ddPose.value, (float)ctx.Dbl("time"));
                if (reset || ctx.Has("time") || ctx.Has("paused")) cc.animBody.speed = paused ? 0f : 1f;
                yield return null;
                yield return new WaitForSecondsRealtime(0.35f);
                yield return new WaitForEndOfFrame();
            }
            Row result = new Row { { "previewOnly", true }, { "blink", cc.fileStatus.eyesBlink },
                { "paused", cc.animBody.speed == 0f }, { "time", cc.animBody.GetCurrentAnimatorStateInfo(0).normalizedTime % 1f } };
            Row choices = new Row();
            foreach (var m in menus)
            {
                result[m.Key] = m.Value.value;
                if (action == "list") choices[m.Key] = m.Value.options.ConvertAll(x => x.text);
            }
            if (action == "list") result["options"] = choices;
            result["eye_open"] = cc.fileStatus.eyesOpenMax;
            result["mouth_open"] = cc.fileStatus.mouthOpenMax;
            result["gaze_rate"] = sliders["gaze_rate"].value;
            result["animation"] = cb.animeStateName;
            ctx.Result = result;
        }
    }
}
