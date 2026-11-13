using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale.SceneMerge
{
    /// <summary>
    /// One thing in a scene as the room planner sees it: a prefab instance as a whole, or a plain object with its own
    /// mesh or collider. Bounds are in world space.
    /// </summary>
    internal sealed class PlanUnit
    {
        public GameObject Go;
        public string Name;
        public string Kind;
        public bool IsPrefab;
        public bool HasRenderer;
        public bool HasSolid;
        public bool Gameplay;
        public bool HasLight;
        public Bounds Render;
        public Bounds Solid;
        public readonly HashSet<string> Materials = new HashSet<string>();
        public Vector3 Pivot;
        public Vector3 LocalScale;
        public Quaternion Rotation;

        long id;
        bool hasId;

        /// <summary>The object's ID in its scene file. Looked up on first use, because it is slow and most units never need it.</summary>
        public long Id
        {
            get
            {
                if (!hasId)
                {
                    id = SceneMergeAutoFix.IdOf(Go);
                    hasId = true;
                }
                return id;
            }
        }

        /// <summary>What it looks like, or else what it collides with, or else just its pivot.</summary>
        public Bounds Bounds { get { return HasRenderer ? Render : HasSolid ? Solid : new Bounds(Pivot, Vector3.zero); } }

        /// <summary>The box a wall is judged by: its collider if it has one.</summary>
        public Bounds WallBounds { get { return HasSolid ? Solid : Bounds; } }

        public bool CeilingLike
        {
            get
            {
                if (Name.IndexOf("Ceiling", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                MeshFilter filter = Go.GetComponentInChildren<MeshFilter>();
                return filter != null && filter.sharedMesh != null && filter.sharedMesh.name.IndexOf("Ceiling", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        public static PlanUnit Of(GameObject go, bool wholeSubtree)
        {
            var u = new PlanUnit
            {
                Go = go,
                Name = go.name,
                Kind = SceneMergeAutoFix.KindOf(go),
                Pivot = go.transform.position,
                Rotation = go.transform.rotation,
                LocalScale = go.transform.localScale,
            };

            Renderer[] renderers = wholeSubtree ? go.GetComponentsInChildren<Renderer>() : go.GetComponents<Renderer>();
            foreach (Renderer r in renderers)
            {
                if (r is ParticleSystemRenderer || !r.enabled) continue;
                Bounds b = Box.FromRenderer(r).World;
                if (u.HasRenderer) u.Render.Encapsulate(b);
                else
                {
                    u.Render = b;
                    u.HasRenderer = true;
                }
                foreach (Material m in r.sharedMaterials)
                    if (m != null) u.Materials.Add(m.name);
            }

            Collider[] colliders = wholeSubtree ? go.GetComponentsInChildren<Collider>() : go.GetComponents<Collider>();
            foreach (Collider c in colliders)
            {
                if (!c.enabled || c.isTrigger) continue;
                Bounds b = Box.FromCollider(c).World;
                if (u.HasSolid) u.Solid.Encapsulate(b);
                else
                {
                    u.Solid = b;
                    u.HasSolid = true;
                }
            }

            MonoBehaviour[] scripts = wholeSubtree ? go.GetComponentsInChildren<MonoBehaviour>() : go.GetComponents<MonoBehaviour>();
            foreach (MonoBehaviour s in scripts)
                if (s != null && SceneMergeAutoFix.IsGameplayScript(s)) u.Gameplay = true;

            u.HasLight = (wholeSubtree ? go.GetComponentInChildren<Light>() : go.GetComponent<Light>()) != null;
            return u;
        }
    }

    internal sealed class FloorSlab
    {
        public Bounds B;
        public PlanUnit Unit;
        public Renderer Renderer;
        public HashSet<string> Materials = new HashSet<string>();
    }

    /// <summary>A solid collider that could be part of a wall: thin and long, standing upright.</summary>
    internal sealed class WallCollider
    {
        public Bounds World;
        public Vector3 Center;
        public Vector3 AxisA, AxisB;
        public float HalfA, HalfB;
        public float Bottom, Top;
        public bool AxisAligned;
    }

    /// <summary>The open cells of one floor level, kept so rooms can be cut differently later.</summary>
    internal sealed class LevelGrid
    {
        public float Y, MinX, MinZ;
        public int Nx, Nz;
        public bool[,] Open;
    }

    internal sealed class RoomDoor
    {
        /// <summary>Which edge of the room it is on: 0 is the low x side, 1 high x, 2 low z, 3 high z.</summary>
        public int Side;
        public Bounds Bounds;
        public string Name;
        public Vector3 Center { get { return Bounds.center; } }
    }

    /// <summary>A rectangle of open floor, with the edges at the centre of the walls around it.</summary>
    internal sealed class RoomRect
    {
        public int Index;
        public int Level, Gi0, Gi1, Gj0, Gj1;
        public float Floor;
        public float X0, X1, Z0, Z1;
        public readonly List<RoomDoor> Doors = new List<RoomDoor>();

        public float Width { get { return X1 - X0; } }
        public float Depth { get { return Z1 - Z0; } }
        public float Area { get { return Width * Depth; } }
        public Vector2 Middle { get { return new Vector2((X0 + X1) / 2, (Z0 + Z1) / 2); } }

        public bool Contains(float x, float z, float margin)
        {
            return x >= X0 - margin && x <= X1 + margin && z >= Z0 - margin && z <= Z1 + margin;
        }

        public float Line(int side)
        {
            return side == 0 ? X0 : side == 1 ? X1 : side == 2 ? Z0 : Z1;
        }

        public override string ToString()
        {
            return "x " + X0.ToString("0.0") + ".." + X1.ToString("0.0") + " z " + Z0.ToString("0.0") + ".." + Z1.ToString("0.0") + " floor " + Floor.ToString("0.00");
        }
    }

    /// <summary>Everything the planner needs to know about one scene: its objects, floors, walls, doors and rooms.</summary>
    internal sealed class SceneScan
    {
        public const float Cell = 0.25f;
        const float LevelTolerance = 0.35f;
        const float SliceHeight = 1.5f;
        const float MinimumArea = 4f;
        const float MinimumSide = 1.2f;
        const int MaximumGrid = 1600;

        public readonly List<PlanUnit> Units = new List<PlanUnit>();
        public readonly List<FloorSlab> Floors = new List<FloorSlab>();
        public readonly List<WallCollider> Walls = new List<WallCollider>();
        public readonly List<Bounds> DoorBounds = new List<Bounds>();
        public readonly List<string> DoorNames = new List<string>();
        public readonly List<RoomRect> Rooms = new List<RoomRect>();
        public readonly List<LevelGrid> Levels = new List<LevelGrid>();
        public readonly HashSet<string> PrefabKinds = new HashSet<string>();

        public static SceneScan Of(Scene scene)
        {
            var scan = new SceneScan();
            foreach (GameObject root in scene.GetRootGameObjects()) scan.Walk(root.transform, null, false);
            scan.FindRooms();
            return scan;
        }

        static bool IsActor(GameObject go)
        {
            return go.CompareTag("Player") || go.CompareTag("MainCamera") || go.GetComponent<Canvas>() != null;
        }

        /// <summary>Doors, gates and hatches, wherever they sit in the hierarchy.</summary>
        static bool NamedLikeDoor(GameObject go)
        {
            return DoorName.IsDoor(go.name);
        }

        static bool NamedLikeCeiling(GameObject go)
        {
            for (Transform t = go.transform; t != null; t = t.parent)
                if (t.name.IndexOf("Ceiling", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            MeshFilter filter = go.GetComponent<MeshFilter>();
            return filter != null && filter.sharedMesh != null && filter.sharedMesh.name.IndexOf("Ceiling", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void Walk(Transform t, PlanUnit prefabOwner, bool inDoor)
        {
            GameObject go = t.gameObject;
            if (!go.activeSelf || IsActor(go)) return;

            PlanUnit unit = prefabOwner;
            if (prefabOwner == null)
            {
                bool prefab = IsOutermostPrefabRoot(go);
                bool own = go.GetComponent<Renderer>() != null || go.GetComponent<Collider>() != null;
                if (prefab || own)
                {
                    unit = PlanUnit.Of(go, prefab);
                    unit.IsPrefab = prefab;
                    Units.Add(unit);
                    if (prefab) PrefabKinds.Add(unit.Kind);
                }
            }

            bool doorLike = false;
            bool nameIsDoor = NamedLikeDoor(go);
            if (nameIsDoor && !inDoor)
            {
                // A door's reach is its meshes and solid colliders. Trigger zones around it are not part of the doorway.
                bool any = false;
                Bounds b = new Bounds();
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
                {
                    if (r is ParticleSystemRenderer) continue;
                    Bounds rb = Box.FromRenderer(r).World;
                    if (any) b.Encapsulate(rb);
                    else
                    {
                        b = rb;
                        any = true;
                    }
                }
                foreach (Collider c in go.GetComponentsInChildren<Collider>())
                {
                    if (c.isTrigger) continue;
                    Bounds cb = Box.FromCollider(c).World;
                    if (any) b.Encapsulate(cb);
                    else
                    {
                        b = cb;
                        any = true;
                    }
                }
                // A holder that merely has "door" in its name spans far more than a doorway; its children are looked at on their own.
                if (any && Mathf.Max(b.size.x, b.size.z) <= 8f && b.size.y <= 8f)
                {
                    DoorBounds.Add(b);
                    DoorNames.Add(go.name);
                    doorLike = true;
                }
            }

            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null && renderer.enabled && unit != null && !NamedLikeCeiling(go))
            {
                Bounds b = Box.FromRenderer(renderer).World;
                if (b.size.y <= 1.2f && b.size.x >= 1.5f && b.size.z >= 1.5f)
                {
                    var slab = new FloorSlab { B = b, Unit = unit, Renderer = renderer };
                    foreach (Material m in renderer.sharedMaterials)
                        if (m != null) slab.Materials.Add(m.name);
                    Floors.Add(slab);
                }
            }

            bool movable = go.GetComponentInParent<Rigidbody>() != null;
            if (!movable && (unit == null || !unit.Gameplay))
                foreach (Collider c in go.GetComponents<Collider>())
                {
                    if (!c.enabled || c.isTrigger || !(c is BoxCollider || c is MeshCollider)) continue;
                    WallCollider wall = AsWall(Box.FromCollider(c));
                    if (wall != null)
                    {
                        // A wall piece's collider can sit a little off its visible core. Rooms are fitted to what shows.
                        if (unit != null && unit.HasRenderer && wall.AxisAligned && unit.Render.Intersects(wall.World))
                        {
                            Bounds shown = unit.Render;
                            Bounds fixedBounds = wall.World;
                            Vector3 c0 = fixedBounds.center;
                            if (fixedBounds.size.z >= fixedBounds.size.x && shown.size.x < 1.5f && Mathf.Abs(shown.center.x - c0.x) < 0.5f) c0.x = shown.center.x;
                            else if (fixedBounds.size.z < fixedBounds.size.x && shown.size.z < 1.5f && Mathf.Abs(shown.center.z - c0.z) < 0.5f) c0.z = shown.center.z;
                            fixedBounds.center = c0;
                            wall.World = fixedBounds;
                        }
                        Walls.Add(wall);
                    }
                }

            PlanUnit passDown = prefabOwner ?? (unit != null && unit.IsPrefab ? unit : null);
            foreach (Transform child in t) Walk(child, passDown, inDoor || doorLike);
        }

        static bool IsOutermostPrefabRoot(GameObject go)
        {
            return UnityEditor.PrefabUtility.IsAnyPrefabInstanceRoot(go) && UnityEditor.PrefabUtility.GetOutermostPrefabInstanceRoot(go) == go;
        }

        static WallCollider AsWall(Box box)
        {
            Vector3[] axes = { box.AxisX, box.AxisY, box.AxisZ };
            float[] half = { box.Half.x, box.Half.y, box.Half.z };
            int up = -1;
            for (int i = 0; i < 3; i++)
                if (Mathf.Abs(axes[i].y) > 0.99f) up = i;
            if (up < 0) return null;
            int a = (up + 1) % 3, b = (up + 2) % 3;
            float thin = 2 * Mathf.Min(half[a], half[b]), length = 2 * Mathf.Max(half[a], half[b]);
            if (thin > 0.9f || length < 1.4f) return null;
            return new WallCollider
            {
                World = box.World,
                Center = box.Center,
                AxisA = axes[a],
                AxisB = axes[b],
                HalfA = half[a],
                HalfB = half[b],
                Bottom = box.World.min.y,
                Top = box.World.max.y,
                AxisAligned = (Mathf.Abs(axes[a].x) > 0.99f || Mathf.Abs(axes[a].z) > 0.99f),
            };
        }

        // ---------------------------------------------------------------- rooms

        void FindRooms()
        {
            var sorted = Floors.OrderBy(f => f.B.max.y).ToList();
            var levels = new List<List<FloorSlab>>();
            foreach (FloorSlab f in sorted)
            {
                if (levels.Count > 0 && f.B.max.y - levels[levels.Count - 1][0].B.max.y <= LevelTolerance) levels[levels.Count - 1].Add(f);
                else levels.Add(new List<FloorSlab> { f });
            }

            foreach (List<FloorSlab> level in levels) RoomsOnLevel(level);
            foreach (RoomRect r in Rooms)
            {
                for (int side = 0; side < 4; side++) Snap(r, side);
            }
            for (int i = 0; i < Rooms.Count; i++) Rooms[i].Index = i;
            foreach (RoomRect r in Rooms) AttachDoors(r);
        }

        static void CellRange(float lo, float hi, float origin, int count, out int first, out int last)
        {
            first = Mathf.Max(0, Mathf.CeilToInt((lo - origin) / Cell - 0.5f));
            last = Mathf.Min(count - 1, Mathf.FloorToInt((hi - origin) / Cell - 0.5f));
        }

        void RoomsOnLevel(List<FloorSlab> level)
        {
            // A stray floor far from the rest would make the grid huge. Only floors within reach of the largest one are used.
            FloorSlab largest = level.OrderByDescending(f => f.B.size.x * f.B.size.z).First();
            float reach = MaximumGrid * Cell * 0.5f;
            level = level.Where(f => Mathf.Abs(f.B.center.x - largest.B.center.x) <= reach && Mathf.Abs(f.B.center.z - largest.B.center.z) <= reach).ToList();
            float y = level.OrderByDescending(f => f.B.size.x * f.B.size.z).First().B.max.y;
            float slice = y + SliceHeight;
            float minX = level.Min(f => f.B.min.x), maxX = level.Max(f => f.B.max.x);
            float minZ = level.Min(f => f.B.min.z), maxZ = level.Max(f => f.B.max.z);
            int nx = Mathf.CeilToInt((maxX - minX) / Cell), nz = Mathf.CeilToInt((maxZ - minZ) / Cell);
            if (nx < 4 || nz < 4) return;
            var open = new bool[nx, nz];
            int levelIndex = Levels.Count;
            Levels.Add(new LevelGrid { Y = y, MinX = minX, MinZ = minZ, Nx = nx, Nz = nz, Open = open });

            foreach (FloorSlab f in level)
            {
                CellRange(f.B.min.x, f.B.max.x, minX, nx, out int i0, out int i1);
                CellRange(f.B.min.z, f.B.max.z, minZ, nz, out int j0, out int j1);
                for (int i = i0; i <= i1; i++)
                    for (int j = j0; j <= j1; j++) open[i, j] = true;
            }

            float pad = Cell * 0.5f;
            foreach (WallCollider w in Walls)
            {
                if (w.Bottom > slice || w.Top < slice) continue;
                CellRange(w.World.min.x - pad, w.World.max.x + pad, minX, nx, out int i0, out int i1);
                CellRange(w.World.min.z - pad, w.World.max.z + pad, minZ, nz, out int j0, out int j1);
                for (int i = i0; i <= i1; i++)
                    for (int j = j0; j <= j1; j++)
                    {
                        var d = new Vector3(minX + (i + 0.5f) * Cell, w.Center.y, minZ + (j + 0.5f) * Cell) - w.Center;
                        if (Mathf.Abs(Vector3.Dot(d, w.AxisA)) <= w.HalfA + pad && Mathf.Abs(Vector3.Dot(d, w.AxisB)) <= w.HalfB + pad) open[i, j] = false;
                    }
            }

            foreach (Bounds door in DoorBounds)
            {
                if (door.min.y > slice || door.max.y < slice) continue;
                CellRange(door.min.x - pad, door.max.x + pad, minX, nx, out int i0, out int i1);
                CellRange(door.min.z - pad, door.max.z + pad, minZ, nz, out int j0, out int j1);
                for (int i = i0; i <= i1; i++)
                    for (int j = j0; j <= j1; j++) open[i, j] = false;
            }

            // Flood fill into regions, then cut each region into rectangles, largest first.
            var label = new int[nx, nz];
            int regions = 0;
            var stack = new Stack<int>();
            for (int si = 0; si < nx; si++)
                for (int sj = 0; sj < nz; sj++)
                {
                    if (!open[si, sj] || label[si, sj] != 0) continue;
                    regions++;
                    int i0 = si, i1 = si, j0 = sj, j1 = sj, cells = 0;
                    label[si, sj] = regions;
                    stack.Push(si * nz + sj);
                    var members = new List<int>();
                    while (stack.Count > 0)
                    {
                        int at = stack.Pop();
                        int i = at / nz, j = at % nz;
                        members.Add(at);
                        cells++;
                        i0 = Mathf.Min(i0, i);
                        i1 = Mathf.Max(i1, i);
                        j0 = Mathf.Min(j0, j);
                        j1 = Mathf.Max(j1, j);
                        for (int n = 0; n < 4; n++)
                        {
                            int ni = i + (n == 0 ? 1 : n == 1 ? -1 : 0), nj = j + (n == 2 ? 1 : n == 3 ? -1 : 0);
                            if (ni < 0 || nj < 0 || ni >= nx || nj >= nz || !open[ni, nj] || label[ni, nj] != 0) continue;
                            label[ni, nj] = regions;
                            stack.Push(ni * nz + nj);
                        }
                    }
                    if (cells < MinimumArea / (Cell * Cell)) continue;
                    var mask = new bool[i1 - i0 + 1, j1 - j0 + 1];
                    foreach (int at2 in members) mask[at2 / nz - i0, at2 % nz - j0] = true;
                    Rooms.AddRange(SplitMask(mask, i0, j0, levelIndex));
                }
        }

        /// <summary>The largest open rectangle in a mask that is wide enough and big enough to be a room.</summary>
        static bool LargestRect(bool[,] mask, int w, int h, out int ri0, out int ri1, out int rj0, out int rj1)
        {
            int minCells = Mathf.CeilToInt(MinimumSide / Cell - 0.001f);
            int minArea = Mathf.CeilToInt(MinimumArea / (Cell * Cell) - 0.001f);
            var heights = new int[w + 1];
            int bestArea = 0;
            ri0 = ri1 = rj0 = rj1 = 0;
            var stack = new Stack<int>();
            for (int j = 0; j < h; j++)
            {
                for (int i = 0; i < w; i++) heights[i] = mask[i, j] ? heights[i] + 1 : 0;
                stack.Clear();
                for (int i = 0; i <= w; i++)
                {
                    int current = i == w ? 0 : heights[i];
                    while (stack.Count > 0 && heights[stack.Peek()] >= current)
                    {
                        int top = stack.Pop();
                        int height = heights[top];
                        int left = stack.Count == 0 ? 0 : stack.Peek() + 1;
                        int width = i - left;
                        int area = width * height;
                        if (area > bestArea && width >= minCells && height >= minCells && area >= minArea)
                        {
                            bestArea = area;
                            ri0 = left;
                            ri1 = i - 1;
                            rj0 = j - height + 1;
                            rj1 = j;
                        }
                    }
                    stack.Push(i);
                }
            }
            return bestArea > 0;
        }

        RoomRect MakeRoom(int level, int i0, int i1, int j0, int j1)
        {
            LevelGrid g = Levels[level];
            return new RoomRect
            {
                Level = level,
                Gi0 = i0,
                Gi1 = i1,
                Gj0 = j0,
                Gj1 = j1,
                Floor = g.Y,
                X0 = g.MinX + i0 * Cell,
                X1 = g.MinX + (i1 + 1) * Cell,
                Z0 = g.MinZ + j0 * Cell,
                Z1 = g.MinZ + (j1 + 1) * Cell,
            };
        }

        /// <summary>Cuts a mask of open cells into rectangles, largest first.</summary>
        List<RoomRect> SplitMask(bool[,] mask, int offsetI, int offsetJ, int level)
        {
            var found = new List<RoomRect>();
            int w = mask.GetLength(0), h = mask.GetLength(1);
            while (LargestRect(mask, w, h, out int bi0, out int bi1, out int bj0, out int bj1))
            {
                found.Add(MakeRoom(level, offsetI + bi0, offsetI + bi1, offsetJ + bj0, offsetJ + bj1));
                for (int i = bi0; i <= bi1; i++)
                    for (int j = bj0; j <= bj1; j++) mask[i, j] = false;
            }
            return found;
        }

        /// <summary>A rectangle found by growing from a start point, to compare against a room of the other scene.</summary>
        public sealed class CarveResult
        {
            public int Level, I0, I1, J0, J1;
            public RoomRect Rect;
        }

        bool CellFree(int level, int i, int j, List<RoomRect> taken)
        {
            LevelGrid g = Levels[level];
            if (i < 0 || j < 0 || i >= g.Nx || j >= g.Nz || !g.Open[i, j]) return false;
            foreach (RoomRect t in taken)
                if (i >= t.Gi0 && i <= t.Gi1 && j >= t.Gj0 && j <= t.Gj1) return false;
            return true;
        }

        /// <summary>
        /// The largest open rectangle inside a box on the level with the given floor, avoiding rooms already matched,
        /// grown outwards while the cells stay open. Nothing is changed.
        /// </summary>
        public CarveResult FindCarve(float x0, float x1, float z0, float z1, float floor, Func<RoomRect, bool> matched)
        {
            int level = -1;
            float nearest = 1.2f;
            for (int i = 0; i < Levels.Count; i++)
                if (Mathf.Abs(Levels[i].Y - floor) <= nearest)
                {
                    nearest = Mathf.Abs(Levels[i].Y - floor);
                    level = i;
                }
            if (level < 0) return null;

            LevelGrid g = Levels[level];
            var taken = Rooms.Where(r => r.Level == level && matched(r)).ToList();
            CellRange(x0, x1, g.MinX, g.Nx, out int ci0, out int ci1);
            CellRange(z0, z1, g.MinZ, g.Nz, out int cj0, out int cj1);
            if (ci1 < ci0 || cj1 < cj0) return null;

            int w = ci1 - ci0 + 1, h = cj1 - cj0 + 1;
            var mask = new bool[w, h];
            for (int i = 0; i < w; i++)
                for (int j = 0; j < h; j++) mask[i, j] = CellFree(level, ci0 + i, cj0 + j, taken);
            if (!LargestRect(mask, w, h, out int bi0, out int bi1, out int bj0, out int bj1)) return null;

            int a0 = ci0 + bi0, a1 = ci0 + bi1, b0 = cj0 + bj0, b1 = cj0 + bj1;
            bool grew = true;
            while (grew)
            {
                grew = false;
                bool ok = true;
                for (int j = b0; j <= b1 && ok; j++) ok = CellFree(level, a0 - 1, j, taken);
                if (ok)
                {
                    a0--;
                    grew = true;
                }
                ok = true;
                for (int j = b0; j <= b1 && ok; j++) ok = CellFree(level, a1 + 1, j, taken);
                if (ok)
                {
                    a1++;
                    grew = true;
                }
                ok = true;
                for (int i = a0; i <= a1 && ok; i++) ok = CellFree(level, i, b0 - 1, taken);
                if (ok)
                {
                    b0--;
                    grew = true;
                }
                ok = true;
                for (int i = a0; i <= a1 && ok; i++) ok = CellFree(level, i, b1 + 1, taken);
                if (ok)
                {
                    b1++;
                    grew = true;
                }
            }
            return new CarveResult { Level = level, I0 = a0, I1 = a1, J0 = b0, J1 = b1, Rect = MakeRoom(level, a0, a1, b0, b1) };
        }

        /// <summary>
        /// Makes a carved rectangle a room. Unmatched rooms it overlaps give up the cells it takes, and what is left of
        /// them is cut into rooms again.
        /// </summary>
        public RoomRect ApplyCarve(CarveResult c, Func<RoomRect, bool> matched)
        {
            RoomRect room = c.Rect;
            var fresh = new List<RoomRect> { room };
            foreach (RoomRect u in Rooms.Where(r => r.Level == c.Level && !matched(r)).ToList())
            {
                if (u.Gi1 < c.I0 || u.Gi0 > c.I1 || u.Gj1 < c.J0 || u.Gj0 > c.J1) continue;
                Rooms.Remove(u);
                int w = u.Gi1 - u.Gi0 + 1, h = u.Gj1 - u.Gj0 + 1;
                var mask = new bool[w, h];
                for (int i = 0; i < w; i++)
                    for (int j = 0; j < h; j++)
                    {
                        int gi = u.Gi0 + i, gj = u.Gj0 + j;
                        mask[i, j] = !(gi >= c.I0 && gi <= c.I1 && gj >= c.J0 && gj <= c.J1);
                    }
                fresh.AddRange(SplitMask(mask, u.Gi0, u.Gj0, c.Level));
            }
            foreach (RoomRect r in fresh)
            {
                for (int side = 0; side < 4; side++) Snap(r, side);
                AttachDoors(r);
                Rooms.Add(r);
            }
            for (int i = 0; i < Rooms.Count; i++) Rooms[i].Index = i;
            return room;
        }

        /// <summary>Moves a room's edge to the centre plane of the wall along it, if there is one.</summary>
        void Snap(RoomRect r, int side)
        {
            float line = r.Line(side);
            float slice = r.Floor + SliceHeight;
            bool xEdge = side < 2;
            var clusters = new List<Vector2>();
            foreach (WallCollider w in Walls)
            {
                if (w.Bottom > slice || w.Top < slice || !w.AxisAligned) continue;
                Bounds b = w.World;
                if (xEdge != (b.size.z >= b.size.x)) continue;
                float center = xEdge ? b.center.x : b.center.z;
                if (Mathf.Abs(center - line) > 1.2f) continue;
                float overlap = xEdge ? Mathf.Min(b.max.z, r.Z1) - Mathf.Max(b.min.z, r.Z0) : Mathf.Min(b.max.x, r.X1) - Mathf.Max(b.min.x, r.X0);
                if (overlap < 0.5f) continue;

                int at = clusters.FindIndex(c => Mathf.Abs(c.x - center) < 0.15f);
                if (at < 0) clusters.Add(new Vector2(center, overlap));
                else clusters[at] = new Vector2((clusters[at].x * clusters[at].y + center * overlap) / (clusters[at].y + overlap), clusters[at].y + overlap);
            }
            if (clusters.Count == 0) return;
            Vector2 best = clusters.OrderByDescending(c => c.y - 2f * Mathf.Abs(c.x - line)).First();
            if (best.y < 1f) return;
            if (side == 0) r.X0 = best.x;
            else if (side == 1) r.X1 = best.x;
            else if (side == 2) r.Z0 = best.x;
            else r.Z1 = best.x;
        }

        void AttachDoors(RoomRect r)
        {
            for (int d = 0; d < DoorBounds.Count; d++)
            {
                Bounds b = DoorBounds[d];
                if (b.min.y > r.Floor + SliceHeight + 0.1f || b.max.y < r.Floor + 1f) continue;
                for (int side = 0; side < 4; side++)
                {
                    bool xEdge = side < 2;
                    if (xEdge != (b.size.z >= b.size.x)) continue;
                    float across = xEdge ? b.center.x : b.center.z;
                    float along = xEdge ? b.center.z : b.center.x;
                    float lo = xEdge ? r.Z0 : r.X0, hi = xEdge ? r.Z1 : r.X1;
                    if (Mathf.Abs(across - r.Line(side)) > 0.9f || along < lo - 0.3f || along > hi + 0.3f) continue;
                    r.Doors.Add(new RoomDoor { Side = side, Bounds = b, Name = DoorNames[d] });
                    break;
                }
            }
        }

        /// <summary>The room just past a door of another room, if there is one.</summary>
        public RoomRect PastRoom(RoomRect r, RoomDoor d)
        {
            foreach (float step in new[] { 0.6f, 0.9f, 1.3f })
            {
                float x = d.Center.x, z = d.Center.z;
                if (d.Side == 0) x = r.X0 - step;
                else if (d.Side == 1) x = r.X1 + step;
                else if (d.Side == 2) z = r.Z0 - step;
                else z = r.Z1 + step;

                RoomRect found = null;
                foreach (RoomRect q in Rooms)
                {
                    if (q == r || !q.Contains(x, z, 0f) || Mathf.Abs(q.Floor - r.Floor) > 1.5f) continue;
                    if (found == null || q.Floor > found.Floor) found = q;
                }
                if (found != null) return found;
            }
            return null;
        }
    }
}
