using UnityEngine;

// Holds one Pickup in front of the camera. PlayerInteract decides when to pick up and drop (E).
// While held the object is kinematic and placed in front of the view every frame, so it moves
// exactly with you (no pushing it around, no lag). It's pulled in closer when a wall is in the way.
[RequireComponent(typeof(FPSController))]
public class PlayerCarry : MonoBehaviour
{
    public float holdDistance = 1.6f;
    [Tooltip("How far below the centre of the view the object sits (metres).")]
    public float holdDrop = 0.25f;
    [Tooltip("Walking speed while carrying, as a fraction of normal speed.")]
    [Range(0f, 1f)] public float carrySpeedMultiplier = 0.8f;

    private FPSController fps;
    private Rigidbody playerBody;
    private CapsuleCollider capsule;
    private Collider[] playerColliders;
    private Collider[] heldColliders;
    private float heldRadius;
    // Object's rotation relative to the player's facing, so it turns with you
    private Quaternion heldRotationOffset;
    private readonly RaycastHit[] wallHits = new RaycastHit[16];

    public Pickup Held { get; private set; }
    public bool IsHolding => Held != null;

    void Awake()
    {
        fps = GetComponent<FPSController>();
        playerBody = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();
    }

    public void PickUp(Pickup item)
    {
        if (IsHolding || item == null || item.IsHeld)
            return;

        Held = item;
        item.BeginHold();
        // Every collider on the player (capsule and any on Banana Man's bones) ignores the object
        playerColliders = GetComponentsInChildren<Collider>(true);
        heldColliders = item.GetComponentsInChildren<Collider>(true);
        SetIgnore(true);

        heldRadius = 0f;
        foreach (var c in heldColliders)
            if (c != null)
                heldRadius = Mathf.Max(heldRadius, c.bounds.extents.magnitude);
        heldRotationOffset = Quaternion.Inverse(transform.rotation) * item.transform.rotation;
        fps.speedMultiplier = carrySpeedMultiplier;
    }

    public void Drop()
    {
        if (!IsHolding)
            return;

        SetIgnore(false);
        // Keep the player's walking momentum so it doesn't stop dead in mid-air
        Held.EndHold(playerBody != null ? playerBody.linearVelocity : Vector3.zero);
        Held = null;
        heldColliders = null;
        fps.speedMultiplier = 1f;
    }

    // After the camera has moved this frame, so the object never trails behind the view
    void LateUpdate()
    {
        if (ReferenceEquals(Held, null))
            return;

        // Destroyed while held (e.g. by a level script): Unity's == says null, the reference doesn't
        if (Held == null)
        {
            Held = null;
            heldColliders = null;
            fps.speedMultiplier = 1f;
            return;
        }

        Transform view = fps.cameraHolder;
        Vector3 from = view.position;
        Vector3 target = KeepClearOfBody(from + view.forward * holdDistance - Vector3.up * holdDrop);

        // Don't push it into walls: stop short of the first thing between the eyes and the hold point
        Vector3 toTarget = target - from;
        float distance = toTarget.magnitude;
        if (distance > 0.001f && FirstWallHit(from, toTarget / distance, distance, out float hitDistance))
            target = from + toTarget / distance * Mathf.Max(hitDistance - 0.02f, 0f);

        Held.transform.SetPositionAndRotation(target, transform.rotation * heldRotationOffset);
    }

    bool FirstWallHit(Vector3 from, Vector3 dir, float distance, out float hitDistance)
    {
        hitDistance = distance;
        float radius = Mathf.Max(heldRadius * 0.6f, 0.05f);
        int count = Physics.SphereCastNonAlloc(from, radius, dir, wallHits, distance, ~0, QueryTriggerInteraction.Ignore);
        bool hit = false;
        for (int i = 0; i < count; i++)
        {
            var c = wallHits[i].collider;
            // Ignore the player and the object itself
            if (c.transform.IsChildOf(transform) || c.transform.IsChildOf(Held.transform))
                continue;
            // Hits that start overlapping report distance 0; skip them rather than snapping to the eyes
            if (wallHits[i].distance <= 0f)
                continue;
            if (wallHits[i].distance < hitDistance)
            {
                hitDistance = wallHits[i].distance;
                hit = true;
            }
        }
        return hit;
    }

    // Looking down would put the object inside your own body; keep it in front of the capsule instead
    Vector3 KeepClearOfBody(Vector3 target)
    {
        if (capsule == null)
            return target;

        float clearance = capsule.radius * transform.lossyScale.x + heldRadius * 0.7f + 0.1f;
        Vector3 flat = target - transform.position;
        flat.y = 0f;
        if (flat.magnitude >= clearance)
            return target;

        Vector3 ahead = Vector3.ProjectOnPlane(fps.cameraHolder.forward, Vector3.up);
        if (ahead.sqrMagnitude < 0.0001f)
            ahead = transform.forward;
        Vector3 pushed = transform.position + ahead.normalized * clearance;
        return new Vector3(pushed.x, target.y, pushed.z);
    }

    void SetIgnore(bool ignore)
    {
        foreach (var held in heldColliders)
            foreach (var own in playerColliders)
                if (held != null && own != null)
                    Physics.IgnoreCollision(held, own, ignore);
    }

    void OnDisable()
    {
        Drop();
    }
}
