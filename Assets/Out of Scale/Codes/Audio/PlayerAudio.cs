using UnityEngine;

namespace OutOfScale
{
    // Which set of sounds the size gun or glove uses. A picks ids ending in _a, B in _b, C in _c
    // (gun_start_a, glove_pickup_b ...). A missing id falls back to the original one.
    public enum SoundSet { Original = 0, A = 1, B = 2, C = 3 }

    // Every sound the player makes: footsteps, jump, landing, the size gun and the glove.
    // Goes on the player next to FPSController; the gun and glove are found automatically if left empty.
    // Each text field is a sound id from the AudioManager library. Leave one empty to mute that sound.
    // The gun and glove only raise events; all their sound is played here.
    [RequireComponent(typeof(FPSController))]
    public class PlayerAudio : MonoBehaviour
    {
        [Header("Footsteps")]
        public string footstep = "footstep_wood";
        [Tooltip("Played instead of the footstep above on floors whose material or object name sounds like metal.")]
        public string footstepMetal = "footstep_metal";
        [Tooltip("Played on floors whose material or object name sounds like stone, brick or concrete.")]
        public string footstepStone = "footstep_stone";
        public string[] metalWords = { "metal", "iron", "steel", "grate", "grill", "brass", "copper", "pipe" };
        public string[] stoneWords = { "stone", "brick", "concrete", "rock", "cobble", "tile", "marble" };
        [Tooltip("Metres walked between two footsteps.")]
        [Min(0.1f)] public float stepDistance = 2f;
        [Tooltip("Slower than this (m/s) counts as standing still.")]
        public float minStepSpeed = 0.5f;

        [Header("Jump / Land")]
        public string jump = "jump";
        public string land = "land";
        [Tooltip("Shorter hops than this (seconds in the air) land silently.")]
        public float minAirTime = 0.2f;
        [Tooltip("Fall speed (m/s) that gives a full-volume landing; softer landings are quieter.")]
        public float hardLandingSpeed = 12f;

        [Header("Size Gun")]
        public SizeGun gun;
        [Tooltip("Original, or an alternative set (ids ending in _a, _b, _c).")]
        public SoundSet gunSoundSet = SoundSet.Original;
        [Tooltip("Start sound for both grow and shrink, used when the ones below don't exist.")]
        public string gunStart = "gun_start";
        public string gunGrowStart = "gun_grow_start";
        public string gunShrinkStart = "gun_shrink_start";
        [Tooltip("Starts when gunStart finishes and loops until the player lets go.")]
        public string gunZoomLoop = "gun_zoom_loop";
        public float growPitch = 1.15f;
        public float shrinkPitch = 0.8f;

        [Header("Ultra Glove")]
        public UltraGlove glove;
        [Tooltip("Original, or an alternative set (ids ending in _a, _b, _c).")]
        public SoundSet gloveSoundSet = SoundSet.Original;
        public string pickup = "glove_pickup";
        public string drop = "glove_drop";
        public string rotateLoop = "glove_rotate_loop";
        [Tooltip("Quiet hum while something is held. Empty = none.")]
        public string carryHum = "glove_carry_hum";

        private FPSController controller;
        private Rigidbody rb;

        private float stepTravel;
        private bool wasGrounded = true;
        private float airTime;
        private float fallSpeed;

        private SoundHandle beamStart;
        private SoundHandle beam;
        private int beamMode;
        private SoundHandle rotate;
        private SoundHandle hum;
        private readonly RaycastHit[] floorHits = new RaycastHit[8];

        void Awake()
        {
            controller = GetComponent<FPSController>();
            rb = GetComponent<Rigidbody>();
            if (gun == null) gun = GetComponentInChildren<SizeGun>(true);
            if (gun == null) gun = FindAnyObjectByType<SizeGun>(FindObjectsInactive.Include);
            if (glove == null) glove = GetComponentInChildren<UltraGlove>(true);
            if (glove == null) glove = FindAnyObjectByType<UltraGlove>(FindObjectsInactive.Include);
        }

        void OnEnable()
        {
            if (gun != null)
            {
                gun.BeamChanged += OnBeamChanged;
            }
            if (glove != null)
            {
                glove.PickedUp += OnPickedUp;
                glove.Dropped += OnDropped;
                glove.RotatingChanged += OnRotatingChanged;
            }
        }

        void OnDisable()
        {
            if (gun != null)
            {
                gun.BeamChanged -= OnBeamChanged;
            }
            if (glove != null)
            {
                glove.PickedUp -= OnPickedUp;
                glove.Dropped -= OnDropped;
                glove.RotatingChanged -= OnRotatingChanged;
            }
            beamStart.Stop();
            beam.Stop();
            beamMode = 0;
            rotate.Stop();
            hum.Stop();
        }

