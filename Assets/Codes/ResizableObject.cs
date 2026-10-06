using UnityEngine;

[RequireComponent(typeof(Collider))]
[RequireComponent(typeof(Rigidbody))]
public class ResizableObject : MonoBehaviour
{
    [Header("Scaling")]
    public float minMultiplier = 0.5f;
    public float maxMultiplier = 5f;
    public float scaleSpeed = 2f;

    [Header("Ground")]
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

        objectCollider = GetComponent<Collider>();
        rb = GetComponent<Rigidbody>();
        moveableObject = GetComponent<MoveableObject>();

        originalMass = rb.mass;
    }

    private void UpdateMass()
    {
        rb.mass = originalMass * Mathf.Pow(scaleMultiplier, 2);
    }

    public void Grow()
    {
        if (moveableObject != null && moveableObject.isBeingHeld)
            return;

        if (player != null &&
            player.objectUnderPlayer == moveableObject)
            return;

        scaleMultiplier += scaleSpeed * Time.deltaTime;
        scaleMultiplier = Mathf.Clamp(
            scaleMultiplier,
            minMultiplier,
            maxMultiplier
        );

        transform.localScale = originalScale * scaleMultiplier;

        SnapToGround();
    }

    public void Shrink()
    {
        if (moveableObject != null && moveableObject.isBeingHeld)
            return;

        if (player != null &&
            player.objectUnderPlayer == moveableObject)
            return;

        scaleMultiplier -= scaleSpeed * Time.deltaTime;
        scaleMultiplier = Mathf.Clamp(
            scaleMultiplier,
            minMultiplier,
            maxMultiplier
        );

        transform.localScale = originalScale * scaleMultiplier;

        SnapToGround();
    }

    private void SnapToGround()
    {
        RaycastHit hit;

        Vector3 rayStart = transform.position + Vector3.up * 100f;

        if (Physics.Raycast(rayStart, Vector3.down, out hit, 200f, groundLayer))
        {
            float halfHeight = objectCollider.bounds.extents.y;

            Vector3 targetPosition = new Vector3(
                rb.position.x,
                hit.point.y + halfHeight,
                rb.position.z
            );

            rb.MovePosition(targetPosition);
        }
    }
}