using UnityEngine;

namespace OutOfScale
{
    public class MultiSwitchDoor : MonoBehaviour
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

        private bool open;
        private float currentAngle;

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
                Hud.Show("The door is open.");

                if (audioSource != null && doorOpenSound != null)
                {
                    audioSource.PlayOneShot(doorOpenSound);
                }
            }
            else if (!allSolved && open)
            {
                open = false;
                Hud.Show("The door is closed.");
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