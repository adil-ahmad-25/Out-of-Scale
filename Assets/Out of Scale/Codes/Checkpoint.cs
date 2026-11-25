#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;

public class Checkpoint : MonoBehaviour
{
    private MeshRenderer meshRenderer;

    public Transform spawnDirection;

    [Header("Audio")]
    public AudioClip checkpointSound;

    private void Start()
    {
        meshRenderer = GetComponent<MeshRenderer>();

        if (meshRenderer != null)
            meshRenderer.enabled = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            CheckpointManager.Instance.SetCheckpoint(
                transform.position,
                spawnDirection.rotation
            );

            if (checkpointSound != null)
            {
                AudioSource.PlayClipAtPoint(
                    checkpointSound,
                    transform.position
                );
            }
        }
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (spawnDirection == null)
            return;

        Handles.color = Color.cyan;

        Handles.ArrowHandleCap(
            0,
            spawnDirection.position,
            spawnDirection.rotation,
            2f,
            EventType.Repaint
        );
    }
#endif
}