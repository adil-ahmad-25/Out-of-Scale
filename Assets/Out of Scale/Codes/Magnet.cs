using System.Collections.Generic;
using UnityEngine;
using OutOfScale;

public class Magnet : MonoBehaviour
{
    [Header("Resizable Object")]
    [SerializeField] private ResizableObject resizableObject;

    [Header("Force Settings")]
    [Tooltip("Scale range used only when no Resizable Object is assigned.")]
    [SerializeField] private float minScale = 0.2f;
    [SerializeField] private float maxScale = 1f;

    [SerializeField] private float minForce = 20f;
    [SerializeField] private float maxForce = 100f;

    [Tooltip("Off: reads this object's own scale, which stays 1 when the magnet sits on a resized parent, so force never changes. On: force follows the magnet's world size.")]
    [SerializeField] private bool useWorldScale;

    [Tooltip("Keeps this magnet's body awake. Two sleeping bodies send no trigger events, so a resting magnet grown next to a resting metal object never notices it.")]
    [SerializeField] private bool stayAwake;

    private Rigidbody body;

    private void Awake()
    {
        body = GetComponentInParent<Rigidbody>();
    }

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
        if (stayAwake && body != null)
            body.WakeUp();

        // No ResizableObject assigned (e.g. Magnet Foundry magnets): read the transform scale instead.
        float t = resizableObject != null
            ? Mathf.InverseLerp(resizableObject.minScale, resizableObject.maxScale, resizableObject.ScaleMultiplier)
            : Mathf.InverseLerp(minScale, maxScale, useWorldScale ? transform.lossyScale.x : transform.localScale.x);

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