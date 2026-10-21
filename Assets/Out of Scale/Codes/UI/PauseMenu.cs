using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OutOfScale
{
    // Esc pauses: freezes time, frees the cursor, opens Resume / Restart / Settings / Controls / Main Menu / Quit.
    // Gameplay scripts check IsPaused so mouse look and tools stop too.
    public class PauseMenu : MenuPages
    {
        public static bool IsPaused { get; private set; }

        public string mainMenuScene = "MainMenu";
        [Tooltip("Dark backdrop behind the pause pages.")]
        public Image dim;

        protected override void Start()
        {
            base.Start();
            IsPaused = false;
            if (dim != null)
            {
                dim.gameObject.SetActive(false);
                dim.color = new Color(0f, 0f, 0f, 0f);
            }
        }

        void Update()
        {
            if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame)
                return;

            if (!IsPaused) Pause();
            else if (current != home) Back();
            else Resume();
        }

        public void Pause()
        {
            IsPaused = true;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (dim != null)
            {
                dim.gameObject.SetActive(true);
                dim.DOKill();
                dim.DOFade(0.6f, 0.25f).SetUpdate(true);
            }
            Open(home);
        }

        public void Resume()
        {
            IsPaused = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            CloseAll();
            if (dim != null)
            {
                dim.DOKill();
                dim.DOFade(0f, 0.2f).SetUpdate(true).OnComplete(() => dim.gameObject.SetActive(false));
            }
        }

        public void Restart() => LoadScene(SceneManager.GetActiveScene().name);
        public void MainMenu() => LoadScene(mainMenuScene);

        void OnDestroy()
        {
            IsPaused = false;
        }
    }
}
