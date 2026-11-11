using UnityEngine;

public class ResettableObject : MonoBehaviour
{
    private Vector3 startPosition;
    private Quaternion startRotation;
    private Vector3 startScale;
    private Rigidbody rb;

    private void Awake()
    {
        startPosition = transform.position;
        startRotation = transform.rotation;
        startScale = transform.localScale;

        rb = GetComponent<Rigidbody>();
    }

    public void ResetObject()
    {
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        transform.position = startPosition;
        transform.rotation = startRotation;
        transform.localScale = startScale;

        if (rb != null)
        {
            rb.isKinematic = false;
        }
    }
}
