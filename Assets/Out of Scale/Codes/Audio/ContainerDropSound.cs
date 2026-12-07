using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    // Impact sound for a physics object: plays every time it hits something hard enough (a drop, a crate bumping a
    // crate, a ball rolling into glass), louder the harder the hit. The sound depends on what the two things are made
    // of: anything hitting glass clinks, metal clanks, wood knocks; other hits use the generic thud.
    // Soft bumps, resting contact and the level settling on load stay silent, and a short cooldown stops rattling
    // spam. When two objects that both have this component collide, only one of them plays.
    // Goes on any physics object next to its Rigidbody. Sounds are ids from the AudioManager library; an id that is
    // not in the library falls back to the generic thud. Bigger resizable objects sound deeper.
    // (Named ContainerDropSound because it started as the container drop thud; scenes reference it by this name.)
    [RequireComponent(typeof(Rigidbody))]
    public class ContainerDropSound : MonoBehaviour
    {
        public enum Surface { Auto, Generic, Wood, Metal, Glass, Stone }

        [Tooltip("What this object is made of. Auto works it out from its material and object names.")]
        public Surface surface = Surface.Auto;
        [Tooltip("Generic thud, and the fallback when a surface sound is missing from the library.")]
        [SoundId] public string sound = "container_drop";
        [Tooltip("Used instead of the generic thud when the object has been shrunk below the scale below. Empty = never.")]
        [SoundId] public string smallSound = "drop_small";
        [SoundId] public string glassSound = "impact_glass";
        [SoundId] public string metalSound = "impact_metal";
        [SoundId] public string woodSound = "impact_wood";
        [Tooltip("Scale multiplier (1 = normal size) below which the small sound plays.")]
        [Range(0.05f, 1f)] public float smallScale = 0.6f;
        [Tooltip("Impacts slower than this (m/s) make no sound.")]
        [Min(0f)] public float minImpactSpeed = 1.2f;
        [Tooltip("Impact speed (m/s) that plays at full volume; softer impacts are quieter.")]
        [Min(0.01f)] public float fullVolumeSpeed = 6f;
        [Tooltip("Shortest gap between two impact sounds from this object (seconds).")]
        [Min(0f)] public float cooldown = 0.12f;
        [Tooltip("Stay quiet while the glove is holding it, so carrying it along a wall doesn't rattle.")]
        public bool silentWhileHeld = true;
        [Tooltip("Seconds after the object appears before any sound can play.")]
        [Min(0f)] public float startupGrace = 2.5f;
        [Tooltip("Slower than this (m/s) counts as still.")]
        [Min(0f)] public float stillSpeed = 0.1f;
        [Tooltip("Seconds it must stay still (after loading) before it makes sounds.")]
        [Min(0f)] public float stillTime = 0.3f;

        static bool warnedNoManager;
        // surface of whatever we hit, worked out once per collider
        static readonly Dictionary<Collider, Surface> colliderSurfaces = new Dictionary<Collider, Surface>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            warnedNoManager = false;
            colliderSurfaces.Clear();
        }

        private MoveableObject moveable;
        private Rigidbody body;
        private ResizableObject resizable;
        private Surface mySurface;
        private float graceEnd;
        private float stillFor;
        private bool settled;
        private bool held;
        private float lastPlayed = float.NegativeInfinity;

        void Awake()
        {
            moveable = GetComponent<MoveableObject>();
            body = GetComponent<Rigidbody>();
            resizable = GetComponentInParent<ResizableObject>();
            mySurface = surface != Surface.Auto ? surface : Detect(gameObject);
            // The library is the AudioManager prefab in Resources; scenes don't need their own copy.
            if (!warnedNoManager && Application.isPlaying && AudioManager.Instance == null)
            {
                warnedNoManager = true;
                Debug.LogWarning("[ContainerDropSound] The AudioManager could not be created, so '" + name +
                    "' will be silent. Check that Assets/Out of Scale/Audio/Resources/AudioManager.prefab exists.", this);
            }
        }

        void OnEnable()
        {
            // Objects settling onto the floor as the scene loads shouldn't make noise
            graceEnd = Time.time + startupGrace;
            settled = false;
            stillFor = 0f;
        }

        void Update()
        {
            held = moveable != null && moveable.isBeingHeld;
            if (settled) return;
            if (held || body.IsSleeping()) { settled = true; return; }
            stillFor = body.linearVelocity.sqrMagnitude < stillSpeed * stillSpeed ? stillFor + Time.deltaTime : 0f;
            if (stillFor >= stillTime) settled = true;
        }

        void OnCollisionEnter(Collision collision)
        {
            if (!settled || Time.time < graceEnd) return;
            if (silentWhileHeld && held) return;
            if (Time.time - lastPlayed < cooldown) return;

            float speed = collision.relativeVelocity.magnitude;
            if (speed < minImpactSpeed) return;

            // Both bodies get this callback: let only one of them play
            var other = collision.rigidbody != null ? collision.rigidbody.GetComponent<ContainerDropSound>() : null;
            if (other != null && other != this && other.isActiveAndEnabled && other.settled &&
                other.GetHashCode() < GetHashCode())
                return;

            Surface hit = SurfaceOf(collision.collider);
            string id = Pick(mySurface, hit);
            if (string.IsNullOrEmpty(id) || !AudioManager.Has(id)) id = sound;

            lastPlayed = Time.time;
            float volume = Mathf.Clamp(speed / fullVolumeSpeed, 0.2f, 1f);
            var handle = AudioManager.PlayAt(id, collision.contactCount > 0 ? collision.GetContact(0).point : transform.position,
                                             volume, SoundSize.Pitch(resizable));
            // An impact is a one-shot. If the library entry has Loop ticked it would repeat forever, so force it off.
            handle.Loop = false;
        }

        string Pick(Surface a, Surface b)
        {
            if (a == Surface.Glass || b == Surface.Glass) return glassSound;
            if (a == Surface.Metal || b == Surface.Metal)
                return Small() ? smallSound : metalSound;
            if (a == Surface.Wood) return woodSound;
            return Small() ? smallSound : sound;
        }

        bool Small() => resizable != null && resizable.ScaleMultiplier < smallScale && !string.IsNullOrEmpty(smallSound) &&
                        AudioManager.Has(smallSound);

        static Surface SurfaceOf(Collider c)
        {
            if (c == null) return Surface.Generic;
            var key = c;
            if (colliderSurfaces.TryGetValue(key, out var s)) return s;
            var own = c.GetComponentInParent<ContainerDropSound>();
            s = own != null && own.surface != Surface.Auto ? own.surface : Detect(c.gameObject);
            colliderSurfaces[key] = s;
            return s;
        }

        // Guess the surface from the material and object names (this one, and up to two parents for the materials)
        public static Surface Detect(GameObject go)
        {
            var sb = new System.Text.StringBuilder(go.name);
            // explicit null checks: Unity's fake-null objects don't work with ??
            Renderer r = go.GetComponent<Renderer>();
            if (r == null) r = go.GetComponentInChildren<Renderer>();
            if (r == null) r = go.GetComponentInParent<Renderer>();
            if (r != null)
                foreach (var m in r.sharedMaterials)
                    if (m != null) sb.Append(' ').Append(m.name);
            string n = sb.ToString().ToLowerInvariant();
            if (Has(n, "glass", "window", "lens", "bulb")) return Surface.Glass;
            if (Has(n, "metal", "brass", "copper", "bronze", "gold", "steel", "iron", "chrome", "silver", "gear", "pipe",
                    "cage", "sphere", "ball", "clock_hand", "magnet", "lamp", "lantern", "lmap", "valve", "gauge")) return Surface.Metal;
            if (Has(n, "wood", "crate", "plank", "container", "box", "shelf", "cabinet", "desk", "chair", "table", "pendulumclock"))
                return Surface.Wood;
            if (Has(n, "stone", "brick", "concrete", "marble", "mable", "wall", "pillar", "floor", "tile")) return Surface.Stone;
            return Surface.Generic;
        }

        static bool Has(string s, params string[] words)
        {
            foreach (var w in words) if (s.Contains(w)) return true;
            return false;
        }
    }
}
