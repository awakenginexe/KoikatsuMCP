using System;
using System.Runtime.CompilerServices;
using ChaCustom;
using KoikatuMakerMCP.Maker.Bones;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// Keeps the Maker's on-screen widgets in step with the character after this plugin wrote to it, so a person can keep editing by hand
    /// next to the AI. Without it a slider still shows the old number and a later nudge of that slider (or a colour picker's brightness bar)
    /// computes from the stale number and writes it back over the AI's value.
    /// The vanilla panels re-read the character when <c>CustomBase.updateCustomUI</c> is set (the flag the Load button sets; CustomControl turns it
    /// into the per-panel update flags on its next Update). ABMX's sliders re-read on the controller's <c>NewDataLoaded</c> event.
    /// Main thread only. The refresh is cosmetic: it never throws, and the character state is already correct when it runs.
    /// </summary>
    internal static class MakerUi
    {
        public static void Refresh(ChaControl cc, bool bones)
        {
            try
            {
                CustomBase cb = CustomBase.Instance;
                if (cb != null) cb.updateCustomUI = true;
            }
            catch (Exception) { /* the Maker is shutting down */ }
            CloseColorPicker();
            if (bones && BonesModule.AbmxInstalled) NotifyAbmx(cc);
        }

        /// <summary>
        /// The colour picker window keeps its own hue/saturation/brightness state for the colour it was opened on; if that colour was just
        /// rewritten, its next nudge would compute from the old state. Closing it makes the person reopen it on the new colour.
        /// </summary>
        internal static void CloseColorPicker()
        {
            try
            {
                foreach (CvsColor c in UnityEngine.Resources.FindObjectsOfTypeAll<CvsColor>())
                    if (c.isOpen) c.Close();
            }
            catch (Exception) { /* cosmetic */ }
        }

        // Separate method so the ABMX-touching call is only compiled once ABMX is known to be loaded.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NotifyAbmx(ChaControl cc)
        {
            try { AbmxOps.NotifyUi(cc); }
            catch (Exception) { /* ABMX has no controller yet or changed its internals */ }
        }
    }
}
