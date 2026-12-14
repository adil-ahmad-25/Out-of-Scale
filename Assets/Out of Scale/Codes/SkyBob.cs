using UnityEngine;

namespace OutOfScale
{
    // Gently bobs and sways a big floating sky object (floating island) around where it was placed, without travelling.
    // Runs in Play mode only, so the scene isn't changed while editing.
    public class SkyBob : MonoBehaviour
    {
        public float bobAmount = 2.5f;
        [Tooltip("Bob cycles per second.")]
        public float bobSpeed = 0.06f;
        [Tooltip("Degrees of slow yaw sway either side.")]
        public float swayDegrees = 4f;
        public float swaySpeed = 0.02f;
        [Tooltip("Degrees of slow tilt either side.")]
        public float tiltDegrees = 1.5f;
        public float phase;

        Vector3 startPos;
        Quaternion startRot;

        void Start()
        {
            startPos = transform.position;
            startRot = transform.rotation;
        }

        void Update()
        {
            float t = Time.time * Mathf.PI * 2f;
            float bob = Mathf.Sin(t * bobSpeed + phase) * bobAmount;
            float yaw = Mathf.Sin(t * swaySpeed + phase * 0.7f) * swayDegrees;
            float tilt = Mathf.Sin(t * bobSpeed * 0.5f + phase * 1.3f) * tiltDegrees;
            transform.SetPositionAndRotation(startPos + Vector3.up * bob, startRot * Quaternion.Euler(tilt, yaw, tilt * 0.6f));
        }
    }
}
