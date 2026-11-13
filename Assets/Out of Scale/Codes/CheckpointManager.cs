using OutOfScale;
using UnityEngine;
using UnityEngine.SceneManagement;

public class CheckpointManager : MonoBehaviour
{
    public static CheckpointManager Instance;

    private Vector3 lastCheckpointPosition;
    private Quaternion lastCheckpointRotation;
    private bool checkpointSaved = false;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);

            SceneManager.sceneLoaded += OnSceneLoaded;
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void Start()
    {
        if (!checkpointSaved)
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");

            if (player != null)
            {
                lastCheckpointPosition = player.transform.position;
            }
        }
    }

    public void SetCheckpoint(Vector3 position, Quaternion rotation)
    {
        lastCheckpointPosition = position;
        lastCheckpointRotation = rotation;
        checkpointSaved = true;

        Debug.Log("CHECKPOINT SAVED: " + lastCheckpointPosition);
    }

    public void ReloadFromCheckpoint()
    {
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Invoke(nameof(MovePlayerToCheckpoint), 0.1f);
    }

    private void MovePlayerToCheckpoint()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");

        if (player != null)
        {
            player.transform.position = lastCheckpointPosition;

            Rigidbody rb = player.GetComponent<Rigidbody>();

            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            FPSController controller =
                player.GetComponent<FPSController>();

            if (controller != null)
            {
                controller.SetLookRotation(lastCheckpointRotation);
            }

            Debug.Log("MOVED PLAYER TO " + lastCheckpointPosition);
        }
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }
}