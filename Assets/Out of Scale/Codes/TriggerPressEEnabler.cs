using UnityEngine;
using UnityEngine.InputSystem;

public class TriggerPressEEnabler : MonoBehaviour
{
    [Header("Detection")]
    [SerializeField] private string requiredTag = "Player";

    [Header("Object To Enable")]
    [SerializeField] private GameObject targetObject;

    [Header("Object To Disable (Optional)")]
    [SerializeField] private GameObject objectToDisable;

    private bool playerInTrigger;
    private bool activated;

    public bool Activated => activated;

    private void Update()
    {
        if (activated)
            return;

        if (playerInTrigger &&
            Keyboard.current != null &&
            Keyboard.current.eKey.wasPressedThisFrame)
        {
            if (targetObject != null)
                targetObject.SetActive(true);

            if (objectToDisable != null)
                objectToDisable.SetActive(false);

            activated = true;
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag(requiredTag))
            playerInTrigger = true;
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag(requiredTag))
            playerInTrigger = false;
    }
}