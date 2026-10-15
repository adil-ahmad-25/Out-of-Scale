using UnityEngine;
using UnityEngine.Serialization;

[RequireComponent(typeof(Light))]
public class ResizableLightIntensity : MonoBehaviour
{
    [SerializeField] private Transform targetObject;

    [Header("Scale Range")]
    [SerializeField] private float minScale = 0.5f;
    [SerializeField] private float maxScale = 2.5f;

    // URP intensity (unitless). Was lumens under HDRP; the HDRP->URP converter rescaled the saved values.
    [Header("Light Intensity Range")]
    [FormerlySerializedAs("minLumens")]
    [SerializeField] private float minIntensity = 0.5f;
    [FormerlySerializedAs("maxLumens")]
    [SerializeField] private float maxIntensity = 6f;

    private Light targetLight;

    private void Awake()
    {
        targetLight = GetComponent<Light>();

        if (targetObject == null && transform.parent != null)
            targetObject = transform.parent;
    }

    private void Update()
    {
        if (targetObject == null)
            return;

        float scale = targetObject.localScale.x;

        float t = Mathf.InverseLerp(minScale, maxScale, scale);

        targetLight.intensity = Mathf.Lerp(minIntensity, maxIntensity, t);
    }
}
