using System;
using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    // Numbered list of rooms for the Room Light Manager. Built in the editor by
    // Tools/Out of Scale/Lighting/Room Lights/Build Room List (RoomLightRegistryBuilder),
    // from the "Room Probe N" reflection probe boxes. Manual overrides live in the
    // override lists below and are re-applied on every rebuild.
    [DisallowMultipleComponent]
    public class RoomRegistry : MonoBehaviour
    {
        [Serializable]
        public class Room
        {
            public int index;                    // the room's number in the list
            public string name;                  // e.g. "Room 12 (Room Probe 29)"
            public string sourceProbe;           // name of the reflection probe the room came from ("" for manual rooms)
            public Bounds bounds;                // world-space, axis-aligned; the combined AABB of volumes (gizmos, ranking)
            public List<Bounds> volumes = new List<Bounds>();         // world-space boxes whose union is the room (L-shapes, merged spaces); empty = use bounds
            public List<GameObject> lamps = new List<GameObject>();   // lamp roots in this room
            public List<int> neighbours = new List<int>();            // indices of connected rooms
            public List<Vector3> openings = new List<Vector3>();      // per neighbours[i]: the doorway / stair point linking them (editor gizmos)
            public int layerColour;              // 0..colourCount-1, no two neighbours share one
            public int routeOrder = -1;          // steps from the spawn room along the neighbour graph (0 = spawn room); -1 = not computed
            public bool routeFromNearest;        // true if no opening reaches it, so it took the nearest reached room's order
            public bool lampsFromFallback;       // true if any lamp was assigned to the nearest volume, not by containment
            [TextArea(1, 6)] public string fitInfo;   // editor: how the volumes were fitted to the walls (faces, merge/split/auto, suspect flags)

            public bool Contains(Vector3 p)
            {
                if (volumes == null || volumes.Count == 0) return bounds.Contains(p);
                for (int i = 0; i < volumes.Count; i++) if (volumes[i].Contains(p)) return true;
                return false;
            }

            // Sum of the volumes (they do not overlap after fitting), or the bounds volume.
            public float TotalVolume()
            {
                if (volumes == null || volumes.Count == 0) { Vector3 s = bounds.size; return s.x * s.y * s.z; }
                float v = 0f;
                for (int i = 0; i < volumes.Count; i++) { Vector3 s = volumes[i].size; v += s.x * s.y * s.z; }
                return v;
            }
        }

        [Serializable]
        public class LampOverride
        {
            public GameObject lamp;
            public string roomProbe;             // sourceProbe of the room it must go to ("" = exclude from all rooms)
        }

        [Serializable]
        public class LinkOverride
        {
            public string probeA, probeB;
            public bool connected = true;        // false = force these two rooms NOT to be neighbours
        }

        [Serializable]
        public class ManualRoom
        {
            public string name;
            public Bounds bounds;                // for areas no probe covers (stairs, corridors)
        }

        public List<Room> rooms = new List<Room>();

        [Header("Manual overrides (kept across rebuilds)")]
        public List<LampOverride> lampOverrides = new List<LampOverride>();
        public List<LinkOverride> linkOverrides = new List<LinkOverride>();
        public List<ManualRoom> manualRooms = new List<ManualRoom>();

        [Serializable]
        public class RouteOverride
        {
            public string roomName;              // Room.name, e.g. "Room 12 (Room Probe 29)"
            public int routeOrder;               // forced order for that room
        }

        [Tooltip("Forced route numbers, re-applied every time the route order is computed.")]
        public List<RouteOverride> routeOverrides = new List<RouteOverride>();

        [Header("Route")]
        [Tooltip("Where the route starts (the player's spawn), in world space.")]
        public Vector3 routeStart;
        public bool hasRoute;

        [Header("Build info")]
        public int colourCount;
        public string lastBuild;

        // Numbers every room by steps from the spawn room through openings (breadth-first, so branches at the
        // same distance share a number). Rooms no opening reaches take the order of the nearest reached room.
        // Returns the spawn room index, or -1 if the spawn is in no room.
        public int ComputeRouteOrder(Vector3 spawn)
        {
            int n = rooms.Count;
            int start = FindRoom(spawn);
            if (start < 0)
            {
                float best = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    if (rooms[i] == null) continue;
                    float d = (rooms[i].bounds.ClosestPoint(spawn) - spawn).sqrMagnitude;
                    if (d < best) { best = d; start = i; }
                }
            }
            if (start < 0) return -1;

            var posOf = new Dictionary<int, int>();
            for (int i = 0; i < n; i++) if (rooms[i] != null && !posOf.ContainsKey(rooms[i].index)) posOf.Add(rooms[i].index, i);
            var links = new List<int>[n];
            for (int i = 0; i < n; i++) links[i] = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (rooms[i] == null || rooms[i].neighbours == null) continue;
                foreach (int idx in rooms[i].neighbours)
                    if (posOf.TryGetValue(idx, out int p) && p != i) { if (!links[i].Contains(p)) links[i].Add(p); if (!links[p].Contains(i)) links[p].Add(i); }
            }

            for (int i = 0; i < n; i++) if (rooms[i] != null) { rooms[i].routeOrder = -1; rooms[i].routeFromNearest = false; }
            var queue = new Queue<int>();
            rooms[start].routeOrder = 0;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int r = queue.Dequeue();
                foreach (int m in links[r])
                {
                    if (rooms[m] == null || rooms[m].routeOrder >= 0) continue;
                    rooms[m].routeOrder = rooms[r].routeOrder + 1;
                    queue.Enqueue(m);
                }
            }

            for (int i = 0; i < n; i++)
            {
                if (rooms[i] == null || rooms[i].routeOrder >= 0 || rooms[i].routeFromNearest) continue;
                int best = -1; float bestD = float.MaxValue;
                for (int j = 0; j < n; j++)
                {
                    if (j == i || rooms[j] == null || rooms[j].routeOrder < 0 || rooms[j].routeFromNearest) continue;
                    float d = (rooms[j].bounds.ClosestPoint(rooms[i].bounds.center) - rooms[i].bounds.center).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = j; }
                }
                if (best >= 0) { rooms[i].routeOrder = rooms[best].routeOrder; rooms[i].routeFromNearest = true; }
            }

            if (routeOverrides != null)
                foreach (var o in routeOverrides)
                    for (int i = 0; i < n; i++)
                        if (o != null && rooms[i] != null && rooms[i].name == o.roomName) rooms[i].routeOrder = o.routeOrder;

            routeStart = spawn;
            hasRoute = true;
            return start;
        }

        // Index of the room containing p (tested against its volumes), or -1. Smallest total volume wins (nested rooms).
        public int FindRoom(Vector3 p)
        {
            int best = -1;
            float bestVol = float.MaxValue;
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                if (r == null || !r.bounds.Contains(p) || !r.Contains(p)) continue;
                float v = r.TotalVolume();
                if (v < bestVol) { bestVol = v; best = i; }
            }
            return best;
        }
    }
}
