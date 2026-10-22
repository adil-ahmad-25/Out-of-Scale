using UnityEngine;

namespace OutOfScale
{
    [RequireComponent(typeof(Collider))]
    [RequireComponent(typeof(Rigidbody))]
    public class ResizableObject : MonoBehaviour
    {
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

        private void Start()
        {
            player = FindFirstObjectByType<FPSController>();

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

        private void UpdateMass()
        {
            rb.mass = originalMass * Mathf.Pow(scaleMultiplier, 2);
        }

        public void Grow()
        {
            Resize(scaleSpeed * Time.deltaTime);
        }

        public void Shrink()
        {
            Resize(-scaleSpeed * Time.deltaTime);
        }

        private void Resize(float delta)
        {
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

            float newMultiplier =
                currentMultiplier + scaleDelta;

            newMultiplier =
                Mathf.Clamp(newMultiplier, minScale, maxScale);

            transform.localScale =
                originalScale * newMultiplier;

            Physics.SyncTransforms();

            PushOutOfWalls();

            scaleMultiplier = newMultiplier;

            UpdateMass();
            SnapToGround();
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

                rb.MovePosition(rb.position + totalPush);

                Physics.SyncTransforms();
            }
        }

        private void SnapToGround()
        {
            if (objectCollider == null)
                return;

            RaycastHit hit;

            Vector3 rayStart =
                transform.position + Vector3.up * 100f;

            if (Physics.Raycast(
                rayStart,
                Vector3.down,
                out hit,
                200f,
                groundLayer))
            {
                float halfHeight =
                    objectCollider.bounds.extents.y;

                Vector3 targetPosition =
                    new Vector3(
                        rb.position.x,
                        hit.point.y + halfHeight,
                        rb.position.z
                    );

                rb.MovePosition(targetPosition);
            }
        }
    }
}