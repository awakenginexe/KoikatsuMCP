using System.Reflection;
using UnityEngine;
using MScene = Manager.Scene;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Main-thread helpers for the game's scene state (title screen, loading fades, overlay scenes).</summary>
    internal static class GameScenes
    {
        private static FieldInfo raycasterField;

        public static MScene Scene { get { return Singleton<MScene>.Instance; } }

        public static bool IsLoading
        {
            get { MScene s = Scene; return s != null && s.IsNowLoadingFade; }
        }

        /// <summary>Returns null when the title menu can take a click, otherwise a short reason why not.</summary>
        public static string TitleNotReady(out TitleScene title)
        {
            title = UnityEngine.Object.FindObjectOfType<TitleScene>();
            if (title == null) return "the title screen is not open";
            if (!title.enabled) return "the title screen is still starting";
            MScene s = Scene;
            if (s != null)
            {
                if (s.IsNowLoadingFade) return "a scene is loading or fading";
                if (!string.IsNullOrEmpty(s.AddSceneName)) return "an overlay scene is open: " + s.AddSceneName;
            }
            if (raycasterField == null)
                raycasterField = typeof(TitleScene).GetField("graphicRaycaster", BindingFlags.Instance | BindingFlags.NonPublic);
            Behaviour gr = raycasterField != null ? raycasterField.GetValue(title) as Behaviour : null;
            if (gr != null && !gr.enabled) return "the title menu is not accepting input yet";
            return null;
        }
    }
}
