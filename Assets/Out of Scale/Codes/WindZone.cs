using UnityEngine;

public class WindZone : MonoBehaviour
{
    [SerializeField] float baseWindForce = 15f; // Force at scale 1,1,1
    [SerializeField] float scaleMultiplier = 2f; // Adjust this in Inspector

    private void OnTriggerStay(Collider other)
    {
        Rigidbody rb = other.GetComponent<Rigidbody>();

        if (rb != null)
        {
            float currentWindForce =
                baseWindForce *
                transform.lossyScale.y *
                scaleMultiplier;

            rb.AddForce(transform.up * currentWindForce);
        }
    }
}