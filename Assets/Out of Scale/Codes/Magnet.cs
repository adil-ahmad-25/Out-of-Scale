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

    [Header("Detection")]
    [Tooltip("Metal objects inside this capsule's radius are pulled. Leave empty to use this object's trigger collider instead.")]
    [SerializeField] private CapsuleCollider magneticRange;

    private Rigidbody body;
    private readonly List<Rigidbody> nearbyObjects = new();
    private readonly HashSet<Rigidbody> affectedBodies = new();

    private void Awake()
    {
        body = GetComponentInParent<Rigidbody>();
    }

    // Trigger detection, used when no Magnetic Range is assigned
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

        if (magneticRange != null)
        {
            float range =
                magneticRange.radius *
                Mathf.Max(
                    magneticRange.transform.lossyScale.x,
                    magneticRange.transform.lossyScale.y,
                    magneticRange.transform.lossyScale.z);

            Collider[] hits = Physics.OverlapSphere(
                magneticRange.transform.position,
                range);

            affectedBodies.Clear();

            foreach (Collider hit in hits)
            {
                if (!hit.CompareTag("MetalObject"))
                    continue;

                Rigidbody rb = hit.attachedRigidbody;

                if (rb == null || !affectedBodies.Add(rb))
                    continue;

                Pull(rb, rb.worldCenterOfMass, currentForce);
            }
            return;
        }

        foreach (Rigidbody rb in nearbyObjects)
        {
            if (rb == null)
                continue;

            Pull(rb, rb.position, currentForce);
        }
    }

    private void Pull(Rigidbody rb, Vector3 from, float force)
    {
        Vector3 direction = (transform.position - from).normalized;

        rb.AddForce(
            direction * force,
            ForceMode.Force);
    }
}
