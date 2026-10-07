using UnityEngine;
using UnityEngine.InputSystem;

// E is the use key: press the Button you're looking at, pick up the Pickup you're looking at,
// or drop what you're carrying. Shows a prompt for whichever applies.
[RequireComponent(typeof(FPSController))]
public class PlayerInteract : MonoBehaviour
{
    public float reach = 2.5f;
    [Tooltip("Thickness of the look ray, so small buttons are easy to hit.")]
    public float aimRadius = 0.1f;
    [Tooltip("How close (metres) the player must be for a button's hint to appear.")]
    public float hintRadius = 4f;

    public string pickUpPrompt = "Press E to pick up";
    public string dropPrompt = "Press E to drop";

    private FPSController fps;
    private PlayerCarry carry;
    private Transform view;
    private Button[] buttons;
    private string prompt;
    private GUIStyle style;

    void Awake()
    {
        fps = GetComponent<FPSController>();
        view = fps.cameraHolder;
        carry = GetComponent<PlayerCarry>();
        if (carry == null)
            carry = gameObject.AddComponent<PlayerCarry>();
        if (GetComponent<Crosshair>() == null)
            gameObject.AddComponent<Crosshair>();
    }

    void Start()
    {
        // Buttons are static level pieces, so find them once
        buttons = FindObjectsByType<Button>(FindObjectsSortMode.None);
    }

    void Update()
    {
        // Getting up after a hop
        if (fps.inputLocked)
        {
            prompt = null;
            return;
        }

        bool use = Keyboard.current.eKey.wasPressedThisFrame;
        Button aimed = null;
        Pickup aimedPickup = null;
        // Starts inside the player's own capsule, which SphereCast ignores; a held object is on Ignore Raycast
        if (Physics.SphereCast(view.position, aimRadius, view.forward, out RaycastHit hit, reach, ~0, QueryTriggerInteraction.Ignore))
        {
            aimed = hit.collider.GetComponentInParent<Button>();
            aimedPickup = hit.collider.attachedRigidbody != null ? hit.collider.attachedRigidbody.GetComponent<Pickup>() : null;
        }

        // A button you're looking at wins, even while carrying
        if (aimed != null)
        {
            prompt = aimed.aimPrompt;
            if (use)
                aimed.Press();
            return;
        }

        if (carry.IsHolding)
        {
            prompt = dropPrompt;
            if (use)
                carry.Drop();
            return;
        }

        if (aimedPickup != null)
        {
            prompt = string.IsNullOrEmpty(aimedPickup.displayName) ? pickUpPrompt : $"{pickUpPrompt} the {aimedPickup.displayName}";
            if (use)
                carry.PickUp(aimedPickup);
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
