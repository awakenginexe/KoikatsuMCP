using System.Collections.Generic;
using ChaCustom;
using KoikatuMakerMCP.Core;
using MScene = Manager.Scene;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Core Chara Maker commands: lifecycle, status, cards, capture, shapes and diagnostics.</summary>
    internal static class MakerCommands
    {
        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("maker.status",
                "Game/Maker state: mode, whether Chara Maker is open and ready, whether the title screen can start it, loading flags, character sex.",
                "{}", false, ctx => Status(p));

            r.Register("maker.enter",
                "Open Chara Maker from the title screen with a new default character. Slow (tens of seconds with many mods).",
                "{sex?:\"female\"|\"male\"}", false, ctx => Lifecycle.Enter(p, ctx));

            r.Register("maker.exit",
                "Leave Chara Maker back to the title screen. Unsaved edits are discarded.",
                "{}", false, ctx => Lifecycle.Exit(p, ctx));

            r.Register("card.load",
                "Load a character card PNG (from the workspace or UserData) into the open Maker character, like the Maker's Load button. Card sex must match.",
                "{path}", true, ctx => CardIO.Load(p, ctx));

            r.Register("card.save",
                "Save the live Maker character as a card PNG in the workspace (thumbnails rendered automatically). Existing files are kept unless overwrite=true.",
                "{path, overwrite?:bool}", true, ctx => CardIO.Save(p, ctx));

            r.Register("capture.shot",
                "Render the live character without any UI. views: list of \"front\" / \"left:face\" / {view,focus,yaw,pitch,fov,zoom}; returns native images.",
                "{views?, width?, height?, background?:\"#rrggbb\"|\"transparent\", format?:\"jpg\"|\"png\", layout?:\"separate\"|\"grid\", look?:\"game\"|\"neutral\", supersample?:1|2}",
                true, ctx => Capture.Shot(p, ctx));

            r.Register("chara.dump",
                "Raw read-only dump of card data of the live character (custom, parameter, status, coordinate) for diagnostics.",
                "{sections?:[\"custom\",\"parameter\",\"status\",\"coordinate\"], coordinate?:\"current\"|\"all\"|int, depth?:int}",
                true, ctx => CharaCommands.Dump(ctx));

            r.Register("chara.shape",
                "Get/set raw face or body shape slider values by index (0..1; -1..2 with SliderUnlocker). Applies live; wait a frame before capturing.",
                "{part:\"face\"|\"body\", set?:{\"<index>\":value}}", true, ctx => CharaCommands.Shape(ctx));

            r.Register("probe.scene",
                "Diagnostics: cameras, lights, canvases, character layers/bounds, config look values, SliderUnlocker settings.",
                "{}", false, ctx => Probes.Scene(p));

            r.Register("probe.bones",
                "Diagnostics: transforms under the character root with world positions. filter = comma-separated name fragments.",
                "{filter?, limit?}", true, ctx => GeometryProbes.Bones(ctx));

            r.Register("probe.ui",
                "Diagnostics: compare the Maker's native shape sliders with the card values, optionally run the UI refresh (refresh=true) and move one slider from code (touch).",
                "{refresh?:bool, desync?:{part,index,value}, touch?:{part:\"face\"|\"body\", index:int, value:number}, abmx?:bool, abmx_touch?:{bone,value}, frames?:int}", true, ctx => UiProbe.Run(ctx));

            r.Register("probe.shape_motion",
                "Calibration diagnostic: per native shape slider, measure in the real game which skin vertices and bones move between the given values (default 0, 0.5, 1) and in which direction. Restores the values. Paged: pass next_offset as offset.",
                "{scope:\"face\"|\"body\", indices?:[int], values?:[number], limit?:int, offset?:int, frames?:int}", true, ctx => ShapeProbe.Run(ctx));

            r.Register("probe.bounds",
                "Diagnostics: renderer bounds vs baked mesh bounds, head bone, scene renderers outside the character.",
                "{}", true, ctx => GeometryProbes.Bounds(ctx));

            r.Register("camera.get",
                "Current Maker camera pose: target, rotation, distance, fov, limits.",
                "{}", true, ctx => CameraRig.Describe(CameraRig.Get()));

            r.Register("camera.set",
                "Frame the live character. view: front|back|left|right|three_quarter_left|three_quarter_right (or numeric yaw, + = toward the character's right); focus: full|upper|head|face|eyes.",
                "{view?,focus?,yaw?,pitch?,fov?,zoom?}", true, ctx =>
                {
                    CameraControl_Ver2 cam = CameraRig.Get();
                    CameraRig.Own(cam);
                    CameraRig.ViewSpec v = CameraRig.ParseView(ctx.Args);
                    return CameraRig.Place(cam, CustomBase.Instance.chaCtrl, v);
                });
        }

        public static Dictionary<string, object> Status(Plugin p)
        {
            string why;
            bool ready = MakerGate.CheckReady(out why);
            var d = new Dictionary<string, object>
            {
                { "mode", p.Gate.ModeName },
                { "insideMaker", p.Gate.InsideMaker },
                { "ready", ready },
            };
            if (!ready && p.Gate.InsideMaker) d["notReadyReason"] = why;

            MScene s = GameScenes.Scene;
            if (s != null)
            {
                d["loading"] = s.IsNowLoadingFade;
                d["scene"] = s.LoadSceneName;
                d["overlayScene"] = s.AddSceneName;
            }

            TitleScene title;
            string blocked = GameScenes.TitleNotReady(out title);
            d["titleReady"] = blocked == null;
            if (blocked != null && !p.Gate.InsideMaker) d["titleBlockedBy"] = blocked;

            if (ready) d["sex"] = CustomBase.Instance.chaCtrl.sex == 1 ? "female" : "male";
            return d;
        }
    }
}
