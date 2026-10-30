using UnityEngine;

public class PortalTeleporter : MonoBehaviour
{
    public Transform player;
    public Transform receiver;

    private bool playerIsOverlapping = false;
    private Collider portalCollider;

    void Start()
    {
        portalCollider = GetComponent<Collider>();
    }

    void Update()
    {
        if (playerIsOverlapping)
        {
            Vector3 portalToPlayer =
                player.position - transform.position;

            float dotProduct =
                Vector3.Dot(transform.up, portalToPlayer);

            if (dotProduct < 0f)
            {
                float rotationDiff =
                    -Quaternion.Angle(
                        transform.rotation,
                        receiver.rotation
                    );

                rotationDiff += 180f;

                var fps = player.GetComponent<OutOfScale.FPSController>();
                if (fps != null)
                    fps.Turn(rotationDiff);
                else
                    player.Rotate(Vector3.up, rotationDiff);

                Vector3 positionOffset =
                    Quaternion.Euler(0f, rotationDiff, 0f)
                    * portalToPlayer;

                player.position =
                    receiver.position + positionOffset;

                playerIsOverlapping = false;
            }
        }
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            playerIsOverlapping = true;
        }
    }

    void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            playerIsOverlapping = false;
        }
    }
}