using UnityEngine;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using System.Collections;

namespace OutOfScale
{
    public class SizeGun : MonoBehaviour
    {
        [Header("References")]
        public Camera playerCamera;
        public Transform shootPoint;
        public ParticleSystem laserParticles;
        public Transform particleTarget;

        [Header("Settings")]
        public float range = 100f;

        [Header("Laser Materials")]
        public Material greenLaserMaterial;
        public Material redLaserMaterial;

        [Header("Limit Feedback")]
        public Transform gunVisual;
        public float shakeAmount = 0.03f;
        public float shakeDuration = 0.1f;

        [Header("No Target Feedback")]
        public float noRotationAngle = 15f;
        public float noRotationDuration = 0.4f;

        private bool isPlayingNoFeedback;
        private float noFeedbackTimer;
        private Vector3 gunStartRotation;
        private float lastBlockedFeedbackTime;
        private ParticleSystemRenderer laserRenderer;

        [Header("Resize Block Check")]
        public Transform playerTransform;
        public float playerObjectCheckDistance = 3f;
        public LayerMask resizeBlockLayers;

        [System.Serializable]
        public class GunMaterialTarget
        {
            public Renderer renderer;

            public Material baseMaterial;
            public Material targetMaterial;
            public Material resizingMaterial;
            public Material limitReachedMaterial;
        }

        [Header("Gun Material Feedback")]
        public GunMaterialTarget[] materialTargets;

        [Tooltip("Off = the glow swaps straight to each state's material (Adil's original). On = it eases between states (GlowFader, saved in GlowMats/Saved Teal Glow (Thanh)).")]
        public bool smoothGlow = false;
        [Tooltip("Smooth Glow only: how fast the glow eases to the next state. About 95% of the way in 3 / this many seconds.")]
        public float glowFadeSpeed = 6f;

        private readonly Dictionary<Renderer, GlowFader> glowFaders = new Dictionary<Renderer, GlowFader>();


        // Fired when the beam starts, stops or switches: 0 idle, 1 growing, 2 shrinking
        public event System.Action<int> BeamChanged;
        // 0 idle, 1 growing, 2 shrinking
        private int beamMode;

        private ResizableObject currentTarget;

        private Vector3 currentHitPoint;

        private OutlineTarget currentOutline;

        private bool shakeRunning;
        private float lastLimitFeedbackTime;

        // Read by ObjectControlPrompt
        public ResizableObject CurrentTarget => currentTarget;

        void Start()
        {
            ObjectControlPrompt.Create(this);

            if (laserParticles != null)
            {
                laserRenderer = laserParticles.GetComponent<ParticleSystemRenderer>();
                laserParticles.Stop();
            }


            if (gunVisual != null)
            {
                gunStartRotation = gunVisual.localEulerAngles;
            }
        }

        void Update()
        {
            if (PauseMenu.IsPaused || PauseMenu.InCutscene) return;

            DetectTarget();

            bool usingLaser = false;
            int mode = 0;

            if (Mouse.current.leftButton.wasPressedThisFrame ||
                Mouse.current.rightButton.wasPressedThisFrame)
            {
                if (!HasValidTarget())
                {
                    TriggerNoFeedback();
                    AudioManager.Play("gun_dry_fire");
                }
            }

            if (currentTarget != null)
            {
                bool playerAboveObject = IsPlayerAboveObject();

                if (Mouse.current.leftButton.isPressed)
                {
                    if (playerAboveObject)
                    {
                        SetLaserMaterial(redLaserMaterial);

                        TriggerResizeBlockedFeedback();
                    }
                    else
                    {
                        SetLaserMaterial(greenLaserMaterial);
                        currentTarget.Grow();
                        HandleScaleLimitFeedback();
                    }

                    UpdateLaser();
                    usingLaser = true;
                    mode = 1;
                }
                else if (Mouse.current.rightButton.isPressed)
                {
                    if (playerAboveObject)
                    {
                        SetLaserMaterial(redLaserMaterial);

                        TriggerResizeBlockedFeedback();
                    }
                    else
                    {
                        SetLaserMaterial(greenLaserMaterial);
                        currentTarget.Shrink();
                        HandleScaleLimitFeedback();
                    }


                    UpdateLaser();
                    usingLaser = true;
                    mode = 2;
                }
            }

            if (laserParticles != null)
            {
                if (usingLaser)
                {
                    if (!laserParticles.isPlaying)
                        laserParticles.Play();
                }
                else
                {
                    if (laserParticles.isPlaying)
                        laserParticles.Stop();
                }
            }

            UpdateSound(mode);
            UpdateNoFeedback();
            UpdateGunMaterials();
        }

        // Tells listeners (PlayerAudio) when the beam starts, stops or switches
        void UpdateSound(int mode)
        {
            if (mode == beamMode)
                return;
            beamMode = mode;
            BeamChanged?.Invoke(mode);
        }

