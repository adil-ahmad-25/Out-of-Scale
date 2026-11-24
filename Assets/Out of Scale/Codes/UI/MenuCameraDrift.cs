using UnityEngine;

namespace OutOfScale
{
    // Slow hand-held sway for the title screen camera, so the hall feels alive behind the menu.
    public class MenuCameraDrift : MonoBehaviour
    {
        public Vector3 moveAmount = new Vector3(0.25f, 0.12f, 0.2f);
        public Vector3 turnAmount = new Vector3(0.6f, 1.2f, 0.3f);
        public float speed = 0.08f;

        Vector3 startPos;
        Quaternion startRot;

        void Start()
        {
            startPos = transform.localPosition;
            startRot = transform.localRotation;
        }

        void Update()
        {
            float t = Time.time * speed * Mathf.PI * 2f;
            transform.localPosition = startPos + Vector3.Scale(moveAmount, new Vector3(Mathf.Sin(t), Mathf.Sin(t * 1.37f + 1f), Mathf.Sin(t * 0.71f + 2f)));
            transform.localRotation = startRot * Quaternion.Euler(Vector3.Scale(turnAmount, new Vector3(Mathf.Sin(t * 0.83f + 3f), Mathf.Sin(t * 0.61f), Mathf.Sin(t * 1.13f + 4f))));
        }
    }
}
