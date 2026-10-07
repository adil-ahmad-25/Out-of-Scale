using UnityEngine;
using UnityEngine.InputSystem;

// First-person Rigidbody controller with a floating capsule for stairs:
// the collider is shortened by Step Height at the bottom, so stair edges pass underneath it,
// and a spring holds the feet on the ground found by a probe below. Going up and down steps
// is then a smooth rise/fall at walking speed, with no snapping. Walls taller than a step still block.
// Standing on a MovingPlatform carries you with it.
// Step() holds all movement so the movement test (Tools > More of You > Test Stairs) can drive it.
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

    public float jumpForce = 5f;
    [Tooltip("Used by other scripts (e.g. CloneHop) to find the floor. The player itself stands on anything walkable.")]
    public LayerMask groundLayer;
    [Tooltip("Not used for grounding any more; kept so existing scenes keep their reference.")]
    public Transform groundCheck;
    public float groundCheckRadius = 0.2f;

    [Header("Stairs")]
    [Tooltip("Tallest step the player walks up without jumping (metres).")]
    public float stepHeight = 0.4f;
    [Tooltip("Furthest drop the player follows down without falling (metres).")]
    public float stepDownHeight = 0.5f;
    [Tooltip("Fastest the body rises onto a step (m/s).")]
    public float stepUpSpeed = 6f;
    [Tooltip("Fastest the body sinks onto a lower step (m/s).")]
    public float stepDownSpeed = 3f;
    [Tooltip("How quickly the feet follow the ground height (higher = tighter, lower = softer steps).")]
    public float rideSpring = 20f;
    [Tooltip("1 = settles without bouncing. Lower bounces, higher feels sluggish.")]
    public float rideDamping = 1f;
    [Tooltip("Strongest up/down push from a step (m/s²). Lower = softer steps, but slower on steep stairs.")]
    public float maxStepAcceleration = 60f;
    [Tooltip("How far ahead (seconds of walking) to look for the next step, so climbing starts in time.")]
    public float stepLookAhead = 0.12f;
    [Tooltip("Steepest ground the player can stand on (degrees).")]
    [Range(0f, 89f)] public float maxSlope = 50f;
    [Tooltip("Walking speed while going down stairs, as a fraction of normal speed.")]
    [Range(0.1f, 1f)] public float stairsDownSpeed = 0.7f;
    [Tooltip("How long after the last step down you still count as going downstairs (seconds).")]
    public float stairsDownMemory = 0.4f;

    [Tooltip("Set by CloneHop during the get-up animation: no look, move or jump.")]
    public bool inputLocked;

    // Scales moveSpeed, e.g. PlayerCarry slows you down while carrying something
    [HideInInspector] public float speedMultiplier = 1f;

    private Rigidbody rb;
    private CapsuleCollider capsule;
    private PhysicsScene physicsScene;
    private float xRotation;
    private bool isGrounded;
    private bool jumpRequested;
    private bool initialised;
    private float feetLocalY;      // the original capsule bottom, in local space
    private float simTime;
    private float lastJumpTime = -10f;
    private float lastStepDownTime = -10f;
    private Vector3 groundVelocity; // velocity of a moving platform under the feet
    private readonly RaycastHit[] hits = new RaycastHit[16];

    // Read by PlayerAnimator and CameraHeadBob
    public bool IsGrounded => isGrounded;
    public Vector3 Velocity => rb.linearVelocity;
    // Walking velocity, without the platform you're riding on
    public Vector3 PlanarVelocity => new Vector3(rb.linearVelocity.x - groundVelocity.x, 0f, rb.linearVelocity.z - groundVelocity.z);
    // How far the transform sits above the feet; CloneHop uses it to stand the player up after a hop
    public float PivotAboveFeet => -feetLocalY * transform.lossyScale.y;
    public bool GoingDownstairs => simTime - lastStepDownTime < stairsDownMemory;

    public void ResetLook()
    {
        xRotation = 0f;
    }

    void Awake()
    {
        Init();
    }

    // Separate from Awake so the movement test can set the controller up in edit mode
    public void Init()
    {
        if (initialised)
            return;
        initialised = true;

        rb = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();
        rb.freezeRotation = true;
        physicsScene = gameObject.scene.GetPhysicsScene();

        if (capsule != null)
        {
            feetLocalY = capsule.center.y - capsule.height * 0.5f;
            // Lift the collider's bottom by the step height; the spring keeps the feet on the floor
            float lift = Mathf.Clamp(stepHeight, 0f, capsule.height - capsule.radius * 2f - 0.01f);
            capsule.height -= lift;
            capsule.center += Vector3.up * (lift * 0.5f);
        }
    }

    void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;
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

        if (Keyboard.current.spaceKey.wasPressedThisFrame)
            jumpRequested = true;
    }

    void FixedUpdate()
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

        if (inputLocked)
        {
            move = Vector3.zero;
            jumpRequested = false;
        }

        Step(move, jumpRequested, Time.fixedDeltaTime);
        jumpRequested = false;
    }

    // One physics step of movement. move = desired direction in world space (any length up to 1).
    public void Step(Vector3 move, bool jump, float dt)
    {
        simTime += dt;
        if (move.sqrMagnitude > 1f)
            move.Normalize();

        bool recentlyJumped = simTime - lastJumpTime < 0.25f;
        Vector3 velocity = rb.linearVelocity;
        bool hasGround = ProbeGround(velocity - groundVelocity, out float feetHeight, out float groundRate, out float baseY, out Vector3 platformVelocity);

        // Feet within reach of the ground (a step up or down counts): the spring takes over from gravity
        bool riding = hasGround && !recentlyJumped && feetHeight <= stepDownHeight
            && (velocity.y - platformVelocity.y <= 0.5f || feetHeight < 0f);
        isGrounded = riding && feetHeight < 0.1f;

        // Walk relative to the platform under you, so it carries you along
        Vector3 carried = riding ? new Vector3(platformVelocity.x, 0f, platformVelocity.z) : Vector3.zero;
        Vector3 ownPlanar = new Vector3(velocity.x, 0f, velocity.z) - groundVelocity;
        groundVelocity = carried;

        // Slower while going down stairs (each step down keeps this on for stairsDownMemory seconds)
        Vector3 target = move * moveSpeed * speedMultiplier * (GoingDownstairs ? stairsDownSpeed : 1f);
        float rate = move.sqrMagnitude > 0f ? acceleration : deceleration;
        if (!riding)
            rate *= airControl;
        Vector3 walk = Vector3.MoveTowards(ownPlanar, target, rate * dt);
        if (riding)
            walk = BlockTallObstacles(walk, baseY, dt);
        Vector3 planar = walk + carried;

        float vertical = velocity.y;
        if (riding)
        {
            // Damped spring toward the ground height: speeds up and slows down gradually, so each step
            // is a soft rise or dip instead of a jolt
            float relative = velocity.y - platformVelocity.y;
            // Damping pulls toward the stair slope's rate rather than toward standing still
            float spring = -rideSpring * rideSpring * feetHeight + 2f * rideDamping * rideSpring * (groundRate - relative);
            // Capped, so even a tall step changes vertical speed gradually
            spring = Mathf.Clamp(spring, -maxStepAcceleration, maxStepAcceleration);
            float follow = Mathf.Clamp(relative + spring * dt, -stepDownSpeed, stepUpSpeed);
            if (follow < -0.5f && move.sqrMagnitude > 0f)
                lastStepDownTime = simTime;
            // Pre-cancel the gravity the solver adds this step, so the feet settle exactly on the floor
            vertical = follow + platformVelocity.y - Physics.gravity.y * dt;
        }

        if (jump && isGrounded)
        {
            vertical = jumpForce / rb.mass + platformVelocity.y;
            lastJumpTime = simTime;
            isGrounded = false;
        }

        rb.linearVelocity = new Vector3(planar.x, vertical, planar.z);
    }

    // Height of the feet above the walkable ground below (negative = ground is above the feet, a step up),
    // and the rate the ground rises or falls ahead along the walk (the stair slope times walking speed).
    bool ProbeGround(Vector3 planarVelocity, out float feetHeight, out float groundRate, out float baseY, out Vector3 platformVelocity)
    {
        feetHeight = 0f;
        groundRate = 0f;
        platformVelocity = Vector3.zero;
        baseY = FeetY();
        if (capsule == null)
            return false;

        float radius = Radius() * 0.9f;
        Vector3 origin = transform.TransformPoint(capsule.center);
        float feetY = FeetY();
        float reach = origin.y - feetY + stepDownHeight;
        float minNormalY = Mathf.Cos(maxSlope * Mathf.Deg2Rad);

        // Straight down from the centre: the slope you're on, and the step you're on. Steps are measured
        // from this, so being nudged up against a tall edge never makes that edge look climbable.
        if (Nearest(physicsScene.Raycast(origin, Vector3.down, hits, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), out RaycastHit below))
        {
            if (below.normal.y < minNormalY)
                return false;
            baseY = below.point.y;
        }
        float maxY = baseY + stepHeight + 0.01f;

        // The sphere finds the highest walkable point under the whole body, stair edges included
        float sphereDistance = reach - radius;
        if (sphereDistance <= 0f)
            return false;
        int count = physicsScene.SphereCast(origin, radius, Vector3.down, hits, sphereDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (!Nearest(count, out RaycastHit hit, maxY))
            return false;
        float groundY = hit.point.y;
        Collider ground = hit.collider;

        // Look ahead along the walk: how fast must the feet rise (or sink) to be at the right height
        // when we get there? Feeding this in means stairs are followed like a ramp, without lag.
        // Samples follow the stair profile one step at a time; a wall or a ledge ends the look-ahead.
        Vector3 flat = new Vector3(planarVelocity.x, 0f, planarVelocity.z);
        float speed = flat.magnitude;
        float leadDistance = speed * stepLookAhead;
        if (leadDistance > 0.01f)
        {
            Vector3 dir = flat / speed;
            float previousY = groundY, aheadY = groundY, aheadDistance = 0f;
            const int samples = 4;
            for (int k = 1; k <= samples; k++)
            {
                float d = leadDistance * k / samples;
                int aheadCount = physicsScene.Raycast(origin + dir * d, Vector3.down, hits, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (!Nearest(aheadCount, out RaycastHit ahead) || ahead.normal.y < minNormalY)
                    break;
                if (ahead.point.y > previousY + stepHeight + 0.01f || ahead.point.y < previousY - stepDownHeight)
                    break;
                previousY = aheadY = ahead.point.y;
                aheadDistance = d;
            }
            if (aheadDistance > 0f)
                groundRate = Mathf.Clamp((aheadY - feetY) * speed / aheadDistance, -stepDownSpeed, stepUpSpeed);
        }

        feetHeight = feetY - groundY;
        var platform = ground.GetComponentInParent<MovingPlatform>();
        if (platform != null)
            platformVelocity = platform.Velocity;
        return true;
    }

    // Sweep the body along the walk: if it would touch something taller than a step (measured from the
    // ground under us), take out the push into it. Otherwise the rounded bottom rides up the edge like a ramp.
    Vector3 BlockTallObstacles(Vector3 planar, float baseY, float dt)
    {
        float speed = planar.magnitude;
        if (capsule == null || speed < 0.01f)
            return planar;

        float radius = Radius() * 0.95f;
        float half = Mathf.Max(capsule.height * transform.lossyScale.y * 0.5f - Radius(), 0f);
        Vector3 center = transform.TransformPoint(capsule.center);
        Vector3 dir = planar / speed;
        int count = physicsScene.CapsuleCast(center - Vector3.up * half, center + Vector3.up * half, radius, dir, hits,
            speed * dt + 0.06f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        float tooTall = baseY + stepHeight + 0.01f;
        for (int i = 0; i < count; i++)
        {
            var h = hits[i];
            if (h.collider.transform.IsChildOf(transform) || h.distance <= 0f || h.point.y <= tooTall)
                continue;
            Vector3 normal = new Vector3(h.normal.x, 0f, h.normal.z);
            if (normal.sqrMagnitude < 0.0001f)
                continue;
            normal.Normalize();
            float into = Vector3.Dot(planar, normal);
            if (into < 0f)
                planar -= normal * into;
        }
        return planar;
    }

    float FeetY() => transform.TransformPoint(new Vector3(0f, feetLocalY, 0f)).y;

    float Radius() => capsule.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);

    // Nearest hit in the buffer that isn't part of the player, or anything the cast started inside,
    // optionally only hits no higher than maxY
    bool Nearest(int count, out RaycastHit hit, float maxY = float.MaxValue)
    {
        hit = default;
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].collider.transform.IsChildOf(transform) || hits[i].distance <= 0f || hits[i].distance >= best || hits[i].point.y > maxY)
                continue;
            best = hits[i].distance;
            hit = hits[i];
        }
        return best < float.MaxValue;
    }
}
