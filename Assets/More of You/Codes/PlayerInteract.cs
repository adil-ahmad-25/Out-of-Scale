using UnityEngine;
using UnityEngine.InputSystem;

// Look at a Button and press E to use it. Shows the button's prompt when nearby or aiming at it.
[RequireComponent(typeof(FPSController))]
public class PlayerInteract : MonoBehaviour
{
    public float reach = 2.5f;
    [Tooltip("Thickness of the look ray, so small buttons are easy to hit.")]
    public float aimRadius = 0.1f;
    [Tooltip("How close (metres) the player must be for a button's hint to appear.")]
    public float hintRadius = 4f;

    private Transform view;
    private Button[] buttons;
    private string prompt;
    private GUIStyle style;

    void Awake()
    {
        view = GetComponent<FPSController>().cameraHolder;
    }

    void Start()
    {
        // Buttons are static level pieces, so find them once
        buttons = FindObjectsByType<Button>(FindObjectsSortMode.None);
    }

    void Update()
    {
        Button aimed = null;
        // Starts inside the player's own capsule, which SphereCast ignores
        if (Physics.SphereCast(view.position, aimRadius, view.forward, out RaycastHit hit, reach, ~0, QueryTriggerInteraction.Ignore))
            aimed = hit.collider.GetComponentInParent<Button>();

        if (aimed != null)
        {
            prompt = aimed.aimPrompt;
            if (Keyboard.current.eKey.wasPressedThisFrame)
                aimed.Press();
            return;
        }

        prompt = null;
        float closest = hintRadius * hintRadius;
        foreach (var button in buttons)
        {
            float sqr = (button.transform.position - transform.position).sqrMagnitude;
            if (sqr < closest)
            {
                closest = sqr;
                prompt = button.nearPrompt;
            }
        }
    }

    void OnGUI()
    {
        if (string.IsNullOrEmpty(prompt))
            return;

        if (style == null)
            style = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };

        // Lower-middle of the screen, with a drop shadow so it reads on any background
        var rect = new Rect(0f, Screen.height * 0.72f, Screen.width, 50f);
        style.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
        GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), prompt, style);
        style.normal.textColor = Color.white;
        GUI.Label(rect, prompt, style);
    }
}
