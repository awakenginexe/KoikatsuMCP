using System.Collections;
using BepInEx.Bootstrap;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>Module B: bones (ABMX), history (undo) and checkpoints. <c>Modules.RegisterAll</c> calls <see cref="Register"/>.</summary>
    internal static class BonesModule
    {
        public const string AbmxGuid = "KKABMX.Core";

        public static void Register(Plugin p)
        {
            BoneCommands.Register(p);
            HistoryCommands.Register(p);
            CheckpointCommands.Register(p);
        }

        public static bool AbmxInstalled { get { return !SimulatedMissing.Has("abmx") && Chainloader.PluginInfos.ContainsKey(AbmxGuid); } }

        public static string AbmxVersion()
        {
            BepInEx.PluginInfo info;
            return Chainloader.PluginInfos.TryGetValue(AbmxGuid, out info) && info.Metadata != null ? info.Metadata.Version.ToString() : null;
        }

        public static void RequireAbmx()
        {
            if (!AbmxInstalled)
                throw new CommandException(ErrorCodes.Unsupported, "Advanced Bonemod (ABMX, plugin " + AbmxGuid + ") is not installed.",
                    "Bone edits need ABMX. The native shape sliders (chara.shape) still work without it.");
        }

        /// <summary>
        /// Wait <paramref name="minFrames"/> frames, then (when ABMX is present) until ABMX has measured its baselines
        /// (at most <paramref name="maxFrames"/>), then until the end of that frame. ABMX applies edits in LateUpdate and
        /// re-measures after a card load, so anything captured or compared earlier would be stale.
        /// </summary>
        public static IEnumerator Settle(ChaControl cc, int minFrames, int maxFrames)
        {
            int frames = 0;
            while (frames < minFrames) { yield return null; frames++; }
            if (AbmxInstalled)
                while (frames < maxFrames && !AbmxOps.BaselineKnown(cc)) { yield return null; frames++; }
            yield return new WaitForEndOfFrame();
        }
    }
}
