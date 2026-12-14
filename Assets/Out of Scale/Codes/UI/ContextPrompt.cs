using TMPro;
using UnityEngine;

namespace OutOfScale
{
    // A short keybind line under the crosshair that follows what you can do right now:
    //   aiming at something resizable   LMB Grow   RMB Shrink
    //   aiming at something movable     Hold MMB Grab
    //   carrying                        Q/E Spin   R/F Tilt   Scroll Distance   Release MMB Drop
    //   at the gun / glove podium       E Pick up the Size Gun   /   E Put back the Ultra Glove
    // The aiming and carrying lines are only a fallback: once the hover panel over the object (ObjectControlPrompt)
    // exists, only the podium line shows here.
    // Fades out when there's nothing to do and while paused. Lives on GameUI next to the hint box;
    // it builds its own label, copying the hint box's font.
    [RequireComponent(typeof(RectTransform))]
    public class ContextPrompt : MonoBehaviour
    {
        public string keyColour = "#E3B26A";
        public float fontSize = 24f;
        [Tooltip("Pixels below the screen centre (canvas reference 1920x1080).")]
        public float offset = 110f;
        public float fadeSpeed = 8f;

        private TextMeshProUGUI label;
        private CanvasGroup group;
        private Camera cam;
        private SizeGun gun;
        private UltraGlove glove;
        private string current = "";

        void Awake()
        {
            var rect = (RectTransform)transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, -offset);
            rect.sizeDelta = new Vector2(1200f, 50f);

            group = GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            label = GetComponent<TextMeshProUGUI>();
            if (label == null) label = gameObject.AddComponent<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = fontSize;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            var sample = transform.parent != null ? transform.parent.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            if (sample != null && sample != label) label.font = sample.font;
            label.outlineWidth = 0.15f;
            label.outlineColor = new Color32(0, 0, 0, 200);
        }

        void Update()
        {
            string text = PauseMenu.IsPaused || PauseMenu.InCutscene ? "" : Prompt();
            if (text.Length > 0 && text != current)
            {
                current = text;
                label.text = text;
            }
            float target = text.Length > 0 ? 1f : 0f;
            group.alpha = Mathf.MoveTowards(group.alpha, target, fadeSpeed * Time.unscaledDeltaTime);
        }

        ObjectControlPrompt hoverPrompt;
        float nextSearch;

        string Prompt()
        {
            if (cam == null) cam = Camera.main;
            // Searching the scene is slow (2 ms a frame in the full level), so missing things are looked for twice a second
            if (Time.unscaledTime >= nextSearch)
            {
                nextSearch = Time.unscaledTime + 0.5f;
                if (gun == null) gun = FindAnyObjectByType<SizeGun>();
                if (glove == null) glove = FindAnyObjectByType<UltraGlove>();
                if (hoverPrompt == null) hoverPrompt = FindAnyObjectByType<ObjectControlPrompt>();
            }
            if (cam == null) return "";

            // standing at a gun / glove podium: pick up or put back
            string podium = TriggerPressEEnabler.CurrentPrompt(cam.transform.position);
            if (podium != null)
                return Key("E") + " " + podium;

            // Aiming at / holding objects is covered by the hover panel over the object (ObjectControlPrompt, made
            // by the size gun). Once that exists this line stays quiet for objects, so there is one prompt, not two.
            if (hoverPrompt != null)
                return "";

            if (glove != null && glove.IsHolding)
                return Join(Key("Q/E") + " Spin", Key("R/F") + " Tilt", "Release " + Key("MMB") + " to drop");

            int mask = ~LayerMask.GetMask("ObjectBarrier", "Glass", "GlassNoScale");
            float reach = Mathf.Max(gun != null ? gun.range : 0f, glove != null ? glove.grabDistance : 0f);
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (!Physics.Raycast(ray, out RaycastHit hit, reach, mask, QueryTriggerInteraction.Ignore))
                return "";

            bool resizable = gun != null && hit.distance <= gun.range && hit.collider.GetComponent<ResizableObject>() != null;
            var moveable = hit.collider.GetComponentInParent<MoveableObject>();
            bool grabbable = glove != null && moveable != null && moveable.canBeMoved && hit.distance <= glove.grabDistance;

            if (resizable && grabbable) return Join(Key("LMB") + " Grow", Key("RMB") + " Shrink", "Hold " + Key("MMB") + " Grab");
            if (resizable) return Join(Key("LMB") + " Grow", Key("RMB") + " Shrink");
            if (grabbable) return "Hold " + Key("MMB") + " Grab";
            return "";
        }

        string Key(string k) => $"<color={keyColour}><b>{k}</b></color>";

        static string Join(params string[] parts) => string.Join("     ", parts);
    }
}
