using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Runs the ending: the cage lift ride, fade to black, title and credits, then back to the main menu.
    // The Timeline (EndingTimeline) does the moving and fading; its Signal track calls the public methods below.
    // Play() (from EndingTrigger) also locks and attaches the player itself, so the first frame never depends on the
    // signals at 0 s being delivered. Esc returns to the menu once ShowEscHint() has run.
    public class EndingDirector : MonoBehaviour
    {
        public PlayableDirector director;
        [Tooltip("What the Timeline moves (LiftController.lift). The player is parented under it.")]
        public Transform liftRoot;
        [Tooltip("Full-screen black image, faded by the Timeline.")]
        public CanvasGroup blackOverlay;
        public CanvasGroup escHint;
        public CreditsRoll credits;
        [Tooltip("Used when the scene has no PauseMenu (whose Main Menu scene is used otherwise).")]
        public string menuScene = "MainMenuV2";
        public float audioFade = 3f;
        public float hintFade = 0.6f;
        public float returnFade = 0.5f;

        private bool started;
        private bool locked;
        private bool attached;
        private bool canReturn;
        private bool returning;
        private FPSController player;

        void OnEnable()
        {
            if (credits != null) credits.onFinished.AddListener(ReturnToMenu);
        }

        void OnDisable()
        {
            if (credits != null) credits.onFinished.RemoveListener(ReturnToMenu);
        }

        void Update()
        {
            if (!canReturn || returning || Keyboard.current == null) return;
            if (Keyboard.current.escapeKey.wasPressedThisFrame) ReturnToMenu();
        }

        // Called once by EndingTrigger when the player steps into the cage
        public void Play()
        {
            if (started) return;
            started = true;
            LockControls();
            AttachToLift();
            if (director == null) director = GetComponent<PlayableDirector>();
            if (director != null) director.Play();
        }

        // Signal: 0 s
        public void LockControls()
        {
            if (locked) return;
            locked = true;
            PauseMenu.BeginCutscene();

            var glove = FindAnyObjectByType<UltraGlove>();
            if (glove != null) glove.ForceRelease();
            var gun = FindAnyObjectByType<SizeGun>();
            if (gun != null) gun.StopBeam();
        }

        // Signal: 0 s
        public void AttachToLift()
        {
            if (attached) return;
            attached = true;

            if (player == null) player = FindAnyObjectByType<FPSController>();
            if (player == null) return;

            player.enabled = false;
            var rb = player.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                // An interpolated body fights its moving parent
                rb.interpolation = RigidbodyInterpolation.None;
                rb.isKinematic = true;
            }
            if (liftRoot != null) player.transform.SetParent(liftRoot, true);
        }

        // Signal: 5 s
        // The game's background music keeps playing through the ending and the credits; only the room ambience fades
        public void FadeOutAudio()
        {
            AudioManager.StopAmbience(audioFade);
        }

        // Signal: 10 s. From here Esc returns to the menu.
        public void ShowEscHint()
        {
            canReturn = true;
            if (escHint == null) return;
            escHint.DOKill();
            escHint.DOFade(1f, hintFade).SetUpdate(true);
        }

        // Signal: 13 s
        public void StartCredits()
        {
            if (credits != null) credits.Play();
        }

        public void ReturnToMenu()
        {
            if (returning) return;
            returning = true;

            if (credits != null) credits.Stop();
            // Pausing the director stops the Timeline from overriding the fade below
            if (director != null) director.Pause();

            if (blackOverlay != null && blackOverlay.alpha < 0.99f)
            {
                blackOverlay.DOKill();
                blackOverlay.DOFade(1f, returnFade).SetUpdate(true).OnComplete(LoadMenu);
            }
            else LoadMenu();
        }

        void LoadMenu()
        {
            var pause = FindAnyObjectByType<PauseMenu>();
            string scene = pause != null && !string.IsNullOrEmpty(pause.mainMenuScene) ? pause.mainMenuScene : menuScene;

            // Same cleanup as MenuPages.Load
            DOTween.KillAll();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            // InCutscene stays set until the menu has loaded (PauseMenu clears it on scene load): clearing it here let
            // the pause menu act on this same Esc press and start a tween on an Image the scene change destroys
            SceneManager.LoadScene(scene);
        }
    }
}
