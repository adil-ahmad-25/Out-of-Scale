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
    [Range(0f, 1f)] public float checkpointVolume = 0.45f;

    // Checkpoints whose sound has played this session. Static, so it survives the scene reload on respawn:
    // the chime plays the first time the player reaches a checkpoint, never again on later passes.
    private static readonly System.Collections.Generic.HashSet<string> chimed =
        new System.Collections.Generic.HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetChimed() => chimed.Clear();

    // Same checkpoint after a scene reload = same scene and same spot
    private string Key => gameObject.scene.name + "|" + transform.position.ToString("F2");

    private void Start()
    {
        meshRenderer = GetComponent<MeshRenderer>();

        if (meshRenderer != null)
            meshRenderer.enabled = false;
    }

    // The player has more than one Player-tagged collider, so OnTriggerEnter fires once per collider.
    // Track which are inside and only react when the first one enters.
    private readonly System.Collections.Generic.HashSet<Collider> playerCollidersInside =
        new System.Collections.Generic.HashSet<Collider>();

    private void OnDisable() => playerCollidersInside.Clear();

    private void OnTriggerExit(Collider other) => playerCollidersInside.Remove(other);

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            // Drop colliders that were destroyed or disabled while inside (they never send OnTriggerExit)
            playerCollidersInside.RemoveWhere(c => c == null || !c.enabled || !c.gameObject.activeInHierarchy);
            bool firstIn = playerCollidersInside.Count == 0;
            playerCollidersInside.Add(other);
            if (!firstIn)
                return;

            CheckpointManager.Instance.SetCheckpoint(
                transform.position,
                spawnDirection.rotation
            );

            if (checkpointSound != null && chimed.Add(Key))
            {
                // Through the AudioManager so the SFX slider applies
                OutOfScale.AudioManager.PlayAt(
                    checkpointSound,
                    transform.position,
                    checkpointVolume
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