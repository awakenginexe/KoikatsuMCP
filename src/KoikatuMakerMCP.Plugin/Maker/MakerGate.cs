using ChaCustom;
using System;
using System.Collections.Generic;
using HarmonyLib;
using KKAPI;
using KKAPI.Maker;
using KoikatuMakerMCP.Core;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// Tracks what the game is doing and decides whether a command that needs Chara Maker may run.
    /// Refreshed once per frame from the main thread; other threads only read the cached snapshot.
    /// </summary>
    internal sealed class MakerGate
    {
        public volatile string ModeName = "Starting";
        public volatile bool MakerReady;
        public volatile bool InsideMaker;

        /// <summary>Raised on the main thread when the Maker was left (by anyone) its outfit changed or its character object was replaced, e.g. a new Maker session or another sex.</summary>
        public System.Action SessionEnded;
        private object lastChara;
        private int lastSlot = -1;
        private string characterId;
        internal string CharacterId { get { return characterId; } }
        internal int Revision { get; private set; }

        internal Dictionary<string, object> Active()
        {
            ChaControl cc = CustomBase.Instance.chaCtrl;
            return new Dictionary<string, object> {
                { "characterId", characterId }, { "name", cc.chaFile.parameter.fullname },
                { "sex", cc.sex == 1 ? "female" : "male" }, { "coordinate", cc.fileStatus.coordinateType },
                { "revision", Revision }
            };
        }

        internal void WatchLoads()
        {
            // The Maker load button reuses both ChaControl and ChaFileControl, even for a new card.
#pragma warning disable CS0618 // ReloadCustomInterface also fires on unrelated model refreshes.
            MakerAPI.ChaFileLoaded += (sender, args) =>
            {
                if (MakerAPI.InsideMaker && CustomBase.Instance != null && CustomBase.Instance.chaCtrl != null
                    && ReferenceEquals(sender, CustomBase.Instance.chaCtrl.chaFile)) Invalidate(true);
            };
#pragma warning restore CS0618
            new Harmony(Plugin.GUID).Patch(AccessTools.Method(typeof(ChaFileCoordinate), "LoadFile", new[] { typeof(string) }),
                postfix: new HarmonyMethod(typeof(MakerGate), nameof(OutfitLoaded)));
        }

        private static void OutfitLoaded(ChaFileCoordinate __instance, bool __result)
        {
            if (!__result || !MakerAPI.InsideMaker || CustomBase.Instance == null) return;
            ChaControl cc = CustomBase.Instance.chaCtrl;
            if (cc != null && ReferenceEquals(__instance, cc.nowCoordinate)) Plugin.Instance.Gate.Invalidate(false);
        }

        internal void Invalidate(bool character)
        {
            if (character) characterId = Guid.NewGuid().ToString("N");
            Revision++;
            OriginalTextures.ClearEdits();
            if (SessionEnded != null) SessionEnded();
        }

        public void Refresh()
        {
            GameMode gm = KoikatuAPI.GetCurrentGameMode();
            bool inside = MakerAPI.InsideMaker;
            string why;
            bool ready = inside && CheckReady(out why);

            object chara = ready ? CustomBase.Instance.chaCtrl : null;
            if (lastChara != null && (!inside || (chara != null && !ReferenceEquals(chara, lastChara))))
            {
                lastChara = null;
                OriginalTextures.Clear();
                Invalidate(true);
            }
            if (chara != null)
            {
                int slot = CustomBase.Instance.chaCtrl.fileStatus.coordinateType;
                if (characterId == null) characterId = Guid.NewGuid().ToString("N");
                if (lastChara != null && slot != lastSlot)
                {
                    Revision++;
                    if (SessionEnded != null) SessionEnded();
                }
                lastSlot = slot;
                lastChara = chara;
            }

            InsideMaker = inside;
            MakerReady = ready;
            ModeName = inside ? (MakerAPI.InsideAndLoaded ? "Maker" : "MakerLoading") : gm.ToString();
        }

        /// <summary>
        /// Main thread only. True when the Maker is fully built, the character model is loaded and no scene
        /// change is running. Otherwise <paramref name="why"/> says what is missing.
        /// </summary>
        public static bool CheckReady(out string why)
        {
            why = null;
            if (!MakerAPI.InsideMaker) { why = "Chara Maker is not open"; return false; }
            if (!MakerAPI.InsideAndLoaded) { why = "Chara Maker is still building its UI"; return false; }
            CustomBase cb = CustomBase.Instance;
            if (cb == null || cb.chaCtrl == null) { why = "the character has not been created yet"; return false; }
            if (!cb.chaCtrl.loadEnd) { why = "the character model is still loading"; return false; }
            if (GameScenes.IsLoading) { why = "a scene is loading or fading"; return false; }
            if (MakerAPI.CharaListIsLoading) { why = "the Maker card list is loading"; return false; }
            return true;
        }

        /// <summary>Used by the dispatcher before each command runs (main thread).</summary>
        public CommandException Precondition(CommandInfo info)
        {
            if (!info.RequiresMaker) return null;
            string why;
            if (CheckReady(out why)) return null;
            if (!MakerAPI.InsideMaker)
                return new CommandException(ErrorCodes.NotInMaker,
                    "Chara Maker is not open (mode: " + ModeName + ").",
                    "Open it with maker.enter from the title screen, or open it manually, then retry.");
            return new CommandException(ErrorCodes.NotReady,
                "Chara Maker is not ready: " + why + ".",
                "Poll maker.status until ready=true, then retry.");
        }
    }
}
