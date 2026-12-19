using System;
using System.Collections;
using System.Collections.Generic;
using ChaCustom;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Enter / leave Chara Maker from the title screen by calling the same methods the title buttons call.</summary>
    internal static class Lifecycle
    {
        /// <summary>Milliseconds this command may use, leaving some headroom before the dispatcher watchdog fires.</summary>
        public static long Budget(CommandContext ctx, long fallback)
        {
            long t = ctx.TimeoutMs;
            if (t <= 0) return fallback;
            return t > 8000 ? t - 3000 : t;
        }

        public static IEnumerator Enter(Plugin p, CommandContext ctx)
        {
            string sex = (ctx.Str("sex", "female") ?? "female").ToLowerInvariant();
            if (sex != "female" && sex != "male")
                throw new CommandException(ErrorCodes.BadArgs, "sex must be \"female\" or \"male\".");

            long deadline = p.Clock.ElapsedMilliseconds + Budget(ctx, 120000);
            string why;

            if (p.Gate.InsideMaker)
            {
                while (!MakerGate.CheckReady(out why))
                {
                    if (p.Clock.ElapsedMilliseconds > deadline)
                        throw new CommandException(ErrorCodes.Timeout, "Chara Maker is open but not ready: " + why + ".");
                    yield return null;
                }
                bool female = CustomBase.Instance.chaCtrl.sex == 1;
                if (female != (sex == "female"))
                    throw new CommandException(ErrorCodes.Conflict,
                        "Chara Maker is already open for a " + (female ? "female" : "male") + " character.",
                        "Call maker.exit first, then maker.enter with the other sex.");
                ctx.Result = MakerCommands.Status(p);
                yield break;
            }

            TitleScene title;
            while ((why = GameScenes.TitleNotReady(out title)) != null)
            {
                if (p.Clock.ElapsedMilliseconds > deadline)
                    throw new CommandException(ErrorCodes.NotReady,
                        "The title screen never became ready: " + why + ".",
                        "Close any dialog or overlay in the game window and retry.");
                yield return null;
            }

            if (sex == "female") title.OnCustomFemale(); else title.OnCustomMale();
            yield return null;

            while (!MakerGate.CheckReady(out why))
            {
                if (ctx.Canceled) throw new CommandException(ErrorCodes.Canceled, "Canceled while Chara Maker was loading.");
                if (p.Clock.ElapsedMilliseconds > deadline)
                    throw new CommandException(ErrorCodes.Timeout, "Chara Maker did not finish loading: " + why + ".",
                        "Loading can be slow with many mods; poll maker.status and retry the command you need.");
                yield return null;
            }

            // The camera, dynamic bones and plugin controllers settle a few frames after the Maker reports ready.
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            ctx.Result = MakerCommands.Status(p);
        }

        public static IEnumerator Exit(Plugin p, CommandContext ctx)
        {
            long deadline = p.Clock.ElapsedMilliseconds + Budget(ctx, 60000);
            TitleScene title;

            if (!p.Gate.InsideMaker)
            {
                ctx.Result = MakerCommands.Status(p);
                yield break;
            }

            while (GameScenes.IsLoading)
            {
                if (p.Clock.ElapsedMilliseconds > deadline)
                    throw new CommandException(ErrorCodes.Timeout, "A scene change is still running; cannot leave Chara Maker yet.");
                yield return null;
            }

            p.Undo.Clear();
            CustomBase cb = CustomBase.Instance;
            if (cb == null || cb.customCtrl == null || cb.customCtrl.cvsChangeScene == null)
                throw new CommandException(ErrorCodes.NotReady, "Chara Maker is not in a state that can be left.", "Retry in a moment.");

            // Same three calls CvsExit.ExitScene makes; unsaved edits are discarded.
            cb.customCtrl.cvsChangeScene.gameObject.SetActive(true);
            cb.customSettingSave.Save();
            GameScenes.Scene.UnLoad();
            yield return null;

            while (p.Gate.InsideMaker || GameScenes.TitleNotReady(out title) != null)
            {
                if (p.Clock.ElapsedMilliseconds > deadline)
                    throw new CommandException(ErrorCodes.Timeout, "Chara Maker did not return to the title screen in time.",
                        "Poll maker.status; the exit may still complete.");
                yield return null;
            }
            ctx.Result = MakerCommands.Status(p);
        }
    }
}
