using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OutOfScale
{
    // Runs the opening: the player wakes up with their head on the desk, sits up, glances at the clock, stands, and
    // gets control; then the W A S D pop-up shows. It plays when the scene is entered from another scene (the main
    // menu) and no checkpoint is saved; a retry or checkpoint reload skips it.
    //
    // The Timeline (OpeningTimeline) animates the "Pose" child (where the head is) and the eyeOpen / blur fields below.
    // This script puts the camera on that pose every frame and adds what makes it feel human: breathing, a groggy
    // sway that calms down, and blinks. Its signal ReturnControl hands the player back. Holding Space skips.
    public class OpeningDirector : MonoBehaviour
    {
        public PlayableDirector director;
        [Tooltip("Animated by the Timeline: where the player's eyes are during the opening.")]
        public Transform pose;
        [Tooltip("Where the player ends up standing (the Standing pose marker); the body waits there during the opening.")]
        public Transform endPose;
        [Tooltip("Full-screen Image with the Eyelids material: soft, curved lids drawn by a shader.")]
        public Image eyelids;
        public CanvasGroup overlay;
        [Tooltip("Hold Space to skip: the text and the ring that fills while Space is held.")]
        public CanvasGroup skipHint;
        public Image skipRing;
        [Tooltip("Blur and darkening while the eyes are not yet focused.")]
        public Volume blurVolume;
        public MovePrompt movePrompt;

        [Header("Animated by the Timeline")]
        [Range(0f, 1f)] public float eyeOpen;
        [Range(0f, 1f)] public float blur = 1f;

        [Header("Feel")]
        public bool playInEditor = true;
        public float skipHoldSeconds = 1f;
        [Tooltip("Seconds after control returns before the W A S D pop-up shows.")]
        public float promptDelay = 0.6f;
        [Tooltip("Head sway right after waking, in metres per metre of eye height and degrees.")]
        public float swayMove = 0.012f, swayTurn = 0.9f;
        public float breathMove = 0.004f;

        // Which scene was loaded before this one, to tell a fresh start from a retry
        static string currentScene, previousScene;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void TrackScenes()
        {
            currentScene = previousScene = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // Not "!= Single": a build reports its first scene (the menu) with another mode, and it must be recorded
            if (mode == LoadSceneMode.Additive) return;
            previousScene = currentScene;
            currentScene = scene.name;
        }

        FPSController player;
        Rigidbody body;
        Transform cam;
        Vector3 camLocalPos;
        float eyeScale = 1f;
        float started = -1f;
        float skipHeld;
        bool running;
        Material eyeMat;
        static readonly int OpenId = Shader.PropertyToID("_Open"), AspectId = Shader.PropertyToID("_Aspect");
        Renderer[] hidden;
        Collider[] camColliders;
        Vector3 endShift;   // how far the body had to move out of furniture; blended into the stand-up
        const float StandFrom = 10.95f;
        float[] blinks = { 6.95f, 10.05f };

        public bool Running => running;

        void Start()
        {
            // A copy of the material, so the asset itself is never changed while playing
            if (eyelids != null && eyelids.material != null)
            {
                eyeMat = new Material(eyelids.material);
                eyelids.material = eyeMat;
            }
            SetEyes(1f);
            if (blurVolume != null) blurVolume.weight = 0f;
            if (skipHint != null) skipHint.alpha = 0f;
            if (overlay != null) overlay.alpha = 0f;

            if (!ShouldPlay()) { enabled = false; return; }
            Begin();
        }

        bool ShouldPlay()
        {
            if (director == null || pose == null || director.playableAsset == null) return false;
            if (CheckpointManager.Instance != null && CheckpointManager.Instance.HasCheckpoint) return false;
            if (previousScene == null) return Application.isEditor && playInEditor;   // pressed Play in the editor
            return previousScene != currentScene;                                       // from the menu, not a reload
        }

        void Begin()
        {
            running = true;
            started = Time.time;
            PauseMenu.BeginCutscene();

            player = FindAnyObjectByType<FPSController>();
            if (player != null)
            {
                cam = player.cameraHolder;
                body = player.GetComponent<Rigidbody>();
                player.enabled = false;
                if (body != null)
                {
                    body.linearVelocity = Vector3.zero;
                    body.isKinematic = true;
                    body.interpolation = RigidbodyInterpolation.None;
                }
                if (cam != null)
                {
                    // Nothing in the hands while asleep: hide what is held in front of the camera (gun, glove)
                    hidden = System.Array.FindAll(cam.GetComponentsInChildren<Renderer>(), r => r.enabled);
                    foreach (var r in hidden) r.enabled = false;
                    camLocalPos = cam.localPosition;
                    eyeScale = Mathf.Max(0.1f, cam.position.y - FeetY(player)) / 1.7f;
                }
                // The body waits where the player will stand; only the camera follows the pose
                Vector3 end = FinalPose(out Quaternion endRot);
                // Where the camera sits on the body (it is not over the centre), so the hand-off does not jump
                Vector3 camOnBody = cam != null
                    ? Quaternion.Inverse(player.transform.rotation) * (cam.position - player.transform.position)
                    : Vector3.up * 1.7f;
                Quaternion bodyRot = Quaternion.Euler(0f, endRot.eulerAngles.y, 0f);
                player.transform.SetPositionAndRotation(end - bodyRot * camOnBody, bodyRot);
                endShift = PushOut(player);
                // The camera floats over the desk during the opening: its colliders (the hand) must not shove the props
                if (cam != null)
                {
                    camColliders = System.Array.FindAll(cam.GetComponentsInChildren<Collider>(), c => c.enabled);
                    foreach (var c in camColliders) c.enabled = false;
                }
                if (body != null) { body.position = player.transform.position; body.rotation = player.transform.rotation; }
            }

            if (overlay != null) overlay.alpha = 1f;
            if (skipHint != null) skipHint.alpha = 1f;
            director.time = 0;
            director.Play();
            director.Evaluate();
            ApplyPose();
        }

        Vector3 FinalPose(out Quaternion rot)
        {
            Transform t = endPose != null ? endPose : pose;
            rot = t.rotation;
            return t.position;
        }

        // Moves the player's capsule out of anything solid it overlaps (a chair, the floor) and returns the move, so
        // physics does not shove the body (and the camera) the moment control returns
        static Vector3 PushOut(FPSController p)
        {
            // Every solid collider of the player counts (it has more than one capsule)
            var own = System.Array.FindAll(p.GetComponentsInChildren<Collider>(), c => c.enabled && !c.isTrigger);
            Vector3 total = Vector3.zero;
            for (int pass = 0; pass < 6; pass++)
            {
                Physics.SyncTransforms();
                Vector3 moved = Vector3.zero;
                foreach (var mine in own)
                {
                    Bounds b = mine.bounds;
                    foreach (var other in Physics.OverlapBox(b.center, b.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (other.transform.IsChildOf(p.transform)) continue;
                        if (Physics.ComputePenetration(mine, mine.transform.position, mine.transform.rotation,
                                                       other, other.transform.position, other.transform.rotation, out Vector3 dir, out float dist))
                        {
                            Vector3 step = dir * (dist + 0.005f);
                            p.transform.position += step;
                            moved += step;
                            Physics.SyncTransforms();
                        }
                    }
                }
                total += moved;
                if (moved.sqrMagnitude < 1e-6f) break;
            }
            return total;
        }

        static float FeetY(FPSController p)
        {
            var c = p.GetComponent<Collider>();
            return c != null ? c.bounds.min.y : p.transform.position.y;
        }

        void Update()
        {
            if (!running) return;

            // Hold Space to skip
            var kb = Keyboard.current;
            if (kb != null && kb.spaceKey.isPressed) skipHeld += Time.unscaledDeltaTime;
            else skipHeld = Mathf.Max(0f, skipHeld - Time.unscaledDeltaTime * 3f);
            if (skipRing != null) skipRing.fillAmount = Mathf.Clamp01(skipHeld / skipHoldSeconds);
            if (skipHeld >= skipHoldSeconds) Skip();
        }

        void LateUpdate()
        {
            if (running) ApplyPose();
        }

        void ApplyPose()
        {
            float t = (float)director.time;
            float clock = Time.time;

            Vector3 pos = pose.position;
            Quaternion rot = pose.rotation;
            // The body was pushed clear of the furniture: the stand-up ends where the body really is
            pos += endShift * Mathf.SmoothStep(0f, 1f, (t - StandFrom) / ((float)director.duration - StandFrom));

            // Breathing: always there, a slow rise and fall
            float br = Mathf.Sin(clock * Mathf.PI * 2f * 0.24f);
            pos += Vector3.up * br * breathMove * eyeScale;

            // Groggy sway: strongest just after waking, calming to a light idle sway
            if (t >= 5.8f)
            {
                float grog = 0.35f + 0.65f * Mathf.Exp(-Mathf.Max(0f, t - 6.5f) / 3.5f);
                Vector3 right = rot * Vector3.right, up = rot * Vector3.up;
                pos += (right * Drift(clock * 0.6f, 1f) + up * Drift(clock * 0.5f, 4f) * 0.7f) * swayMove * eyeScale * grog;
                rot *= Quaternion.Euler(Drift(clock * 0.4f, 9f) * swayTurn * 0.6f * grog,
                                        Drift(clock * 0.35f, 2f) * swayTurn * grog,
                                        Drift(clock * 0.45f, 7f) * swayTurn * grog);
            }

            if (cam != null) cam.SetPositionAndRotation(pos, rot);
            float eyes = Mathf.Min(eyeOpen, 1f - Blink(t));
            SetEyes(eyes);
            // Half-shut eyes see a blur: the blur comes back with every flutter and blink, not only before waking
            if (blurVolume != null) blurVolume.weight = Mathf.Max(blur, Mathf.SmoothStep(0f, 1f, 1f - eyes) * 0.9f);
        }

        // A soft sum of sines: smooth drift that does not look like it repeats
        static float Drift(float t, float s) =>
            Mathf.Sin(t * 1.31f + s) * 0.55f + Mathf.Sin(t * 2.67f + s * 2.1f) * 0.3f + Mathf.Sin(t * 4.1f + s * 3.7f) * 0.15f;

        float Blink(float t)
        {
            float c = 0f;
            foreach (float b in blinks)
            {
                float d = t - b;
                if (d < 0f || d > 0.26f) continue;
                c = Mathf.Max(c, d < 0.08f ? d / 0.08f : 1f - (d - 0.08f) / 0.18f);   // fast close, slower open
            }
            return Mathf.SmoothStep(0f, 1f, c);
        }

        // 0 shut, 1 open: the shader draws curved lids with a soft edge
        void SetEyes(float open)
        {
            if (eyeMat == null) return;
            eyeMat.SetFloat(OpenId, Mathf.Clamp01(open));
            eyeMat.SetFloat(AspectId, Screen.height > 0 ? (float)Screen.width / Screen.height : 16f / 9f);
            eyelids.enabled = open < 0.999f;
        }

        public void Skip()
        {
            if (!running) return;
            director.time = director.duration;
            director.Evaluate();
            ReturnControl();
        }

        // Signal: end of the Timeline
        public void ReturnControl()
        {
            if (!running) return;
            running = false;
            // Paused, not stopped: this can run inside the Timeline's own signal; it holds the last frame harmlessly
            director.Pause();

            Quaternion endRot = pose.rotation;
            if (player != null)
            {
                if (cam != null) cam.localPosition = camLocalPos;
                if (hidden != null) foreach (var r in hidden) if (r != null) r.enabled = true;
                if (camColliders != null) foreach (var c in camColliders) if (c != null) c.enabled = true;
                if (body != null)
                {
                    body.isKinematic = false;
                    body.interpolation = RigidbodyInterpolation.Interpolate;
                    body.linearVelocity = Vector3.zero;
                }
                player.enabled = true;
                player.SetLookRotation(Quaternion.Euler(0f, endRot.eulerAngles.y, 0f));
            }

            SetEyes(1f);
            if (blurVolume != null) blurVolume.weight = 0f;
            if (overlay != null) overlay.alpha = 0f;
            if (skipHint != null) skipHint.alpha = 0f;
            PauseMenu.EndCutscene();

            if (movePrompt != null) movePrompt.ShowAfter(promptDelay);
        }

        void OnDisable()
        {
            // Never leave the player locked if this is switched off mid-opening
            if (running) ReturnControl();
        }
    }
}
