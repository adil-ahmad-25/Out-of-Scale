using UnityEngine;
using UnityEngine.InputSystem;

public class CheckpointReload : MonoBehaviour
{
    public void ReloadCheckpoint()
    {
        CheckpointManager.Instance.RespawnPlayer();
    }

    private void Update()
    {
        if (Keyboard.current.lKey.wasPressedThisFrame)
        {
            ReloadCheckpoint();
        }
    }
}