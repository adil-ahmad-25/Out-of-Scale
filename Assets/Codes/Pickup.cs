using UnityEngine;

// Something the player can carry with E (a cube, cylinder, key...). PlayerCarry does the holding.
[RequireComponent(typeof(Rigidbody))]
public class Pickup : MonoBehaviour
{
    [Tooltip("Shown in the prompt: \"Press E to pick up the <name>\". Leave empty for just \"Press E to pick up\".")]
    public string displayName = "";
    [Tooltip("Weighs down pressure plates when resting on one. Turn off for small items like keys.")]
    public bool pressesPlates = true;

    public Rigidbody Body { get; private set; }
    public bool IsHeld { get; private set; }

    private bool savedKinematic;
    private RigidbodyInterpolation savedInterpolation;
    private int[] savedLayers;
    private Transform[] parts;

    void Awake()
    {
        Body = GetComponent<Rigidbody>();
        parts = GetComponentsInChildren<Transform>(true);
    }

    // PlayerCarry places the object every frame while held, so physics is switched off
    public void BeginHold()
    {
        IsHeld = true;
        savedKinematic = Body.isKinematic;
        savedInterpolation = Body.interpolation;

        if (!Body.isKinematic)
        {
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
        }
        Body.isKinematic = true;
        // Interpolation would smooth toward an old position and lag behind the camera
        Body.interpolation = RigidbodyInterpolation.None;

        // Look rays (buttons, hop aim) pass through what you're holding
        savedLayers = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            savedLayers[i] = parts[i].gameObject.layer;
            parts[i].gameObject.layer = 2; // Ignore Raycast
        }
    }

    public void EndHold(Vector3 velocity)
    {
        IsHeld = false;
        Body.isKinematic = savedKinematic;
        Body.interpolation = savedInterpolation;
        if (!Body.isKinematic)
        {
            Body.linearVelocity = velocity;
            Body.angularVelocity = Vector3.zero;
        }
        for (int i = 0; i < parts.Length; i++)
            parts[i].gameObject.layer = savedLayers[i];
    }
}
