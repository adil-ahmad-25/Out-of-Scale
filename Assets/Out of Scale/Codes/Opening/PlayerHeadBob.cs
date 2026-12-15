using UnityEngine;

namespace OutOfScale
{
    // Camera-only walking feel: a dip on every footstep, a small side-to-side weight shift, and a lean into strafes.
    // It reads the player's speed and never changes movement. Put it on the player (next to FPSController).
    [DefaultExecutionOrder(100)]   // after FPSController has set the camera's look for the frame
    public class PlayerHeadBob : MonoBehaviour
    {
        public FPSController player;
        [Tooltip("Footstep dip and side sway, in metres per metre of eye height.")]
        public float bobHeight = 0.018f, bobSide = 0.01f;
        [Tooltip("Steps per second at full walking speed.")]
        public float stepRate = 1.9f;
        public float strafeLean = 1.4f, stepRoll = 0.5f;
        [Tooltip("How quickly the bob grows and fades when starting and stopping.")]
        public float response = 6f;

        Transform cam;
        Vector3 basePos;
        float eyeScale = 1f, amount, phase, lean;

        void Start()
        {
            if (player == null) player = GetComponent<FPSController>();
            if (player == null || player.cameraHolder == null) { enabled = false; return; }
            cam = player.cameraHolder;

            // The player prefab still carries the first head bob. Its movement never showed (this script overwrites it
            // before the frame is drawn) but it shook the aim of the gun and the glove and the prompts that follow them.
            var old = cam.GetComponent<HeadBob>();
            if (old != null) old.enabled = false;
        }

        bool measured;

        // Measured the first frame the player has control: the opening moves the camera before that
        void Measure()
        {
            measured = true;
            basePos = cam.localPosition;
            var col = player.GetComponent<Collider>();
            eyeScale = Mathf.Max(0.1f, cam.position.y - (col != null ? col.bounds.min.y : transform.position.y)) / 1.7f;
        }

        void LateUpdate()
        {
            // FPSController sets the camera's rotation only while it is in control; outside that, leave the camera be
            if (!player.enabled || PauseMenu.IsPaused || PauseMenu.InCutscene) return;

            if (!measured) Measure();

            Vector3 v = player.PlanarVelocity;
            float speed = player.moveSpeed > 0f ? Mathf.Clamp01(v.magnitude / player.moveSpeed) : 0f;
            if (!player.IsGrounded) speed = 0f;
            amount = Mathf.MoveTowards(amount, speed, Time.deltaTime * response * 0.5f);
            phase += Time.deltaTime * stepRate * Mathf.PI * Mathf.Max(speed, amount);

            float side = Vector3.Dot(v, transform.right) / Mathf.Max(0.01f, player.moveSpeed);
            lean = Mathf.Lerp(lean, -side * strafeLean, 1f - Mathf.Exp(-Time.deltaTime * 4f));

            float dip = (0.5f - Mathf.Abs(Mathf.Sin(phase))) * bobHeight * eyeScale * amount;
            float sway = Mathf.Sin(phase) * bobSide * eyeScale * amount;
            cam.localPosition = basePos + new Vector3(sway, dip, 0f);
            // FPSController writes the rotation fresh each frame, so adding roll here never builds up
            cam.rotation *= Quaternion.Euler(0f, 0f, lean + Mathf.Sin(phase) * stepRoll * amount);
        }
    }
}
