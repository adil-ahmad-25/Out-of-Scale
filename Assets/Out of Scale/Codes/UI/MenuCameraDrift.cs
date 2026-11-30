using UnityEngine;

namespace OutOfScale
{
    // Title screen camera: a slow dolly push toward the subject when the menu opens, eased out so it settles,
    // with a faint hand-held sway on top so the hall feels alive behind the menu.
    public class MenuCameraDrift : MonoBehaviour
    {
        public Vector3 moveAmount = new Vector3(0.25f, 0.12f, 0.2f);
        public Vector3 turnAmount = new Vector3(0.6f, 1.2f, 0.3f);
        public float speed = 0.08f;

        [Tooltip("How far the camera dollies forward over Push Duration (metres). 0 turns the push off.")]
        public float pushDistance = 0f;
        [Tooltip("Seconds the push takes; it eases out and then holds.")]
        public float pushDuration = 40f;

        Vector3 startPos;
        Quaternion startRot;

        void Start()
        {
            startPos = transform.localPosition;
            startRot = transform.localRotation;
        }

        void Update()
        {
            float t = Time.time * speed * Mathf.PI * 2f;
            float p = pushDuration > 0f ? Mathf.Clamp01(Time.timeSinceLevelLoad / pushDuration) : 1f;
            float eased = 1f - (1f - p) * (1f - p) * (1f - p);
            Vector3 push = startRot * Vector3.forward * (pushDistance * eased);

            transform.localPosition = startPos + push + Vector3.Scale(moveAmount, new Vector3(Mathf.Sin(t), Mathf.Sin(t * 1.37f + 1f), Mathf.Sin(t * 0.71f + 2f)));
            transform.localRotation = startRot * Quaternion.Euler(Vector3.Scale(turnAmount, new Vector3(Mathf.Sin(t * 0.83f + 3f), Mathf.Sin(t * 0.61f), Mathf.Sin(t * 1.13f + 4f))));
        }
    }
}
