using UnityEngine;

public class PortalCamera : MonoBehaviour
{
    public Transform playerCamera;
    public Transform portal;
    public Transform otherPortal;

    private Vector3 startingOffset;

    void Start()
    {
        startingOffset = transform.position - otherPortal.position;
    }

    void Update()
    {
        Vector3 playerOffset = playerCamera.position - portal.position;

        transform.position =
            otherPortal.position +
            startingOffset +
            playerOffset;

        float angularDifferenceBetweenPortalRotations = Quaternion.Angle(portal.rotation, otherPortal.rotation);

        Quaternion portalRotationDifference = Quaternion.AngleAxis(angularDifferenceBetweenPortalRotations, Vector3.up);
        Vector3 newCameraDirection = portalRotationDifference * playerCamera.forward;
        transform.rotation = Quaternion.LookRotation(newCameraDirection, Vector3.up);
    }
}