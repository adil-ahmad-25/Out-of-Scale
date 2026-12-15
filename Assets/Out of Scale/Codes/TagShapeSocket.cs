using UnityEngine;

namespace OutOfScale
{
    public class TagShapeSocket : MonoBehaviour, IRoomState
    {
        [Header("Required Tag")]
        public string requiredTag = "Puzzle";

        [Header("Size Check")]
        public float targetScale = 1f;
        public float scaleTolerance = 0.1f;

        [Header("Snap")]
        public Transform snapPoint;
        public float snapDistance = 1f;

        [Header("Snap Rotation")]
        public Vector3 snappedRotationEuler;

        public bool IsSolved { get; private set; }

        private GameObject snappedObject;

        // Room reset on Restart (RoomReset)
        public object SaveState() => (IsSolved, snappedObject);
        public void LoadState(object state) => (IsSolved, snappedObject) = ((bool, GameObject))state;
        public System.Collections.Generic.IEnumerable<Transform> Moves => System.Array.Empty<Transform>();

        private void Update()
        {
            if (IsSolved)
                return;

            GameObject[] taggedObjects =
                GameObject.FindGameObjectsWithTag(requiredTag);

            foreach (GameObject obj in taggedObjects)
            {
                float distance = Vector3.Distance(
                    obj.transform.position,
                    snapPoint.position);

                if (distance > snapDistance)
                    continue;

                float scale = obj.transform.localScale.x;

                bool correctSize =
                    Mathf.Abs(scale - targetScale)
                    <= scaleTolerance;

                if (!correctSize)
                    continue;

                snappedObject = obj;
                SnapObject();
                break;
            }
        }

        private void LateUpdate()
        {
            if (IsSolved && snappedObject != null)
            {
                snappedObject.transform.position =
                    snapPoint.position;

                snappedObject.transform.rotation =
                    snapPoint.rotation *
                    Quaternion.Euler(snappedRotationEuler);
            }
        }

        private void SnapObject()
        {
            IsSolved = true;

            UltraGlove glove = FindAnyObjectByType<UltraGlove>();

            if (glove != null &&
                glove.IsHolding &&
                glove.HeldCollider != null &&
                glove.HeldCollider.transform.IsChildOf(
                    snappedObject.transform))
            {
                glove.ForceRelease();
            }

            snappedObject.transform.SetParent(snapPoint);
            snappedObject.transform.localPosition = Vector3.zero;
            snappedObject.transform.localRotation =
                Quaternion.Euler(snappedRotationEuler);

            Rigidbody rb = snappedObject.GetComponent<Rigidbody>();

            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.isKinematic = true;
            }

            MoveableObject moveable =
                snappedObject.GetComponent<MoveableObject>();

            if (moveable != null)
            {
                moveable.canBeMoved = false;
                moveable.isBeingHeld = false;
                moveable.enabled = false;
            }

            ResizableObject resizeable =
                snappedObject.GetComponent<ResizableObject>();

            if (resizeable != null)
            {
                resizeable.enabled = false;
                resizeable.allowScaling = false;
            }

            Outline outline = snappedObject.GetComponent<Outline>();

            if (outline != null)
            {
                Color c = outline.OutlineColor;
                c.a = 0f;
                outline.OutlineColor = c;
                outline.enabled = false;
            }

            foreach (OutlineTarget outlineTarget in
                     snappedObject.GetComponentsInChildren<OutlineTarget>(true))
            {
                outlineTarget.enabled = false;
            }

            BoxCollider boxCollider =
                snappedObject.GetComponent<BoxCollider>();

            if (boxCollider != null)
            {
                boxCollider.enabled = false;
            }

            AutoRotate autoRotate =
                snappedObject.GetComponent<AutoRotate>();

            if (autoRotate != null)
            {
                autoRotate.enabled = true;
            }

            LightHideObject lightHideObject =
                snappedObject.GetComponent<LightHideObject>();

            if (lightHideObject != null)
            {
                lightHideObject.enabled = false;
            }

            LightRevealObject lightRevealObject =
                snappedObject.GetComponent<LightRevealObject>();

            if (lightRevealObject != null)
            {
                lightRevealObject.enabled = false;
            }
        }
    }
}