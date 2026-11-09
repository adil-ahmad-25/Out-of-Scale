using UnityEngine;

public class SpikeTrap_Thanh_Proto : MonoBehaviour
{
    private void OnCollisionEnter(Collision collision)
    {
        if (collision.gameObject.CompareTag("Player"))
        {
            CheckpointManager.Instance.ReloadFromCheckpoint();
        }
    }
}