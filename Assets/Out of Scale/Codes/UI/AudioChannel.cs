using UnityEngine;

namespace OutOfScale
{
    // Put next to an AudioSource so the SFX / BGM sliders scale it. Master is applied globally.
    [RequireComponent(typeof(AudioSource))]
    public class AudioChannel : MonoBehaviour
    {
        public enum Channel { Sfx, Bgm, Ambience }

        public Channel channel = Channel.Sfx;

        private AudioSource source;
        private float baseVolume;

        void Awake()
        {
            source = GetComponent<AudioSource>();
            baseVolume = source.volume;
        }

        void OnEnable()
        {
            GameSettings.Changed += Apply;
            Apply();
        }

        void OnDisable()
        {
            GameSettings.Changed -= Apply;
        }

        void Apply()
        {
            source.volume = baseVolume * (channel == Channel.Bgm ? GameSettings.Bgm : GameSettings.Sfx);
        }
    }
}
