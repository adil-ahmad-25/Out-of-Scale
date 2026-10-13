
using UnityEngine;

public class BucketWaterDetection : MonoBehaviour
{
    public GameObject waterInsideBucket;

    private void Start()
    {
        // Water starts disabled
        waterInsideBucket.SetActive(false);
    }

    private void OnTriggerEnter(Collider other)
    {
        // Detect the water collider by its tag
        if (other.CompareTag("Water"))
        {
            waterInsideBucket.SetActive(true);
        }
    }
}
