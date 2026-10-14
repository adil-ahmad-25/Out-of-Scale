using UnityEngine;

public class BouncePad : MonoBehaviour
{
    [SerializeField] private float bounceMultiplier = 1.5f;
    [SerializeField] private float minBounceForce = 8f;

    private void OnTriggerEnter(Collider other)
    {
        Rigidbody rb = other.attachedRigidbody;

        if (rb == null)
            return;

        // Ignore objects moving upwards
        if (rb.linearVelocity.y >= 0f)
            return;

        float downwardSpeed = Mathf.Abs(rb.linearVelocity.y);

        float bounceForce = Mathf.Max(
            minBounceForce,
            downwardSpeed * bounceMultiplier);

        Vector3 velocity = rb.linearVelocity;
        velocity.y = 0f;
        rb.linearVelocity = velocity;

        rb.AddForce(Vector3.up * bounceForce, ForceMode.VelocityChange);
    }
}