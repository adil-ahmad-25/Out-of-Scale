using UnityEngine;

// Walks a freshly made clone straight out of the cloning device, then drops it into ragdoll.
// Idle until CloneSpawn calls Begin().
public class CloneWalker : MonoBehaviour
{
    public float walkSpeed = 1.2f;

    private Rigidbody body;
    private CloneRagdoll ragdoll;
    private Vector3 origin;
    private float collapseAt;
    private bool walking;

    public void Begin(Vector3 deviceCenter, float collapseRadius)
    {
        body = GetComponent<Rigidbody>();
        ragdoll = GetComponent<CloneRagdoll>();
        origin = deviceCenter;
        collapseAt = collapseRadius;
        walking = true;

        // Kinematic so it walks at a steady pace instead of being shoved by physics
        if (body != null)
            body.isKinematic = true;
    }

    void FixedUpdate()
    {
        if (!walking)
            return;

        // Move the transform directly: the clone's body has X/Z position frozen (so the player
        // can't shove it), and MovePosition respects those constraints, leaving it stuck in the tube
        Vector3 next = transform.position + transform.forward * walkSpeed * Time.fixedDeltaTime;
        transform.position = next;

        Vector3 fromDevice = next - origin;
        fromDevice.y = 0f;
        if (fromDevice.magnitude >= collapseAt)
        {
            walking = false;
            if (ragdoll != null)
                ragdoll.SetRagdoll(true);
        }
    }
}
