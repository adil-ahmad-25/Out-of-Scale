using OutOfScale;
using UnityEngine;

public class CheckpointManager : MonoBehaviour
{
    public static CheckpointManager Instance;

    [Header("Starting Spawn Point")]
    [SerializeField] private Transform spawnPoint;

    private Vector3 lastCheckpointPosition;
    private Quaternion lastCheckpointRotation;
    private bool checkpointSaved;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;

            if (transform.parent != null)
                transform.SetParent(null);

            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    public bool HasCheckpoint => checkpointSaved;

    public void SetCheckpoint(Vector3 position, Quaternion rotation)
    {
        lastCheckpointPosition = position;
        lastCheckpointRotation = rotation;
        checkpointSaved = true;

        Debug.Log("Checkpoint Saved: " + position);
    }

    public void RespawnPlayer()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");

        if (player == null)
        {
            Debug.LogError("Player not found!");
            return;
        }

        Vector3 respawnPosition;
        Quaternion respawnRotation;

        // Use last checkpoint if one exists
        if (checkpointSaved)
        {
            respawnPosition = lastCheckpointPosition;
            respawnRotation = lastCheckpointRotation;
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
        else
        {
            player.transform.SetPositionAndRotation(
                respawnPosition,
                respawnRotation
            );
        }

        if (cc != null)
            cc.enabled = true;

        FPSController controller = player.GetComponent<FPSController>();

        if (controller != null)
            controller.SetLookRotation(respawnRotation);

        OutOfScale.AudioManager.PlayUI("respawn");

        Debug.Log("Player respawned");
    }
}