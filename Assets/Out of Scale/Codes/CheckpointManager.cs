using System.Collections.Generic;
using OutOfScale;
using UnityEngine;

public class CheckpointManager : MonoBehaviour
{
    public static CheckpointManager Instance;

    [Header("Starting Spawn Point")]
    [SerializeField] private Transform spawnPoint;

    // Every checkpoint the player has reached in this game, each one once
    private readonly List<Pose> reached = new List<Pose>();

    // Floors are only about 4 m apart, so height counts extra: otherwise the "nearest" checkpoint is often the one
    // straight below or above, on another floor
    private const float HeightWeight = 3f;

    private RoomReset rooms;

    // One per scene, not DontDestroyOnLoad: respawning no longer reloads the scene, and a manager that outlived it
    // carried the old checkpoint into a new game from the main menu (which also skipped the opening).
    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
            Destroy(gameObject);
    }

    // Once every script has started, remember how the level stands
    private System.Collections.IEnumerator Start()
    {
        yield return null;
        rooms ??= new RoomReset();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public bool HasCheckpoint => reached.Count > 0;

    public void SetCheckpoint(Vector3 position, Quaternion rotation)
    {
        rooms ??= new RoomReset();
        rooms.Enter(position);

        if (reached.Exists(c => c.position == position))
            return;

        reached.Add(new Pose(position, rotation));

        Debug.Log("Checkpoint Saved: " + position);
    }

    private Pose NearestReached(Vector3 from)
    {
        Pose nearest = reached[0];
        float best = float.PositiveInfinity;

        foreach (Pose c in reached)
        {
            Vector3 offset = c.position - from;
            offset.y *= HeightWeight;

            if (offset.sqrMagnitude < best)
            {
                best = offset.sqrMagnitude;
                nearest = c;
            }
        }

        return nearest;
    }

    public void RespawnPlayer()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");

        if (player == null)
        {
            Debug.LogError("Player not found!");
            return;
        }

        // Let go of what the player holds, then put the room back
        UltraGlove glove = FindAnyObjectByType<UltraGlove>();
        if (glove != null && glove.IsHolding)
            glove.ForceRelease();

        SizeGun gun = FindAnyObjectByType<SizeGun>();
        if (gun != null)
            gun.StopBeam();

        if (rooms != null)
            Debug.Log("Room reset: " + rooms.ResetCurrent() + " objects put back");

        Vector3 respawnPosition;
        Quaternion respawnRotation;

        // Use the nearest checkpoint the player has reached, if there is one
        if (HasCheckpoint)
        {
            Pose checkpoint = NearestReached(player.transform.position);
            respawnPosition = checkpoint.position;
            respawnRotation = checkpoint.rotation;
        }
        // Otherwise use the original spawn point
        else
        {
            if (spawnPoint == null)
            {
                Debug.LogError("No Spawn Point assigned!");
                return;
            }

            respawnPosition = spawnPoint.position;
            respawnRotation = spawnPoint.rotation;
        }

        CharacterController cc = player.GetComponent<CharacterController>();

        if (cc != null)
            cc.enabled = false;

        Rigidbody rb = player.GetComponent<Rigidbody>();

        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;

            rb.position = respawnPosition;
            rb.rotation = respawnRotation;
        }

        // The transform too: SetLookRotation below turns it, and with its old position that could undo the move
        player.transform.SetPositionAndRotation(
            respawnPosition,
            respawnRotation
        );

        if (cc != null)
            cc.enabled = true;

        FPSController controller = player.GetComponent<FPSController>();

        if (controller != null)
            controller.SetLookRotation(respawnRotation);

        OutOfScale.AudioManager.PlayUI("respawn");

        Debug.Log("Player respawned");
    }
}