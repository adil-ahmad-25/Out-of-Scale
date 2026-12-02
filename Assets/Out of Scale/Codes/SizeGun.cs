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
        public LineRenderer laserLine;

        [Header("Settings")]
        public float range = 100f;

        [Header("Sound (empty = default clip from Audio/Resources/Sfx)")]
        public AudioClip startSound;
        [Tooltip("Starts when startSound finishes and loops until the player lets go.")]
        public AudioClip zoomLoop;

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

        [Tooltip("How fast the glow eases to the next state. About 95% of the way in 3 / this many seconds. 0 = instant.")]
        public float glowFadeSpeed = 8f;

        private readonly Dictionary<Renderer, GlowFader> glowFaders = new Dictionary<Renderer, GlowFader>();


        // Fired when the beam starts, stops or switches: 0 idle, 1 growing, 2 shrinking
        public event System.Action<int> BeamChanged;
        // Set by PlayerAudio, which plays the gun's sounds through the AudioManager instead
        public bool SilenceOwnSound { get; set; }
        private float loopAt;

        private SfxPlayer sfx;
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

            if (laserLine != null)
            {
                laserLine.enabled = false;
            }

            sfx = gameObject.AddComponent<SfxPlayer>();
            if (startSound == null) startSound = SfxPlayer.Load("sizegun_shoot_start");
            if (zoomLoop == null) zoomLoop = SfxPlayer.Load("sizegun_shoot_zoom_loop");

            if (gunVisual != null)
            {
                gunStartRotation = gunVisual.localEulerAngles;
            }
        }

        void Update()
        {
            if (PauseMenu.IsPaused) return;

            DetectTarget();

            bool usingLaser = false;
            int mode = 0;

            if (Mouse.current.leftButton.wasPressedThisFrame ||
                Mouse.current.rightButton.wasPressedThisFrame)
            {
                if (!HasValidTarget())
                {
                    TriggerNoFeedback();
                }
            }

            if (currentTarget != null)
            {
                bool playerAboveObject = IsPlayerAboveObject();

                if (Mouse.current.leftButton.isPressed)
                {
                    if (playerAboveObject)
                    {
                        if (laserLine != null && redLaserMaterial != null)
                        {
                            laserLine.material = redLaserMaterial;
                        }

                        TriggerResizeBlockedFeedback();
                    }
                    else
                    {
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
                        if (laserLine != null && redLaserMaterial != null)
                        {
                            laserLine.material = redLaserMaterial;
                        }

                        TriggerResizeBlockedFeedback();
                    }
                    else
                    {
                        currentTarget.Shrink();
                        HandleScaleLimitFeedback();
                    }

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
            UpdateNoFeedback();
            UpdateGunMaterials();
        }

        // Magnify / shrink sting when the beam starts, then a beam hum pitched up or down while held
        void UpdateSound(int mode)
        {
            if (mode != 0 && mode == beamMode && !SilenceOwnSound && Time.time >= loopAt)
                sfx.Loop(zoomLoop, mode == 1 ? 1.15f : 0.8f);
            if (mode == beamMode)
                return;
            bool wasOn = beamMode != 0;
            beamMode = mode;
            BeamChanged?.Invoke(mode);

            if (SilenceOwnSound || mode == 0)
            {
                sfx.Stop();
                return;
            }
            if (!wasOn)
            {
                sfx.Play(startSound);
                loopAt = Time.time + (startSound != null ? startSound.length : 0f);
            }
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
    }
}