using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Stand in the trigger and press E: turns one object on and another off. Used by the podiums that hand the player
// the size gun / glove at the start and take them back at the end.
// While the player is in range and it can be used, it offers a prompt ("E  Pick up the Size Gun" /
// "E  Put back the Ultra Glove") that the on-screen ContextPrompt shows under the crosshair.
// A put-back podium (its objectToDisable is the player's own item) only works while the player is holding that item.
public class TriggerPressEEnabler : MonoBehaviour
{
    [Header("Detection")]
    [SerializeField] private string requiredTag = "Player";

    [Header("Object To Enable")]
    [SerializeField] private GameObject targetObject;

    [Header("Object To Disable (Optional)")]
    [SerializeField] private GameObject objectToDisable;

    [Header("Prompt")]
    [Tooltip("What pressing E does, shown after the key. Leave empty to work it out: \"Pick up the Size Gun\" / \"Put back the Ultra Glove\".")]
    [SerializeField] private string promptText = "";

    [Header("Sound")]
    [Tooltip("Played when this podium hands the player the Size Gun. Empty = silent.")]
    [SerializeField, OutOfScale.SoundId] private string gunPickupSound = "gun_equip";
    [Tooltip("Played when this podium hands the player the Ultra Glove. Empty = silent.")]
    [SerializeField, OutOfScale.SoundId] private string glovePickupSound = "glove_equip";

    // the player has more than one Player-tagged collider: count them, so leaving with one doesn't end it
    private int playerColliders;
    private bool activated;

    public bool Activated => activated;

    static readonly List<TriggerPressEEnabler> inRange = new List<TriggerPressEEnabler>();

    // The action of the nearest usable podium the player stands at, or null
    public static string CurrentPrompt(Vector3 from)
    {
        TriggerPressEEnabler best = null;
        float bestDistance = float.MaxValue;
        foreach (var e in inRange)
        {
            if (e == null || !e.CanUse) continue;
            float d = (e.transform.position - from).sqrMagnitude;
            if (d < bestDistance) { bestDistance = d; best = e; }
        }
        return best != null ? best.Action : null;
    }

    private bool PlayerInTrigger => playerColliders > 0;

    // a put-back podium needs the player to be holding the item it takes
    private bool CanUse => !activated && PlayerInTrigger && isActiveAndEnabled
                           && (!TakesFromPlayer || objectToDisable.activeInHierarchy);

    private bool TakesFromPlayer => objectToDisable != null && IsPlayerItem(objectToDisable);

    private string Action
    {
        get
        {
            if (!string.IsNullOrEmpty(promptText)) return promptText;
            if (TakesFromPlayer) return "Put back the " + ItemName(objectToDisable);
            if (targetObject != null && IsPlayerItem(targetObject)) return "Pick up the " + ItemName(targetObject);
            return "Use";
        }
    }

    private static bool IsPlayerItem(GameObject go) =>
        go.GetComponentInChildren<OutOfScale.SizeGun>(true) != null || go.GetComponentInChildren<OutOfScale.UltraGlove>(true) != null;

    private static string ItemName(GameObject go)
    {
        if (go.GetComponentInChildren<OutOfScale.SizeGun>(true) != null) return "Size Gun";
        if (go.GetComponentInChildren<OutOfScale.UltraGlove>(true) != null) return "Ultra Glove";
        return go.name;
    }

    private void Update()
    {
        if (!CanUse)
            return;

        if (Keyboard.current != null &&
            Keyboard.current.eKey.wasPressedThisFrame)
        {
            if (targetObject != null)
                targetObject.SetActive(true);

            if (objectToDisable != null)
                objectToDisable.SetActive(false);

            PlayPickupSound();
            activated = true;
        }
    }

    // Only for taking the item: put-back podiums switch on their own display model, which is not a pick-up
    private void PlayPickupSound()
    {
        if (targetObject == null || TakesFromPlayer) return;
        string id = null;
        if (targetObject.GetComponentInChildren<OutOfScale.SizeGun>(true) != null) id = gunPickupSound;
        else if (targetObject.GetComponentInChildren<OutOfScale.UltraGlove>(true) != null) id = glovePickupSound;
        if (!string.IsNullOrEmpty(id)) OutOfScale.AudioManager.Play(id);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!other.CompareTag(requiredTag))
            return;

        playerColliders++;
        if (!inRange.Contains(this))
            inRange.Add(this);
    }

    private void OnTriggerExit(Collider other)
    {
        if (!other.CompareTag(requiredTag))
            return;

        playerColliders = Mathf.Max(0, playerColliders - 1);
        if (playerColliders == 0)
            inRange.Remove(this);
    }

    private void OnDisable()
    {
        playerColliders = 0;
        inRange.Remove(this);
    }
}
