using UnityEngine;

public class ResizableLightIntensity : MonoBehaviour
{
    [SerializeField] private Transform targetObject;
    [SerializeField] private Light targetLight;

    [Header("Scale Range")]
    [SerializeField] private float minScale = 0.5f;
    [SerializeField] private float maxScale = 2.5f;

    [Header("Light Intensity Range")]
    [SerializeField] private float minIntensity = 0.5f;
    [SerializeField] private float maxIntensity = 6f;

    private void Update()
    {
        if (targetObject == null || targetLight == null)
            return;

        float scale = targetObject.localScale.x;
        float t = Mathf.InverseLerp(minScale, maxScale, scale);

        targetLight.intensity = Mathf.Lerp(minIntensity, maxIntensity, t);
    }
}