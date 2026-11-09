using System.Collections.Generic;
using UnityEngine;
using OutOfScale;

public class Magnet : MonoBehaviour
{
    [Header("Resizable Object")]
    [SerializeField] private ResizableObject resizableObject;

    [Header("Force Settings")]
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
        if (resizableObject == null)
            return;

        float t = Mathf.InverseLerp(
            resizableObject.minScale,
            resizableObject.maxScale,
            resizableObject.ScaleMultiplier);

        float currentForce = Mathf.Lerp(
            minForce,
            maxForce,
            t);

        foreach (Rigidbody rb in nearbyObjects)
        {
            if (rb == null)
                continue;

            Vector3 direction =
                (transform.position - rb.position).normalized;

            rb.AddForce(
                direction * currentForce,
                ForceMode.Force);
        }
    }
}