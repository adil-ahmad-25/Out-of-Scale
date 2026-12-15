using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    public class WeightPlate : MonoBehaviour, IRoomState
    {
        [Header("Mass Range")]
        public float minimumMass = 40f;
        public float maximumMass = 60f;

        // Keeps compatibility with older scripts that still reference requiredMass
        [HideInInspector]
        public float requiredMass = 40f;

        [Header("Door Settings")]
        public Transform door;

        [Tooltip("Local hinge position relative to the door.")]
        public Vector3 pivotOffset = new Vector3(0f, 0f, 0f);

        [Tooltip("Degrees to rotate around the Y axis.")]
        public float openAngle = 90f;

        [Tooltip("Rotation speed in degrees per second.")]
        public float rotationSpeed = 90f;

        [Header("Sensor Settings")]
        [Tooltip("Local position of the sensor box relative to the weight plate.")]
        public Vector3 sensorOffset = new Vector3(0f, 1f, 0f);

        [Tooltip("Size of the sensor box (X = Width, Y = Height, Z = Depth).")]
        public Vector3 sensorSize = new Vector3(1f, 1f, 1f);

        [Tooltip("Only bodies with this tag count, e.g. MetalObject. Empty counts everything, the player included.")]
        public string requiredTag = "";

        [Tooltip("Seconds the mass must stay in range before the door opens. 0 opens on the first touch.")]
        public float holdTime = 0f;

        private float inRangeFor;

        [Header("Plate Movement")]
        public Transform plateVisual;

        [Tooltip("How far down the plate can move.")]
        public float pressDistance = 0.2f;

        [Tooltip("How quickly the plate moves.")]
        public float pressSpeed = 5f;

        [Header("Audio")]
        public AudioSource audioSource;
        public AudioClip doorOpenSound;

        [Header("Sound ids (AudioManager library)")]
        [SoundId] public string pressSound = "plate_press";
        [SoundId] public string releaseSound = "plate_release";
        [SoundId] public string swingSound = "door_swing";
        [Tooltip("Plays when the door has finished opening.")]
        [SoundId] public string lockSound = "door_lock";

        // Objects landing as the level loads shouldn't click the plate
        private const float QuietAfterLoad = 1.5f;

        private Vector3 plateStartLocalPos;
        private bool pressed;
        private bool locked;
        private float pressPitch = 1f;

        private readonly HashSet<Rigidbody> bodies = new HashSet<Rigidbody>();

        private bool open;
        private float currentAngle;

        public float CurrentMass { get; private set; }

        // Room reset on Restart (RoomReset)
        public object SaveState() => (open, locked, currentAngle);
        public void LoadState(object state)
        {
            (open, locked, currentAngle) = ((bool, bool, float))state;
            inRangeFor = 0f;
        }
        public System.Collections.Generic.IEnumerable<Transform> Moves => new[] { door };

        private void Start()
        {
            if (plateVisual != null)
                plateStartLocalPos = plateVisual.localPosition;
        }

        private void FixedUpdate()
        {
            Vector3 center = transform.TransformPoint(sensorOffset);
            Vector3 halfExtents = sensorSize * 0.5f;

            bodies.Clear();

            foreach (Collider hit in Physics.OverlapBox(
                center,
                halfExtents,
                transform.rotation))
            {
                if (hit.attachedRigidbody != null &&
                    (requiredTag.Length == 0 || hit.attachedRigidbody.CompareTag(requiredTag)))
                    bodies.Add(hit.attachedRigidbody);
            }

            float mass = 0f;

            foreach (Rigidbody body in bodies)
                mass += body.mass;

            CurrentMass = mass;

            bool nowPressed = bodies.Count > 0;
            if (nowPressed != pressed)
            {
                pressed = nowPressed;
                if (pressed)
                {
                    Rigidbody heaviest = null;
                    foreach (Rigidbody body in bodies)
                        if (heaviest == null || body.mass > heaviest.mass)
                            heaviest = body;
                    pressPitch = SoundSize.Pitch(heaviest);
                }
                string id = pressed ? pressSound : releaseSound;
                if (Time.timeSinceLevelLoad >= QuietAfterLoad && !string.IsNullOrEmpty(id))
                    AudioManager.PlayAt(id, transform.position, 1f, pressPitch);
            }

            if (plateVisual != null)
            {
                float pressPercent = Mathf.Clamp01(mass / maximumMass);

                Vector3 targetPos =
                    plateStartLocalPos +
                    Vector3.down * (pressDistance * pressPercent);

                plateVisual.localPosition = Vector3.Lerp(
                    plateVisual.localPosition,
                    targetPos,
                    pressSpeed * Time.fixedDeltaTime);
            }

            // Opens permanently once correct weight is reached
            bool inRange = mass >= minimumMass && mass <= maximumMass;
            inRangeFor = inRange ? inRangeFor + Time.fixedDeltaTime : 0f;

            if (!open && inRange && inRangeFor >= holdTime)
            {
                open = true;
                Hud.Show("Perfect weight! The door is open.");

                PlayOpenSound();
                if (!string.IsNullOrEmpty(swingSound))
                    AudioManager.PlayAt(swingSound, door != null ? door.position : transform.position);
            }


            if (door != null)
            {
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
        }

        private void OnDrawGizmosSelected()
        {
            Vector3 center = transform.TransformPoint(sensorOffset);

            Gizmos.color = Color.yellow;
            Gizmos.matrix = Matrix4x4.TRS(
                center,
                transform.rotation,
                Vector3.one);

            Gizmos.DrawWireCube(Vector3.zero, sensorSize);

            if (door != null)
            {
                Gizmos.color = Color.red;
                Vector3 pivot = door.TransformPoint(pivotOffset);
                Gizmos.DrawSphere(pivot, 0.1f);
            }
        }

        private void PlayOpenSound()
        {
            if (audioSource != null &&
                doorOpenSound != null &&
                !audioSource.isPlaying)
            {
                audioSource.PlayOneShot(doorOpenSound);
            }
        }

    }
}