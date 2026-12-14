using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OutOfScale
{
    // Brass keybind plate in the corner. H slides it in and out; it tucks away while paused.
    [RequireComponent(typeof(CanvasGroup))]
    public class OnScreenControls : MonoBehaviour
    {
        public float hiddenOffset = -520f;

        private RectTransform rect;
        private CanvasGroup group;
        private Vector2 shownPos;
        private bool shown = true;
        private bool wasPaused;

        void Awake()
        {
            rect = (RectTransform)transform;
            group = GetComponent<CanvasGroup>();
            shownPos = rect.anchoredPosition;
        }

        void Start()
        {
            rect.anchoredPosition = shownPos + new Vector2(hiddenOffset, 0f);
            group.alpha = 0f;
            Slide(true, 0.6f);
        }

        void Update()
        {
            // Tucks away during the ending cutscene too
            bool blocked = PauseMenu.IsPaused || PauseMenu.InCutscene;
            if (blocked != wasPaused)
            {
                wasPaused = blocked;
                Slide(shown && !wasPaused, 0f);
            }
            if (!wasPaused && Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
            {
                shown = !shown;
                Slide(shown, 0f);
            }
        }

        void Slide(bool show, float delay)
        {
            rect.DOKill();
            group.DOKill();
            rect.DOAnchorPos(show ? shownPos : shownPos + new Vector2(hiddenOffset, 0f), 0.45f)
                .SetEase(show ? Ease.OutBack : Ease.InBack).SetDelay(delay).SetUpdate(true);
            group.DOFade(show ? 1f : 0f, 0.35f).SetDelay(delay).SetUpdate(true);
        }
    }
}
