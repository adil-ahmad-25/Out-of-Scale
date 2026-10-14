using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

[RequireComponent(typeof(HDAdditionalLightData))]
public class ResizableLightIntensity : MonoBehaviour
{
    [SerializeField] private Transform targetObject;

    [Header("Scale Range")]
    [SerializeField] private float minScale = 0.5f;
    [SerializeField] private float maxScale = 2.5f;

    [Header("Light Range (Lumens)")]
    [SerializeField] private float minLumens = 65f;
    [SerializeField] private float maxLumens = 800f;

    private HDAdditionalLightData hdLight;

    private void Awake()
    {
        hdLight = GetComponent<HDAdditionalLightData>();

        if (targetObject == null && transform.parent != null)
            targetObject = transform.parent;
    }

    private void Update()
    {
        if (targetObject == null)
            return;

        float scale = targetObject.localScale.x;

        float t = Mathf.InverseLerp(minScale, maxScale, scale);

        float lumens = Mathf.Lerp(minLumens, maxLumens, t);

        hdLight.SetIntensity(lumens, LightUnit.Lumen);
    }
}