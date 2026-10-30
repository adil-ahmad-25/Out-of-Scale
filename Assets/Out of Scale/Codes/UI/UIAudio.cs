using UnityEngine;

namespace OutOfScale
{
    // Menu hover and click sounds. One source shared by every scene; it keeps playing while the game
    // is paused (the pause menu pauses all other audio) and follows the SFX slider.
    public static class UIAudio
    {
        private static AudioSource source;
        private static AudioClip hover;
        private static AudioClip click;
        private static AudioClip death;

        public static void Hover() => Play(ref hover, "ui_hover", 0.35f);
        public static void Click() => Play(ref click, "ui_click", 0.7f);
        public static void Death() => Play(ref death, "death", 0.9f);

        static void Play(ref AudioClip clip, string name, float volume)
        {
            if (!Application.isPlaying) return;
            if (clip == null) clip = SfxPlayer.Load(name);
            if (source == null)
            {
                var go = new GameObject("UI Audio");
                Object.DontDestroyOnLoad(go);
                source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.ignoreListenerPause = true;
                go.AddComponent<AudioChannel>();
            }
            if (clip != null) source.PlayOneShot(clip, volume);
        }
    }
}
