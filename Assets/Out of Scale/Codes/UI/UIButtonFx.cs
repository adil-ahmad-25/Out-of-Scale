using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OutOfScale
{
    // Brass button feel: swells and brightens on hover, a little mechanical kick on click,
    // and spins its gear icon (if any) while hovered.
    public class UIButtonFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler, ISelectHandler, IDeselectHandler
    {
        public float hoverScale = 1.06f;
        public Color hoverText = new Color(1f, 0.86f, 0.5f);
        public RectTransform gear;

        private TMP_Text label;
        private Color baseText;
        private Tween gearSpin;

        void Awake()
        {
            label = GetComponentInChildren<TMP_Text>();
            if (label != null) baseText = label.color;
        }

        public void OnPointerEnter(PointerEventData e) => Highlight(true);
        public void OnPointerExit(PointerEventData e) => Highlight(false);
        public void OnSelect(BaseEventData e) => Highlight(true);
        public void OnDeselect(BaseEventData e) => Highlight(false);

        public void OnPointerClick(PointerEventData e)
        {
            transform.DOKill(true);
            transform.DOPunchScale(Vector3.one * -0.08f, 0.25f, 8, 0.6f).SetUpdate(true);
        }

        void Highlight(bool on)
        {
            transform.DOKill();
            transform.DOScale(on ? hoverScale : 1f, 0.18f).SetEase(Ease.OutQuad).SetUpdate(true);
            if (label != null)
            {
                label.DOKill();
                label.DOColor(on ? hoverText : baseText, 0.18f).SetUpdate(true);
            }
            if (gear != null)
            {
                gearSpin?.Kill();
                if (on)
                    gearSpin = gear.DOLocalRotate(new Vector3(0f, 0f, -360f), 1.2f, RotateMode.FastBeyond360)
                        .SetRelative().SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true);
            }
        }

        void OnDisable()
        {
            transform.DOKill();
            transform.localScale = Vector3.one;
            gearSpin?.Kill();
            if (label != null) { label.DOKill(); label.color = baseText; }
        }
    }
}
