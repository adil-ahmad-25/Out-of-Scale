using UnityEngine;

namespace OutOfScale
{
    public class MazeGoal : MonoBehaviour
    {
        [Header("Door Settings")]
        public Transform door;

        [Tooltip("Local hinge position relative to the door.")]
        public Vector3 pivotOffset = Vector3.zero;

        [Tooltip("Degrees to rotate around the Y axis.")]
        public float openAngle = 90f;

        [Tooltip("Rotation speed in degrees per second.")]
        public float rotationSpeed = 90f;

        private bool open;
        private float currentAngle;

        private void OnTriggerEnter(Collider other)
        {
            if (open)
                return;

            if (other.CompareTag("MetalObject"))
            {
                open = true;
                Hud.Show("Ball reached the goal! Door opened.");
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