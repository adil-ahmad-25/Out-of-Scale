using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OutOfScale
{
    // Esc pauses: freezes time, frees the cursor, opens Resume / Restart / Settings / Controls / Main Menu / Quit.
    // Die() shows the You Died page instead (Retry / Main Menu, R retries). Gameplay scripts check IsPaused
    // so mouse look and tools stop in both cases.
    public class PauseMenu : MenuPages
    {
        public static bool IsPaused { get; private set; }
        public static bool IsDead { get; private set; }

        private static PauseMenu instance;

        // A tutorial prompt (TutCheckpoint) freezes the game until the player presses Esc. It counts as paused so
        // look and tools stop, but the pause menu stays shut and the cursor stays locked.
        public static bool PromptOpen { get; private set; }
        private static int promptClosedFrame = -1;

        // The ending cutscene (EndingDirector) locks the player. Gameplay scripts treat it like a pause for input
        // and HUD, but time keeps running and Esc does not open the pause menu.
        public static bool InCutscene { get; private set; }

        public static void BeginCutscene() => InCutscene = true;
        public static void EndCutscene() => InCutscene = false;

        // Statics survive scene loads (and Enter Play Mode without domain reload), so clear the flag on every load
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCutscene()
        {
            InCutscene = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InCutscene = false;

        public static void HoldForPrompt()
        {
            PromptOpen = true;
            IsPaused = true;
            Time.timeScale = 0f;
        }

        public static void ReleasePrompt()
        {
            if (!PromptOpen) return;
            PromptOpen = false;
            promptClosedFrame = Time.frameCount;
            IsPaused = false;
            Time.timeScale = 1f;
        }

        public string mainMenuScene = "MainMenu";
        [Tooltip("Dark backdrop behind the pause pages.")]
        public Image dim;
        [Tooltip("The You Died page.")]
        public UIPanel died;
        [Tooltip("The Level Complete page.")]
        public UIPanel complete;

        private string nextScene;

        static readonly Color DeathTint = new Color(0.12f, 0.02f, 0.01f, 0f);

        protected override void Start()
        {
            base.Start();
            instance = this;
            IsPaused = false;
            IsDead = false;
            if (dim != null)
            {
                dim.gameObject.SetActive(false);
                dim.color = new Color(0f, 0f, 0f, 0f);
            }
        }

        // Called by hazards. Without a GameUI in the scene it falls back to reloading straight away.
        public static void Die()
        {
            if (instance == null || instance.died == null)
            {
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
                return;
            }
            instance.ShowDeath();
        }

        // Called by the goal pad. Empty next = last level, so Continue replays the current one.
        public static void Win(string next)
        {
            if (instance == null || instance.complete == null) return;
            instance.ShowComplete(next);
        }

        void ShowComplete(string next)
        {
            if (IsPaused) return;
            nextScene = next;
            IsPaused = true;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            AudioManager.SetPaused(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (dim != null)
            {
                dim.gameObject.SetActive(true);
                dim.DOKill();
                dim.DOFade(0.7f, 0.5f).SetUpdate(true);
            }
            Open(complete);
            AudioManager.PlayUI("level_complete");
        }

        public void NextLevel() => LoadScene(string.IsNullOrEmpty(nextScene) ? SceneManager.GetActiveScene().name : nextScene);

        void ShowDeath()
        {
            if (IsDead) return;
            IsDead = true;
            IsPaused = true;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            AudioManager.SetPaused(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            UIAudio.Death();

            if (dim != null)
            {
                dim.gameObject.SetActive(true);
                dim.DOKill();
                dim.color = DeathTint;
                dim.DOFade(0.85f, 0.6f).SetUpdate(true);
            }
            Open(died);
        }

        void Update()
        {
            if (Keyboard.current == null || InCutscene)
                return;

            if (IsDead)
            {
                if (Keyboard.current.rKey.wasPressedThisFrame) Restart();
                return;
            }

            // While a tutorial prompt is up, Esc belongs to the prompt (it also covers the frame the prompt closes in)
            if (PromptOpen || Time.frameCount <= promptClosedFrame)
                return;

            if (!Keyboard.current.escapeKey.wasPressedThisFrame)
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
            AudioManager.SetPaused(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (dim != null)
            {
                dim.gameObject.SetActive(true);
                dim.DOKill();
                dim.DOFade(0.6f, 0.25f).SetUpdate(true);
            }
            Open(home);
            AudioManager.PlayUI("ui_pause_open");
        }

        public void Resume()
        {
            Unfreeze();
            AudioManager.PlayUI("ui_pause_close");
        }

        // Back to gameplay from the pause or You Died page: time, sound, cursor and backdrop
        void Unfreeze()
        {
            IsDead = false;
            IsPaused = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            AudioManager.SetPaused(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            CloseAll();
            if (dim != null)
            {
                dim.DOKill();
                dim.DOFade(0f, 0.2f).SetUpdate(true).OnComplete(() =>
                {
                    dim.color = new Color(0f, 0f, 0f, 0f); // drop the red death tint
                    dim.gameObject.SetActive(false);
                });
            }
        }

        // Moves the player to the nearest checkpoint they have reached. The scene is not reloaded, so the game has to be unfrozen here.
        public void Restart()
        {
            if (CheckpointManager.Instance == null)
            {
                LoadScene(SceneManager.GetActiveScene().name);
                return;
            }
            Unfreeze();
            CheckpointManager.Instance.RespawnPlayer();
        }

        public void MainMenu() => LoadScene(mainMenuScene);

        void OnDestroy()
        {
            if (IsPaused) AudioManager.SetPaused(false);
            IsPaused = false;
            IsDead = false;
            if (instance == this) instance = null;
        }
    }
}
