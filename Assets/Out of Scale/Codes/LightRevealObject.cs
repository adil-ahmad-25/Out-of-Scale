using UnityEngine;

public class LightRevealObject : MonoBehaviour
{
    [SerializeField] private Light puzzleLight;

    [SerializeField] private float revealIntensity = 5f;
    [SerializeField] private float revealDistance = 5f;

    [SerializeField] private Collider objectCollider;
    [SerializeField] private Rigidbody objectRigidbody;

    private Renderer[] childRenderers;

    private void Awake()
    {
        childRenderers = GetComponentsInChildren<Renderer>();

        SetActiveState(false);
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

        SetActiveState(revealed);
    }

    private void SetActiveState(bool active)
    {
        foreach (Renderer r in childRenderers)
            r.enabled = active;

        if (objectCollider != null)
            objectCollider.enabled = active;

        if (objectRigidbody != null)
            objectRigidbody.isKinematic = !active;
    }
}