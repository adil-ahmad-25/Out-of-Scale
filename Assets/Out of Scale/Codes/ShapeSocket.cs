using UnityEngine;

namespace OutOfScale
{
    public class ShapeSocket : MonoBehaviour
    {
        [Header("Required Object")]
        public PuzzleObject requiredObject;

        [Header("Size Check")]
        public float targetScale = 1f;
        public float scaleTolerance = 0.1f;

        [Header("Snap")]
        public Transform snapPoint;
        public float snapDistance = 1f;
        public float rotationTolerance = 10f;

        public bool IsSolved { get; private set; }

        private void Update()
        {
            if (IsSolved || requiredObject == null)
                return;

            float distance = Vector3.Distance(
                requiredObject.transform.position,
                snapPoint.position);

            if (distance > snapDistance)
                return;

            float scale =
                requiredObject.transform.localScale.x;

            float angleDifference =
                Quaternion.Angle(
                requiredObject.transform.rotation,
                snapPoint.rotation);

            if (angleDifference > rotationTolerance)
                return;

            bool correctSize =
                Mathf.Abs(scale - targetScale)
                <= scaleTolerance;

            if (!correctSize)
                return;

            SnapObject();
        }

        private void LateUpdate()
        {
            if (IsSolved)
            {
                requiredObject.transform.position = snapPoint.position;
                requiredObject.transform.rotation = snapPoint.rotation;
            }
        }

        private void SnapObject()
        {
            IsSolved = true;

            requiredObject.transform.SetParent(snapPoint);
            requiredObject.transform.localPosition = Vector3.zero;
            requiredObject.transform.localRotation = Quaternion.identity;

            Rigidbody rb = requiredObject.GetComponent<Rigidbody>();

            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.constraints = RigidbodyConstraints.FreezeAll;
                rb.isKinematic = true;
            }

            MoveableObject moveable =
                requiredObject.GetComponent<MoveableObject>();

            if (moveable != null)
            {
                moveable.canBeMoved = false;
                moveable.isBeingHeld = false;
                moveable.enabled = false;
            }

            ResizableObject resizeable =
                requiredObject.GetComponent<ResizableObject>();

            if (resizeable != null)
            {
                resizeable.enabled = false;
            }

            Outline outline =
                requiredObject.GetComponent<Outline>();

            if (outline != null)
            {
                outline.enabled = false;
            }
        }
    }
}