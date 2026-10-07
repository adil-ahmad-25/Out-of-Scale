using System.Collections.Generic;
using UnityEngine;

// Opens when enough of its pressure plates are pressed. Drag any objects into Plates: each one
// becomes a PressurePlate when the game starts (add the component yourself to tune its radius etc.).
// Plates Needed = how many must be pressed at the same time (0 = all of them).
public class Door : MonoBehaviour
{
    [Tooltip("The objects that act as plates for this door. Anything works; it gets a PressurePlate if it has none.")]
    public GameObject[] plates = new GameObject[0];
    [Tooltip("How many of the plates above must be pressed at once. 0 = all of them.")]
    [Min(0)] public int platesNeeded = 0;

    [Header("Movement")]
    [Tooltip("Where the door moves when open, relative to where it starts (world space).")]
    public Vector3 openOffset = new Vector3(0f, 3f, 0f);
    public float speed = 2f;
    [Tooltip("Stay open once opened, even if the plates are released.")]
    public bool stayOpen = false;

    public bool IsOpen { get; private set; }
    public int PressedCount { get; private set; }
    public int NeededCount { get; private set; }

    private Vector3 closedPosition;
    private readonly List<PressurePlate> sensors = new List<PressurePlate>();

    void Start()
    {
        closedPosition = transform.position;
        foreach (var plate in plates)
        {
            if (plate == null)
                continue;
            var sensor = plate.GetComponent<PressurePlate>();
            if (sensor == null)
                sensor = plate.AddComponent<PressurePlate>();
            sensors.Add(sensor);
        }
        if (gameObject.isStatic)
            Debug.LogWarning($"{name}: door is marked Static, so it won't visibly move. Untick Static.", this);
    }

    void Update()
    {
        int listed = 0, pressed = 0;
        foreach (var sensor in sensors)
        {
            if (sensor == null)
                continue;
            listed++;
            if (sensor.IsPressed)
                pressed++;
        }

        PressedCount = pressed;
        NeededCount = platesNeeded <= 0 ? listed : Mathf.Min(platesNeeded, listed);
        bool open = NeededCount > 0 && pressed >= NeededCount;
        IsOpen = open || (stayOpen && IsOpen);

        Vector3 goal = IsOpen ? closedPosition + openOffset : closedPosition;
        transform.position = Vector3.MoveTowards(transform.position, goal, speed * Time.deltaTime);
    }

    void OnDrawGizmosSelected()
    {
        // Lines to each plate (green = pressed) and an outline where the door ends up when open
        foreach (var plate in plates)
        {
            if (plate == null)
                continue;
            var sensor = plate.GetComponent<PressurePlate>();
            Gizmos.color = Application.isPlaying && sensor != null && sensor.IsPressed ? Color.green : Color.yellow;
            Gizmos.DrawLine(transform.position, plate.transform.position);
        }

        var rend = GetComponentInChildren<Renderer>();
        if (rend != null)
        {
            Vector3 start = Application.isPlaying ? closedPosition : transform.position;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(rend.bounds.center - transform.position + start + openOffset, rend.bounds.size);
        }
    }
}