        void Update()
        {
            if (PauseMenu.IsPaused || PauseMenu.InCutscene) return;

            bool grounded = controller.IsGrounded;

            if (grounded)
            {
                if (!wasGrounded && airTime >= minAirTime)
                    Play(land, Mathf.Clamp(fallSpeed / hardLandingSpeed, 0.3f, 1f));
                airTime = 0f;
                fallSpeed = 0f;
                UpdateFootsteps();
            }
            else
            {
                // Left the ground going up = a jump; walking off a ledge stays quiet
                if (wasGrounded && rb != null && rb.linearVelocity.y > 1f)
                    Play(jump);
                airTime += Time.deltaTime;
                if (rb != null) fallSpeed = Mathf.Max(fallSpeed, -rb.linearVelocity.y);
            }

            wasGrounded = grounded;

            // Zoom loop takes over once the start sound has finished, while the beam is still on
            if (beamMode != 0 && !beamStart.IsPlaying && !beam.IsPlaying)
            {
                beam = Play(Variant(gunZoomLoop, gunSoundSet));
                beam.Pitch = beamMode == 1 ? growPitch : shrinkPitch;
            }
        }

        void UpdateFootsteps()
        {
            float speed = controller.PlanarVelocity.magnitude;
            if (speed < minStepSpeed)
            {
                // Primed so the first step comes quickly once walking starts
                stepTravel = stepDistance * 0.7f;
                return;
            }

            stepTravel += speed * Time.deltaTime;
            if (stepTravel >= stepDistance)
            {
                stepTravel -= stepDistance;
                Play(FootstepForFloor());
            }
        }

        // 0 idle, 1 growing, 2 shrinking: the start sound, then Update() hands over to the zoom loop
        void OnBeamChanged(int mode)
        {
            bool wasOn = beamMode != 0;
            beamMode = mode;
            if (mode == 0)
            {
                beamStart.Stop(0.05f);
                beam.Stop(0.05f);
                return;
            }
            // Switching grow <-> shrink mid-beam keeps the loop going, just re-pitched
            if (wasOn && beam.IsPlaying)
            {
                beam.Pitch = mode == 1 ? growPitch : shrinkPitch;
                return;
            }
            if (!wasOn) beamStart = Play(Variant(mode == 1 ? gunGrowStart : gunShrinkStart, gunStart, gunSoundSet));
        }

        void OnPickedUp()
        {
            Play(Variant(pickup, gloveSoundSet));
            hum.Stop(0f);
            if (!string.IsNullOrEmpty(carryHum)) hum = Play(carryHum);
        }

        void OnDropped()
        {
            hum.Stop(0.15f);
            Play(Variant(drop, gloveSoundSet));
        }

        // Picks the footstep id from what the player stands on: metal and stone floors are recognised by the
        // name of their physic material, render material or object; anything else uses the default footstep.
        string FootstepForFloor()
        {
            Vector3 origin = transform.position + Vector3.up * 0.5f;
            int n = Physics.RaycastNonAlloc(origin, Vector3.down, floorHits, 2.5f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Collider floor = null;
            for (int i = 0; i < n; i++)
            {
                var c = floorHits[i].collider;
                if (c.transform.IsChildOf(transform) || floorHits[i].distance >= best) continue;
                best = floorHits[i].distance;
                floor = c;
            }
            if (floor == null) return footstep;

            if (Matches(floor, metalWords) && AudioManager.Has(footstepMetal)) return footstepMetal;
            if (Matches(floor, stoneWords) && AudioManager.Has(footstepStone)) return footstepStone;
            return footstep;
        }

        static bool Matches(Collider c, string[] words)
        {
            if (words == null) return false;
            string physic = c.sharedMaterial != null ? c.sharedMaterial.name : "";
            var r = c.GetComponent<Renderer>();
            string render = r != null && r.sharedMaterial != null ? r.sharedMaterial.name : "";
            foreach (string w in words)
            {
                if (string.IsNullOrEmpty(w)) continue;
                if (physic.IndexOf(w, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    render.IndexOf(w, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.name.IndexOf(w, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        void OnRotatingChanged(bool on)
        {
            if (on) rotate = Play(Variant(rotateLoop, gloveSoundSet));
            else rotate.Stop(0.05f);
        }

        static string Suffix(SoundSet set)
        {
            switch (set)
            {
                case SoundSet.A: return "_a";
                case SoundSet.B: return "_b";
                case SoundSet.C: return "_c";
                default: return null;
            }
        }

        // The id for a sound set: the suffixed one if it exists, else the original
        static string Variant(string id, SoundSet set) => Variant(id, null, set);

        // Like above, with a second id to use when the first doesn't exist (gun_grow_start -> gun_start)
        static string Variant(string id, string fallback, SoundSet set)
        {
            string suffix = Suffix(set);
            if (suffix != null)
            {
                if (!string.IsNullOrEmpty(id) && AudioManager.Has(id + suffix)) return id + suffix;
                if (!string.IsNullOrEmpty(fallback) && AudioManager.Has(fallback + suffix)) return fallback + suffix;
            }
            if (!string.IsNullOrEmpty(id) && AudioManager.Has(id)) return id;
            return string.IsNullOrEmpty(fallback) ? id : fallback;
        }

        static SoundHandle Play(string id, float volume = 1f) =>
            string.IsNullOrEmpty(id) ? default : AudioManager.Play(id, volume);
    }
}
