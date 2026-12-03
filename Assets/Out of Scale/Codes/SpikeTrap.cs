using UnityEngine;

public class SpikeTrap : MonoBehaviour
{
    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            if (!OutOfScale.PauseMenu.IsDead)
                OutOfScale.AudioManager.PlayAt("spike_stab", other.transform.position);
            OutOfScale.PauseMenu.Die();
        }
    }
}