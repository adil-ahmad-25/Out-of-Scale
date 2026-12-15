using UnityEngine;

namespace OutOfScale
{
    public class TimedSwitch : MonoBehaviour, IRoomState
    {
        public Vector3 sensorOffset = new Vector3(0, 1, 0);
        public Vector3 sensorSize = new Vector3(1, 1, 1);

        [Header("Plate Movement")]
        public Transform plateVisual;

        public float pressDistance = 0.2f;
        public float pressSpeed = 5f;

        [Header("Sound ids (AudioManager library)")]
        [SoundId] public string pressSound = "plate_press";
        [SoundId] public string releaseSound = "plate_release";

        // Objects landing as the level loads shouldn't click the plate
        private const float QuietAfterLoad = 1.5f;

        private Vector3 plateStartLocalPos;
        private float pressPitch = 1f;

        public float CurrentMass { get; private set; }

        public bool IsPressed { get; private set; }

        // Room reset on Restart (RoomReset)
        public object SaveState() => IsPressed;
        public void LoadState(object state) => IsPressed = (bool)state;
        public System.Collections.Generic.IEnumerable<Transform> Moves => System.Array.Empty<Transform>();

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
            bool wasPressed = IsPressed;
            IsPressed = false;
            Rigidbody heaviest = null;

            foreach (Collider hit in hits)
            {
                if (hit.attachedRigidbody != null)
                {
                    totalMass += hit.attachedRigidbody.mass;
                    IsPressed = true;
                    if (heaviest == null || hit.attachedRigidbody.mass > heaviest.mass)
                        heaviest = hit.attachedRigidbody;
                }
            }

            if (IsPressed != wasPressed)
            {
                if (IsPressed) pressPitch = SoundSize.Pitch(heaviest);
                string id = IsPressed ? pressSound : releaseSound;
                if (Time.timeSinceLevelLoad >= QuietAfterLoad && !string.IsNullOrEmpty(id))
                    AudioManager.PlayAt(id, transform.position, 1f, pressPitch);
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