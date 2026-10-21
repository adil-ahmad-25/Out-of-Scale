using UnityEngine;
using UnityEngine.InputSystem;


namespace OutOfScale
{
    public class UltraGlove : MonoBehaviour
    {
        public Camera playerCamera;


        [Header("Grab Settings")]
        public float grabDistance = 3f;
        public float holdDistance = 3f;
        public float followSpeed = 15f;


        [Header("Rotation")]
        public float rotationSpeed = 100f;

        [Header("Visuals")]
        public Transform glovePoint;
        public LineRenderer energyBeam;

        private OutlineTarget heldOutline;

        private Rigidbody heldObject;
        private MoveableObject heldMoveable;
        private RigidbodyConstraints originalConstraints;


        private FPSController player;


        void Start()
        {
            player = FindFirstObjectByType<FPSController>();
        }


        void Update()
        {
            if (Mouse.current.middleButton.wasPressedThisFrame)
            {
                GrabObject();
            }


            if (Mouse.current.middleButton.wasReleasedThisFrame)
            {
                ReleaseObject();
            }


            if (heldObject != null)
            {
                float scroll = Mouse.current.scroll.ReadValue().y;


                holdDistance += scroll * 0.01f;
                holdDistance = Mathf.Clamp(holdDistance, 1f, 10f);


                // Y-axis rotation
                if (Keyboard.current.qKey.isPressed)
                {
                    heldObject.transform.RotateAround(
                        heldObject.transform.position,
                        playerCamera.transform.up,
                        rotationSpeed * Time.deltaTime
                    );
                }


                if (Keyboard.current.eKey.isPressed)
                {
                    heldObject.transform.RotateAround(
                        heldObject.transform.position,
                        playerCamera.transform.up,
                        -rotationSpeed * Time.deltaTime
                    );
                }


                // X-axis rotation
                if (Keyboard.current.rKey.isPressed)
                {
                    heldObject.transform.RotateAround(
                        heldObject.transform.position,
                        playerCamera.transform.right,
                        rotationSpeed * Time.deltaTime
                    );
                }


                if (Keyboard.current.fKey.isPressed)
                {
                    heldObject.transform.RotateAround(
                        heldObject.transform.position,
                        playerCamera.transform.right,
                        -rotationSpeed * Time.deltaTime
                    );
                }
            }
        }


        void FixedUpdate()
        {
            if (heldObject == null)
                return;


            Collider col = GetSizeCollider();


            if (col != null)
            {
                float objectRadius = col.bounds.extents.magnitude;


                // If object gets bigger while held,
                // automatically move it further away
                holdDistance = Mathf.Max(
                    holdDistance,
                    objectRadius + 1.5f
                );
            }


            Vector3 targetPosition =
                playerCamera.transform.position +
                playerCamera.transform.forward * holdDistance;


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
            if (heldObject != null)
                return;


            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f)
            );


            int raycastMask =
                ~LayerMask.GetMask("ObjectBarrier", "Glass");


            if (Physics.Raycast(
                ray,
                out RaycastHit hit,
                grabDistance,
                raycastMask))
            {
                MoveableObject moveable =
    hit.collider.GetComponentInParent<MoveableObject>();

                if (moveable == null)
                    return;

                // Prevent grabbing objects that cannot be moved
                if (!moveable.canBeMoved)
                    return;


                if (player != null &&
                    player.objectUnderPlayer == moveable)
                    return;


                Rigidbody rb =
                    moveable.GetComponent<Rigidbody>();


                if (rb == null)
                    return;


                heldObject = rb;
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


                if (col != null)
                {
                    float objectRadius =
                        col.bounds.extents.magnitude;


                    holdDistance =
                        objectRadius + 1.5f;
                }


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
            }
        }


        void ReleaseObject()
        {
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
        }


        public void ForceRelease()
        {
            ReleaseObject();
        }

        private Collider GetSizeCollider()
        {
            if (heldMoveable != null &&
                heldMoveable.sizeCollider != null)
            {
                return heldMoveable.sizeCollider;
            }

            return heldObject.GetComponent<Collider>();
        }
    }
}