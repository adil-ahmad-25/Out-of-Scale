using OutOfScale;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections;

public class CheckpointManager : MonoBehaviour
{
    public static CheckpointManager Instance;

    private Vector3 lastCheckpointPosition;
    private Quaternion lastCheckpointRotation;
    private bool checkpointSaved;

    private bool hasGun;
    private bool hasGlove;

    [SerializeField] private GameObject gun;
    [SerializeField] private GameObject glove;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            // The scene keeps GameManager filed under "--- Systems ---"; DontDestroyOnLoad only works on root objects
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);

            SceneManager.sceneLoaded += OnSceneLoaded;
        }
        else
        {
            Destroy(gameObject);
        }
    }

    // Read by OpeningDirector: a saved checkpoint means the game is being resumed, so the opening is skipped
    public bool HasCheckpoint => checkpointSaved;

    public void SetCheckpoint(Vector3 position, Quaternion rotation)
    {
        lastCheckpointPosition = position;
        lastCheckpointRotation = rotation;
        checkpointSaved = true;

        Debug.Log("Checkpoint Saved: " + position);
    }

    public void ReloadFromCheckpoint()
    {
        if (!checkpointSaved)
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");

            if (player != null)
            {
                lastCheckpointPosition = player.transform.position;
                lastCheckpointRotation = player.transform.rotation;
            }
        }

        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (checkpointSaved)
        {
            StartCoroutine(RestorePlayer());
        }
    }

    private IEnumerator RestorePlayer()
    {
        if (!checkpointSaved)
            yield break;

        GameObject player = null;

        float timeout = 5f;

        while (player == null && timeout > 0)
        {
            player = GameObject.FindGameObjectWithTag("Player");
            timeout -= Time.deltaTime;
            yield return null;
        }

        if (player == null)
        {
            Debug.LogError("Player not found after scene load!");
            yield break;
        }

        CharacterController cc = player.GetComponent<CharacterController>();
        if (cc != null)
            cc.enabled = false;

        Rigidbody rb = player.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.isKinematic = true;
            rb.position = lastCheckpointPosition;
            rb.rotation = lastCheckpointRotation;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = false;
        }
        else
        {
            player.transform.SetPositionAndRotation(
                lastCheckpointPosition,
                lastCheckpointRotation
            );
        }

        if (cc != null)
            cc.enabled = true;

        if (gun != null)
            gun.SetActive(hasGun);

        if (glove != null)
            glove.SetActive(hasGlove);

        FPSController controller = player.GetComponent<FPSController>();
        if (controller != null)
            controller.SetLookRotation(lastCheckpointRotation);

        // Clockwork rewind as the player comes back at the checkpoint
        OutOfScale.AudioManager.PlayUI("respawn");

        Debug.Log("Player restored to checkpoint");
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }
}