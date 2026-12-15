using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    public class PhysicsWeightSwitch : MonoBehaviour, IRoomState
    {
        [Header("Mass Range")]
        public float minimumMass = 40f;
        public float maximumMass = 60f;

        [Header("Physics Target")]
        public Rigidbody targetRigidbody;

        [Header("Sensor Settings")]
        public Vector3 sensorOffset = new Vector3(0f, 1f, 0f);
        public Vector3 sensorSize = new Vector3(1f, 1f, 1f);

        [Header("Animation")]
        public Transform buttonVisual;

        public float startPressedMass = 10f;
        public float fullyPressedMass = 60f;

        public float pressedDistance = 0.1f;
        public float pressSpeed = 5f;

        private Vector3 startLocalPosition;

        public string requiredTag = "";

        private readonly HashSet<Rigidbody> bodies = new HashSet<Rigidbody>();

        private bool activated;

        public float CurrentMass { get; private set; }

        // Room reset on Restart (RoomReset)
        public object SaveState() => (activated, CurrentMass);
        public void LoadState(object state) => (activated, CurrentMass) = ((bool, float))state;
        public System.Collections.Generic.IEnumerable<Transform> Moves => System.Array.Empty<Transform>();

        private void Start()
        {
            if (targetRigidbody != null)
            {
                targetRigidbody.isKinematic = true;
                targetRigidbody.useGravity = false;
            }

            if (buttonVisual != null)
            {
                startLocalPosition = buttonVisual.localPosition;
            }
        }

        private void FixedUpdate()
        {
            if (activated)
            {
                AnimateButton(CurrentMass);
                return;
            }

            Vector3 center = transform.TransformPoint(sensorOffset);
            Vector3 halfExtents = sensorSize * 0.5f;

            bodies.Clear();

            foreach (Collider hit in Physics.OverlapBox(
                center,
                halfExtents,
                transform.rotation))
            {
                if (hit.attachedRigidbody != null &&
                    (string.IsNullOrEmpty(requiredTag) ||
                     hit.attachedRigidbody.CompareTag(requiredTag)))
                {
                    bodies.Add(hit.attachedRigidbody);
                }
            }

            float mass = 0f;

            foreach (Rigidbody body in bodies)
                mass += body.mass;

            CurrentMass = mass;

            AnimateButton(mass);

            bool inRange = mass >= minimumMass &&
                           mass <= maximumMass;

            if (inRange)
            {
                activated = true;

                if (targetRigidbody != null)
                {
                    targetRigidbody.isKinematic = false;
                    targetRigidbody.useGravity = true;
                }
            }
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

        private void OnDrawGizmosSelected()
        {
            Vector3 center = transform.TransformPoint(sensorOffset);

            Gizmos.color = Color.green;
            Gizmos.matrix = Matrix4x4.TRS(
                center,
                transform.rotation,
                Vector3.one);

            Gizmos.DrawWireCube(Vector3.zero, sensorSize);
        }
    }
}