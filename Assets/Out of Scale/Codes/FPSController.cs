using UnityEngine;
using UnityEngine.InputSystem;

namespace OutOfScale
{
    [RequireComponent(typeof(Rigidbody))]
    public class FPSController : MonoBehaviour
    {
        [Header("Movement")]
        public float moveSpeed = 5f;
        [Range(0f, 1f)]
        public float airSpeedMultiplier = 0.3f;

        [Header("Mouse Look")]
        public float mouseSensitivity = 0.2f;
        public Transform cameraHolder;

        [Header("Look Limits")]
        public float maxLookUp = 70f;
        public float maxLookDown = 40f;

        [Header("Jump")]
        public float jumpForce = 7.5f;

        [Header("Gravity")]
        public float extraGravity = 15f;

        [Header("Ground Check")]
        public LayerMask groundLayer;
        public Transform groundCheck;
        public float groundCheckRadius = 0.2f;

        private Rigidbody rb;
        private float xRotation;
        private float yRotation;
        private bool isGrounded;

        // Read by ResizableObject and UltraGlove
        public MoveableObject objectUnderPlayer;

        public bool IsGrounded => isGrounded;

        public Vector3 PlanarVelocity =>
            new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();

            rb.freezeRotation = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        }

        private void Start()
        {
            Cursor.lockState = CursorLockMode.Locked;

            yRotation = transform.eulerAngles.y;
        }

        private void Update()
        {
            if (PauseMenu.IsPaused || PauseMenu.InCutscene) return;

            HandleLook();

            if (Keyboard.current.spaceKey.wasPressedThisFrame && isGrounded)
            {
                Jump();
            }
        }

        private void FixedUpdate()
        {
            CheckGround();

            // Turn the body through physics so interpolation stays smooth
            rb.MoveRotation(Quaternion.Euler(0f, yRotation, 0f));

            DetectObjectUnderPlayer();

            MovePlayer();

            ApplyExtraGravity();
        }

        private void HandleLook()
        {
            Vector2 mouseDelta = Mouse.current.delta.ReadValue();

            float mouseX = mouseDelta.x * mouseSensitivity;
            float mouseY = mouseDelta.y * mouseSensitivity;

            xRotation -= mouseY;
            xRotation = Mathf.Clamp(
                xRotation,
                -maxLookUp,
                maxLookDown
            );

            yRotation += mouseX;

            // Rotating the interpolated Rigidbody's transform every frame fights interpolation and jitters,
            // so the camera gets the full look in world space and the body catches up in FixedUpdate
            cameraHolder.rotation =
                Quaternion.Euler(xRotation, yRotation, 0f);
        }

        // Instant turn for teleports (portals); a plain transform.Rotate would be undone by the next FixedUpdate
        public void Turn(float degrees)
        {
            yRotation += degrees;
            Quaternion facing = Quaternion.Euler(0f, yRotation, 0f);
            rb.rotation = facing;
            transform.rotation = facing;
            cameraHolder.rotation = Quaternion.Euler(xRotation, yRotation, 0f);
        }

        private void MovePlayer()
        {
            Quaternion facing = Quaternion.Euler(0f, yRotation, 0f);
            Vector3 forward = facing * Vector3.forward;
            Vector3 right = facing * Vector3.right;

            Vector3 move = Vector3.zero;

            if (Keyboard.current.wKey.isPressed)
                move += forward;

            if (Keyboard.current.sKey.isPressed)
                move -= forward;

            if (Keyboard.current.aKey.isPressed)
                move -= right;

            if (Keyboard.current.dKey.isPressed)
                move += right;

            move.Normalize();

            float speed =
                isGrounded
                ? moveSpeed
                : moveSpeed * airSpeedMultiplier;

            Vector3 targetVelocity = move * speed;

            rb.linearVelocity = new Vector3(
                targetVelocity.x,
                rb.linearVelocity.y,
                targetVelocity.z
            );
        }

        private void Jump()
        {
            rb.linearVelocity = new Vector3(
                rb.linearVelocity.x,
                0f,
                rb.linearVelocity.z
            );

            rb.AddForce(
                Vector3.up * jumpForce,
                ForceMode.Impulse
            );
        }

        private void ApplyExtraGravity()
        {
            if (!isGrounded)
            {
                rb.AddForce(
                    Vector3.down * extraGravity,
                    ForceMode.Acceleration
                );
            }
        }

        private void CheckGround()
        {
            isGrounded = Physics.CheckSphere(
                groundCheck.position,
                groundCheckRadius,
                groundLayer
            );
        }

        private void DetectObjectUnderPlayer()
        {
            objectUnderPlayer = null;

            if (Physics.Raycast(
                    transform.position,
                    Vector3.down,
                    out RaycastHit hit,
                    2f))
            {
                objectUnderPlayer =
                    hit.collider.GetComponent<MoveableObject>();
            }
        }

        public void SetLookRotation(Quaternion rotation)
        {
            Vector3 euler = rotation.eulerAngles;

            yRotation = euler.y;
            xRotation = 0f;

            rb.rotation = Quaternion.Euler(0f, yRotation, 0f);
            transform.rotation = Quaternion.Euler(0f, yRotation, 0f);

            cameraHolder.rotation =
                Quaternion.Euler(xRotation, yRotation, 0f);
        }
    }
}