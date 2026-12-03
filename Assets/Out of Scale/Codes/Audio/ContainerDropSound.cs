using UnityEngine;

namespace OutOfScale
{
    // Plays a thud when this object hits something, like a container dropped by the glove.
    // Louder the harder it lands; soft bumps and the object resting against things stay silent.
    // Goes on any physics object next to its Rigidbody. Sound is an id from the AudioManager library.
    // It stays quiet while the level loads and objects settle: it only arms once the body has been still
    // (or asleep) or has been held by the glove. Bigger resizable objects thud deeper.
    [RequireComponent(typeof(Rigidbody))]
    public class ContainerDropSound : MonoBehaviour
    {
        [SoundId] public string sound = "container_drop";
        [Tooltip("Used instead when the object has been shrunk below the scale below. Empty = always use the sound above.")]
        [SoundId] public string smallSound = "drop_small";
        [Tooltip("Scale multiplier (1 = normal size) below which the small sound plays.")]
        [Range(0.05f, 1f)] public float smallScale = 0.6f;
        [Tooltip("Impacts slower than this (m/s) make no sound.")]
        [Min(0f)] public float minImpactSpeed = 1.5f;
        [Tooltip("Impact speed (m/s) that plays at full volume; softer impacts are quieter.")]
        [Min(0.01f)] public float fullVolumeSpeed = 6f;
        [Tooltip("Stay quiet while the glove is holding it, so only a real drop makes noise.")]
        public bool silentWhileHeld = true;
        [Tooltip("Seconds after the object appears before any thud can play.")]
        [Min(0f)] public float startupGrace = 2.5f;
        [Tooltip("Slower than this (m/s) counts as still.")]
        [Min(0f)] public float stillSpeed = 0.1f;
        [Tooltip("Seconds it must stay still before it arms.")]
        [Min(0f)] public float stillTime = 0.3f;

        static bool warnedNoManager;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetWarning() => warnedNoManager = false;

        private MoveableObject moveable;
        private Rigidbody body;
        private ResizableObject resizable;
        private float graceEnd;
        private float stillFor;
        private bool settled;
        private bool armed;
        private bool wasHeld;

        void Awake()
        {
            moveable = GetComponent<MoveableObject>();
            body = GetComponent<Rigidbody>();
            resizable = GetComponentInParent<ResizableObject>();
            // The library is the AudioManager prefab in Resources; scenes don't need their own copy.
            // Logged once, not once per container
            if (!warnedNoManager && Application.isPlaying && AudioManager.Instance == null)
            {
                warnedNoManager = true;
                Debug.LogWarning("[ContainerDropSound] The AudioManager could not be created, so '" + name +
                    "' will be silent. Check that Assets/Out of Scale/Audio/Resources/AudioManager.prefab exists.", this);
            }
        }

        void OnEnable()
        {
            // Objects settling onto the floor as the scene loads shouldn't thud
            graceEnd = Time.time + startupGrace;
            settled = false;
            armed = false;
            wasHeld = false;
            stillFor = 0f;
        }

        // Arms after the first time it is still, asleep or held. After a thud, it re-arms only when picked up again.
        void Update()
        {
            bool held = moveable != null && moveable.isBeingHeld;

            if (!settled)
            {
                if (held || body.IsSleeping())
                {
                    settled = true;
                }
                else
                {
                    stillFor = body.linearVelocity.sqrMagnitude < stillSpeed * stillSpeed ? stillFor + Time.deltaTime : 0f;
                    if (stillFor >= stillTime) settled = true;
                }
                if (settled) armed = true;
            }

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
            bool small = resizable != null && resizable.ScaleMultiplier < smallScale &&
                         !string.IsNullOrEmpty(smallSound) && AudioManager.Has(smallSound);
            var handle = AudioManager.PlayAt(small ? smallSound : sound, transform.position, volume, SoundSize.Pitch(resizable));
            // A thud is a one-shot. If the library entry has Loop ticked it would repeat forever, so force it off.
            handle.Loop = false;
        }
    }
}
