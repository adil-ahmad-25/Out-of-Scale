using UnityEngine;

public class TriggerObjectEnabler : MonoBehaviour
{
    [Header("Detection")]
    [SerializeField] private string requiredTag = "Player";

    [Header("Object To Enable")]
    [SerializeField] private GameObject targetObject;

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag(requiredTag))
        {
            if (targetObject != null)
                targetObject.SetActive(true);
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag(requiredTag))
        {
            if (targetObject != null)
                targetObject.SetActive(false);
        }
    }
}