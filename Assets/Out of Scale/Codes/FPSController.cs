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
        }

        private void Update()
        {
            HandleLook();

            if (Keyboard.current.spaceKey.wasPressedThisFrame && isGrounded)
            {
                Jump();
            }
        }

        private void FixedUpdate()
        {
            CheckGround();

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

            cameraHolder.localRotation =
                Quaternion.Euler(xRotation, 0f, 0f);

            transform.Rotate(Vector3.up * mouseX);
        }

        private void MovePlayer()
        {
            Vector3 move = Vector3.zero;

            if (Keyboard.current.wKey.isPressed)
                move += transform.forward;

            if (Keyboard.current.sKey.isPressed)
                move -= transform.forward;

            if (Keyboard.current.aKey.isPressed)
                move -= transform.right;

            if (Keyboard.current.dKey.isPressed)
                move += transform.right;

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
    }
}