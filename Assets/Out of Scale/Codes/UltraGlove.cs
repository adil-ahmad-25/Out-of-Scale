using UnityEngine;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace OutOfScale
{
    public class UltraGlove : MonoBehaviour
    {
        public Camera playerCamera;


        [Header("Hand Models")]
        public GameObject openHandModel;
        public GameObject closedHandModel;


        [Header("Grab Settings")]
        public float grabDistance = 3f;
        public float followSpeed = 15f;


        [Header("Hold Settings")]
        public float defaultHoldDistance = 3f;
        public float minHoldDistance = 1f;
        public float maxHoldDistance = 5f;
        public float scrollDistanceSpeed = 0.05f;


        [Header("Rotation")]
        public float rotationLerpSpeed = 12f;
        public float rotationIncrement = 45f;
        public float rotationOvershoot = 5f;
        public float rotationDuration = 0.15f;


        [Header("Visuals")]
        public Transform glovePoint;
        public LineRenderer energyBeam;

        [Header("Beam Wave")]
        public int beamSegments = 20;
        public float waveAmplitude = 0.08f;
        public float waveFrequency = 4f;
        public float waveSpeed = 5f;


        [Header("Glove Feedback")]
        public Transform gloveVisual;

        [Header("Auto Drop")]
        public float autoDropDistanceBuffer = 2f;


        private float currentHoldDistance;


        public float maxWeightPull = 0.05f;
        public float pullReturnSpeed = 5f;


        public float beamPulseSpeed = 8f;
        public float beamPulseAmount = 0.15f;


        public float moveShakeAmount = 0.005f;
        public float moveShakeThreshold = 2f;


        [Header("Failed Grab Feedback")]
        public float noRotationAngle = 15f;
        public float noRotationSpeed = 12f;
        public float noRotationDuration = 0.4f;

        [System.Serializable]
        public class GloveMaterialTarget
        {
            public Renderer renderer;

            public Material baseMaterial;
            public Material targetMaterial;
            public Material holdingMaterial;
            public Material blockedMaterial;
        }

        [Header("Glove Material Feedback")]
        public GloveMaterialTarget[] materialTargets;

        [Tooltip("Off = the glow swaps straight to each state's material (Adil's original). On = it eases between states (GlowFader, saved in GlowMats/Saved Teal Glow (Thanh)).")]
        public bool smoothGlow = false;
        [Tooltip("Smooth Glow only: how fast the glow eases to the next state. About 95% of the way in 3 / this many seconds.")]
        public float glowFadeSpeed = 6f;

        private readonly Dictionary<Renderer, GlowFader> glowFaders = new Dictionary<Renderer, GlowFader>();


        private bool isPlayingNoFeedback;
        private float noFeedbackTimer;


        public event System.Action PickedUp;
        public event System.Action Dropped;
        // True while a rotate key is held on a held object
        public event System.Action<bool> RotatingChanged;
        public bool IsHolding => heldObject != null;


        private bool rotating;


        private OutlineTarget heldOutline;


        private Rigidbody heldObject;
        private MoveableObject heldMoveable;
        private RigidbodyConstraints originalConstraints;


        private Vector3 gloveStartLocalPos;


        private FPSController player;
        private Quaternion rotationOffset;

        private Quaternion targetRotation;
        private Quaternion overshootRotation;
        private bool isRotationAnimating;
        private float rotationAnimTime;
        private Quaternion startRotation;

        void Start()
        {
            player = FindAnyObjectByType<FPSController>();


            SetHandClosed(false);


            currentHoldDistance = defaultHoldDistance;


            if (gloveVisual != null)
            {
                gloveStartLocalPos = gloveVisual.localPosition;
            }
        }

        void Update()
        {
            if (PauseMenu.IsPaused || PauseMenu.InCutscene) return;


            if (Mouse.current.middleButton.wasPressedThisFrame)
            {
                if (heldObject == null)
                    GrabObject();
                else
                    ReleaseObject();
            }

            if (heldObject != null)
            {
                float scroll = Mouse.current.scroll.ReadValue().y;

                currentHoldDistance += scroll * scrollDistanceSpeed;
                currentHoldDistance = Mathf.Clamp(
                    currentHoldDistance,
                    minHoldDistance,
                    maxHoldDistance
                    );

                if (Keyboard.current.qKey.wasPressedThisFrame)
                {
                    QueueCameraRelativeRotation(playerCamera.transform.up, 45f);
                }

                if (Keyboard.current.eKey.wasPressedThisFrame)
                {
                    QueueCameraRelativeRotation(playerCamera.transform.up, -45f);
                }

                if (Keyboard.current.rKey.wasPressedThisFrame)
                {
                    QueueCameraRelativeRotation(playerCamera.transform.right, 45f);
                }

                if (Keyboard.current.fKey.wasPressedThisFrame)
                {
                    QueueCameraRelativeRotation(playerCamera.transform.right, -45f);
                }


                UpdateRotationAnimation();

                // Fires RotatingChanged while any rotate key is held; PlayerAudio plays the servo whirr
                var kb = Keyboard.current;
                SetRotating(kb.qKey.isPressed || kb.eKey.isPressed || kb.rKey.isPressed || kb.fKey.isPressed);
            }


            UpdateGloveFeedback();
            UpdateBeamPulse();
            UpdateGloveMaterials();
        }




        void FixedUpdate()
        {
            if (heldObject == null)
                return;

            // Auto-drop if object gets too far away
            float distanceFromPlayer = Vector3.Distance(
                playerCamera.transform.position,
                heldObject.worldCenterOfMass
            );

            if (distanceFromPlayer > maxHoldDistance + autoDropDistanceBuffer)
            {
                ReleaseObject();
                return;
            }

            // Prevent moving object if player is standing on it
            if (player != null &&
                heldMoveable != null &&
                player.objectUnderPlayer == heldMoveable)
            {
                ReleaseObject();
                return;
            }


            Collider heldCol = GetSizeCollider();

            float extraDistance = 0f;

            if (heldCol != null)
            {
                Bounds b = heldCol.bounds;

                float radius =
                    Mathf.Max(
                        b.extents.x,
                        b.extents.y,
                        b.extents.z
                    );

                extraDistance = radius;
            }

            Vector3 targetPosition =
                playerCamera.transform.position +
                playerCamera.transform.forward *
                (currentHoldDistance + extraDistance);


            if (PipeGuide.CurrentGuide != null)
            {
                targetPosition =
                    PipeGuide.CurrentGuide.ConstrainPosition(targetPosition);
            }


            Vector3 direction =
                targetPosition - heldObject.position;




            heldObject.linearVelocity =
                direction * followSpeed;

            heldObject.MoveRotation(rotationOffset);

            if (energyBeam != null)
            {
                UpdateZigZagBeam();
            }
        }




        void GrabObject()
        {
            SetHandClosed(true);

            if (heldObject != null)
                return;


            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f)
            );


            int raycastMask =
                ~LayerMask.GetMask("ObjectBarrier", "Glass", "GlassNoScale");


            // Long raycast for feedback checking
            if (Physics.Raycast(
                ray,
                out RaycastHit hit,
                1000f,
                raycastMask))
            {
                MoveableObject moveable =
                    hit.collider.GetComponentInParent<MoveableObject>();


                if (moveable == null)
                {
                    TriggerNoFeedback();
                    SetHandClosed(false);
                    return;
                }


                // Object exists but is too far away
                if (hit.distance > grabDistance)
                {
                    TriggerNoFeedback();
                    SetHandClosed(false);
                    return;
                }


                if (!moveable.canBeMoved)
                {
                    TriggerNoFeedback();
                    SetHandClosed(false);
                    return;
                }


                if (player != null &&
                    player.objectUnderPlayer == moveable)
                {
                    TriggerNoFeedback();
                    SetHandClosed(false);
                    return;
                }


                Rigidbody rb =
                    moveable.GetComponent<Rigidbody>();


                if (rb == null)
                {
                    TriggerNoFeedback();
                    SetHandClosed(false);
                    return;
                }


                heldObject = rb;

                CapsuleCollider playerCol =
                    player.GetComponent<CapsuleCollider>();

                if (playerCol != null)
                {
                    foreach (Collider c in heldObject.GetComponentsInChildren<Collider>())
                    {
                        Physics.IgnoreCollision(playerCol, c, true);
                    }
                }

                EnablePhysicsOnInteract activator =
                    rb.GetComponent<EnablePhysicsOnInteract>();


                activator?.ActivatePhysics();


                Vector3 euler = heldObject.rotation.eulerAngles;


                euler.x = Mathf.Round(euler.x / 90f) * 90f;
                euler.y = Mathf.Round(euler.y / 90f) * 90f;
                euler.z = Mathf.Round(euler.z / 90f) * 90f;

                // Snap to nearest world 90�
                Quaternion snappedRotation = Quaternion.Euler(
                    Mathf.Round(euler.x / 90f) * 90f,
                    Mathf.Round(euler.y / 90f) * 90f,
                    Mathf.Round(euler.z / 90f) * 90f
                );

                heldObject.rotation = snappedRotation;

                rotationOffset = snappedRotation;

                startRotation = rotationOffset;
                targetRotation = rotationOffset;
                overshootRotation = rotationOffset;

                currentHoldDistance = Mathf.Clamp(
                    hit.distance,
                    1f,
                    maxHoldDistance
                    );


                heldMoveable = moveable;
                heldOutline = heldMoveable.GetComponent<OutlineTarget>();


                if (heldOutline != null)
                {
                    heldOutline.SetHeld(true);
                }


                if (energyBeam != null)
                {
                    energyBeam.enabled = true;
                }


                heldMoveable.isBeingHeld = true;


                Collider col = GetSizeCollider();


                originalConstraints =
                    heldObject.constraints;


                heldObject.constraints =
                    originalConstraints |
                    RigidbodyConstraints.FreezeRotationX |
                    RigidbodyConstraints.FreezeRotationY |
                    RigidbodyConstraints.FreezeRotationZ;


                heldObject.useGravity = false;
                heldObject.linearVelocity = Vector3.zero;
                heldObject.angularVelocity = Vector3.zero;


                PickedUp?.Invoke();
            }
            else
            {
                // Looking into the sky / empty space
                TriggerNoFeedback();
                SetHandClosed(false);
            }
        }

        void ReleaseObject()
        {
            SetHandClosed(false);

            if (heldObject != null)
            {
                CapsuleCollider playerCol =
                    player.GetComponent<CapsuleCollider>();

                if (playerCol != null)
                {
                    foreach (Collider c in heldObject.GetComponentsInChildren<Collider>())
                    {
                        Physics.IgnoreCollision(playerCol, c, false);
                    }
                }
            }

            if (heldObject == null)
                return;

            heldObject.useGravity = true;
            heldObject.constraints = originalConstraints;

            if (heldMoveable != null)
            {
                heldMoveable.isBeingHeld = false;
            }


            if (heldOutline != null)
            {
                heldOutline.SetHeld(false);
                heldOutline = null;
            }


            if (energyBeam != null)
            {
                energyBeam.enabled = false;
            }


            heldObject = null;
            heldMoveable = null;


            SetRotating(false);
            Dropped?.Invoke();


            if (energyBeam != null)
            {
                energyBeam.widthMultiplier = 1f;
            }
        }

        public void ForceRelease()
        {
            ReleaseObject();
        }


        // Servo whirr while any rotate key is held
        void SetRotating(bool on)
        {
            if (on == rotating)
                return;
            rotating = on;
            RotatingChanged?.Invoke(on);
        }


        // Read by ObjectControlPrompt
        public Collider HeldCollider => heldObject != null ? GetSizeCollider() : null;


        private Collider GetSizeCollider()
        {
            if (heldMoveable != null &&
                heldMoveable.sizeCollider != null)
            {
                return heldMoveable.sizeCollider;
            }


            return heldObject.GetComponent<Collider>();
        }


        private void UpdateGloveFeedback()
        {
            if (gloveVisual == null)
                return;


            Vector3 targetPos = gloveStartLocalPos;


            if (heldObject != null)
            {
                // Constant forward pull while holding
                targetPos += Vector3.forward * maxWeightPull;


                // Tiny shake if object is moving
                if (heldObject.linearVelocity.magnitude >
                    moveShakeThreshold)
                {
                    targetPos +=
                        Random.insideUnitSphere *
                        moveShakeAmount;
                }
            }


            gloveVisual.localPosition =
                Vector3.Lerp(
                    gloveVisual.localPosition,
                    targetPos,
                    Time.deltaTime * pullReturnSpeed);


            if (isPlayingNoFeedback)
            {
                noFeedbackTimer -= Time.deltaTime;


                float progress =
                    1f - (noFeedbackTimer / noRotationDuration);


                float angle =
                    Mathf.Sin(progress *
                    Mathf.PI * 4f) *
                    noRotationAngle;


                Vector3 rot = gloveVisual.localEulerAngles;
                rot.z = angle;
                gloveVisual.localEulerAngles = rot;


                if (noFeedbackTimer <= 0f)
                {
                    isPlayingNoFeedback = false;


                    rot = gloveVisual.localEulerAngles;
                    rot.z = 0f;
                    gloveVisual.localEulerAngles = rot;
                }
            }
            else
            {
                Vector3 rot = gloveVisual.localEulerAngles;
                rot.z = Mathf.LerpAngle(rot.z, 0f,
                    Time.deltaTime * 10f);
                gloveVisual.localEulerAngles = rot;
            }


        }


        private void UpdateBeamPulse()
        {
            if (energyBeam == null)
                return;


            if (heldObject == null)
                return;


            float pulse =
                1f +
                Mathf.Sin(Time.time * beamPulseSpeed)
                * beamPulseAmount;


            energyBeam.widthMultiplier = pulse;
        }


        private void SetHandClosed(bool closed)
        {
            bool wasClosed = closedHandModel != null && closedHandModel.activeSelf;
            if (smoothGlow && closed != wasClosed)
                CarryGlowAcross(closed ? openHandModel : closedHandModel, closed ? closedHandModel : openHandModel);

            if (openHandModel != null)
                openHandModel.SetActive(!closed);


            if (closedHandModel != null)
                closedHandModel.SetActive(closed);
        }


        private void TriggerNoFeedback()
        {
            if (heldObject != null)
                return;


            isPlayingNoFeedback = true;
            noFeedbackTimer = noRotationDuration;
        }

        private void QueueRotation(Vector3 axis, float angle)
        {
            if (isRotationAnimating)
                return;

            startRotation = rotationOffset;

            Quaternion step =
                Quaternion.AngleAxis(angle, axis);

            targetRotation =
                rotationOffset * step;

            overshootRotation =
                rotationOffset *
                Quaternion.AngleAxis(
                    angle + Mathf.Sign(angle) * rotationOvershoot,
                    axis
                );

            rotationAnimTime = 0f;
            isRotationAnimating = true;
        }


        private void UpdateRotationAnimation()
        {
            if (!isRotationAnimating)
                return;

            rotationAnimTime += Time.deltaTime;

            float overshootPhase =
                rotationDuration * 0.6f;

            if (rotationAnimTime < overshootPhase)
            {
                float t =
                    rotationAnimTime / overshootPhase;

                rotationOffset =
                    Quaternion.Slerp(
                        startRotation,
                        overshootRotation,
                        t
                    );
            }
            else if (rotationAnimTime < rotationDuration)
            {
                float t =
                    (rotationAnimTime - overshootPhase) /
                    (rotationDuration - overshootPhase);

                rotationOffset =
                    Quaternion.Slerp(
                        overshootRotation,
                        targetRotation,
                        t
                    );
            }
            else
            {
                rotationOffset = SnapTo45Degrees(targetRotation);
                targetRotation = rotationOffset;

                isRotationAnimating = false;
            }

        }

        private void QueueCameraRelativeRotation(Vector3 cameraAxis, float angle)
        {
            if (isRotationAnimating)
                return;

            startRotation = rotationOffset;

            Vector3 right = rotationOffset * Vector3.right;
            Vector3 up = rotationOffset * Vector3.up;
            Vector3 forward = rotationOffset * Vector3.forward;

            float dotRight = Mathf.Abs(Vector3.Dot(cameraAxis, right));
            float dotUp = Mathf.Abs(Vector3.Dot(cameraAxis, up));
            float dotForward = Mathf.Abs(Vector3.Dot(cameraAxis, forward));

            Vector3 chosenAxis;

            if (dotRight > dotUp && dotRight > dotForward)
            {
                chosenAxis = right * Mathf.Sign(Vector3.Dot(cameraAxis, right));
            }
            else if (dotUp > dotForward)
            {
                chosenAxis = up * Mathf.Sign(Vector3.Dot(cameraAxis, up));
            }
            else
            {
                chosenAxis = forward * Mathf.Sign(Vector3.Dot(cameraAxis, forward));
            }

            Quaternion step =
                Quaternion.AngleAxis(angle, chosenAxis);

            targetRotation =
                SnapTo45Degrees(step * rotationOffset);

            overshootRotation =
                Quaternion.AngleAxis(
                    angle + Mathf.Sign(angle) * rotationOvershoot,
                    chosenAxis
                ) * rotationOffset;

            rotationAnimTime = 0f;
            isRotationAnimating = true;
        }

        private Quaternion SnapTo45Degrees(Quaternion rotation)
        {
            Vector3 euler = rotation.eulerAngles;

            euler.x = Mathf.Round(euler.x / 45f) * 45f;
            euler.y = Mathf.Round(euler.y / 45f) * 45f;
            euler.z = Mathf.Round(euler.z / 45f) * 45f;

            return Quaternion.Euler(euler);
        }

        private void UpdateGloveMaterials()
        {
            if (heldObject != null)
            {
                SetHoldingMaterials();
                return;
            }

            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f));

            int raycastMask =
                ~LayerMask.GetMask(
                    "ObjectBarrier",
                    "Glass",
                    "GlassNoScale");

            if (Physics.Raycast(ray, out RaycastHit hit, 1000f, raycastMask))
            {
                MoveableObject moveable =
                    hit.collider.GetComponentInParent<MoveableObject>();

                if (moveable != null)
                {
                    bool canGrab =
                        hit.distance <= grabDistance &&
                        moveable.canBeMoved &&
                        !(player != null &&
                          player.objectUnderPlayer == moveable) &&
                        moveable.GetComponent<Rigidbody>() != null;

                    if (canGrab)
                    {
                        SetTargetMaterials();
                    }
                    else
                    {
                        SetBlockedMaterials();
                    }

                    return;
                }
            }

            SetBaseMaterials();
        }

        // The open hand and the fist each have their own glowing parts. When one replaces the other, start the new
        // hand's parts from the old hand's current glow (matched by name), so the glow carries on instead of
        // dropping to the resting look and fading up again.
        private void CarryGlowAcross(GameObject from, GameObject to)
        {
            if (from == null || to == null || materialTargets == null)
                return;

            foreach (var t in materialTargets)
            {
                if (t == null || t.renderer == null || !t.renderer.transform.IsChildOf(to.transform))
                    continue;

                Renderer source = null;
                foreach (var o in materialTargets)
                    if (o != null && o.renderer != null && o.renderer.name == t.renderer.name &&
                        o.renderer.transform.IsChildOf(from.transform))
                    { source = o.renderer; break; }
                if (source == null)
                    continue;

                if (!glowFaders.TryGetValue(t.renderer, out GlowFader fader))
                {
                    fader = new GlowFader(t.renderer);
                    glowFaders[t.renderer] = fader;
                }
                //fader.StartFrom(source);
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
                SetMaterial(
                    target.baseMaterial,
                    target.renderer);
            }
        }

        private void SetTargetMaterials()
        {
            foreach (var target in materialTargets)
            {
                SetMaterial(
                    target.targetMaterial,
                    target.renderer);
            }
        }

        private void SetHoldingMaterials()
        {
            foreach (var target in materialTargets)
            {
                SetMaterial(
                    target.holdingMaterial,
                    target.renderer);
            }
        }

        private void SetBlockedMaterials()
        {
            foreach (var target in materialTargets)
            {
                SetMaterial(
                    target.blockedMaterial,
                    target.renderer);
            }
        }

        private void UpdateZigZagBeam()
        {
            Vector3 start = glovePoint.position;
            Vector3 end = heldObject.worldCenterOfMass;

            energyBeam.positionCount = beamSegments + 1;

            Vector3 direction = (end - start).normalized;

            Vector3 side = Vector3.Cross(direction, Vector3.up);

            if (side.sqrMagnitude < 0.01f)
                side = Vector3.Cross(direction, Vector3.right);

            side.Normalize();

            for (int i = 0; i <= beamSegments; i++)
            {
                float t = (float)i / beamSegments;

                Vector3 point = Vector3.Lerp(start, end, t);

                // Keep ends attached
                if (i > 0 && i < beamSegments)
                {
                    float offset =
                        Random.Range(-waveAmplitude, waveAmplitude);

                    point += side * offset;
                }

                energyBeam.SetPosition(i, point);
            }
        }
    }
}