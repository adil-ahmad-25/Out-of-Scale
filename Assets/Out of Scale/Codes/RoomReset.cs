using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OutOfScale
{
    // A puzzle script with progress of its own (a door that is open, a socket that is filled...) that Restart puts back.
    public interface IRoomState
    {
        // A plain value (tuple) holding the script's progress. Compared with Equals to see whether it changed.
        object SaveState();
        void LoadState(object state);
        // Objects this script moves, saved together with it: its door
        IEnumerable<Transform> Moves { get; }
    }

    // Puts a room back the way it was when the player first came in. Used by CheckpointManager.
    // Checkpoints stand in the doorways, so a "room" is the time between crossing one checkpoint and the next:
    // the first crossing photographs every puzzle object, and whatever changes before the next crossing belongs to that
    // room. Reset restores only those objects, so rooms solved earlier stay solved. The player's gun and glove, the
    // podiums and the tutorial pop-ups are never touched.
    public class RoomReset
    {
        class Item
        {
            public Transform transform;         // a loose object...
            public Rigidbody body;
            public MoveableObject moveable;
            public RigidbodyConstraints constraints;
            public Behaviour[] behaviours;      // sockets switch these off when an object snaps in
            public Collider[] colliders;
            public IRoomState script;           // ...or a puzzle script
            public Transform[] moves;

            public bool Gone => script != null ? script as Object == null : transform == null;
        }

        struct Pose3
        {
            public Transform parent; public Vector3 position, scale; public Quaternion rotation;

            public Pose3(Transform t)
            {
                parent = t.parent; position = t.localPosition; rotation = t.localRotation; scale = t.localScale;
            }

            public void Apply(Transform t)
            {
                if (t.parent != parent) t.SetParent(parent, false);
                t.localPosition = position; t.localRotation = rotation; t.localScale = scale;
            }
        }

        class Saved
        {
            public Pose3 pose; public Vector3 worldPosition; public Quaternion worldRotation;
            public bool kinematic, gravity; public float mass;
            public bool[] behaviours, colliders;
            public object state; public Pose3[] moves;
        }

        class Room
        {
            public Saved[] start;
            public readonly HashSet<int> changed = new HashSet<int>();
        }

        private readonly List<Item> items = new List<Item>();
        private readonly Dictionary<Vector3, Room> rooms = new Dictionary<Vector3, Room>();
        private Room current;
        private Saved[] lastCrossing;

        // Call once the level's scripts have started: this is the first room, before any checkpoint
        public RoomReset()
        {
            foreach (Rigidbody body in Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (body.GetComponentInParent<FPSController>(true) != null) continue;
                items.Add(new Item
                {
                    transform = body.transform, body = body, moveable = body.GetComponent<MoveableObject>(),
                    constraints = body.constraints,
                    behaviours = body.GetComponents<Behaviour>().Concat(body.GetComponentsInChildren<OutlineTarget>(true)).Distinct().ToArray(),
                    colliders = body.GetComponents<Collider>(),
                });
            }

            foreach (MonoBehaviour script in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (script is IRoomState s)
                    items.Add(new Item { script = s, moves = s.Moves.Where(t => t != null).ToArray() });

            lastCrossing = Capture();
            current = new Room { start = lastCrossing };
        }

        public int ItemCount => items.Count;

        // The player walked into the checkpoint at this position
        public void Enter(Vector3 checkpoint)
        {
            Saved[] now = Capture();
            NoteChanges(now);
            lastCrossing = now;

            if (!rooms.TryGetValue(checkpoint, out Room room))
                rooms[checkpoint] = room = new Room { start = now };
            current = room;
        }

        // Puts back everything that changed in the current room. Returns how many objects and scripts that was.
        public int ResetCurrent()
        {
            NoteChanges(Capture());

            foreach (int i in current.changed)
                if (!items[i].Gone) Restore(items[i], current.start[i]);
            Physics.SyncTransforms();

            int count = current.changed.Count;
            current.changed.Clear();
            lastCrossing = Capture();
            return count;
        }

        void NoteChanges(Saved[] now)
        {
            for (int i = 0; i < items.Count; i++)
                if (Changed(items[i], lastCrossing[i], now[i])) current.changed.Add(i);
        }

        Saved[] Capture()
        {
            var all = new Saved[items.Count];
            for (int i = 0; i < all.Length; i++)
                if (!items[i].Gone) all[i] = Save(items[i]);
            return all;
        }

        static Saved Save(Item item)
        {
            if (item.script != null)
                return new Saved
                {
                    state = item.script.SaveState(),
                    moves = item.moves.Select(t => t != null ? new Pose3(t) : default).ToArray(),
                };

            // The glove switches gravity off while it carries something; carried into a room, it must still fall after a reset
            bool held = item.moveable != null && item.moveable.isBeingHeld;
            return new Saved
            {
                pose = new Pose3(item.transform),
                worldPosition = item.transform.position, worldRotation = item.transform.rotation,
                kinematic = item.body.isKinematic, gravity = held || item.body.useGravity, mass = item.body.mass,
                behaviours = item.behaviours.Select(b => b != null && b.enabled).ToArray(),
                colliders = item.colliders.Select(c => c != null && c.enabled).ToArray(),
            };
        }

        static bool Changed(Item item, Saved a, Saved b)
        {
            if (a == null || b == null) return false;
            if (item.script != null) return !Equals(a.state, b.state);
            // Small settling of the physics doesn't count
            return a.pose.parent != b.pose.parent || a.kinematic != b.kinematic
                   || (a.worldPosition - b.worldPosition).sqrMagnitude > 0.05f * 0.05f
                   || Quaternion.Angle(a.worldRotation, b.worldRotation) > 2f
                   || (a.pose.scale - b.pose.scale).sqrMagnitude > 0.01f * 0.01f;
        }

        static void Restore(Item item, Saved s)
        {
            if (s == null) return;

            if (item.script != null)
            {
                for (int i = 0; i < item.moves.Length; i++)
                    if (item.moves[i] != null) s.moves[i].Apply(item.moves[i]);
                item.script.LoadState(s.state);
                return;
            }

            Rigidbody body = item.body;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            s.pose.Apply(item.transform);
            body.position = item.transform.position;
            body.rotation = item.transform.rotation;
            body.mass = s.mass;
            body.useGravity = s.gravity;
            body.constraints = item.constraints;
            body.isKinematic = s.kinematic;

            for (int i = 0; i < item.behaviours.Length; i++)
                if (item.behaviours[i] != null) item.behaviours[i].enabled = s.behaviours[i];
            for (int i = 0; i < item.colliders.Length; i++)
                if (item.colliders[i] != null) item.colliders[i].enabled = s.colliders[i];
        }
    }
}
