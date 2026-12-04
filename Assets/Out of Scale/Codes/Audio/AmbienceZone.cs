using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    // A trigger area with its own background loop. While the player is inside, the AudioManager plays this
    // zone's ambience; on leaving it goes back to the zone the player is still in (zones can nest and overlap,
    // the most recently entered wins), or to the default ambience.
    // Put it on an object with a Collider; Is Trigger is switched on for you. The player must have the Player tag.
    [RequireComponent(typeof(Collider))]
    public class AmbienceZone : MonoBehaviour
    {
        [Tooltip("Ambience loop from the AudioManager library.")]
        [SoundId] public string ambience;
        [Tooltip("Seconds to crossfade into this ambience.")]
        [Min(0f)] public float fade = 2f;
        [Tooltip("Seconds to crossfade back out when no other zone applies.")]
        [Min(0f)] public float exitFade = 2f;

        // Zones the player is inside, oldest first
        static readonly List<AmbienceZone> stack = new List<AmbienceZone>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => stack.Clear();

        private readonly HashSet<Collider> inside = new HashSet<Collider>();

        void Reset()
        {
            var c = GetComponent<Collider>();
            if (c != null) c.isTrigger = true;
        }

        void OnDisable()
        {
            inside.Clear();
            if (stack.Remove(this)) Apply(exitFade);
        }

        void OnTriggerEnter(Collider other)
        {
            if (!other.CompareTag("Player")) return;
            inside.Add(other);
            if (stack.Contains(this)) return;
            stack.Add(this);
            Apply(fade);
        }

        void OnTriggerExit(Collider other)
        {
            if (!inside.Remove(other) || inside.Count > 0) return;
            if (stack.Remove(this)) Apply(exitFade);
        }

        // Plays the top zone's ambience, or the default when the player is in no zone
        static void Apply(float fadeTime)
        {
            string id = null;
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                if (stack[i] != null && !string.IsNullOrEmpty(stack[i].ambience))
                {
                    id = stack[i].ambience;
                    break;
                }
            }
            if (id == null) id = AudioManager.DefaultAmbience;
            AudioManager.PlayAmbience(id, fadeTime);
        }
    }
}
