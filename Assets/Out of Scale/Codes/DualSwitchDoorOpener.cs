using UnityEngine;

public class DualSwitchDoorOpener : MonoBehaviour
{
    [Header("Required Switches")]
    public TriggerPressEEnabler switch1;
    public TriggerPressEEnabler switch2;

    [Header("Doors")]
    public Transform leftDoor;
    public Transform rightDoor;

    [Header("Slide Direction")]
    public Vector3 leftDoorMove = Vector3.left;
    public Vector3 rightDoorMove = Vector3.right;

    [Header("Movement")]
    public float slideDistance = 3f;
    public float slideSpeed = 2f;

    private Vector3 leftClosedPos;
    private Vector3 rightClosedPos;
    private Vector3 leftOpenPos;
    private Vector3 rightOpenPos;

    private bool opening;

    private void Start()
    {
        leftClosedPos = leftDoor.position;
        rightClosedPos = rightDoor.position;

        leftOpenPos = leftClosedPos + leftDoorMove.normalized * slideDistance;
        rightOpenPos = rightClosedPos + rightDoorMove.normalized * slideDistance;
    }

    private void Update()
    {
        if (!opening &&
            switch1 != null &&
            switch2 != null &&
            switch1.Activated &&
            switch2.Activated)
        {
            opening = true;
        }

        if (opening)
        {
            leftDoor.position = Vector3.MoveTowards(
                leftDoor.position,
                leftOpenPos,
                slideSpeed * Time.deltaTime);

            rightDoor.position = Vector3.MoveTowards(
                rightDoor.position,
                rightOpenPos,
                slideSpeed * Time.deltaTime);
        }
    }
}