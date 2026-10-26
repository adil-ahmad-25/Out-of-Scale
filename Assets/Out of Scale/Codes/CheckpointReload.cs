using UnityEngine;
using UnityEngine.InputSystem;

public class CheckpointReload : MonoBehaviour
{
    private void Update()
    {
        if (Keyboard.current.lKey.wasPressedThisFrame)
        {
            CheckpointManager.Instance.ReloadFromCheckpoint();
        }
    }
}