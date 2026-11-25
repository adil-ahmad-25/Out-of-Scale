using UnityEngine;

namespace OutOfScale
{
    public class MultiPlateDoor : MonoBehaviour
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

        private float currentAngle;
        private bool wasOpen;

        private void Update()
        {
            bool shouldOpen = true;

            if (shouldOpen && !wasOpen)
            {
                if (audioSource != null && doorOpenSound != null)
                {
                    audioSource.PlayOneShot(doorOpenSound);
                }
            }

            wasOpen = shouldOpen;

            foreach (TimedSwitch sw in switches)
            {
                if (!sw.IsPressed)
                {
                    shouldOpen = false;
                    break;
                }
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