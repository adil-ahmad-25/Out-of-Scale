using UnityEngine;

public class ResizableLightIntensity : MonoBehaviour
{
    [SerializeField] private Light targetLight;

    [Header("Scale")]
    [SerializeField] private float minScale = 0.5f;
    [SerializeField] private float maxScale = 2f;

    [Header("Intensity")]
    [SerializeField] private float minIntensity = 35f;
    [SerializeField] private float maxIntensity = 75f;

    [Header("Range")]
    [SerializeField] private float minRange = 5f;
    [SerializeField] private float maxRange = 20f;

    private void Update()
    {
        if (targetLight == null)
            return;

        float currentScale = transform.localScale.x;

        float t = Mathf.InverseLerp(
            minScale,
            maxScale,
            currentScale
        );

        targetLight.intensity = Mathf.Lerp(
            minIntensity,
            maxIntensity,
            t
        );

        targetLight.range = Mathf.Lerp(
            minRange,
            maxRange,
            t
        );
    }
}