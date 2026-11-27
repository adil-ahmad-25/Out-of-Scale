using UnityEngine;

public class PendulumOscillation : MonoBehaviour
{
    [Header("Oscillation Settings")]
    public Vector3 rotationAxis = Vector3.forward;
    public float distance = 30f; // Maximum angle in degrees
    public float speed = 1f;     // Oscillation speed

    private Quaternion startRotation;

    private void Start()
    {
        startRotation = transform.localRotation;
    }

    private void Update()
    {
        float angle = Mathf.Sin(Time.time * speed) * distance;

        transform.localRotation = startRotation *
                                  Quaternion.AngleAxis(angle, rotationAxis.normalized);
    }
}