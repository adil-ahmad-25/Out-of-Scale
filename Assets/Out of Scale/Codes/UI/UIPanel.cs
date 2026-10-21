using DG.Tweening;
using UnityEngine;

namespace OutOfScale
{
    // A menu page. Fades and springs in, then slides its buttons in one after another.
    // Runs on unscaled time so it still animates while the game is paused.
    [RequireComponent(typeof(CanvasGroup))]
    public class UIPanel : MonoBehaviour
    {
        public float duration = 0.35f;
        [Tooltip("Children that slide in one by one, e.g. the buttons.")]
        public RectTransform[] stagger = new RectTransform[0];

        private CanvasGroup group;
        private Sequence sequence;

        public bool IsOpen { get; private set; }

        CanvasGroup Group => group != null ? group : group = GetComponent<CanvasGroup>();

        public void Show()
        {
            IsOpen = true;
            gameObject.SetActive(true);
            Group.interactable = true;
            Group.blocksRaycasts = true;

            sequence?.Kill(true);
            Group.alpha = 0f;
            transform.localScale = Vector3.one * 0.92f;
            sequence = DOTween.Sequence().SetUpdate(true)
                .Join(Group.DOFade(1f, duration))
                .Join(transform.DOScale(1f, duration).SetEase(Ease.OutBack));

            for (int i = 0; i < stagger.Length; i++)
            {
                var item = stagger[i];
                var cg = item.GetComponent<CanvasGroup>();
                if (cg == null) cg = item.gameObject.AddComponent<CanvasGroup>();
                cg.alpha = 0f;
                float at = 0.08f + i * 0.06f;
                sequence.Insert(at, cg.DOFade(1f, 0.25f));
                sequence.Insert(at, item.DOLocalMoveX(item.localPosition.x, 0.3f)
                    .From(item.localPosition.x - 60f).SetEase(Ease.OutCubic));
            }
        }

        public void Hide()
        {
            IsOpen = false;
            Group.interactable = false;
            Group.blocksRaycasts = false;

            sequence?.Kill(true);
            sequence = DOTween.Sequence().SetUpdate(true)
                .Join(Group.DOFade(0f, duration * 0.6f))
                .Join(transform.DOScale(0.95f, duration * 0.6f).SetEase(Ease.InQuad))
                .OnComplete(() => gameObject.SetActive(false));
        }

        public void HideInstant()
        {
            sequence?.Kill();
            IsOpen = false;
            Group.alpha = 0f;
            gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            sequence?.Kill();
        }
    }
}
