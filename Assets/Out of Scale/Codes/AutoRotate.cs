using UnityEngine;

public class AutoRotate : MonoBehaviour
{
    [Header("Rotation Settings")]
    public Vector3 rotationAxis = Vector3.up;
    public float rotationSpeed = 90f; // Degrees per second

    // Turning a part costs Unity time every frame even when nobody sees it, and the level has hundreds of them.
    // Out of sight or far away, the turn is saved up and applied when the part comes back into view.
    private const float FarAway = 30f;
    private Renderer[] renderers;
    private bool alwaysTurn;   // has a collider, so things can bump into it: never skip
    private float pending;
    private static Camera cam;

    private void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>();
        alwaysTurn = renderers.Length == 0 || GetComponentInChildren<Collider>() != null;
    }

    private bool Seen()
    {
        if (cam == null) cam = Camera.main;
        if (cam != null && (cam.transform.position - transform.position).sqrMagnitude > FarAway * FarAway) return false;
        foreach (var r in renderers)
            if (r != null && r.isVisible) return true;
        return false;
    }

    private void Update()
    {
        pending += rotationSpeed * Time.deltaTime;
        if (!alwaysTurn && !Seen()) return;
        transform.Rotate(rotationAxis.normalized * pending, Space.Self);
        pending = 0f;
    }
}
