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

        [Header("Animation")]
        public Transform buttonVisual;

        public float startPressedMass = 10f;
        public float fullyPressedMass = 60f;

        public float pressedDistance = 0.1f;
        public float pressSpeed = 5f;

        private Vector3 startLocalPosition;

        public bool IsSolved { get; private set; }

        private readonly HashSet<Rigidbody> bodies =
            new HashSet<Rigidbody>();

        private void Start()
        {
            if (buttonVisual != null)
            {
                startLocalPosition = buttonVisual.localPosition;
            }
        }

        private void FixedUpdate()
        {
            float totalMassOnSwitch = 0f;

            foreach (Rigidbody body in bodies)
            {
                totalMassOnSwitch += body.mass;
            }

            Vector3 center = transform.TransformPoint(sensorOffset);

            bodies.Clear();

            foreach (Collider hit in Physics.OverlapBox(
                center,
                sensorSize * 0.5f,
                transform.rotation,
                ~0,
                QueryTriggerInteraction.Ignore))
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

            AnimateButton(totalMassOnSwitch);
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

        private void AnimateButton(float totalMass)
        {
            if (buttonVisual == null)
                return;

            float pressAmount = Mathf.InverseLerp(
                startPressedMass,
                fullyPressedMass,
                totalMass);

            Vector3 targetPosition =
                startLocalPosition +
                Vector3.down * (pressedDistance * pressAmount);

            buttonVisual.localPosition = Vector3.Lerp(
                buttonVisual.localPosition,
                targetPosition,
                pressSpeed * Time.fixedDeltaTime);
        }
    }
}