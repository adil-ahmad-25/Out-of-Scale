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

    // Chime when the object appears or disappears (not on the first call from Awake)
    private bool? shownState;

    private void SetVisible(bool visible)
    {
        if (shownState.HasValue && shownState.Value != visible)
            OutOfScale.AudioManager.PlayAt(visible ? "reveal_chime" : "hide_chime", transform.position);
        shownState = visible;

        foreach (Renderer r in childRenderers)
            r.enabled = visible;

        if (objectCollider != null)
            objectCollider.enabled = visible;

        if (objectRigidbody != null)
            objectRigidbody.isKinematic = !visible;
    }
}