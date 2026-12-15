using UnityEngine;

namespace OutOfScale
{
    public class SocketDoor : MonoBehaviour, IRoomState
    {
        [Header("Sockets")]
        public ShapeSocket[] sockets;

        [Header("Door")]
        public Transform door;

        public Vector3 pivotOffset;
        public float openAngle = 90f;
        public float rotationSpeed = 90f;

        [Header("Sound ids (AudioManager library)")]
        [SoundId] public string swingSound = "door_swing";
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
            if (!open)
            {
                bool allSolved = true;

                foreach (ShapeSocket socket in sockets)
                {
                    if (!socket.IsSolved)
                    {
                        allSolved = false;
                        break;
                    }
                }

                if (allSolved)
                {
                    open = true;
                    Hud.Show("The door is open.");
                    if (!string.IsNullOrEmpty(swingSound))
                        AudioManager.PlayAt(swingSound, door.position);
                }
            }

            float targetAngle =
                open ? openAngle : 0f;

            float newAngle =
                Mathf.MoveTowards(
                    currentAngle,
                    targetAngle,
                    rotationSpeed * Time.deltaTime);

            float delta =
                newAngle - currentAngle;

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
                if (!string.IsNullOrEmpty(lockSound))
                    AudioManager.PlayAt(lockSound, door.position);
            }
        }
    }
}
