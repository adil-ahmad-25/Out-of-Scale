using UnityEngine;

namespace OutOfScale
{
    public class MultiPlateDoor : MonoBehaviour, IRoomState
    {
        [Header("Switches")]
        public TimedSwitch[] switches;

        [Header("Door")]
        public Transform door;

        public Vector3 pivotOffset;
        public float openAngle = 90f;
        public float rotationSpeed = 180f;

        [Header("Audio")]
        public AudioSource audioSource;
        public AudioClip doorOpenSound;

        [Header("Sound ids (AudioManager library)")]
        [SoundId] public string openSound = "door_open";
        [SoundId] public string closeSound = "door_close";
        [Tooltip("Plays when the door has finished opening.")]
        [SoundId] public string lockSound = "door_lock";

        private float currentAngle;
        private bool open;
        private bool locked;

        // Room reset on Restart (RoomReset)
        public object SaveState() => (open, locked, currentAngle);
        public void LoadState(object state) => (open, locked, currentAngle) = ((bool, bool, float))state;
        public System.Collections.Generic.IEnumerable<Transform> Moves => new[] { door };

        private void Update()
        {
            bool shouldOpen = true;

            foreach (TimedSwitch sw in switches)
            {
                if (!sw.IsPressed)
                {
                    shouldOpen = false;
                    break;
                }
            }

            if (shouldOpen && !open)
            {
                open = true;
                locked = false;
                PlayOpenSound();
                PlayAt(openSound);
            }
            else if (!shouldOpen && open)
            {
                open = false;
                locked = false;
                PlayAt(closeSound);
            }

            float targetAngle =
                shouldOpen ? openAngle : 0f;

            float newAngle = Mathf.MoveTowards(
                currentAngle,
                targetAngle,
                rotationSpeed * Time.deltaTime);

            float delta = newAngle - currentAngle;

            if (Mathf.Abs(delta) > 0.001f)
            {
                Vector3 pivot =
                    door.TransformPoint(pivotOffset);

                door.RotateAround(
                    pivot,
                    Vector3.up,
                    delta);

                currentAngle = newAngle;
            }

            if (open && !locked && Mathf.Abs(currentAngle - openAngle) < 0.01f)
            {
                locked = true;
                PlayAt(lockSound);
            }
        }

        private void PlayAt(string id)
        {
            if (!string.IsNullOrEmpty(id))
                AudioManager.PlayAt(id, door != null ? door.position : transform.position);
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