using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody))]
public class FPSController : MonoBehaviour
{
    public float moveSpeed = 5f;
    public float mouseSensitivity = 0.2f;
    public Transform cameraHolder;

    [Header("Look Limits (degrees)")]
    public float maxLookUp = 70f;
    [Tooltip("Keep low enough that the camera never sees Banana Man's own torso.")]
    public float maxLookDown = 25f;

    [Header("Acceleration")]
    public float acceleration = 20f;
    public float deceleration = 25f;
    [Range(0f, 1f)] public float airControl = 0.3f;

    private Rigidbody rb;
    private float xRotation;

    public float jumpForce = 5f;
    public LayerMask groundLayer;
    public Transform groundCheck;
    public float groundCheckRadius = 0.2f;

    private bool isGrounded;

    [Tooltip("Set by CloneHop during the get-up animation: no look, move or jump.")]
    public bool inputLocked;

    // Scales moveSpeed, e.g. PlayerCarry slows you down while carrying something
    [HideInInspector] public float speedMultiplier = 1f;

    public void ResetLook()
    {
        xRotation = 0f;
    }

    // Read by PlayerAnimator and CameraHeadBob
    public bool IsGrounded => isGrounded;
    public Vector3 Velocity => rb.linearVelocity;
    public Vector3 PlanarVelocity => new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
    }

    void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;

        rb.freezeRotation = true;
    }

    void Update()
    {
        if (inputLocked)
            return;

        // Mouse Look
        Vector2 mouseDelta = Mouse.current.delta.ReadValue();

        float mouseX = mouseDelta.x * mouseSensitivity;
        float mouseY = mouseDelta.y * mouseSensitivity;

        xRotation -= mouseY;
        // Positive pitch looks down
        xRotation = Mathf.Clamp(xRotation, -maxLookUp, maxLookDown);

        cameraHolder.localRotation = Quaternion.Euler(xRotation, 0f, 0f);
        transform.Rotate(Vector3.up * mouseX);

        if (Keyboard.current.spaceKey.wasPressedThisFrame && isGrounded)
        {
            rb.AddForce(Vector3.up * jumpForce, ForceMode.Impulse);
        }
    }

    void FixedUpdate()
    {
        isGrounded = Physics.CheckSphere(
            groundCheck.position,
            groundCheckRadius,
            groundLayer
        );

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
        if (inputLocked)
            move = Vector3.zero;

        // Ease toward the target speed instead of snapping, so starts and stops have weight
        Vector3 target = move * moveSpeed * speedMultiplier;
        float rate = move.sqrMagnitude > 0f ? acceleration : deceleration;
        if (!isGrounded)
            rate *= airControl;

        Vector3 planar = Vector3.MoveTowards(PlanarVelocity, target, rate * Time.fixedDeltaTime);
        rb.linearVelocity = new Vector3(planar.x, rb.linearVelocity.y, planar.z);
    }
}
