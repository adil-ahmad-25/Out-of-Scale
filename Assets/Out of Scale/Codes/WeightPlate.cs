using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    // Opens a door once enough weight rests on the plate. Grown objects weigh more
    // (ResizableObject scales mass with size), so a small crate has to be carried here and grown.
    public class WeightPlate : MonoBehaviour
    {
        public float requiredMass = 40f;
        public Transform door;
        public Vector3 openOffset = new Vector3(0f, -3.2f, 0f);
        public float doorSpeed = 2f;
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
            Vector3 center = transform.position + Vector3.up * (size.y * 0.5f + sensorHeight * 0.5f);
            Vector3 halfExtents = new Vector3(size.x * 0.5f, sensorHeight * 0.5f, size.z * 0.5f);

            bodies.Clear();
            foreach (var hit in Physics.OverlapBox(center, halfExtents, transform.rotation))
                if (hit.attachedRigidbody != null)
                    bodies.Add(hit.attachedRigidbody);

            float mass = 0f;
            foreach (var body in bodies)
                mass += body.mass;
            CurrentMass = mass;

            // Stays open once opened, so taking the weight off can't trap the player
            if (!open && mass >= requiredMass)
            {
                open = true;
                Hud.Show("Heavy enough! The door is open.");
            }

            if (door != null)
            {
                Vector3 goal = open ? closedPosition + openOffset : closedPosition;
                door.position = Vector3.MoveTowards(door.position, goal, doorSpeed * Time.fixedDeltaTime);
            }
        }
    }
}
