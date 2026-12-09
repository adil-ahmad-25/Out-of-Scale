using UnityEngine;

namespace OutOfScale
{
    // Plays a one-shot from the AudioManager library at this spot now and then, like steam venting from a pipe
    // joint or a gear clicking somewhere in the walls. Each play waits a random time between Interval x and y.
    // It stays silent while the player is out of earshot, so it costs nothing far away.
    public class RandomSoundEmitter : MonoBehaviour
    {
        [Tooltip("One-shot sound from the AudioManager library.")]
        [SoundId] public string sound = "steam_burst";
        [Tooltip("Seconds between plays: a random value between x and y each time.")]
        public Vector2 interval = new Vector2(20f, 40f);
        [Range(0f, 1f)] public float volume = 1f;
        [Tooltip("Only plays while the listener is this close. 0 = the sound's own max distance.")]
        [Min(0f)] public float hearingRange;

        private float next;
        static AudioListener listener;

        void OnEnable()
        {
            // Spread the first play out so emitters that start together don't fire together
            next = Time.time + Random.Range(interval.x * 0.25f, Mathf.Max(interval.x, interval.y));
        }

        void Update()
        {
            if (Time.time < next) return;
            next = Time.time + Random.Range(Mathf.Min(interval.x, interval.y), Mathf.Max(interval.x, interval.y));
            if (string.IsNullOrEmpty(sound) || PauseMenu.IsPaused) return;

            if (listener == null || !listener.isActiveAndEnabled) listener = FindAnyObjectByType<AudioListener>();
            if (listener == null) return;
            float range = hearingRange > 0f ? hearingRange : AudioManager.MaxDistance(sound);
            if ((listener.transform.position - transform.position).sqrMagnitude > range * range) return;

            AudioManager.PlayAt(sound, transform.position, volume);
        }
    }
}
