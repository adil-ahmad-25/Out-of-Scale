using UnityEngine;

public class LightRevealObject : MonoBehaviour
{
    [SerializeField] private Light puzzleLight;

    [SerializeField] private float revealIntensity = 5f;
    [SerializeField] private float revealDistance = 5f;

    [SerializeField] private Collider objectCollider;

    private Renderer[] childRenderers;

    private void Awake()
    {
        childRenderers = GetComponentsInChildren<Renderer>();

        foreach (Renderer r in childRenderers)
            r.enabled = false;

        if (objectCollider != null)
            objectCollider.enabled = false;
    }

    private void Update()
    {
        if (puzzleLight == null)
            return;

        float distance = Vector3.Distance(
            transform.position,
            puzzleLight.transform.position
        );

        bool revealed =
            distance <= revealDistance &&
            puzzleLight.intensity >= revealIntensity;

        foreach (Renderer r in childRenderers)
            r.enabled = revealed;

        if (objectCollider != null)
            objectCollider.enabled = revealed;
    }
}