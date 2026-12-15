using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    public class ObjectSwitch : MonoBehaviour, IRoomState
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

        [Header("Sound ids (AudioManager library)")]
        [SoundId] public string pressSound = "plate_press";
        [SoundId] public string releaseSound = "plate_release";
        [Tooltip("A puzzle object is on the plate but it is the wrong one, or the wrong mass.")]
        [SoundId] public string wrongSound = "plate_wrong";

        // Objects landing as the level loads shouldn't click the plate
        private const float QuietAfterLoad = 1.5f;

        private Vector3 startLocalPosition;
        private bool pressed;
        private bool wrongPlayed;
        private float pressPitch = 1f;

        public bool IsSolved { get; private set; }

        private readonly HashSet<Rigidbody> bodies =
            new HashSet<Rigidbody>();

        // Room reset on Restart (RoomReset)
        public object SaveState() => (IsSolved, pressed);
        public void LoadState(object state)
        {
            (IsSolved, pressed) = ((bool, bool))state;
            bodies.Clear();
        }
        public System.Collections.Generic.IEnumerable<Transform> Moves => System.Array.Empty<Transform>();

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
            bool hasPuzzleObject = false;
            Rigidbody heaviest = null;

            foreach (Rigidbody body in bodies)
            {
                if (heaviest == null || body.mass > heaviest.mass)
                    heaviest = body;

                PuzzleObject puzzleObject =
                    body.GetComponent<PuzzleObject>();

                if (puzzleObject == null)
                    continue;

                hasPuzzleObject = true;

                if (puzzleObject.objectID != requiredObjectID)
                    continue;

                if (body.mass >= minimumMass &&
                    body.mass <= maximumMass)
                {
                    IsSolved = true;
                    break;
                }
            }

            UpdateSounds(heaviest, hasPuzzleObject);

            AnimateButton(totalMassOnSwitch);
        }

        private void UpdateSounds(Rigidbody heaviest, bool hasPuzzleObject)
        {
            bool nowPressed = heaviest != null;
            bool quiet = Time.timeSinceLevelLoad < QuietAfterLoad;
            Vector3 position = transform.position;

            if (nowPressed && !pressed)
            {
                pressPitch = SoundSize.Pitch(heaviest);
                if (!quiet && !string.IsNullOrEmpty(pressSound))
                    AudioManager.PlayAt(pressSound, position, 1f, pressPitch);
            }
            else if (!nowPressed && pressed)
            {
                if (!quiet && !string.IsNullOrEmpty(releaseSound))
                    AudioManager.PlayAt(releaseSound, position, 1f, pressPitch);
            }
            pressed = nowPressed;

            // Once per placement: a puzzle object sits here but doesn't solve it
            if (!pressed || IsSolved) wrongPlayed = false;
            else if (hasPuzzleObject && !wrongPlayed)
            {
                wrongPlayed = true;
                if (!quiet && !string.IsNullOrEmpty(wrongSound))
                    AudioManager.PlayAt(wrongSound, position);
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