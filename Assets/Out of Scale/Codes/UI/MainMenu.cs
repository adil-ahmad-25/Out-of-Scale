using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OutOfScale
{
    // Title screen: slow camera-style drift over the background, buttons slide in. The title stays still.
    public class MainMenu : MenuPages
    {
        public string gameScene = "OutOfScale_posh";
        public RectTransform background;
        public RectTransform title;
        public CanvasGroup titleGroup;
        [Tooltip("The Credits page. Opening it starts its roll; leaving it stops and rewinds the roll.")]
        public UIPanel credits;
        public CreditsRoll creditsRoll;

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

            DOVirtual.DelayedCall(0.7f, () => Open(home));
        }

        // Esc steps back from Settings / Controls / Credits to the home page
        void Update()
        {
            if (Keyboard.current == null || current == null || current == home)
                return;
            if (Keyboard.current.escapeKey.wasPressedThisFrame)
                Back();
        }

        public void OpenCredits() => Open(credits);

        // Title steps aside while a bigger page (Settings, Controls, Credits) is open
        protected override void OnPageChanged(UIPanel page)
        {
            if (creditsRoll != null)
            {
                if (page != null && page == credits) creditsRoll.Play();
                else creditsRoll.ResetRoll();
            }

            if (titleGroup == null) return;
            titleGroup.DOKill();
            titleGroup.DOFade(page == home ? 1f : 0f, 0.3f).SetUpdate(true);
        }

        public void Play()
        {
            AudioManager.PlayUI("ui_start");
            LoadScene(gameScene);
        }
    }
}
