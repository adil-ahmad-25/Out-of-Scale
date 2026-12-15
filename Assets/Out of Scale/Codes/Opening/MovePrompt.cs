using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OutOfScale
{
    // The W A S D pop-up after the opening. Same card as the ControlPrompt_* pop-ups (it is built from
    // ControlPrompt_Jump), at the same height, and it behaves like them (TutCheckpoint): the game freezes behind a
    // blur and Esc continues.
    [RequireComponent(typeof(Canvas))]
    public class MovePrompt : MonoBehaviour
    {
        public float fadeSeconds = 0.35f;
        [Tooltip("How far the card rises while fading in, in canvas units (same as TutCheckpoint).")]
        public float riseDistance = 23f;
        [Tooltip("The global volume that blurs the game behind the tutorial pop-ups (the one TutCheckpoint uses).")]
        public UnityEngine.Rendering.Volume blurVolume;

        Canvas canvas;
        CanvasGroup group;
        RectTransform panel;
        Vector2 panelPos;
        Vector3 panelScale;
        bool showing;

        void Awake()
        {
            canvas = GetComponent<Canvas>();
            group = GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = false;
            panel = transform.Find("Panel Border") as RectTransform;
            if (panel != null) { panelPos = panel.anchoredPosition; panelScale = panel.localScale; }

            SetAlpha(0f);
            canvas.enabled = false;
        }

        public void ShowAfter(float delay) => StartCoroutine(Run(delay));

        IEnumerator Run(float delay)
        {
            if (showing) yield break;
            showing = true;
            yield return new WaitForSeconds(delay);
            // Wait until nothing else holds the game (another pop-up, the pause menu)
            while (PauseMenu.IsPaused) yield return null;
            PauseMenu.HoldForPrompt();
            canvas.enabled = true;
            yield return Fade(0f, 1f);

            while (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame)
                yield return null;
            PauseMenu.ReleasePrompt();
            yield return Fade(1f, 0f);
            canvas.enabled = false;
            gameObject.SetActive(false);
        }

        // Never leave the game frozen if this is switched off while it is up
        void OnDisable() => PauseMenu.ReleasePrompt();

        // Longest step the fade takes in one frame: a hitch as the prompt opens (e.g. picking up the gun) must not skip it
        const float MaxFadeStep = 1f / 30f;

        // The game is frozen while the pop-up is up, so the fades run on unscaled time
        IEnumerator Fade(float from, float to)
        {
            for (float t = 0f; t < fadeSeconds; t += Mathf.Min(Time.unscaledDeltaTime, MaxFadeStep))
            {
                SetAlpha(Mathf.Lerp(from, to, t / fadeSeconds));
                yield return null;
            }
            SetAlpha(to);
        }

        void SetAlpha(float a)
        {
            group.alpha = a;
            if (blurVolume != null) blurVolume.weight = a;
            if (panel == null) return;
            panel.anchoredPosition = panelPos - new Vector2(0f, (1f - a) * riseDistance);
            panel.localScale = panelScale * Mathf.Lerp(0.97f, 1f, a);
        }
    }
}
