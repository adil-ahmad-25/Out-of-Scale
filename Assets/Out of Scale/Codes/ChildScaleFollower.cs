using UnityEngine;
using OutOfScale;

public class ChildScaleFollower : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private ResizableObject resizableObject;

    [Header("Scaling")]
    [SerializeField] private bool scaleX = true;
    [SerializeField] private bool scaleY = true;
    [SerializeField] private bool scaleZ = true;

    [SerializeField] private float scaleMultiplier = 1f;

    private Vector3 originalScale;

    private void Start()
    {
        originalScale = transform.localScale;
    }

    private void LateUpdate()
    {
        if (resizableObject == null)
            return;

        float scale =
            resizableObject.ScaleMultiplier * scaleMultiplier;

        Vector3 newScale = originalScale;

        if (scaleX)
            newScale.x = originalScale.x * scale;

        if (scaleY)
            newScale.y = originalScale.y * scale;

        if (scaleZ)
            newScale.z = originalScale.z * scale;

        transform.localScale = newScale;
    }
}