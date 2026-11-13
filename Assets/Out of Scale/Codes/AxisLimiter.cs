using UnityEngine;

public class AxisLimiter : MonoBehaviour
{
    public enum Axis { X, Y, Z }

    [Header("Axis To Limit")]
    public Axis axis = Axis.Z;

    [Header("Minimum Limit")]
    public bool useMin = true;
    public float minValue = -15.5f;

    [Header("Maximum Limit")]
    public bool useMax = false;
    public float maxValue = 15f;

    void LateUpdate()
    {
        Vector3 pos = transform.position;

        switch (axis)
        {
            case Axis.X:
                if (useMin) pos.x = Mathf.Max(pos.x, minValue);
                if (useMax) pos.x = Mathf.Min(pos.x, maxValue);
                break;

            case Axis.Y:
                if (useMin) pos.y = Mathf.Max(pos.y, minValue);
                if (useMax) pos.y = Mathf.Min(pos.y, maxValue);
                break;

            case Axis.Z:
                if (useMin) pos.z = Mathf.Max(pos.z, minValue);
                if (useMax) pos.z = Mathf.Min(pos.z, maxValue);
                break;
        }

        transform.position = pos;
    }
}