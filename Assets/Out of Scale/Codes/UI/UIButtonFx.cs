using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OutOfScale
{
    // Text-button feel: label turns brass and a marker dot fades in on hover/select, a small kick on click,
    // plus the hover and click sounds.
    public class UIButtonFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler, ISelectHandler, IDeselectHandler
    {
        public float hoverScale = 1.03f;
        public Color hoverText = new Color(0.89f, 0.7f, 0.42f);
        [Tooltip("Optional dot or icon shown only while highlighted.")]
        public Graphic marker;

        private TMP_Text label;
        private Color baseText;

        void Awake()
        {
            label = GetComponentInChildren<TMP_Text>();
            if (label != null) baseText = label.color;
            if (marker != null) marker.canvasRenderer.SetAlpha(0f);
        }

        public void OnPointerEnter(PointerEventData e)
        {
            Highlight(true);
            UIAudio.Hover();
        }

        public void OnPointerExit(PointerEventData e) => Highlight(false);
        public void OnSelect(BaseEventData e) => Highlight(true);
        public void OnDeselect(BaseEventData e) => Highlight(false);

        public void OnPointerClick(PointerEventData e)
        {
            UIAudio.Click();
            transform.DOKill(true);
            transform.DOPunchScale(Vector3.one * -0.05f, 0.2f, 8, 0.6f).SetUpdate(true);
        }

        void Highlight(bool on)
        {
            transform.DOKill();
            transform.DOScale(on ? hoverScale : 1f, 0.15f).SetEase(Ease.OutQuad).SetUpdate(true);
            if (label != null)
            {
                label.DOKill();
                label.DOColor(on ? hoverText : baseText, 0.15f).SetUpdate(true);
            }
            if (marker != null)
                marker.CrossFadeAlpha(on ? 1f : 0f, 0.15f, true);
        }

        void OnDisable()
        {
            transform.DOKill();
            transform.localScale = Vector3.one;
            if (label != null) { label.DOKill(); label.color = baseText; }
            if (marker != null) marker.canvasRenderer.SetAlpha(0f);
        }
    }
}
