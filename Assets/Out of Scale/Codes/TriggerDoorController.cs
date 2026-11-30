using UnityEngine;

public class TriggerDoorController : MonoBehaviour
{
    public enum RotationAxis
    {
        X,
        Y,
        Z
    }

    [Header("Detection")]
    [SerializeField] private string requiredTag = "Player";

    [Header("Door Settings")]
    [SerializeField] private Transform door;
    [SerializeField] private RotationAxis openAxis = RotationAxis.Y;
    [SerializeField] private float openAngle = 90f;
    [SerializeField] private float openSpeed = 2f;

    private Quaternion closedRotation;
    private Quaternion openRotation;

    private void Start()
    {
        if (door == null)
            return;

        closedRotation = door.localRotation;

        Vector3 rotationOffset = Vector3.zero;

        switch (openAxis)
        {
            case RotationAxis.X:
                rotationOffset = new Vector3(openAngle, 0f, 0f);
                break;

            case RotationAxis.Y:
                rotationOffset = new Vector3(0f, openAngle, 0f);
                break;

            case RotationAxis.Z:
                rotationOffset = new Vector3(0f, 0f, openAngle);
                break;
        }

        openRotation = closedRotation * Quaternion.Euler(rotationOffset);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag(requiredTag))
        {
            StopAllCoroutines();
            StartCoroutine(RotateDoor(openRotation));
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag(requiredTag))
        {
            StopAllCoroutines();
            StartCoroutine(RotateDoor(closedRotation));
        }
    }

    private System.Collections.IEnumerator RotateDoor(Quaternion targetRotation)
    {
        while (Quaternion.Angle(door.localRotation, targetRotation) > 0.1f)
        {
            door.localRotation = Quaternion.Slerp(
                door.localRotation,
                targetRotation,
                openSpeed * Time.deltaTime);

            yield return null;
        }

        door.localRotation = targetRotation;
    }
}