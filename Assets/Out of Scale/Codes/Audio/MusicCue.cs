using UnityEngine;

namespace OutOfScale
{
    // Starts a scene's music (and optionally its background ambience) when the scene starts.
    // Menu: Music = music_menu, Ambience = ambience_menu_hall. Game: Music = music_game.
    // With no Ambience set, the AudioManager prefab's default ambience plays.
    public class MusicCue : MonoBehaviour
    {
        [SoundId] public string music;
        [Tooltip("Seconds to crossfade from whatever music is playing.")]
        [Min(0f)] public float musicFade = 1.5f;
        [Tooltip("Optional background loop for this scene. AmbienceZones fall back to it.")]
        [SoundId] public string ambience;
        [Min(0f)] public float ambienceFade = 2f;
        [Tooltip("Optional loop layered over the music while this scene is open (the menu's music box).")]
        [SoundId] public string layer;

        private SoundHandle layerHandle;

        void OnDestroy() => layerHandle.Stop(1f);

        // Re-reads the layer's library volume (after it was changed in the Inspector during Play mode)
        public void RefreshLayerVolume(float libraryVolume)
        {
            if (layerHandle.IsPlaying) layerHandle.Volume = libraryVolume;
        }

        void Start()
        {
            if (!string.IsNullOrEmpty(layer))
            {
                layerHandle = AudioManager.Play(layer);
                layerHandle.FadeIn(3f);
            }

            // The scene's Audio Manager board picks the music when there is one
            if (!string.IsNullOrEmpty(music) && !AudioBoard.ControlsMusic)
                AudioManager.PlayMusic(music, musicFade);

            // Empty = go back to the prefab's own default (also undoes the previous scene's ambience)
            AudioManager.SetDefaultAmbience(ambience);
            AudioManager.PlayAmbience(AudioManager.DefaultAmbience, ambienceFade);
        }
    }
}
