using DG.Tweening;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OutOfScale
{
    // Shared by the main menu and pause menu: one page open at a time, plus fade-to-black scene loads.
    public abstract class MenuPages : MonoBehaviour
    {
        public UIPanel home;
        public UIPanel settings;
        public UIPanel controls;
        [Tooltip("Full-screen black image used for scene transitions.")]
        public Image fade;

        protected UIPanel current;
        private bool loading;

        protected virtual void Start()
        {
            if (fade != null)
            {
                fade.raycastTarget = false;
                fade.color = Color.black;
                fade.DOFade(0f, 0.6f).SetUpdate(true);
            }
        }

        public void OpenSettings() => Open(settings);
        public void OpenControls() => Open(controls);
        public void Back() => Open(home);

        protected void Open(UIPanel page)
        {
            if (current == page) return;
            if (current != null) current.Hide();
            current = page;
            if (page != null) page.Show();
            OnPageChanged(page);
        }

        protected void CloseAll()
        {
            if (current != null) current.Hide();
            current = null;
            OnPageChanged(null);
        }

        protected virtual void OnPageChanged(UIPanel page) { }

        protected void LoadScene(string sceneName)
        {
            if (loading) return;
            loading = true;
            if (fade == null)
            {
                Load(sceneName);
                return;
            }
            fade.raycastTarget = true;
            fade.DOKill();
            fade.DOFade(1f, 0.5f).SetUpdate(true).OnComplete(() => Load(sceneName));
        }

        static void Load(string sceneName)
        {
            DOTween.KillAll();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            SceneManager.LoadScene(sceneName);
        }

        public void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
