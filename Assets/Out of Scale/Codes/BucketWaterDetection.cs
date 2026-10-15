using UnityEngine;

public class BucketWaterDetection : MonoBehaviour
{
    [Header("Water")]
    public GameObject waterInsideBucket;

    [Header("State")]
    public bool hasWater = false;

    private void Start()
    {
        waterInsideBucket.SetActive(false);
        hasWater = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Water"))
        {
            waterInsideBucket.SetActive(true);
            hasWater = true;
        }
    }
}