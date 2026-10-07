using UnityEngine;

// A platform that moves between where it starts and a destination when a button is pressed (E).
// Drag any objects into Buttons: each becomes a Button when the game starts.
//   Toggle             each press sends it to the other side
//   Return After Delay goes over, waits Return Delay seconds, comes back on its own
//   Loop               moves back and forth, pausing Pause At Ends at each end; press again to stop
// The player standing on it moves with it (FPSController reads Velocity).
public class MovingPlatform : MonoBehaviour
{
    public enum Mode { Toggle, ReturnAfterDelay, Loop }

    [Header("Buttons")]
    [Tooltip("Objects that start the platform when pressed with E. Anything works; it gets a Button if it has none.")]
    public GameObject[] buttons = new GameObject[0];

    [Header("Path")]
    [Tooltip("Where the platform goes, relative to where it starts (world space). Shown as a cyan outline.")]
    public Vector3 moveOffset = new Vector3(0f, 0f, 5f);
    [Tooltip("Optional: an object marking the destination. If set, it's used instead of Move Offset.")]
    public Transform destination;
    [Tooltip("Seconds to travel from one end to the other.")]
    [Min(0.1f)] public float travelTime = 3f;
    [Tooltip("Ease in and out at the ends instead of moving at a constant speed.")]
    public bool smooth = true;

    [Header("Behaviour")]
    public Mode mode = Mode.Toggle;
    [Tooltip("Return After Delay: seconds at the destination before it comes back.")]
    [Min(0f)] public float returnDelay = 2f;
    [Tooltip("Loop: seconds it waits at each end before moving again.")]
    [Min(0f)] public float pauseAtEnds = 1f;
    [Tooltip("Loop: start moving back and forth as soon as the level starts, without a button.")]
    public bool loopOnStart = false;

    // World-space velocity this physics step, for anything riding on it
    public Vector3 Velocity { get; private set; }
    public bool IsMoving => direction != 0;
    public bool IsLooping => looping;

    private Rigidbody body;
    private Vector3 startPosition;
    private Vector3 endPosition;
    private float progress;         // 0 = start, 1 = destination
    private int direction;          // +1 toward destination, -1 back, 0 stopped
    private int queuedDirection;    // what to do when the wait ends
    private float waitTimer;
    private bool looping;
    private bool initialised;

    void Awake()
    {
        Init();
        // Before any Start, so PlayerInteract's button list already includes these
        foreach (var go in buttons)
        {
            if (go == null)
                continue;
            var button = go.GetComponent<Button>();
            if (button == null)
                button = go.AddComponent<Button>();
            button.onPressed.AddListener(Activate);
        }
    }

    // Separate from Awake so the movement test can set it up in edit mode
    public void Init()
    {
        if (initialised)
            return;
        initialised = true;

        startPosition = transform.position;
        // Read once: a destination parented to the platform would otherwise move with it
        endPosition = destination != null ? destination.position : startPosition + moveOffset;

        // Kinematic body: moved by script, still pushes and carries what's on it
        body = GetComponent<Rigidbody>();
        if (body == null)
            body = gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        if (gameObject.isStatic)
            Debug.LogWarning($"{name}: platform is marked Static, so it won't visibly move. Untick Static.", this);
    }

    void Start()
    {
        if (mode == Mode.Loop && loopOnStart)
            Activate();
    }

    // What a button press does
    public void Activate()
    {
        switch (mode)
        {
            case Mode.Toggle:
                // Stopped: go to the other end. Moving: turn around.
                direction = direction == 0 ? (progress >= 0.5f ? -1 : 1) : -direction;
                waitTimer = 0f;
                break;

            case Mode.ReturnAfterDelay:
                // Only from the start; it's already on its way otherwise
                if (direction == 0 && waitTimer <= 0f && progress <= 0f)
                    direction = 1;
                break;

            case Mode.Loop:
                looping = !looping;
                if (looping && direction == 0 && waitTimer <= 0f)
                    direction = progress >= 0.5f ? -1 : 1;
                break;
        }
    }

    void FixedUpdate()
    {
        Tick(Time.fixedDeltaTime);
    }

    // One physics step of movement (public so the movement test can drive it)
    public void Tick(float dt)
    {
        Vector3 before = PositionAt(progress);

        if (waitTimer > 0f)
        {
            waitTimer -= dt;
            if (waitTimer <= 0f)
            {
                waitTimer = 0f;
                // A loop switched off during the pause stays where it is
                if (mode != Mode.Loop || looping)
                    direction = queuedDirection;
            }
        }

        if (direction != 0)
        {
            progress = Mathf.Clamp01(progress + direction * dt / travelTime);
            body.MovePosition(PositionAt(progress));

            if (direction > 0 && progress >= 1f)
                Arrive(atDestination: true);
            else if (direction < 0 && progress <= 0f)
                Arrive(atDestination: false);
        }

        Velocity = dt > 0f ? (PositionAt(progress) - before) / dt : Vector3.zero;
    }

    Vector3 PositionAt(float t) => Vector3.Lerp(startPosition, endPosition, smooth ? Mathf.SmoothStep(0f, 1f, t) : t);

    void Arrive(bool atDestination)
    {
        direction = 0;
        if (mode == Mode.ReturnAfterDelay && atDestination)
            Wait(returnDelay, -1);
        else if (mode == Mode.Loop && looping)
            Wait(pauseAtEnds, atDestination ? -1 : 1);
    }

    void Wait(float seconds, int then)
    {
        queuedDirection = then;
        if (seconds <= 0f)
            direction = then;
        else
            waitTimer = seconds;
    }

    void OnDrawGizmosSelected()
    {
        // Path, and an outline where the platform ends up
        Vector3 from = Application.isPlaying ? startPosition : transform.position;
        Vector3 to = Application.isPlaying ? endPosition : (destination != null ? destination.position : from + moveOffset);
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(from, to);

        var rend = GetComponentInChildren<Renderer>();
        if (rend != null)
            Gizmos.DrawWireCube(rend.bounds.center - transform.position + to, rend.bounds.size);

        // Lines to the buttons
        Gizmos.color = Color.yellow;
        foreach (var go in buttons)
            if (go != null)
                Gizmos.DrawLine(transform.position, go.transform.position);
    }
}
