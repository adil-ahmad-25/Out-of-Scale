using UnityEngine;

public class LightHideObject : MonoBehaviour
{
    [SerializeField] private Light puzzleLight;

    [Header("Hide Conditions")]
    [SerializeField] private float minHideIntensity = 5f;
    [SerializeField] private float maxHideIntensity = 20f;
    [SerializeField] private float hideDistance = 5f;

    [SerializeField] private Collider objectCollider;
    [SerializeField] private Rigidbody objectRigidbody;

    private Renderer[] childRenderers;

    private void Awake()
    {
        childRenderers = GetComponentsInChildren<Renderer>();
    }

    private void Update()
    {
        if (puzzleLight == null)
            return;

        float distance = Vector3.Distance(
            transform.position,
            puzzleLight.transform.position
        );

        bool shouldHide =
            distance <= hideDistance &&
            puzzleLight.intensity >= minHideIntensity &&
            puzzleLight.intensity <= maxHideIntensity;

        SetVisible(!shouldHide);
    }

    private void SetVisible(bool visible)
    {
        foreach (Renderer r in childRenderers)
            r.enabled = visible;

        if (objectCollider != null)
            objectCollider.enabled = visible;

        if (objectRigidbody != null)
            objectRigidbody.isKinematic = !visible;
    }
}