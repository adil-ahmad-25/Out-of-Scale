using UnityEngine;

// The cloning device. A Button's onPressed calls SpawnClone(): the clone appears inside the tube,
// walks out the front, and collapses once it is collapseDistance past the device's edge.
public class CloneSpawn : MonoBehaviour
{
    public GameObject clonePrefab;
    [Tooltip("Where the clone appears; its forward is the way it walks out.")]
    public Transform spawnPoint;
    [Tooltip("Radius of the device's base, measured from this object's position.")]
    public float deviceRadius = 1.1f;
    [Tooltip("How far past the device's edge the clone gets before it drops.")]
    public float collapseDistance = 1f;
    [Tooltip("Most clones allowed in the level at once. Making one more removes the oldest. 0 = no limit.")]
    [Min(0)] public int maxClones = 3;

    public void SpawnClone()
    {
        // Over the limit: the oldest clone disappears to make room
        CloneRagdoll.MakeRoomFor(maxClones);
        GameObject clone = Instantiate(clonePrefab, spawnPoint.position, spawnPoint.rotation);

        // Set before the clone's Start runs, so it walks out instead of collapsing in the tube
        var ragdoll = clone.GetComponent<CloneRagdoll>();
        if (ragdoll != null)
            ragdoll.ragdollOnSpawn = false;

        var walker = clone.GetComponent<CloneWalker>();
        if (walker == null)
            walker = clone.AddComponent<CloneWalker>();
        walker.Begin(transform.position, deviceRadius + collapseDistance);
    }
}
