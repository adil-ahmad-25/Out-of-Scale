using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections;

namespace OutOfScale
{
    public class SizeGun : MonoBehaviour
    {
        [Header("References")]
        public Camera playerCamera;
        public Transform shootPoint;
        public LineRenderer laserLine;

        [Header("Settings")]
        public float range = 100f;

        [Header("Sound (empty = default clip from Audio/Resources/Sfx)")]
        public AudioClip growSound;
        public AudioClip shrinkSound;
        public AudioClip beamLoop;

        [Header("Laser Materials")]
        public Material greenLaserMaterial;
        public Material redLaserMaterial;

        [Header("Limit Feedback")]
        public Transform gunVisual;
        public float shakeAmount = 0.03f;
        public float shakeDuration = 0.1f;

        // Fired when the beam starts, stops or switches: 0 idle, 1 growing, 2 shrinking
        public event System.Action<int> BeamChanged;
        // Set by PlayerAudio, which plays the gun's sounds through the AudioManager instead
        public bool SilenceOwnSound { get; set; }

        private SfxPlayer sfx;
        // 0 idle, 1 growing, 2 shrinking
        private int beamMode;

        private ResizableObject currentTarget;

        private Vector3 currentHitPoint;

        private OutlineTarget currentOutline;

        private bool shakeRunning;
        private float lastLimitFeedbackTime;

        void Start()
        {
            if (laserLine != null)
            {
                laserLine.enabled = false;
            }

            sfx = gameObject.AddComponent<SfxPlayer>();
            if (growSound == null) growSound = SfxPlayer.Load("gun_grow");
            if (shrinkSound == null) shrinkSound = SfxPlayer.Load("gun_shrink");
            if (beamLoop == null) beamLoop = SfxPlayer.Load("gun_beam_loop");
        }

        void Update()
        {
            if (PauseMenu.IsPaused) return;

            DetectTarget();

            bool usingLaser = false;
            int mode = 0;

            if (currentTarget != null)
            {
                if (Mouse.current.leftButton.isPressed)
                {
                    currentTarget.Grow();

                    HandleScaleLimitFeedback();

                    UpdateLaser();
                    usingLaser = true;
                    mode = 1;
                }
                else if (Mouse.current.rightButton.isPressed)
                {
                    currentTarget.Shrink();

                    HandleScaleLimitFeedback();

                    UpdateLaser();
                    usingLaser = true;
                    mode = 2;
                }
            }

            if (laserLine != null)
            {
                laserLine.enabled = usingLaser;
            }

            UpdateSound(mode);
        }

        // Magnify / shrink sting when the beam starts, then a beam hum pitched up or down while held
        void UpdateSound(int mode)
        {
            if (mode == beamMode)
                return;
            beamMode = mode;
            BeamChanged?.Invoke(mode);

            if (SilenceOwnSound)
            {
                sfx.Stop();
                return;
            }
            if (mode == 0)
            {
                sfx.Stop();
                return;
            }
            sfx.Play(mode == 1 ? growSound : shrinkSound);
            sfx.Loop(beamLoop, mode == 1 ? 1.15f : 0.8f);
        }

        void DetectTarget()
        {
            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f));

            int raycastMask =
                ~LayerMask.GetMask("ObjectBarrier", "Glass");

            if (Physics.Raycast(ray, out RaycastHit hit, range, raycastMask))
            {
                currentHitPoint = hit.point;

                ResizableObject resizable =
    hit.collider.GetComponent<ResizableObject>();

                if (resizable != null)
                {
                    if (currentTarget != resizable)
                    {
                        RemoveHighlight();

                        currentTarget = resizable;

                        currentOutline =
                            currentTarget.GetComponent<OutlineTarget>();

                        if (currentOutline != null)
                        {
                            currentOutline.ShowOutline();
                        }
                    }

                    return;
                }
            }

            RemoveHighlight();
        }

        void UpdateLaser()
        {
            if (laserLine == null || shootPoint == null)
                return;

            laserLine.SetPosition(0, shootPoint.position);
            laserLine.SetPosition(1, currentHitPoint);
        }

        void RemoveHighlight()
        {
            if (currentOutline != null)
            {
                currentOutline.HideOutline();
            }

            currentOutline = null;
            currentTarget = null;
        }

        private void HandleScaleLimitFeedback()
        {
            if (!currentTarget.ScaleLimitReached)
            {
                if (laserLine != null &&
                    greenLaserMaterial != null)
                {
                    laserLine.material =
                        greenLaserMaterial;
                }

                return;
            }

            if (laserLine != null &&
                redLaserMaterial != null)
            {
                laserLine.material =
                    redLaserMaterial;
            }

            if (Time.time - lastLimitFeedbackTime < 0.15f)
                return;

            lastLimitFeedbackTime = Time.time;

            currentTarget.Pulse();

            if (currentOutline != null)
                currentOutline.FlashRed();

            ShakeGun();
        }

        private void ShakeGun()
        {
            if (gunVisual == null || shakeRunning)
                return;

            StartCoroutine(ShakeRoutine());
        }

        private IEnumerator ShakeRoutine()
        {
            shakeRunning = true;

            Vector3 originalPos =
                gunVisual.localPosition;

            float timer = 0f;

            while (timer < shakeDuration)
            {
                timer += Time.deltaTime;

                gunVisual.localPosition =
                    originalPos +
                    Random.insideUnitSphere *
                    shakeAmount;

                yield return null;
            }

            gunVisual.localPosition =
                originalPos;

            shakeRunning = false;
        }
    }
}