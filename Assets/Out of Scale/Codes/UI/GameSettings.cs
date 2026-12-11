using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OutOfScale
{
    // Player settings: display mode and the three volume channels. Saved in PlayerPrefs, applied on boot.
    // Master drives AudioListener.volume; SFX and BGM are read by AudioChannel on each AudioSource.
    public static class GameSettings
    {
        public static readonly string[] AspectNames = { "Any", "16:9", "16:10", "21:9", "4:3" };
        static readonly float[] AspectValues = { 0f, 16f / 9f, 16f / 10f, 21f / 9f, 4f / 3f };

        public static float Master { get; private set; } = 1f;
        public static float Sfx { get; private set; } = 1f;
        public static float Bgm { get; private set; } = 0.7f;
        public static int Aspect { get; private set; }
        public static bool Fullscreen { get; private set; } = true;

        // Frame rate cap. "Off" leaves the project's own setting (one frame per screen refresh).
        public static readonly string[] FpsNames = { "30 FPS", "60 FPS", "Off" };
        static readonly int[] FpsValues = { 30, 60, -1 };
        public static int FpsCap { get; private set; } = FpsNames.Length - 1;
        static int projectVSync;

        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Load()
        {
            Master = PlayerPrefs.GetFloat("vol.master", Master);
            Sfx = PlayerPrefs.GetFloat("vol.sfx", Sfx);
            Bgm = PlayerPrefs.GetFloat("vol.bgm", Bgm);
            Aspect = Mathf.Clamp(PlayerPrefs.GetInt("display.aspect", 0), 0, AspectNames.Length - 1);
            Fullscreen = PlayerPrefs.GetInt("display.fullscreen", 1) == 1;
            AudioListener.volume = Master;

            projectVSync = QualitySettings.vSyncCount;
            // the editor would otherwise save a vSync change made while playing into the project settings
            if (Application.isEditor) Application.quitting += () => QualitySettings.vSyncCount = projectVSync;
            FpsCap = Mathf.Clamp(PlayerPrefs.GetInt("display.fpscap", FpsCap), 0, FpsNames.Length - 1);
            ApplyFpsCap();
        }

        public static void SetFpsCap(int index)
        {
            FpsCap = Mathf.Clamp(index, 0, FpsNames.Length - 1);
            PlayerPrefs.SetInt("display.fpscap", FpsCap);
            PlayerPrefs.Save();
            ApplyFpsCap();
        }

        static void ApplyFpsCap()
        {
            int fps = FpsValues[FpsCap];
            // Unity ignores targetFrameRate while vSync is on, so a cap has to switch vSync off
            QualitySettings.vSyncCount = fps > 0 ? 0 : projectVSync;
            Application.targetFrameRate = fps;
        }

        public static void SetMaster(float v) { Master = v; AudioListener.volume = v; Save("vol.master", v); }
        public static void SetSfx(float v) { Sfx = v; Save("vol.sfx", v); }
        public static void SetBgm(float v) { Bgm = v; Save("vol.bgm", v); }

        public static void SetAspect(int index)
        {
            Aspect = index;
            PlayerPrefs.SetInt("display.aspect", index);
            PlayerPrefs.Save();
        }

        public static void SetFullscreen(bool on)
        {
            Fullscreen = on;
            PlayerPrefs.SetInt("display.fullscreen", on ? 1 : 0);
            PlayerPrefs.Save();
            Screen.fullScreenMode = on ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
        }

        // Unique sizes matching the chosen aspect, smallest first. Refresh rates are folded together.
        public static List<Vector2Int> Resolutions()
        {
            float target = AspectValues[Aspect];
            var sizes = Screen.resolutions
                .Select(r => new Vector2Int(r.width, r.height))
                .Distinct()
                .Where(s => target == 0f || Mathf.Abs((float)s.x / s.y - target) < 0.02f)
                .OrderBy(s => s.x * s.y)
                .ToList();
            if (sizes.Count == 0)
                sizes.Add(new Vector2Int(Screen.width, Screen.height));
            return sizes;
        }

        public static void SetResolution(Vector2Int size)
        {
            Screen.SetResolution(size.x, size.y, Screen.fullScreenMode);
        }

        static void Save(string key, float value)
        {
            PlayerPrefs.SetFloat(key, value);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }
    }
}
