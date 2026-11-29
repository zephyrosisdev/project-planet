using UnityEngine;

namespace MassiveArmy
{
    internal static class DisplayModeSettings
    {
        const string Preference = "Survival.Windowed";
        static bool? requestedWindowed;

        internal static bool Windowed => requestedWindowed ?? (Screen.fullScreenMode == FullScreenMode.Windowed);

        internal static void Restore()
        {
            if (!Application.isEditor && PlayerPrefs.HasKey(Preference))
                Apply(PlayerPrefs.GetInt(Preference) == 1);
        }

        internal static void SetWindowed(bool windowed)
        {
            Apply(windowed);
            PlayerPrefs.SetInt(Preference, windowed ? 1 : 0);
            PlayerPrefs.Save();
        }

        static void Apply(bool windowed)
        {
            requestedWindowed = windowed;
            if (!windowed)
            {
                var resolution = Screen.currentResolution;
                Screen.SetResolution(resolution.width, resolution.height, FullScreenMode.FullScreenWindow);
                return;
            }

            var area = Screen.mainWindowDisplayInfo.workArea;
            int width = Mathf.Clamp(Screen.width, 1, Mathf.Max(1, area.width * 9 / 10));
            int height = Mathf.Clamp(Screen.height, 1, Mathf.Max(1, area.height * 9 / 10));
            Screen.SetResolution(width, height, FullScreenMode.Windowed);
        }
    }
}
