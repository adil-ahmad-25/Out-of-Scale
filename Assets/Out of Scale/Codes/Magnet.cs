using System.Collections.Generic;
using UnityEngine;

public class Magnet : MonoBehaviour
{
    [SerializeField] private float magnetForce = 20f;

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
        foreach (Rigidbody rb in nearbyObjects)
        {
            if (rb == null)
                continue;

            Vector3 direction = (transform.position - rb.position).normalized;

            rb.AddForce(direction * magnetForce, ForceMode.Force);
        }
    }
}