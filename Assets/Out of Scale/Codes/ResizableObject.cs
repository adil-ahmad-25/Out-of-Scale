using UnityEngine;

namespace OutOfScale
{
    [RequireComponent(typeof(Collider))]
    [RequireComponent(typeof(Rigidbody))]
    public class ResizableObject : MonoBehaviour, IRoomState
    {
        public bool allowScaling = true;
        [Header("Scaling")]
        public float minScale = 0.5f;
        public float maxScale = 5f;
        public float scaleSpeed = 2f;

        [Header("Ground")]
        [Tooltip("Must not include this object's own layer, or it snaps onto its own top.")]
        public LayerMask groundLayer;

        private Vector3 originalScale;
        private float scaleMultiplier = 1f;

        private Collider objectCollider;
        private Rigidbody rb;
        private MoveableObject moveableObject;

        private float originalMass;

        private FPSController player;

        public bool ScaleLimitReached { get; private set; }
        public float ScaleMultiplier => scaleMultiplier;

        private bool pulseRunning;


        private void OnValidate()
        {
            groundLayer = LayerMask.GetMask("Ground", "Object");
        }

        private void Start()
        {
            player = FindAnyObjectByType<FPSController>();

            originalScale = transform.localScale;

            rb = GetComponent<Rigidbody>();
            moveableObject = GetComponent<MoveableObject>();

            // Use specified collider if assigned
            if (moveableObject != null &&
                moveableObject.sizeCollider != null)
            {
                objectCollider = moveableObject.sizeCollider;
            }
            else
            {
                objectCollider = GetComponentInChildren<Collider>();
            }

            originalMass = rb.mass;
        }
        
        // Room reset on Restart (RoomReset)
        public object SaveState() => (allowScaling, scaleMultiplier);
        public void LoadState(object state)
        {
            (allowScaling, scaleMultiplier) = ((bool, float))state;
            StopAllCoroutines(); // a size pulse in progress would put its own scale back
            pulseRunning = false;
            ScaleLimitReached = false;
        }
        public System.Collections.Generic.IEnumerable<Transform> Moves => System.Array.Empty<Transform>();

        private void UpdateMass()
        {
            rb.mass = originalMass * Mathf.Pow(scaleMultiplier, 2);
        }

        public void Grow()
        {
            if (!allowScaling)
                return;

            Resize(scaleSpeed * Time.deltaTime);
        }

        public void Shrink()
        {
            if (!allowScaling)
                return;

            Resize(-scaleSpeed * Time.deltaTime);
        }

        private void Resize(float delta)
        {
            if (!allowScaling)
                return;

            EnablePhysicsOnInteract activator =
                GetComponent<EnablePhysicsOnInteract>();

            activator?.ActivatePhysics();

            bool groundedBeforeResize = IsGrounded();
            float oldBottomY = 0f;

            if (groundedBeforeResize)
            {
                oldBottomY = objectCollider.bounds.min.y;
            }

            if (moveableObject != null && moveableObject.isBeingHeld)
                return;

            if (player != null &&
                player.objectUnderPlayer == moveableObject)
                return;

            float currentMultiplier =
                transform.localScale.x / originalScale.x;

            float originalSize = originalScale.x;

            if (Mathf.Approximately(originalSize, 0f))
                return;

            float scaleDelta = delta / originalSize;

            float unclampedMultiplier = currentMultiplier + scaleDelta;

            ScaleLimitReached =
                unclampedMultiplier < minScale ||
                unclampedMultiplier > maxScale;

            float newMultiplier =
                Mathf.Clamp(
                    unclampedMultiplier,
                    minScale,
                    maxScale);

            transform.localScale =
                originalScale * newMultiplier;

            Physics.SyncTransforms();

            // Keep object sitting on floor only if it was already grounded
            if (groundedBeforeResize)
            {
                float newBottomY = objectCollider.bounds.min.y;
                float yCorrection = oldBottomY - newBottomY;

                rb.MovePosition(
                    rb.position + Vector3.up * yCorrection);

                Physics.SyncTransforms();
            }

            PushOutOfWalls();

            scaleMultiplier = newMultiplier;

            UpdateMass();


            Debug.Log("After PushOutOfWalls Y = " + rb.position.y);
        }

        private void PushOutOfWalls()
        {
            if (objectCollider == null)
                return;

            for (int i = 0; i < 5; i++)
            {
                Collider[] overlaps = Physics.OverlapBox(
                    objectCollider.bounds.center,
                    objectCollider.bounds.extents,
                    transform.rotation,
                    ~0,
                    QueryTriggerInteraction.Ignore);

                Vector3 totalPush = Vector3.zero;
                bool foundOverlap = false;

                foreach (Collider other in overlaps)
                {
                    if (other == objectCollider)
                        continue;

                    if (other.transform.IsChildOf(transform))
                        continue;

                    // Ignore ground layer
                    if (((1 << other.gameObject.layer) & groundLayer) != 0)
                        continue;

                    Vector3 direction;
                    float distance;

                    if (Physics.ComputePenetration(
                        objectCollider,
                        objectCollider.transform.position,
                        objectCollider.transform.rotation,
                        other,
                        other.transform.position,
                        other.transform.rotation,
                        out direction,
                        out distance))
                    {
                        totalPush += direction * (distance + 0.02f);
                        foundOverlap = true;
                    }
                }

                if (!foundOverlap)
                    break;

                totalPush.y = 0f;

                rb.MovePosition(rb.position + totalPush);

                Physics.SyncTransforms();
            }
        }

        private void SnapToGround()
        {
            if (objectCollider == null)
                return;

            RaycastHit hit;

            Vector3 rayStart = objectCollider.bounds.center + Vector3.up * 100f;

            if (Physics.Raycast(
                rayStart,
                Vector3.down,
                out hit,
                200f,
                groundLayer,
                QueryTriggerInteraction.Ignore))
            {
                float bottomOffset =
                    objectCollider.bounds.center.y -
                    objectCollider.bounds.min.y;

                Vector3 targetPosition = rb.position;

                targetPosition.y =
                    hit.point.y + bottomOffset;

                rb.MovePosition(targetPosition);
            }
        }

        private bool IsGrounded()
        {
            if (objectCollider == null)
                return false;

            return Physics.Raycast(
                objectCollider.bounds.min + Vector3.up * 0.05f,
                Vector3.down,
                0.1f,
                groundLayer,
                QueryTriggerInteraction.Ignore);
        }

        public void Pulse()
        {
            if (!gameObject.activeInHierarchy || pulseRunning)
                return;

            StartCoroutine(PulseRoutine());
        }

        private System.Collections.IEnumerator PulseRoutine()
        {
            pulseRunning = true;

            Vector3 startScale = transform.localScale;
            Vector3 pulseScale = startScale * 1.03f;

            float timer = 0f;

            while (timer < 0.05f)
            {
                timer += Time.deltaTime;

                transform.localScale =
                    Vector3.Lerp(
                        startScale,
                        pulseScale,
                        timer / 0.05f);

                yield return null;
            }

            timer = 0f;

            while (timer < 0.05f)
            {
                timer += Time.deltaTime;

                transform.localScale =
                    Vector3.Lerp(
                        pulseScale,
                        startScale,
                        timer / 0.05f);

                yield return null;
            }

            transform.localScale = startScale;

            pulseRunning = false;
        }
    }
}