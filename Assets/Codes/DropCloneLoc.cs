using UnityEngine;
using UnityEngine.InputSystem;

// Q: remove the nearest clone. (F hops into one - see CloneHop.)
// With directSpawn on, E also drops a clone in front of the player (Prototype_EClone scene).
// With it off, clones come from the cloning device (CloneSpawn) instead (Prototype scene).
public class DropCloneLoc : MonoBehaviour
{
    public Transform player;

    [Header("Direct Spawn (E)")]
    public bool directSpawn = false;
    public GameObject clonepref;
    [Tooltip("How far in front of the player the clone appears (metres).")]
    public float spawnDistance = 1f;
    [Tooltip("Most clones allowed in the level at once. Making one more removes the oldest. 0 = no limit.")]
    [Min(0)] public int maxClones = 3;

    void Update()
    {
        if (directSpawn && Keyboard.current.eKey.wasPressedThisFrame)
        {
            // In front of the player on the horizontal plane, so looking up/down doesn't move it
            Vector3 flatForward = Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized;
            CloneRagdoll.MakeRoomFor(maxClones);
            Instantiate(clonepref, player.position + flatForward * spawnDistance, player.rotation);
        }

        if (Keyboard.current.qKey.wasPressedThisFrame)
        {
            var nearest = CloneRagdoll.Nearest(player.position, float.MaxValue, false);
            if (nearest != null)
                Destroy(nearest.gameObject);
        }
    }
}
