using UnityEngine;
using UnityEngine.Events;

// A pressable button. PlayerInteract calls Press() when the player looks at it and presses E.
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
    public float pressDepth = 0.02f;
    public float pressTime = 0.2f;

    private float nextPressTime;
    private float releaseTime;
    private Vector3 restPosition;

    void Awake()
    {
        restPosition = transform.localPosition;
    }

    public void Press()
    {
        if (Time.time < nextPressTime)
            return;

        nextPressTime = Time.time + cooldown;
        releaseTime = Time.time + pressTime;
        onPressed.Invoke();
    }

    void Update()
    {
        // Sink while pressed, then pop back up
        Vector3 target = Time.time < releaseTime ? restPosition - Vector3.up * pressDepth : restPosition;
        transform.localPosition = Vector3.MoveTowards(transform.localPosition, target, pressDepth / pressTime * 2f * Time.deltaTime);
    }
}
