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

                if (Keyboard.current.qKey.isPressed)
                {
                    heldObject.transform.Rotate(
                        Vector3.up,
                        rotationSpeed * Time.deltaTime,
                        Space.World
                    );
                }

                if (Keyboard.current.eKey.isPressed)
                {
                    heldObject.transform.Rotate(
                        Vector3.up,
                        -rotationSpeed * Time.deltaTime,
                        Space.World
                    );
                }
            }
        }

        void FixedUpdate()
        {
            if (heldObject == null)
                return;

            Vector3 targetPosition =
                playerCamera.transform.position +
                playerCamera.transform.forward * holdDistance;

            Vector3 direction =
                targetPosition - heldObject.position;

            heldObject.linearVelocity = direction * followSpeed;
        }

        void GrabObject()
        {
            if (heldObject != null)
                return;

            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f)
            );

            if (Physics.Raycast(ray, out RaycastHit hit, grabDistance))
            {
                MoveableObject moveable =
                    hit.collider.GetComponent<MoveableObject>();

                if (moveable == null)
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

                heldMoveable.isBeingHeld = true;

                originalConstraints = heldObject.constraints;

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

            heldObject = null;
            heldMoveable = null;
        }
    }
}
