using System.Collections;
using UnityEngine;

// Shows one tutorial pop-up (a TutCheckpoint) once, after a delay, when one of these happens:
//   Player Enters Zone   - the player walks into this object's trigger collider. Move or resize it in the Scene.
//   Size Gun Picked Up   - the player presses E at the Size Gun podium (or, with no podium set, the gun switches on).
//   Ultra Glove Picked Up- the same for the Ultra Glove.
// It only reads the podium and the gun/glove; it never changes them. Keep the TutCheckpoint on an object WITHOUT a
// collider, so the pop-up can only be started from here. Tools > Out of Scale > Tutorial Pop-ups > Wire sets it up.
public class TutorialPopupTrigger : MonoBehaviour
{
    public enum ShowWhen { PlayerEntersZone, SizeGunPickedUp, UltraGlovePickedUp }

    [Tooltip("The pop-up to show.")]
    public TutCheckpoint popup;

    public ShowWhen showWhen = ShowWhen.PlayerEntersZone;

    [Tooltip("Seconds to wait after the trigger before the pop-up appears and the game freezes.")]
    [Min(0f)] public float delay = 0f;

    [Tooltip("The tag the zone reacts to.")]
    public string playerTag = "Player";

    [Tooltip("Pick-up modes: the podium the item is picked up from. The pop-up shows when E is pressed there.")]
    public TriggerPressEEnabler podium;

    [Tooltip("Pick-up modes, used only when no podium is set: the object the podium switches on. " +
             "Leave empty to find the Size Gun / Ultra Glove in the scene.")]
    public GameObject item;

    private bool fired;
    private GameObject watched;   // the gun or glove object
    private bool wasActive;

    void Start()
    {
        if (showWhen == ShowWhen.PlayerEntersZone || podium != null) return;

        watched = FindItem();
        // Already held at start (e.g. a reload after the pick-up): that is not a new pick-up
        wasActive = watched != null && watched.activeInHierarchy;
    }

    void Update()
    {
        if (fired || showWhen == ShowWhen.PlayerEntersZone) return;
        if (podium != null)
        {
            if (podium.Activated) Fire();
            return;
        }
        if (watched == null)
        {
            watched = FindItem();
            if (watched == null) return;
            wasActive = watched.activeInHierarchy;
            return;
        }

        bool active = watched.activeInHierarchy;
        if (active && !wasActive) Fire();
        wasActive = active;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (showWhen == ShowWhen.PlayerEntersZone && other.CompareTag(playerTag))
            Fire();
    }

    private void Fire()
    {
        if (fired || popup == null) return;
        fired = true;
        StartCoroutine(ShowAfterDelay());
    }

    private IEnumerator ShowAfterDelay()
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        popup.ShowControlPrompt();
    }

    private GameObject FindItem()
    {
        if (item != null) return item;
        if (showWhen == ShowWhen.SizeGunPickedUp)
        {
            var gun = FindAnyObjectByType<OutOfScale.SizeGun>(FindObjectsInactive.Include);
            return gun != null ? gun.gameObject : null;
        }
        var glove = FindAnyObjectByType<OutOfScale.UltraGlove>(FindObjectsInactive.Include);
        return glove != null ? glove.gameObject : null;
    }

#if UNITY_EDITOR
    // The zone, drawn in the Scene view so it is easy to find and place
    private void OnDrawGizmos()
    {
        if (showWhen != ShowWhen.PlayerEntersZone) return;
        var box = GetComponent<BoxCollider>();
        if (box == null) return;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.89f, 0.7f, 0.42f, 0.18f);
        Gizmos.DrawCube(box.center, box.size);
        Gizmos.color = new Color(0.89f, 0.7f, 0.42f, 0.9f);
        Gizmos.DrawWireCube(box.center, box.size);
    }
#endif
}
