using System.Collections;
using UnityEngine;

public class LiftController : MonoBehaviour
{
    [Header("Trigger")]
    public string playerTag = "Player";

    [Header("Door")]
    public Transform door;
    public Vector3 closedRotation;
    public float doorSpeed = 90f;

    [Header("Lift Parts")]
    public Transform lift;
    public Transform[] objectsToMove; // doors, walls, roof, etc.
    public Vector3 moveDirection = Vector3.up;
    public float travelDistance = 5f;
    public float liftSpeed = 2f;

    private bool activated = false;
    private Quaternion doorStartRotation;

    private void Start()
    {
        if (door != null)
            doorStartRotation = door.localRotation;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (activated)
            return;

        if (other.CompareTag(playerTag))
        {
            activated = true;
            StartCoroutine(LiftSequence());
        }
    }

    private IEnumerator LiftSequence()
    {
        // Close door
        Quaternion targetRotation = Quaternion.Euler(closedRotation);

        while (Quaternion.Angle(door.localRotation, targetRotation) > 0.1f)
        {
            door.localRotation = Quaternion.RotateTowards(
                door.localRotation,
                targetRotation,
                doorSpeed * Time.deltaTime);

            yield return null;
        }

        door.localRotation = targetRotation;

        // Move lift
        Vector3[] startPositions = new Vector3[objectsToMove.Length];

        for (int i = 0; i < objectsToMove.Length; i++)
        {
            startPositions[i] = objectsToMove[i].position;
        }

        float moved = 0f;

        while (moved < travelDistance)
        {
            float step = liftSpeed * Time.deltaTime;

            lift.position += moveDirection.normalized * step;

            for (int i = 0; i < objectsToMove.Length; i++)
            {
                objectsToMove[i].position += moveDirection.normalized * step;
            }

            moved += step;

            yield return null;
        }
    }
}