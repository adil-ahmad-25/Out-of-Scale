using UnityEngine;

public class SpikeTrap : MonoBehaviour
{
    private void OnCollisionEnter(Collision collision)
    {
        if (collision.gameObject.CompareTag("Player"))
        {
            CheckpointManager.Instance.ReloadFromCheckpoint();
        }
    }
}