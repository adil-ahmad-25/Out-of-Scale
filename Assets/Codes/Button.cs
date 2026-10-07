using UnityEngine;
using UnityEngine.Events;

// A pressable button. PlayerInteract calls Press() when the player looks at it and presses E.
// On press, the cap (Press Part) pushes in, holds for a moment, then springs back like a real button.
public class Button : MonoBehaviour
{
    // Initialised here so editor tools can add listeners right after AddComponent
    public UnityEvent onPressed = new UnityEvent();
    public float cooldown = 1f;

    [Header("Prompts (shown by PlayerInteract)")]
    [Tooltip("Shown when the player is near the button.")]
    public string nearPrompt = "Press E on the button to use it";
    [Tooltip("Shown when the player is aiming at the button.")]
    public string aimPrompt = "Press E";

    [Header("Press Animation")]
    [Tooltip("The part that sinks, e.g. the cap. Empty = the child sitting highest, or this object if it has no children.")]
    public Transform pressPart;
    [Tooltip("How far the part sinks, in metres (not affected by the object's scale).")]
    public float pressDepth = 0.01f;
    [Tooltip("Seconds to push in.")]
    public float pressTime = 0.08f;
    [Tooltip("Seconds it stays pushed in.")]
    public float holdTime = 0.15f;
    [Tooltip("Seconds to spring back out.")]
    public float releaseTime = 0.2f;

    private float nextPressTime;
    private float pressStartTime = float.NegativeInfinity;
    private Vector3 restPosition;
    private Vector3 pressedPosition;

    void Awake()
    {
        if (pressPart == null)
            pressPart = FindCap();

        restPosition = pressPart.localPosition;
        // Sink along this button's own down direction, converted into the part's parent space so scale doesn't matter
        Vector3 worldOffset = -transform.up * pressDepth;
        pressedPosition = restPosition + (pressPart.parent != null ? pressPart.parent.InverseTransformVector(worldOffset) : worldOffset);

        if (pressPart.gameObject.isStatic)
            Debug.LogWarning($"{name}: '{pressPart.name}' is marked Static, so it can't visibly press in. Untick Static on it.", this);
    }

    public void Press()
    {
        if (Time.time < nextPressTime)
            return;

        nextPressTime = Time.time + cooldown;
        pressStartTime = Time.time;
        onPressed.Invoke();
    }

    void Update()
    {
        // 0 = out, 1 = fully in: quick push, short hold, eased release
        float t = Time.time - pressStartTime;
        float depth;
        if (t < pressTime)
            depth = Mathf.SmoothStep(0f, 1f, t / pressTime);
        else if (t < pressTime + holdTime)
            depth = 1f;
        else if (t < pressTime + holdTime + releaseTime)
            depth = Mathf.SmoothStep(1f, 0f, (t - pressTime - holdTime) / releaseTime);
        else
            depth = 0f;

        pressPart.localPosition = Vector3.LerpUnclamped(restPosition, pressedPosition, depth);
    }

    // The cap of a multi-part button is usually the piece on top
    Transform FindCap()
    {
        Transform best = transform;
        float bestTop = float.NegativeInfinity;
        foreach (Transform child in transform)
        {
            var rend = child.GetComponentInChildren<Renderer>();
            if (rend == null)
                continue;
            float top = rend.bounds.max.y;
            if (top > bestTop)
            {
                bestTop = top;
                best = child;
            }
        }
        return best;
    }
}
