using UnityEngine;

public class HeadBob : MonoBehaviour
{
    [SerializeField] private Rigidbody playerRigidbody;

    [SerializeField] private float bobSpeed = 10f;
    [SerializeField] private float bobAmount = 0.05f;

    private Vector3 startLocalPos;
    private float timer;

    private void Start()
    {
        startLocalPos = transform.localPosition;
    }

    private void Update()
    {
        bool isMoving = playerRigidbody != null &&
                        playerRigidbody.linearVelocity.magnitude > 0.1f;

        if (isMoving)
        {
            timer += Time.deltaTime * bobSpeed;

            Vector3 pos = startLocalPos;
            pos.y += Mathf.Sin(timer) * bobAmount;

            transform.localPosition = pos;
        }
        else
        {
            timer = 0f;

            transform.localPosition = Vector3.Lerp(
                transform.localPosition,
                startLocalPos,
                Time.deltaTime * 10f);
        }
    }
}