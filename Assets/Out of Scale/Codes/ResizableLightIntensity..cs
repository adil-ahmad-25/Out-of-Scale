using UnityEngine;
using OutOfScale;

public class ResizableLightIntensity : MonoBehaviour
{
    [SerializeField] private Light targetLight;

    [Header("Light Intensity")]
    [SerializeField] private float minIntensity = 35f;
    [SerializeField] private float maxIntensity = 75f;

    [Header("Light Range")]
    [SerializeField] private float minRange = 5f;
    [SerializeField] private float maxRange = 20f;

    private ResizableObject resizable;

    private void Awake()
    {
        resizable = GetComponent<ResizableObject>();
    }

    private void Update()
    {
        if (resizable == null || targetLight == null)
            return;

        float t = Mathf.InverseLerp(
            resizable.minScale,
            resizable.maxScale,
            resizable.ScaleMultiplier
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