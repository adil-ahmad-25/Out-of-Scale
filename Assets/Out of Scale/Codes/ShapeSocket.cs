using UnityEngine;


namespace OutOfScale
{
    public class ShapeSocket : MonoBehaviour, IRoomState
    {
        [Header("Required Object")]
        public PuzzleObject requiredObject;

        [Header("Size Check")]
        public float targetScale = 1f;
        public float scaleTolerance = 0.1f;

        [Header("Snap")]
        public Transform snapPoint;
        public float snapDistance = 1f;

        [Header("Snap Rotation")]
        public Vector3 snappedRotationEuler;

        [Header("Sound id (AudioManager library)")]
        [SoundId] public string snapSound = "socket_snap";
        [Tooltip("Ratchet as the object comes close to its socket, before it snaps in. Empty = none.")]
        [SoundId] public string alignSound = "socket_ratchet";
        [Tooltip("The ratchet plays inside Snap Distance x this.")]
        [Min(1f)] public float alignRange = 2.5f;
        private bool alignPlayed;

        public bool IsSolved { get; private set; }

        // Room reset on Restart (RoomReset)
        public object SaveState() => (IsSolved, alignPlayed);
        public void LoadState(object state) => (IsSolved, alignPlayed) = ((bool, bool))state;
        public System.Collections.Generic.IEnumerable<Transform> Moves => System.Array.Empty<Transform>();

        private void Update()
        {
            if (IsSolved || requiredObject == null)
                return;


            float distance = Vector3.Distance(
                requiredObject.transform.position,
                snapPoint.position);


            // Ratchet once per approach; re-arms when the object is taken well away again
            if (!alignPlayed && distance <= snapDistance * alignRange && !string.IsNullOrEmpty(alignSound))
            {
                alignPlayed = true;
                AudioManager.PlayAt(alignSound, snapPoint.position);
            }
            else if (alignPlayed && distance > snapDistance * alignRange * 1.3f)
                alignPlayed = false;

            if (distance > snapDistance)
                return;


            float scale =
                requiredObject.transform.localScale.x;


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
                requiredObject.transform.rotation =
                    snapPoint.rotation *
                    Quaternion.Euler(snappedRotationEuler);
            }
        }

        private void SnapObject()
        {
            IsSolved = true;
            float snapPitch = 1f;

            UltraGlove glove = FindAnyObjectByType<UltraGlove>();

            if (glove != null &&
                glove.IsHolding &&
                glove.HeldCollider != null &&
                glove.HeldCollider.transform.IsChildOf(requiredObject.transform))
            {
                glove.ForceRelease();
            }

            requiredObject.transform.SetParent(snapPoint);
            requiredObject.transform.localPosition = Vector3.zero;
            requiredObject.transform.localRotation =
                Quaternion.Euler(snappedRotationEuler);

            Rigidbody rb = requiredObject.GetComponent<Rigidbody>();

            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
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
                // Read the size before the component is switched off
                snapPitch = SoundSize.Pitch(resizeable);
                resizeable.enabled = false;
                resizeable.allowScaling = false;
            }

            if (!string.IsNullOrEmpty(snapSound))
                AudioManager.PlayAt(snapSound, snapPoint.position, 1f, snapPitch);

            Outline outline = requiredObject.GetComponent<Outline>();

            if (outline != null)
            {
                Color c = outline.OutlineColor;
                c.a = 0f;
                outline.OutlineColor = c;
                outline.enabled = false;
            }

            foreach (OutlineTarget outlineTarget in requiredObject.GetComponentsInChildren<OutlineTarget>(true))
            {
                outlineTarget.enabled = false;
            }

            BoxCollider boxCollider = requiredObject.GetComponent<BoxCollider>();

            if (boxCollider != null)
            {
                boxCollider.enabled = false;
            }

            AutoRotate autoRotate = requiredObject.GetComponent<AutoRotate>();

            if(autoRotate != null)
            {
                autoRotate.enabled = true;
            }

            LightHideObject lightHideObject = requiredObject.GetComponent<LightHideObject>();

            if(lightHideObject != null)
            {
                lightHideObject.enabled = false;
            }

            LightRevealObject lightRevealObject = requiredObject.GetComponent<LightRevealObject>();
            if (lightRevealObject != null)
            {
                lightRevealObject .enabled = false;
            }
        }
    }
}