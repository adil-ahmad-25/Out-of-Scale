using UnityEngine;

namespace OutOfScale
{
    // Moves a far-off sky object (airship, balloon, sky ship) on a slow loop around a centre point, with a gentle bob,
    // and keeps it facing along its path. Runs in Play mode only, so the scene isn't changed while editing.
    public class SkyDrift : MonoBehaviour
    {
        public Vector3 centre;
        public float radius = 400f;
        [Tooltip("Metres per second along the loop; negative goes the other way round.")]
        public float speed = 6f;
        public float startAngle;
        public float height;
        public float bobAmount = 1.5f;
        public float bobSpeed = 0.25f;
        [Tooltip("Balloons: slowly rise and fall over this many metres instead of flying a level loop.")]
        public float climb;

        float angle;

        void Start() => angle = startAngle * Mathf.Deg2Rad;

        void Update()
        {
            angle += speed / Mathf.Max(radius, 1f) * Time.deltaTime;
            float t = Time.time;
            Vector3 pos = centre + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * radius;
            pos.y = height + Mathf.Sin(t * bobSpeed + startAngle) * bobAmount + Mathf.Sin(t * 0.03f + startAngle) * climb;
            Vector3 tangent = new Vector3(Mathf.Cos(angle), 0f, -Mathf.Sin(angle)) * Mathf.Sign(speed);
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(tangent, Vector3.up));
        }
    }
}
