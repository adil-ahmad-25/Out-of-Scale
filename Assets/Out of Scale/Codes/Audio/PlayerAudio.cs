using UnityEngine;

namespace OutOfScale
{
    // Every sound the player makes: footsteps, jump, landing, the size gun and the glove.
    // Goes on the player next to FPSController; the gun and glove are found automatically if left empty.
    // Each text field is a sound id from the AudioManager library. Leave one empty to mute that sound.
    // While this is enabled the gun and glove stop playing their own built-in sounds.
    [RequireComponent(typeof(FPSController))]
    public class PlayerAudio : MonoBehaviour
    {
        [Header("Footsteps")]
        public string footstep = "footstep_wood";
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
        public string gunGrow = "gun_grow";
        public string gunShrink = "gun_shrink";
        public string gunBeamLoop = "gun_beam_loop";
        public float growPitch = 1.15f;
        public float shrinkPitch = 0.8f;

        [Header("Ultra Glove")]
        public UltraGlove glove;
        public string pickup = "glove_pickup";
        public string drop = "glove_drop";
        public string rotateLoop = "glove_rotate_loop";

        private FPSController controller;
        private Rigidbody rb;

        private float stepTravel;
        private bool wasGrounded = true;
        private float airTime;
        private float fallSpeed;

        private SoundHandle beam;
        private SoundHandle rotate;

        void Awake()
        {
            controller = GetComponent<FPSController>();
            rb = GetComponent<Rigidbody>();
            if (gun == null) gun = GetComponentInChildren<SizeGun>(true);
            if (gun == null) gun = FindFirstObjectByType<SizeGun>(FindObjectsInactive.Include);
            if (glove == null) glove = GetComponentInChildren<UltraGlove>(true);
            if (glove == null) glove = FindFirstObjectByType<UltraGlove>(FindObjectsInactive.Include);
        }

        void OnEnable()
        {
            if (gun != null)
            {
                gun.SilenceOwnSound = true;
                gun.BeamChanged += OnBeamChanged;
            }
            if (glove != null)
            {
                glove.SilenceOwnSound = true;
                glove.PickedUp += OnPickedUp;
                glove.Dropped += OnDropped;
                glove.RotatingChanged += OnRotatingChanged;
            }
        }

        void OnDisable()
        {
            if (gun != null)
            {
                gun.SilenceOwnSound = false;
                gun.BeamChanged -= OnBeamChanged;
            }
            if (glove != null)
            {
                glove.SilenceOwnSound = false;
                glove.PickedUp -= OnPickedUp;
                glove.Dropped -= OnDropped;
                glove.RotatingChanged -= OnRotatingChanged;
            }
            beam.Stop();
            rotate.Stop();
        }

        void Update()
        {
            if (PauseMenu.IsPaused) return;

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
                Play(footstep);
            }
        }

        // 0 idle, 1 growing, 2 shrinking: a sting when the beam starts, then a hum pitched up or down while held
        void OnBeamChanged(int mode)
        {
            beam.Stop(0.05f);
            if (mode == 0) return;
            Play(mode == 1 ? gunGrow : gunShrink);
            beam = Play(gunBeamLoop);
            beam.Pitch = mode == 1 ? growPitch : shrinkPitch;
        }

        void OnPickedUp() => Play(pickup);

        void OnDropped() => Play(drop);

        void OnRotatingChanged(bool on)
        {
            if (on) rotate = Play(rotateLoop);
            else rotate.Stop(0.05f);
        }

        static SoundHandle Play(string id, float volume = 1f) =>
            string.IsNullOrEmpty(id) ? default : AudioManager.Play(id, volume);
    }
}
