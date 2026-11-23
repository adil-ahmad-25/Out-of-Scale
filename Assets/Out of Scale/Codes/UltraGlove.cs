using UnityEngine;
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

        [Header("Sound (empty = default clip from Audio/Resources/Sfx)")]
        public AudioClip pickupSound;
        public AudioClip dropSound;
        public AudioClip rotateLoop;

        [Header("Glove Feedback")]
        public Transform gloveVisual;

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

        private bool isPlayingNoFeedback;
        private float noFeedbackTimer;

        public event System.Action PickedUp;
        public event System.Action Dropped;
        // True while a rotate key is held on a held object
        public event System.Action<bool> RotatingChanged;
        // Set by PlayerAudio, which plays the glove's sounds through the AudioManager instead
        public bool SilenceOwnSound { get; set; }
        public bool IsHolding => heldObject != null;

        private SfxPlayer sfx;
        private bool rotating;

        private OutlineTarget heldOutline;

        private Rigidbody heldObject;
        private MoveableObject heldMoveable;
        private RigidbodyConstraints originalConstraints;

        private Vector3 gloveStartLocalPos;

        private FPSController player;

        private Quaternion heldRotation;

        private Quaternion targetRotation;
        private Quaternion overshootRotation;
        private bool isRotationAnimating;
        private float rotationAnimTime;
        private Quaternion startRotation;



        void Start()
        {
            player = FindFirstObjectByType<FPSController>();

            SetHandClosed(false);

            currentHoldDistance = defaultHoldDistance;

            sfx = gameObject.AddComponent<SfxPlayer>();
            if (pickupSound == null) pickupSound = SfxPlayer.Load("glove_pickup");
            if (dropSound == null) dropSound = SfxPlayer.Load("glove_drop");
            if (rotateLoop == null) rotateLoop = SfxPlayer.Load("glove_rotate_loop");

            if (gloveVisual != null)
            {
                gloveStartLocalPos = gloveVisual.localPosition;
            }
        }


        void Update()
        {
            if (PauseMenu.IsPaused) return;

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
                    QueueRotation(Vector3.up, rotationIncrement);
                }

                if (Keyboard.current.eKey.wasPressedThisFrame)
                {
                    QueueRotation(Vector3.up, -rotationIncrement);
                }

                if (Keyboard.current.rKey.wasPressedThisFrame)
                {
                    Vector3 cameraRight =
                        Vector3.ProjectOnPlane(
                            playerCamera.transform.right,
                            Vector3.up
                        ).normalized;

                    QueueRotation(cameraRight, rotationIncrement);
                }

                if (Keyboard.current.fKey.wasPressedThisFrame)
                {
                    Vector3 cameraRight =
                        Vector3.ProjectOnPlane(
                            playerCamera.transform.right,
                            Vector3.up
                        ).normalized;

                    QueueRotation(cameraRight, -rotationIncrement);
                }

                UpdateRotationAnimation();

                heldObject.MoveRotation(heldRotation);

                // Servo whirr while any rotate key is held
                var kb = Keyboard.current;
                SetRotating(kb.qKey.isPressed || kb.eKey.isPressed || kb.rKey.isPressed || kb.fKey.isPressed);
            }

            UpdateGloveFeedback();
            UpdateBeamPulse();
        }


        void FixedUpdate()
        {
            if (heldObject == null)
                return;

            // Prevent moving object if player is standing on it
            if (player != null &&
                heldMoveable != null &&
                player.objectUnderPlayer == heldMoveable)
            {
                ReleaseObject();
                return;
            }

            Vector3 targetPosition =
                playerCamera.transform.position +
                playerCamera.transform.forward * currentHoldDistance;

            if (PipeGuide.CurrentGuide != null)
            {
                targetPosition =
                    PipeGuide.CurrentGuide.ConstrainPosition(targetPosition);
            }

            Vector3 direction =
                targetPosition - heldObject.position;


            heldObject.linearVelocity =
                direction * followSpeed;

            if (energyBeam != null)
            {
                energyBeam.SetPosition(
                    0,
                    glovePoint.position
                );

                energyBeam.SetPosition(
                    1,
                    heldObject.worldCenterOfMass
                );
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

                EnablePhysicsOnInteract activator =
                    rb.GetComponent<EnablePhysicsOnInteract>();

                activator?.ActivatePhysics();

                Vector3 euler = heldObject.rotation.eulerAngles;

                euler.x = Mathf.Round(euler.x / 90f) * 90f;
                euler.y = Mathf.Round(euler.y / 90f) * 90f;
                euler.z = Mathf.Round(euler.z / 90f) * 90f;

                heldObject.rotation = Quaternion.Euler(euler);

                heldRotation = heldObject.rotation;
                targetRotation = heldRotation;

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

                if (!SilenceOwnSound) sfx.Play(pickupSound);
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
            if (!SilenceOwnSound) sfx.Play(dropSound);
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
            if (!SilenceOwnSound)
            {
                if (on) sfx.Loop(rotateLoop);
                else sfx.Stop();
            }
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
            startRotation = heldRotation;
            if (isRotationAnimating)
                return;

            Quaternion targetStep =
                Quaternion.AngleAxis(angle, axis);

            targetRotation = targetStep * heldRotation;
            targetRotation = SnapRotationTo45(targetRotation);

            overshootRotation =
                Quaternion.AngleAxis(
                    angle + Mathf.Sign(angle) * rotationOvershoot,
                    axis
                ) * heldRotation;

            rotationAnimTime = 0f;
            isRotationAnimating = true;
        }

        private void UpdateRotationAnimation()
        {
            if (!isRotationAnimating)
                return;

            rotationAnimTime += Time.deltaTime;

            float overshootPhase = rotationDuration * 0.6f;

            if (rotationAnimTime < overshootPhase)
            {
                float t = rotationAnimTime / overshootPhase;

                heldRotation = Quaternion.Slerp(
                    startRotation,
                    overshootRotation,
                    t
                );
            }
            else if (rotationAnimTime < rotationDuration)
            {
                float t = (rotationAnimTime - overshootPhase) /
                          (rotationDuration - overshootPhase);

                heldRotation = Quaternion.Slerp(
                    overshootRotation,
                    targetRotation,
                    t
                );
            }
            else
            {
                heldRotation = SnapRotationTo45(targetRotation);
                targetRotation = heldRotation;
                isRotationAnimating = false;
            }

            heldObject.MoveRotation(heldRotation);
        }

        private Quaternion SnapRotationTo45(Quaternion rotation)
        {
            Vector3 euler = rotation.eulerAngles;

            euler.x = Mathf.Round(euler.x / 45f) * 45f;
            euler.y = Mathf.Round(euler.y / 45f) * 45f;
            euler.z = Mathf.Round(euler.z / 45f) * 45f;

            return Quaternion.Euler(euler);
        }
    }
}