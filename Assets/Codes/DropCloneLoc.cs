using UnityEngine;
using UnityEngine.InputSystem;

// Q: remove the clone. F: swap places with it.
// With directSpawn on, E also drops a clone in front of the player (Prototype_EClone scene).
// With it off, clones come from the cloning device (CloneSpawn) instead (Prototype scene).
public class DropCloneLoc : MonoBehaviour
{
    public Transform player;
    public float swapCooldown = 2f;

    [Header("Direct Spawn (E)")]
    public bool directSpawn = false;
    public GameObject clonepref;
    [Tooltip("How far in front of the player the clone appears (metres).")]
    public float spawnDistance = 1f;

    private float lastSwapTime = float.NegativeInfinity;

    void Update()
    {
        if (directSpawn && Keyboard.current.eKey.wasPressedThisFrame)
            SpawnInFront();

        bool remove = Keyboard.current.qKey.wasPressedThisFrame;
        bool swap = Keyboard.current.fKey.wasPressedThisFrame && Time.time >= lastSwapTime + swapCooldown;
        if (!remove && !swap)
            return;

        // Only searched on a key press, not every frame
        GameObject clone = GameObject.FindGameObjectWithTag("Clone");
        if (clone == null)
            return;

        if (remove)
        {
            Destroy(clone);
            return;
        }

        lastSwapTime = Time.time;
        Vector3 playerPos = player.position;
        player.position = clone.transform.position;
        clone.transform.position = playerPos;
    }

    void SpawnInFront()
    {
        // One clone at a time
        if (GameObject.FindGameObjectWithTag("Clone") != null)
            return;

        // In front of the player on the horizontal plane, so looking up/down doesn't move it
        Vector3 flatForward = Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized;
        Instantiate(clonepref, player.position + flatForward * spawnDistance, player.rotation);
    }
}
