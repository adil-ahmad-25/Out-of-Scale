using UnityEngine;

public class PipeGuide : MonoBehaviour
{
    public enum FreeAxis
    {
        X,
        Y,
        Z
    }

    public FreeAxis freeAxis = FreeAxis.Z;

    public static PipeGuide CurrentGuide;

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("PipeObject"))
        {
            CurrentGuide = this;
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("PipeObject") &&
            CurrentGuide == this)
        {
            CurrentGuide = null;
        }
    }

    public Vector3 ConstrainPosition(Vector3 targetPosition)
    {
        Vector3 center = transform.position;

        switch (freeAxis)
        {
            case FreeAxis.X:
                targetPosition.y = center.y;
                targetPosition.z = center.z;
                break;

            case FreeAxis.Y:
                targetPosition.x = center.x;
                targetPosition.z = center.z;
                break;

            case FreeAxis.Z:
                targetPosition.x = center.x;
                targetPosition.y = center.y;
                break;
        }

        return targetPosition;
    }
}