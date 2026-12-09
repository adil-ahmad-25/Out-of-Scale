using UnityEngine;

namespace OutOfScale
{
    public class SocketDoor : MonoBehaviour
    {
        [Header("Sockets")]
        public ShapeSocket[] sockets;

        [Header("Door")]
        public Transform door;

        public Vector3 pivotOffset;
        public float openAngle = 90f;
        public float rotationSpeed = 90f;

        private bool open;
        private float currentAngle;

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
        }
    }
}