        // Called by EndingDirector when controls lock: stops the beam, its sound and the target outline
        public void StopBeam()
        {
            if (laserParticles != null && laserParticles.isPlaying)
                laserParticles.Stop();
            UpdateSound(0);
            RemoveHighlight();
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

                MoveableObject moveable =
                    hit.collider.GetComponentInParent<MoveableObject>();

                if (moveable != null && moveable.isBeingHeld)
                {
                    RemoveHighlight();
                    return;
                }

                if (resizable != null)
                {
                    if (currentTarget != resizable)
                    {
                        RemoveHighlight();

                        currentTarget = resizable;
                        // The library entry has a cooldown, so sweeping across objects doesn't rattle
                        AudioManager.Play("gun_lock_on");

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
            if (laserParticles == null || shootPoint == null)
                return;

            laserParticles.transform.position = shootPoint.position;

            Vector3 direction = currentHitPoint - shootPoint.position;

            if (direction.sqrMagnitude > 0.001f)
            {
                laserParticles.transform.rotation =
                    Quaternion.LookRotation(direction);
            }

            if (particleTarget != null)
            {
                particleTarget.position = currentHitPoint;
            }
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
                SetLaserMaterial(greenLaserMaterial);

                return;
            }

            SetLaserMaterial(redLaserMaterial);

            if (Time.time - lastLimitFeedbackTime < 0.15f)
                return;

            lastLimitFeedbackTime = Time.time;

            // The strain sound has its own 0.6 s cooldown in the AudioManager library
            AudioManager.Play("gun_size_limit");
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

        private void TriggerNoFeedback()
        {
            isPlayingNoFeedback = true;
            noFeedbackTimer = noRotationDuration;
        }

        private void UpdateNoFeedback()
        {
            if (gunVisual == null)
                return;

            if (isPlayingNoFeedback)
            {
                noFeedbackTimer -= Time.deltaTime;

                float progress =
                    1f - (noFeedbackTimer / noRotationDuration);

                float angle =
                    Mathf.Sin(progress * Mathf.PI * 4f) *
                    noRotationAngle;

                Vector3 rot = gunVisual.localEulerAngles;
                rot.z = gunStartRotation.z + angle;
                gunVisual.localEulerAngles = rot;

                if (noFeedbackTimer <= 0f)
                {
                    isPlayingNoFeedback = false;

                    rot = gunVisual.localEulerAngles;
                    rot.z = gunStartRotation.z;
                    gunVisual.localEulerAngles = rot;
                }
            }
            else
            {
                Vector3 rot = gunVisual.localEulerAngles;

                rot.z = Mathf.LerpAngle(
                    rot.z,
                    gunStartRotation.z,
                    Time.deltaTime * 10f);

                gunVisual.localEulerAngles = rot;
            }
        }

        private bool HasValidTarget()
        {
            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f));

            int raycastMask =
                ~LayerMask.GetMask("ObjectBarrier", "Glass");

            if (Physics.Raycast(ray, out RaycastHit hit, 1000f, raycastMask))
            {
                ResizableObject resizable =
                    hit.collider.GetComponent<ResizableObject>();

                MoveableObject moveable =
                    hit.collider.GetComponentInParent<MoveableObject>();

                if (moveable != null && moveable.isBeingHeld)
                    return false;

                return resizable != null &&
                       hit.distance <= range;
            }

            return false;
        }
        private bool IsPlayerAboveObject()
        {
            if (playerTransform == null || currentTarget == null)
                return false;

            if (Physics.Raycast(
                playerTransform.position,
                Vector3.down,
                out RaycastHit hit,
                playerObjectCheckDistance,
                resizeBlockLayers,
                QueryTriggerInteraction.Ignore))
            {
                ResizableObject objectBelow =
                    hit.collider.GetComponentInParent<ResizableObject>();

                return objectBelow == currentTarget;
            }

            return false;
        }
        private void TriggerResizeBlockedFeedback()
        {
            if (Time.time - lastBlockedFeedbackTime < 0.15f)
                return;

            lastBlockedFeedbackTime = Time.time;

            TriggerNoFeedback();
            // Only on the click itself, not every 0.15 s while the button is held
            if (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame)
                AudioManager.Play("gun_dry_fire");
        }

        private void UpdateGunMaterials()
        {
            bool isResizing =
                currentTarget != null &&
                (Mouse.current.leftButton.isPressed ||
                Mouse.current.rightButton.isPressed);

            bool blocked =
                currentTarget != null &&
                IsPlayerAboveObject();

            if (isResizing)
            {
                if (blocked || currentTarget.ScaleLimitReached)
                {
                    SetLimitReachedMaterials();
                }
                else
                {
                    SetResizingMaterials();
                }

                return;
            }

            if (currentTarget != null)
            {
                SetTargetMaterials();
            }
            else
            {
                SetBaseMaterials();
            }
        }

        private void SetMaterial(Material material, Renderer renderer)
        {
            if (renderer == null || material == null)
                return;

            if (!smoothGlow)
            {
                if (renderer.sharedMaterial == material)
                    return;

                renderer.material = material;
                return;
            }

            if (!glowFaders.TryGetValue(renderer, out GlowFader fader))
            {
                fader = new GlowFader(renderer);
                glowFaders[renderer] = fader;
            }

            fader.MoveTowards(material, glowFadeSpeed, Time.deltaTime);
        }

        private void OnDestroy()
        {
            foreach (var fader in glowFaders.Values)
                fader.Dispose();

            glowFaders.Clear();
        }

        private void SetBaseMaterials()
        {
            foreach (var target in materialTargets)
            {
                SetMaterial(target.baseMaterial, target.renderer);
            }
        }

        private void SetTargetMaterials()
        {
            foreach (var target in materialTargets)
            {
                SetMaterial(target.targetMaterial, target.renderer);
            }
        }

        private void SetResizingMaterials()
        {
            foreach (var target in materialTargets)
            {
                SetMaterial(target.resizingMaterial, target.renderer);
            }
        }

        private void SetLimitReachedMaterials()
        {
            foreach (var target in materialTargets)
            {
                SetMaterial(target.limitReachedMaterial, target.renderer);
            }
        }

        private void SetLaserMaterial(Material material)
        {
            if (laserRenderer == null || material == null)
                return;

            laserRenderer.trailMaterial = material;
        }
    }
}