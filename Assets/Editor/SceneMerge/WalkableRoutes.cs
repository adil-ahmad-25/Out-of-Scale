using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace OutOfScale.SceneMerge
{
    /// <summary>
    /// Finds added objects that cut off a route the player could walk in the base scene. It builds a walkable map with
    /// the added objects and one without, then looks for an area that was one connected piece and is now split. Doors
    /// and movable objects are left out of both maps, so routes through a door count as routes.
    /// </summary>
    internal static class WalkableRoutes
    {
        const float VoxelSize = 0.2f;
        const float DefaultRadius = 0.4f;
        const float DefaultHeight = 1.8f;
        const float SmallestArea = 2f;
        const float SmallestShare = 0.03f;
        const float SameHeight = 0.5f;
        const float Grid = 2f;
        const int MostTests = 60;

        /// <summary>The player size used for the last check, for the report.</summary>
        static float PlayerRadius = DefaultRadius, PlayerHeight = DefaultHeight;

        internal sealed class Result
        {
            public readonly List<AddedThing> Blockers = new List<AddedThing>();
            public string Summary = "";
            public int AreasChecked;
        }

        sealed class Map
        {
            public Vector3[] Vertices;
            public int[] Indices;
            public int[] ComponentOfTriangle;
            public readonly Dictionary<long, List<int>> Cells = new Dictionary<long, List<int>>();
            public float[] Areas;
            public readonly Dictionary<int, float> ComponentArea = new Dictionary<int, float>();
            public int TriangleCount { get { return Indices.Length / 3; } }
        }

        public static Result FindBlockers(List<AddedThing> added)
        {
            var result = new Result();
            NavMeshTriangulation existing = NavMesh.CalculateTriangulation();
            if (existing.indices.Length > 0)
            {
                result.Summary = "Walkable routes were not checked, because another NavMesh is loaded in the editor.";
                return result;
            }

            var addedRoots = new HashSet<GameObject>(added.Select(a => a.Go));
            List<Collider> baseColliders = new List<Collider>();
            var addedColliders = new Dictionary<AddedThing, List<Collider>>();
            foreach (AddedThing a in added)
            {
                List<Collider> own = a.Go.GetComponentsInChildren<Collider>(true).Where(Counts).ToList();
                if (own.Count > 0) addedColliders[a] = own;
            }

            UnityEngine.SceneManagement.Scene scene = added.Count > 0 ? added[0].Go.scene : default;
            if (!scene.IsValid())
            {
                result.Summary = "Walkable routes: nothing was added, so nothing could block them.";
                return result;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
                    if (Counts(c) && !IsMovingOrActor(c.gameObject) && !UnderAny(c.transform, addedRoots)) baseColliders.Add(c);

            NavMeshBuildSettings settings = SettingsFromPlayer(scene);
            Bounds everywhere = BoundsOf(baseColliders.Concat(addedColliders.Values.SelectMany(l => l)));
            everywhere.Expand(4);

            var baseSources = baseColliders.Select(SourceOf).Where(s => s.HasValue).Select(s => s.Value).ToList();
            var addedSources = addedColliders.ToDictionary(p => p.Key, p => p.Value.Select(SourceOf).Where(s => s.HasValue).Select(s => s.Value).ToList());

            Map baseMap = Build(settings, baseSources, everywhere);
            if (baseMap == null)
            {
                result.Summary = "Walkable routes could not be checked, because the walkable map failed to build.";
                return result;
            }

            int builds = 1;
            Map full = Build(settings, baseSources.Concat(addedSources.Values.SelectMany(l => l)).ToList(), everywhere);
            builds++;
            if (full == null)
            {
                result.Summary = "Walkable routes could not be checked, because the walkable map failed to build.";
                return result;
            }

            List<int> cut = CutComponents(baseMap, full);
            int foundCuts = cut.Count;
            var remaining = new List<AddedThing>(addedSources.Keys);

            foreach (int component in cut)
            {
                Bounds area = ComponentBounds(baseMap, component);
                area.Expand(new Vector3(2, 4, 2));

                // Closest to the area first, then find the shortest list of removals that reconnects it.
                List<AddedThing> near = remaining.Where(a => addedColliders[a].Any(c => c.bounds.Intersects(area))).ToList();
                bool StillCut(IEnumerable<AddedThing> removed)
                {
                    var without = new HashSet<AddedThing>(removed);
                    List<NavMeshBuildSource> sources = baseSources.Concat(addedSources.Where(p => !without.Contains(p.Key)).SelectMany(p => p.Value)).ToList();
                    Map map = Build(settings, sources, area);
                    builds++;
                    return map != null && Splits(baseMap, map, component);
                }

                while (near.Count > 0 && builds < MostTests)
                {
                    if (!StillCut(result.Blockers)) break;
                    if (StillCut(result.Blockers.Concat(near))) break; // something else is responsible

                    int low = 1, high = near.Count;
                    while (low < high && builds < MostTests)
                    {
                        int middle = (low + high) / 2;
                        if (StillCut(result.Blockers.Concat(near.Take(middle)))) low = middle + 1;
                        else high = middle;
                    }
                    AddedThing blocker = near[low - 1];
                    result.Blockers.Add(blocker);
                    remaining.Remove(blocker);
                    near.RemoveAt(low - 1);
                }
            }

            int areas = baseMap.ComponentArea.Count(c => c.Value >= SmallestArea);
            float checkedArea = baseMap.ComponentArea.Where(c => c.Value >= SmallestArea).Sum(c => c.Value);
            string measured = areas + " walkable areas covering " + Mathf.RoundToInt(checkedArea) + " square units checked, for a player " + (PlayerRadius * 2).ToString("0.##") + " wide and " + PlayerHeight.ToString("0.##") + " tall";
            if (areas == 0) result.Summary = "Walkable routes could not be checked, because no walkable area was found.";
            else if (foundCuts == 0) result.Summary = "Walkable routes: every route in the base scene is still connected (" + measured + ").";
            else result.Summary = "Walkable routes: " + foundCuts + " area(s) were being split, and " + result.Blockers.Count + " object(s) responsible were removed (" + measured + ").";
            result.AreasChecked = areas;
            return result;
        }

        static bool Counts(Collider c)
        {
            return c.enabled && !c.isTrigger && c.gameObject.activeInHierarchy;
        }

        static bool UnderAny(Transform t, HashSet<GameObject> roots)
        {
            for (Transform up = t; up != null; up = up.parent)
                if (roots.Contains(up.gameObject)) return true;
            return false;
        }

        /// <summary>The player, doors and things that can be pushed or carried don't count as walls.</summary>
        static bool IsMovingOrActor(GameObject go)
        {
            for (Transform t = go.transform; t != null; t = t.parent)
            {
                if (t.CompareTag("Player") || t.CompareTag("MainCamera")) return true;
                if (t.name.Contains("Door")) return true;
                var body = t.GetComponent<Rigidbody>();
                if (body != null && !body.isKinematic) return true;
                if (t.GetComponent("MoveableObject") != null) return true;
            }
            return false;
        }

        static NavMeshBuildSettings SettingsFromPlayer(UnityEngine.SceneManagement.Scene scene)
        {
            NavMeshBuildSettings settings = NavMesh.GetSettingsByIndex(0);
            float radius = DefaultRadius, height = DefaultHeight, climb = 0.4f, slope = 45;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!t.CompareTag("Player")) continue;
                    var controller = t.GetComponent<CharacterController>();
                    var capsule = t.GetComponent<CapsuleCollider>();
                    float scale = Mathf.Abs(t.lossyScale.y);
                    if (controller != null)
                    {
                        radius = controller.radius * scale;
                        height = controller.height * scale;
                        climb = controller.stepOffset * scale;
                        slope = controller.slopeLimit;
                    }
                    else if (capsule != null)
                    {
                        radius = capsule.radius * scale;
                        height = capsule.height * scale;
                    }
                    PlayerRadius = radius;
                    PlayerHeight = height;
                }
            settings.agentRadius = radius;
            settings.agentHeight = height;
            settings.agentClimb = climb;
            settings.agentSlope = slope;
            settings.overrideVoxelSize = true;
            settings.voxelSize = VoxelSize;
            return settings;
        }

        static Bounds BoundsOf(IEnumerable<Collider> colliders)
        {
            bool any = false;
            var all = new Bounds();
            foreach (Collider c in colliders)
            {
                if (!any) all = c.bounds;
                else all.Encapsulate(c.bounds);
                any = true;
            }
            return all;
        }

        static NavMeshBuildSource? SourceOf(Collider c)
        {
            Transform t = c.transform;
            switch (c)
            {
                case BoxCollider box:
                    return new NavMeshBuildSource
                    {
                        shape = NavMeshBuildSourceShape.Box,
                        size = box.size,
                        transform = Matrix4x4.TRS(t.TransformPoint(box.center), t.rotation, t.lossyScale),
                    };
                case MeshCollider mesh when mesh.sharedMesh != null:
                    return new NavMeshBuildSource
                    {
                        shape = NavMeshBuildSourceShape.Mesh,
                        sourceObject = mesh.sharedMesh,
                        transform = t.localToWorldMatrix,
                    };
                case SphereCollider sphere:
                    return new NavMeshBuildSource
                    {
                        shape = NavMeshBuildSourceShape.Sphere,
                        size = Vector3.one * sphere.radius * 2,
                        transform = Matrix4x4.TRS(t.TransformPoint(sphere.center), t.rotation, t.lossyScale),
                    };
                case CapsuleCollider capsule:
                    Vector3 size = new Vector3(capsule.radius * 2, capsule.height, capsule.radius * 2);
                    return new NavMeshBuildSource
                    {
                        shape = NavMeshBuildSourceShape.Capsule,
                        size = size,
                        transform = Matrix4x4.TRS(t.TransformPoint(capsule.center), t.rotation, t.lossyScale),
                    };
                default:
                    return null;
            }
        }

        static Map Build(NavMeshBuildSettings settings, List<NavMeshBuildSource> sources, Bounds area)
        {
            NavMeshData data = NavMeshBuilder.BuildNavMeshData(settings, sources, area, Vector3.zero, Quaternion.identity);
            if (data == null) return null;
            NavMeshDataInstance instance = NavMesh.AddNavMeshData(data);
            try
            {
                NavMeshTriangulation t = NavMesh.CalculateTriangulation();
                return MakeMap(t);
            }
            finally
            {
                NavMesh.RemoveNavMeshData(instance);
                UnityEngine.Object.DestroyImmediate(data);
            }
        }

        static Map MakeMap(NavMeshTriangulation t)
        {
            var map = new Map { Vertices = t.vertices, Indices = t.indices };
            int triangles = map.TriangleCount;
            map.ComponentOfTriangle = new int[triangles];
            map.Areas = new float[triangles];

            // Tiles repeat their border vertices, so vertices at the same spot count as one.
            var joined = new Dictionary<long, int>();
            var parent = new List<int>();
            int Find(int a)
            {
                while (parent[a] != a)
                {
                    parent[a] = parent[parent[a]];
                    a = parent[a];
                }
                return a;
            }
            void Union(int a, int b)
            {
                int x = Find(a), y = Find(b);
                if (x != y) parent[x] = y;
            }
            int NodeOf(Vector3 v)
            {
                long key = KeyOf(Mathf.RoundToInt(v.x / 0.05f), Mathf.RoundToInt(v.y / 0.05f), Mathf.RoundToInt(v.z / 0.05f));
                if (!joined.TryGetValue(key, out int node))
                {
                    node = parent.Count;
                    joined[key] = node;
                    parent.Add(node);
                }
                return node;
            }

            var nodes = new int[triangles * 3];
            for (int i = 0; i < map.Indices.Length; i++) nodes[i] = NodeOf(map.Vertices[map.Indices[i]]);
            for (int i = 0; i < triangles; i++)
            {
                Union(nodes[i * 3], nodes[i * 3 + 1]);
                Union(nodes[i * 3], nodes[i * 3 + 2]);
            }

            for (int i = 0; i < triangles; i++)
            {
                int component = Find(nodes[i * 3]);
                map.ComponentOfTriangle[i] = component;
                Vector3 a = map.Vertices[map.Indices[i * 3]], b = map.Vertices[map.Indices[i * 3 + 1]], c = map.Vertices[map.Indices[i * 3 + 2]];
                float area = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                map.Areas[i] = area;
                map.ComponentArea.TryGetValue(component, out float total);
                map.ComponentArea[component] = total + area;

                Bounds box = new Bounds(a, Vector3.zero);
                box.Encapsulate(b);
                box.Encapsulate(c);
                for (int x = Cell(box.min.x); x <= Cell(box.max.x); x++)
                    for (int z = Cell(box.min.z); z <= Cell(box.max.z); z++)
                    {
                        long key = KeyOf(x, 0, z);
                        if (!map.Cells.TryGetValue(key, out List<int> list)) map.Cells[key] = list = new List<int>();
                        list.Add(i);
                    }
            }
            return map;
        }

        static int Cell(float v)
        {
            return Mathf.FloorToInt(v / Grid);
        }

        static long KeyOf(int x, int y, int z)
        {
            return ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
        }

        static Vector3 Centroid(Map m, int t)
        {
            return (m.Vertices[m.Indices[t * 3]] + m.Vertices[m.Indices[t * 3 + 1]] + m.Vertices[m.Indices[t * 3 + 2]]) / 3f;
        }

        /// <summary>The piece of a map at a point, or -1 if that point isn't walkable there.</summary>
        static int ComponentAt(Map m, Vector3 point)
        {
            if (!m.Cells.TryGetValue(KeyOf(Cell(point.x), 0, Cell(point.z)), out List<int> list)) return -1;
            foreach (int t in list)
            {
                Vector3 a = m.Vertices[m.Indices[t * 3]], b = m.Vertices[m.Indices[t * 3 + 1]], c = m.Vertices[m.Indices[t * 3 + 2]];
                float d1 = Side(point, a, b), d2 = Side(point, b, c), d3 = Side(point, c, a);
                bool hasNegative = d1 < 0 || d2 < 0 || d3 < 0, hasPositive = d1 > 0 || d2 > 0 || d3 > 0;
                if (hasNegative && hasPositive) continue;
                if (Mathf.Abs(point.y - (a.y + b.y + c.y) / 3f) <= SameHeight) return m.ComponentOfTriangle[t];
            }
            return -1;
        }

        static float Side(Vector3 p, Vector3 a, Vector3 b)
        {
            return (p.x - b.x) * (a.z - b.z) - (a.x - b.x) * (p.z - b.z);
        }

        /// <summary>The pieces of the base map that are split in the other map.</summary>
        static List<int> CutComponents(Map baseMap, Map other)
        {
            return baseMap.ComponentArea.Where(c => c.Value >= SmallestArea).Select(c => c.Key).Where(c => Splits(baseMap, other, c)).ToList();
        }

        static bool Splits(Map baseMap, Map other, int component)
        {
            float total = baseMap.ComponentArea[component];
            var shares = new Dictionary<int, float>();
            for (int t = 0; t < baseMap.TriangleCount; t++)
            {
                if (baseMap.ComponentOfTriangle[t] != component) continue;
                int piece = ComponentAt(other, Centroid(baseMap, t));
                if (piece < 0) continue;
                shares.TryGetValue(piece, out float area);
                shares[piece] = area + baseMap.Areas[t];
            }
            float enough = Mathf.Max(SmallestArea, total * SmallestShare);
            return shares.Values.Count(a => a >= enough) >= 2;
        }

        static Bounds ComponentBounds(Map m, int component)
        {
            bool any = false;
            var all = new Bounds();
            for (int t = 0; t < m.TriangleCount; t++)
            {
                if (m.ComponentOfTriangle[t] != component) continue;
                Vector3 p = Centroid(m, t);
                if (!any) all = new Bounds(p, Vector3.one);
                else all.Encapsulate(p);
                any = true;
            }
            return all;
        }
    }
}
