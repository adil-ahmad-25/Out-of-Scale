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

    [Header("Detection")]
    [SerializeField] private CapsuleCollider magneticRange;

    private void FixedUpdate()
    {
        if (resizableObject == null || magneticRange == null)
            return;

        float t = Mathf.InverseLerp(
            resizableObject.minScale,
            resizableObject.maxScale,
            resizableObject.ScaleMultiplier);

        float currentForce = Mathf.Lerp(
            minForce,
            maxForce,
            t);

        float range =
            magneticRange.radius *
            Mathf.Max(
                magneticRange.transform.lossyScale.x,
                magneticRange.transform.lossyScale.y,
                magneticRange.transform.lossyScale.z);

        Collider[] hits = Physics.OverlapSphere(
            magneticRange.transform.position,
            range);

        HashSet<Rigidbody> affectedBodies = new();

        foreach (Collider hit in hits)
        {
            if (!hit.CompareTag("MetalObject"))
                continue;

            Rigidbody rb = hit.attachedRigidbody;

            if (rb == null)
                continue;

            if (!affectedBodies.Add(rb))
                continue;

            Vector3 direction =
                (transform.position - rb.worldCenterOfMass).normalized;

            rb.AddForce(
                direction * currentForce,
                ForceMode.Force);
        }
    }
}