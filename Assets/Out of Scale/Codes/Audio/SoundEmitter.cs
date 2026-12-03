using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    // A looping 3D sound coming from this object, like air hissing through a pipe. It gets louder as the player
    // walks closer and fades to silence at its Max Distance.
    // Pick a sound from the AudioManager library, or drop any clip into Clip to use that instead with the
    // settings below it. It always loops, whether or not the library entry has Loop ticked.
    // It only uses a voice while the player is in range, so a scene can hold lots of these.
    // Only the nearest Max Playing emitters of the same sound play at once; the rest stay silent until they
    // become one of the nearest.
    public class SoundEmitter : MonoBehaviour
    {
        [Tooltip("Sound from the AudioManager library; its distances come from that entry. Ignored when Clip is set.")]
        [SoundId] public string sound = "pipe_air";
        [Tooltip("Any audio clip, played from here with the settings below. Leave empty to use Sound.")]
        public AudioClip clip;
        [Range(0f, 1f)] public float volume = 1f;

        [Header("Clip only")]
        [Tooltip("Random pitch between x and y each time it starts. (1, 1) = no change.")]
        public Vector2 pitch = Vector2.one;
        [Tooltip("Full volume inside this distance.")]
        [Min(0f)] public float minDistance = 1.5f;
        [Tooltip("Silent beyond this distance.")]
        [Min(0.01f)] public float maxDistance = 12f;

        [Header("Playback")]
        [Tooltip("At most this many emitters of the same sound play at once (the nearest ones).")]
        [Min(1)] public int maxPlaying = 8;
        [Tooltip("Start at a random point in the clip so neighbouring emitters don't play in sync.")]
        public bool randomStart = true;
        [Tooltip("Seconds to fade in or out as the player enters or leaves hearing range.")]
        [Min(0f)] public float fade = 0.5f;

        const float CheckInterval = 0.25f;
        // Sorting by distance for every emitter at once; shared so 300 emitters cost one sort per interval
        const float RankInterval = 0.2f;

        static readonly List<SoundEmitter> all = new List<SoundEmitter>();
        static readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        static readonly System.Comparison<SoundEmitter> byDistance = (a, b) => a.sortKey.CompareTo(b.sortKey);
        static Transform listener;
        static float lastRank = float.NegativeInfinity;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            all.Clear();
            listener = null;
            lastRank = float.NegativeInfinity;
        }

        private SoundHandle handle;
        private float range;
        private float nextCheck;
        private string key;
        private float sortKey;
        private bool inRange;
        private bool allowed;

        void OnEnable()
        {
            // Spread the range checks so many emitters don't all run on the same frame
            nextCheck = Time.unscaledTime + Random.value * CheckInterval;
            key = MakeKey();
            all.Add(this);
        }

        void OnDisable()
        {
            all.Remove(this);
            handle.Stop(fade);
        }

        string MakeKey() => clip != null ? "clip:" + clip.name : (sound ?? "");

        // Works out, for every emitter, whether the player is in range and whether it is one of the nearest
        // Max Playing of its sound. Runs at most once per RankInterval whichever emitter asks first.
        static void Rank()
        {
            if (Time.unscaledTime - lastRank < RankInterval) return;
            lastRank = Time.unscaledTime;

            if (listener == null)
            {
                var found = FindAnyObjectByType<AudioListener>();
                if (found == null) return;
                listener = found.transform;
            }

            Vector3 lp = listener.position;
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                e.range = e.clip != null ? e.maxDistance : AudioManager.MaxDistance(e.sound);
                // A little past Max Distance so the sound is already running, at zero volume, when it becomes audible
                float reach = e.range + 2f;
                float d = (lp - e.transform.position).sqrMagnitude;
                e.inRange = e.range > 0f && d < reach * reach;
                // Emitters already playing count as closer, so two similar distances don't swap every interval
                e.sortKey = e.handle.IsPlaying ? d * 0.64f : d;
                e.allowed = false;
            }

            all.Sort(byDistance);
            counts.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                if (!e.inRange) continue;
                counts.TryGetValue(e.key, out int n);
                if (n < Mathf.Max(1, e.maxPlaying)) e.allowed = true;
                counts[e.key] = n + 1;
            }
        }

        // Changing the sound in play mode swaps it at the next range check
        void OnValidate()
        {
            if (maxDistance <= minDistance) maxDistance = minDistance + 0.01f;
            if (!Application.isPlaying) return;
            handle.Stop(0.1f);
            key = MakeKey();
            lastRank = float.NegativeInfinity;
            nextCheck = 0f;
        }

        void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + CheckInterval;

            Rank();
            if (listener == null || range <= 0f) return;

            if (inRange && allowed && !handle.IsPlaying)
            {
                handle = clip != null
                    ? AudioManager.PlayAt(clip, transform, volume, true, minDistance, maxDistance, RandomPitch())
                    : AudioManager.PlayAt(sound, transform, volume);
                handle.Loop = true;
                if (randomStart) handle.PlaybackTime = Random.Range(0f, 600f);
                handle.FadeIn(fade);
            }
            else if (!(inRange && allowed) && handle.IsPlaying)
            {
                handle.Stop(fade);
            }
        }

        float RandomPitch()
        {
            float lo = Mathf.Min(pitch.x, pitch.y), hi = Mathf.Max(pitch.x, pitch.y);
            return hi > 0f ? Random.Range(lo, hi) : 1f;
        }

        void OnDrawGizmosSelected()
        {
            float r = clip != null ? maxDistance : range;
            // Outside play mode, read the distance straight from the library prefab
            if (r <= 0f && !Application.isPlaying)
            {
                var library = Resources.Load<AudioManager>("AudioManager");
                if (library != null) r = library.MaxDistanceOf(sound);
            }
            Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, r > 0f ? r : 12f);
        }
    }
}
