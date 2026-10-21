using DG.Tweening;
using UnityEngine;

namespace OutOfScale
{
    // Title screen: slow camera-style drift over the background, title drops in, buttons slide in.
    public class MainMenu : MenuPages
    {
        public string gameScene = "OutOfScale";
        public RectTransform background;
        public RectTransform title;
        public CanvasGroup titleGroup;

        protected override void Start()
        {
            base.Start();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (background != null)
            {
                background.DOScale(1.08f, 18f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo);
                background.DOAnchorPos(new Vector2(-30f, 12f), 23f).SetRelative().SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo);
            }

            if (title != null)
            {
                title.DOAnchorPosY(420f, 1.1f).From(true)
                    .SetEase(Ease.OutBounce).SetDelay(0.3f);
                title.DOScale(1.02f, 2.4f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(1.4f);
            }

            DOVirtual.DelayedCall(0.7f, () => Open(home));
        }

        // Title steps aside while a bigger page (Settings, Controls) is open
        protected override void OnPageChanged(UIPanel page)
        {
            if (titleGroup == null) return;
            titleGroup.DOKill();
            titleGroup.DOFade(page == home ? 1f : 0f, 0.3f).SetUpdate(true);
        }

        public void Play() => LoadScene(gameScene);
    }
}
