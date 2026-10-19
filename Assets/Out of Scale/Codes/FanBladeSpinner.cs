using UnityEngine;

public class FanBladeSpinner : MonoBehaviour
{
    [SerializeField] private float rotationSpeed = 360f; // Degrees per second

    private void Update()
    {
        transform.Rotate(
            rotationSpeed * Time.deltaTime,
            0f,
            0f,
            Space.Self
        );
    }
}