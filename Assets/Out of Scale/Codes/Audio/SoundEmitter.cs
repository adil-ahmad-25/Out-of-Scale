using UnityEngine;

namespace OutOfScale
{
    // A looping 3D sound coming from this object, like air hissing through a pipe. It gets louder as the player
    // walks closer and fades to silence at the sound's Max Distance (set on its entry in the AudioManager library).
    // It only uses a voice while the player is in range, so a scene can hold lots of these.
    public class SoundEmitter : MonoBehaviour
    {
        [Tooltip("Sound id from the AudioManager library. Tick Loop on that entry.")]
        public string sound = "pipe_air";
        [Range(0f, 1f)] public float volume = 1f;
        [Tooltip("Start at a random point in the clip so neighbouring emitters don't play in sync.")]
        public bool randomStart = true;
        [Tooltip("Seconds to fade in or out as the player enters or leaves hearing range.")]
        [Min(0f)] public float fade = 0.5f;

        const float CheckInterval = 0.25f;

        private SoundHandle handle;
        private Transform listener;
        private float range;
        private float nextCheck;

        void OnEnable()
        {
            // Spread the range checks so many emitters don't all run on the same frame
            nextCheck = Time.unscaledTime + Random.value * CheckInterval;
        }

        void OnDisable()
        {
            handle.Stop(fade);
        }

        void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + CheckInterval;

            if (listener == null)
            {
                var found = FindFirstObjectByType<AudioListener>();
                if (found == null) return;
                listener = found.transform;
            }
            if (range <= 0f)
            {
                range = AudioManager.MaxDistance(sound);
                if (range <= 0f) return;
            }

            // A little past Max Distance so the sound is already running, at zero volume, when it becomes audible
            float reach = range + 2f;
            bool inRange = (listener.position - transform.position).sqrMagnitude < reach * reach;

            if (inRange && !handle.IsPlaying)
            {
                handle = AudioManager.PlayAt(sound, transform, volume);
                if (randomStart) handle.PlaybackTime = Random.Range(0f, 600f);
                handle.FadeIn(fade);
            }
            else if (!inRange && handle.IsPlaying)
            {
                handle.Stop(fade);
            }
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, range > 0f ? range : 12f);
        }
    }
}
