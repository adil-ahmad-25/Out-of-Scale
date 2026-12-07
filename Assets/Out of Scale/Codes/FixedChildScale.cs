using UnityEngine;

public class FixedChildScale : MonoBehaviour
{
    private Vector3 originalWorldScale;

    private void Start()
    {
        originalWorldScale = transform.lossyScale;
    }

    private void LateUpdate()
    {
        if (transform.parent == null)
            return;

        Vector3 parentScale = transform.parent.lossyScale;

        transform.localScale = new Vector3(
            originalWorldScale.x / parentScale.x,
            originalWorldScale.y / parentScale.y,
            originalWorldScale.z / parentScale.z
        );
    }
}