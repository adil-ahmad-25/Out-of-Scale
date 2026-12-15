using UnityEngine;

namespace OutOfScale
{
    public class MazeGoal : MonoBehaviour, IRoomState
    {
        [Header("Door Settings")]
        public Transform door;

        [Tooltip("Local hinge position relative to the door.")]
        public Vector3 pivotOffset = Vector3.zero;

        [Tooltip("Degrees to rotate around the Y axis.")]
        public float openAngle = 90f;

        [Tooltip("Rotation speed in degrees per second.")]
        public float rotationSpeed = 90f;

        [Header("Sound ids (AudioManager library)")]
        [SoundId] public string swingSound = "door_swing";
        [Tooltip("Plays when the door has finished opening.")]
        [SoundId] public string lockSound = "door_lock";

        private bool open;
        private bool locked;
        private float currentAngle;

        // Room reset on Restart (RoomReset)
        public object SaveState() => (open, locked, currentAngle);
        public void LoadState(object state) => (open, locked, currentAngle) = ((bool, bool, float))state;
        public System.Collections.Generic.IEnumerable<Transform> Moves => new[] { door };

        private void OnTriggerEnter(Collider other)
        {
            if (open)
                return;

            if (other.CompareTag("MetalObject"))
            {
                open = true;
                Hud.Show("Ball reached the goal! Door opened.");
                if (!string.IsNullOrEmpty(swingSound))
                    AudioManager.PlayAt(swingSound, door != null ? door.position : transform.position);
            }
        }

        private void FixedUpdate()
        {
            if (door == null)
                return;

            float targetAngle = open ? openAngle : 0f;

            float newAngle = Mathf.MoveTowards(
                currentAngle,
                targetAngle,
                rotationSpeed * Time.fixedDeltaTime);

            float deltaAngle = newAngle - currentAngle;

            if (Mathf.Abs(deltaAngle) > 0.001f)
            {
                Vector3 pivot = door.TransformPoint(pivotOffset);

                door.RotateAround(
                    pivot,
                    Vector3.up,
                    deltaAngle);

                currentAngle = newAngle;
            }

            if (open && !locked && Mathf.Abs(currentAngle - openAngle) < 0.01f)
            {
                locked = true;
                if (!string.IsNullOrEmpty(lockSound))
                    AudioManager.PlayAt(lockSound, door.position);
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (door != null)
            {
                Gizmos.color = Color.red;

                Vector3 pivot = door.TransformPoint(pivotOffset);

                Gizmos.DrawSphere(pivot, 0.1f);
            }
        }
    }
}