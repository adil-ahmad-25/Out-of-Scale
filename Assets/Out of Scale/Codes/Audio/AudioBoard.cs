using UnityEngine;

namespace OutOfScale
{
    // The scene's "Audio Manager" object: a board for the audio in this scene.
    // In the Inspector it shows every sound in the AudioManager library grouped by type (Environment, Player,
    // Interact, Music, UI), which objects in the scene use each one, and lets you edit them (the edits go into
    // the AudioManager prefab, which is still what plays the sounds at runtime).
    // It also picks this scene's background music: the chosen track starts when the scene starts and replaces
    // whatever the scene's MusicCue would have played. Untick Play Music for no music in this scene.
    // Add one with Tools/Out of Scale/Audio/Add Audio Manager To Scene.
    [DisallowMultipleComponent]
    public class AudioBoard : MonoBehaviour
    {
        [Tooltip("Play background music in this scene.")]
        public bool playMusic = true;
        [Tooltip("The background music track.")]
        public AudioClip music;
        [Range(0f, 1f)] public float musicVolume = 0.6f;
        [Tooltip("Seconds to fade the music in.")]
        [Min(0f)] public float musicFade = 2f;

        // True while a board in the open scene decides the music (MusicCue then leaves it alone)
        public static bool ControlsMusic { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => ControlsMusic = false;

        void Awake() => ControlsMusic = true;

        void OnDestroy() => ControlsMusic = false;

        void Start() => ApplyMusic();

        // Also called when the track or volume is changed in the Inspector during Play mode
        public void ApplyMusic()
        {
            if (!Application.isPlaying) return;
            if (playMusic && music != null)
            {
                AudioManager.MusicEnabled = true;
                AudioManager.PlayMusic(music, musicFade, musicVolume);
                AudioManager.SetMusicVolume(musicVolume);
            }
            else
                AudioManager.StopMusic(musicFade);
        }
    }
}
