using UnityEngine;

namespace OutOfScale
{
    public class MultiSwitchDoor : MonoBehaviour, IRoomState
    {
        [Header("Switches")]
        public ObjectSwitch[] switches;

        [Header("Door Settings")]
        public Transform door;

        public Vector3 pivotOffset;
        public float openAngle = 90f;
        public float rotationSpeed = 90f;

        [Header("Audio")]
        public AudioSource audioSource;
        public AudioClip doorOpenSound;

        [Header("Sound ids (AudioManager library)")]
        [SoundId] public string openSound = "door_open";
        [SoundId] public string closeSound = "door_close";
        [Tooltip("Plays when the door has finished opening.")]
        [SoundId] public string lockSound = "door_lock";

        private bool open;
        private bool locked;
        private float currentAngle;

        // Room reset on Restart (RoomReset)
        public object SaveState() => (open, locked, currentAngle);
        public void LoadState(object state) => (open, locked, currentAngle) = ((bool, bool, float))state;
        public System.Collections.Generic.IEnumerable<Transform> Moves => new[] { door };

        private void Update()
        {
            bool allSolved = true;

            foreach (ObjectSwitch sw in switches)
            {
                if (!sw.IsSolved)
                {
                    allSolved = false;
                    break;
                }
            }

            // Only show message when changing state
            if (allSolved && !open)
            {
                open = true;
                locked = false;
                Hud.Show("The door is open.");

                if (audioSource != null && doorOpenSound != null)
                {
                    audioSource.PlayOneShot(doorOpenSound);
                }
                PlayAt(openSound);
            }
            else if (!allSolved && open)
            {
                open = false;
                locked = false;
                Hud.Show("The door is closed.");
                PlayAt(closeSound);
            }

            if (door != null)
            {
                float targetAngle = open ? openAngle : 0f;

                float newAngle = Mathf.MoveTowards(
                    currentAngle,
                    targetAngle,
                    rotationSpeed * Time.deltaTime);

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
                    PlayAt(lockSound);
                }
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