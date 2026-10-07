using UnityEngine;
using UnityEngine.InputSystem;

// The clone has no mind of its own: it ragdolls the moment it spawns.
// R still toggles it for testing (stand up / collapse again).
// The bone Rigidbodies/joints are built by Tools > More of You > Add Ragdoll To Clone.
public class CloneRagdoll : MonoBehaviour
{
    public Animator animator;
    public Collider standingCollider;
    [Tooltip("Small nudge (m/s) away from the player so the body tips over instead of folding straight down.")]
    public float pushForce = 1f;
    public bool ragdollOnSpawn = true;

    private Rigidbody rootBody;
    private Rigidbody[] bodies;
    private Transform hips;
    private Transform[] poseBones;
    private Quaternion[] poseRotations;
    private Vector3[] posePositions;
    private bool ragdolled;

    void Awake()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>();
        if (standingCollider == null)
            standingCollider = GetComponent<Collider>();

        rootBody = GetComponent<Rigidbody>();
        bodies = animator.GetComponentsInChildren<Rigidbody>();
        hips = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;

        // Remember the standing pose so we can snap back after ragdolling
        poseBones = animator.GetComponentsInChildren<Transform>();
        poseRotations = new Quaternion[poseBones.Length];
        posePositions = new Vector3[poseBones.Length];
        for (int i = 0; i < poseBones.Length; i++)
        {
            poseRotations[i] = poseBones[i].localRotation;
            posePositions[i] = poseBones[i].localPosition;
        }

        SetRagdoll(false);
    }

    // Every clone in the scene, so others can search without FindGameObjectsWithTag allocations
    public static readonly System.Collections.Generic.List<CloneRagdoll> All = new System.Collections.Generic.List<CloneRagdoll>();

    // In spawn order, so All[0] is always the oldest clone
    void OnEnable() => All.Add(this);
    void OnDisable() => All.Remove(this);

    // Call just before spawning: removes the oldest clones until there's room for one more.
    // maxClones 0 or less means no limit.
    public static void MakeRoomFor(int maxClones)
    {
        if (maxClones <= 0)
            return;

        while (All.Count >= maxClones)
        {
            GameObject oldest = All[0].gameObject;
            // Deactivate first: OnDisable drops it from All now, while Destroy only happens at end of frame
            oldest.SetActive(false);
            Destroy(oldest);
        }
    }

    // Nearest clone to a point within range (optionally only collapsed ones), or null
    public static CloneRagdoll Nearest(Vector3 point, float range, bool ragdolledOnly)
    {
        CloneRagdoll best = null;
        float bestSqr = range * range;
        foreach (var clone in All)
        {
            if (ragdolledOnly && !clone.ragdolled)
                continue;
            Vector3 at = clone.hips != null ? clone.hips.position : clone.transform.position;
            float sqr = (at - point).sqrMagnitude;
            if (sqr <= bestSqr)
            {
                bestSqr = sqr;
                best = clone;
            }
        }
        return best;
    }

    public bool IsRagdolled => ragdolled;
    public Transform Hips => hips;
    public Animator Animator => animator;

    // Go limp carrying a velocity, e.g. the momentum of a body the player just hopped out of
    public void Collapse(Vector3 velocity)
    {
        SetRagdoll(true);
        foreach (var body in bodies)
            body.linearVelocity = velocity;
    }

    void Start()
    {
        // Nobody is controlling the clone, so it collapses as soon as it exists
        if (ragdollOnSpawn)
            SetRagdoll(true);
    }

    void Update()
    {
        if (Keyboard.current.rKey.wasPressedThisFrame)
            SetRagdoll(!ragdolled);
    }

    public void SetRagdoll(bool on)
    {
        if (!on && ragdolled && hips != null)
        {
            // Stand up where the body ended up
            Vector3 fallen = hips.position;
            transform.position = new Vector3(fallen.x, transform.position.y, fallen.z);
        }

        ragdolled = on;
        animator.enabled = !on;
        // The procedural walk writes bone rotations every frame; it would fight the physics
        var walkAnimation = animator.GetComponent<PlayerAnimator>();
        if (walkAnimation != null)
            walkAnimation.enabled = !on;
        if (standingCollider != null)
            standingCollider.enabled = !on;

        // The standing body would fall through the floor with its collider off
        if (rootBody != null)
            rootBody.isKinematic = on;

        if (!on)
        {
            for (int i = 0; i < poseBones.Length; i++)
            {
                poseBones[i].localRotation = poseRotations[i];
                poseBones[i].localPosition = posePositions[i];
            }
        }

        foreach (var body in bodies)
        {
            body.isKinematic = !on;
            if (on)
                body.AddForce(transform.forward * pushForce, ForceMode.VelocityChange);
        }
    }
}
