using UnityEngine;

namespace OutOfScale
{
    public class TimedSwitch : MonoBehaviour
    {
        public Vector3 sensorOffset = new Vector3(0, 1, 0);
        public Vector3 sensorSize = new Vector3(1, 1, 1);

        [Header("Plate Movement")]
        public Transform plateVisual;

        public float pressDistance = 0.2f;
        public float pressSpeed = 5f;

        private Vector3 plateStartLocalPos;

        public float CurrentMass { get; private set; }

        public bool IsPressed { get; private set; }

        private void Start()
        {
            if (plateVisual != null)
                plateStartLocalPos = plateVisual.localPosition;
        }

        private void FixedUpdate()
        {
            Vector3 center = transform.TransformPoint(sensorOffset);

            Collider[] hits = Physics.OverlapBox(
                center,
                sensorSize * 0.5f,
                transform.rotation);

            float totalMass = 0f;
            IsPressed = false;

            foreach (Collider hit in hits)
            {
                if (hit.attachedRigidbody != null)
                {
                    totalMass += hit.attachedRigidbody.mass;
                    IsPressed = true;
                }
            }

            CurrentMass = totalMass;

            if (plateVisual != null)
            {
                // Adjust this value to determine how much mass
                // is needed to fully press the switch.
                float maxMassForFullPress = 100f;

                float pressPercent =
                    Mathf.Clamp01(totalMass / maxMassForFullPress);

                Vector3 targetPos =
                    plateStartLocalPos +
                    Vector3.down * (pressDistance * pressPercent);

                plateVisual.localPosition = Vector3.Lerp(
                    plateVisual.localPosition,
                    targetPos,
                    pressSpeed * Time.fixedDeltaTime);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.green;

            Vector3 center = transform.TransformPoint(sensorOffset);

            Gizmos.matrix = Matrix4x4.TRS(
                center,
                transform.rotation,
                Vector3.one);

            Gizmos.DrawWireCube(Vector3.zero, sensorSize);
        }
    }
}