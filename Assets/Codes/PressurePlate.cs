using UnityEngine;

// A floor plate that's pressed while something stands on it. A Door lists the plates that open it.
// What counts is set per plate: the player, clones (standing or collapsed), and Pickups with
// "Presses Plates" on that aren't being carried.
public class PressurePlate : MonoBehaviour
{
    [Header("Detection")]
    [Tooltip("How far from the plate's centre something still counts as on it (metres).")]
    [Min(0.05f)] public float radius = 0.75f;
    [Tooltip("How high above the plate's top something still counts as on it (metres).")]
    [Min(0.05f)] public float sensorHeight = 0.5f;
    public bool acceptsPlayer = true;
    public bool acceptsClones = true;
    public bool acceptsPickups = true;

    [Header("Press Animation")]
    [Tooltip("How far the plate sinks when pressed. Needs the plate to not be marked Static.")]
    public float pressDepth = 0.03f;
    public float pressSpeed = 0.3f;

    public bool IsPressed { get; private set; }

    private Vector3 restPosition;
    private float topOffset;
    private readonly Collider[] hits = new Collider[32];

    void Start()
    {
        restPosition = transform.position;
        // Height of the plate's top surface above its pivot, so the sensor follows the plate
        topOffset = GetBounds().max.y - transform.position.y;

        if (gameObject.isStatic && pressDepth > 0f)
        {
            Debug.LogWarning($"{name}: plate is marked Static, so it can't sink when pressed. Untick Static or set Press Depth to 0.", this);
            pressDepth = 0f;
        }
    }

    void FixedUpdate()
    {
        IsPressed = false;
        // Upright cylinder-ish sensor: a capsule from the plate's top surface up to sensorHeight
        Vector3 top = SensorBase();
        int count = Physics.OverlapCapsuleNonAlloc(top, top + Vector3.up * sensorHeight, radius, hits, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (Counts(hits[i]))
            {
                IsPressed = true;
                break;
            }
        }
    }

    void Update()
    {
        Vector3 goal = IsPressed ? restPosition + Vector3.down * pressDepth : restPosition;
        transform.position = Vector3.MoveTowards(transform.position, goal, pressSpeed * Time.deltaTime);
    }

    bool Counts(Collider c)
    {
        if (c.transform.IsChildOf(transform))
            return false;
        if (acceptsPlayer && c.GetComponentInParent<FPSController>() != null)
            return true;
        if (acceptsClones && c.GetComponentInParent<CloneRagdoll>() != null)
            return true;
        if (!acceptsPickups)
            return false;
        var pickup = c.attachedRigidbody != null ? c.attachedRigidbody.GetComponent<Pickup>() : c.GetComponentInParent<Pickup>();
        return pickup != null && pickup.pressesPlates && !pickup.IsHeld;
    }

    // Centre of the plate's top surface (uses the rest height, so sinking doesn't move the sensor)
    Vector3 SensorBase()
    {
        if (Application.isPlaying)
            return new Vector3(transform.position.x, restPosition.y + topOffset, transform.position.z);
        Bounds b = GetBounds();
        return new Vector3(b.center.x, b.max.y, b.center.z);
    }

    Bounds GetBounds()
    {
        var col = GetComponent<Collider>();
        if (col != null)
            return col.bounds;
        var rend = GetComponentInChildren<Renderer>();
        return rend != null ? rend.bounds : new Bounds(transform.position, Vector3.zero);
    }

    void OnDrawGizmos()
    {
        // Sensor area: rings at the bottom and top of the radius. Green while pressed (Play mode), yellow otherwise.
        Gizmos.color = IsPressed ? Color.green : Color.yellow;
        Vector3 bottom = SensorBase();
        DrawRing(bottom);
        DrawRing(bottom + Vector3.up * sensorHeight);
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f;
            Vector3 edge = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
            Gizmos.DrawLine(bottom + edge, bottom + edge + Vector3.up * sensorHeight);
        }
    }

    void DrawRing(Vector3 center)
    {
        const int segments = 32;
        Vector3 previous = center + new Vector3(radius, 0f, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            Vector3 next = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }
}
