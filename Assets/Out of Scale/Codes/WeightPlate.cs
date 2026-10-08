using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    public class WeightPlate : MonoBehaviour
    {
        [Header("Mass Range")]
        public float minimumMass = 40f;
        public float maximumMass = 60f;

        // Keeps compatibility with older scripts that still reference requiredMass
        [HideInInspector]
        public float requiredMass = 40f;

        [Header("Door Settings")]
        public Transform door;
        public Vector3 openOffset = new Vector3(0f, -3.2f, 0f);
        public float doorSpeed = 2f;

        [Header("Sensor Settings")]
        [Tooltip("Height above the plate that counts as 'on' it.")]
        public float sensorHeight = 1f;

        private readonly HashSet<Rigidbody> bodies = new HashSet<Rigidbody>();
        private Vector3 closedPosition;
        private bool open;

        public float CurrentMass { get; private set; }

        void Start()
        {
            if (door != null)
                closedPosition = door.position;
        }

        void FixedUpdate()
        {
            Vector3 size = transform.lossyScale;

            Vector3 center =
                transform.position +
                Vector3.up * (size.y * 0.5f + sensorHeight * 0.5f);

            Vector3 halfExtents =
                new Vector3(
                    size.x * 0.5f,
                    sensorHeight * 0.5f,
                    size.z * 0.5f);

            bodies.Clear();

            foreach (var hit in Physics.OverlapBox(center, halfExtents, transform.rotation))
            {
                if (hit.attachedRigidbody != null)
                    bodies.Add(hit.attachedRigidbody);
            }

            float mass = 0f;

            foreach (var body in bodies)
                mass += body.mass;

            CurrentMass = mass;

            // Open only when mass is within the allowed range
            if (!open && mass >= minimumMass && mass <= maximumMass)
            {
                open = true;
                Hud.Show("Perfect weight! The door is open.");
            }

            if (door != null)
            {
                Vector3 goal = open
                    ? closedPosition + openOffset
                    : closedPosition;

                door.position = Vector3.MoveTowards(
                    door.position,
                    goal,
                    doorSpeed * Time.fixedDeltaTime);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Vector3 size = transform.lossyScale;

            Vector3 center =
                transform.position +
                Vector3.up * (size.y * 0.5f + sensorHeight * 0.5f);

            Vector3 boxSize =
                new Vector3(
                    size.x,
                    sensorHeight,
                    size.z);

            Gizmos.color = Color.yellow;
            Gizmos.matrix = Matrix4x4.TRS(center, transform.rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, boxSize);
        }
    }
}