using UnityEngine;

namespace OutOfScale
{
    // Plays a thud when this object hits something, like a container dropped by the glove.
    // Louder the harder it lands; soft bumps and the object resting against things stay silent.
    // Goes on any physics object next to its Rigidbody. Sound is an id from the AudioManager library.
    [RequireComponent(typeof(Rigidbody))]
    public class ContainerDropSound : MonoBehaviour
    {
        [SoundId] public string sound = "container_drop";
        [Tooltip("Impacts slower than this (m/s) make no sound.")]
        [Min(0f)] public float minImpactSpeed = 1.5f;
        [Tooltip("Impact speed (m/s) that plays at full volume; softer impacts are quieter.")]
        [Min(0.01f)] public float fullVolumeSpeed = 6f;
        [Tooltip("Stay quiet while the glove is holding it, so only a real drop makes noise.")]
        public bool silentWhileHeld = true;

        const float StartupGrace = 0.5f;

        static bool warnedNoManager;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetWarning() => warnedNoManager = false;

        private MoveableObject moveable;
        private float graceEnd;
        private bool armed;
        private bool wasHeld;

        void Awake()
        {
            moveable = GetComponent<MoveableObject>();
            // Logged once, not once per container
            if (!warnedNoManager && FindFirstObjectByType<AudioManager>(FindObjectsInactive.Include) == null)
            {
                warnedNoManager = true;
                Debug.LogWarning("[ContainerDropSound] No AudioManager in the scene, so '" + name +
                    "' can't pick its sound from the scene's library. Add an AudioManager object to the scene.", this);
            }
        }

        void OnEnable()
        {
            // Objects settling onto the floor as the scene loads shouldn't thud
            graceEnd = Time.time + StartupGrace;
            armed = true;
            wasHeld = false;
        }

        // Picking it up again readies the next drop. Until then, bounces and scrapes after the first thud are silent.
        void Update()
        {
            bool held = moveable != null && moveable.isBeingHeld;
            if (held && !wasHeld) armed = true;
            wasHeld = held;
        }

        // Plays once per drop: the first hard impact, then nothing until it has been picked up again
        void OnCollisionEnter(Collision collision)
        {
            if (!armed) return;
            if (Time.time < graceEnd) return;
            if (silentWhileHeld && wasHeld) return;

            float speed = collision.relativeVelocity.magnitude;
            if (speed < minImpactSpeed) return;

            armed = false;
            float volume = Mathf.Clamp(speed / fullVolumeSpeed, 0.25f, 1f);
            var handle = AudioManager.PlayAt(sound, transform.position, volume);
            // A thud is a one-shot. If the library entry has Loop ticked it would repeat forever, so force it off.
            handle.Loop = false;
        }
    }
}
