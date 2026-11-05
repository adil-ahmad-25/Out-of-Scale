using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    public class ObjectSwitch : MonoBehaviour
    {
        [Header("Required Object")]
        public string requiredObjectID;

        [Header("Mass Range")]
        public float minimumMass = 40f;
        public float maximumMass = 60f;

        [Header("Sensor")]
        public Vector3 sensorOffset = new Vector3(0, 1, 0);
        public Vector3 sensorSize = new Vector3(1, 1, 1);

        public bool IsSolved { get; private set; }

        private readonly HashSet<Rigidbody> bodies =
            new HashSet<Rigidbody>();

        private void FixedUpdate()
        {
            Vector3 center = transform.TransformPoint(sensorOffset);

            bodies.Clear();

            foreach (Collider hit in Physics.OverlapBox(
                center,
                sensorSize * 0.5f,
                transform.rotation))
            {
                if (hit.attachedRigidbody != null)
                    bodies.Add(hit.attachedRigidbody);
            }

            IsSolved = false;

            foreach (Rigidbody body in bodies)
            {
                PuzzleObject puzzleObject =
                    body.GetComponent<PuzzleObject>();

                if (puzzleObject == null)
                    continue;

                if (puzzleObject.objectID != requiredObjectID)
                    continue;

                if (body.mass >= minimumMass &&
                    body.mass <= maximumMass)
                {
                    IsSolved = true;
                    break;
                }
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;

            Vector3 center = transform.TransformPoint(sensorOffset);

            Gizmos.matrix = Matrix4x4.TRS(
                center,
                transform.rotation,
                Vector3.one);

            Gizmos.DrawWireCube(
                Vector3.zero,
                sensorSize);
        }
    }
}