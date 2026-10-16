using System.Collections.Generic;
using UnityEngine;

public class Magnet : MonoBehaviour
{
    [Header("Force Settings")]
    [SerializeField] private float minScale = 0.2f;
    [SerializeField] private float maxScale = 1f;

    [SerializeField] private float minForce = 20f;
    [SerializeField] private float maxForce = 100f;

    private readonly List<Rigidbody> nearbyObjects = new();

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("MetalObject"))
        {
            Rigidbody rb = other.attachedRigidbody;

            if (rb != null && !nearbyObjects.Contains(rb))
            {
                nearbyObjects.Add(rb);
            }
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("MetalObject"))
        {
            Rigidbody rb = other.attachedRigidbody;

            if (rb != null)
            {
                nearbyObjects.Remove(rb);
            }
        }
    }

    private void FixedUpdate()
    {
        float currentScale = transform.localScale.x;

        float t = Mathf.InverseLerp(minScale, maxScale, currentScale);
        float currentForce = Mathf.Lerp(minForce, maxForce, t);

        foreach (Rigidbody rb in nearbyObjects)
        {
            if (rb == null)
                continue;

            Vector3 direction = (transform.position - rb.position).normalized;
            rb.AddForce(direction * currentForce, ForceMode.Force);
        }
    }
}