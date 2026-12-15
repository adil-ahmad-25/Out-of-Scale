using UnityEngine;

public class TriggerDoorController : MonoBehaviour, OutOfScale.IRoomState
{
    public enum RotationAxis
    {
        X,
        Y,
        Z
    }

    [Header("Detection")]
    [SerializeField] private string requiredTag = "";

    [Header("Door Settings")]
    [SerializeField] private Transform door;
    [SerializeField] private RotationAxis openAxis = RotationAxis.Y;
    [SerializeField] private float openAngle = 90f;
    [SerializeField] private float openSpeed = 2f;

    private Quaternion closedRotation;
    private Quaternion openRotation;

    private bool opened;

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

    // Room reset on Restart (RoomReset)
    public object SaveState() => opened;
    public void LoadState(object state)
    {
        opened = (bool)state;
        StopAllCoroutines();
        if (opened) StartCoroutine(RotateDoor(openRotation)); // finish a swing that was under way
    }
    public System.Collections.Generic.IEnumerable<Transform> Moves => new[] { door };

    private void OnTriggerEnter(Collider other)
    {
        if (opened)
            return;

        if (other.CompareTag(requiredTag))
        {
            opened = true;

            StopAllCoroutines();
            StartCoroutine(RotateDoor(openRotation));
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