using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale.SceneMerge
{
    /// <summary>
    /// Merges two scenes and repairs the result. The text merge decides what goes where. Unity then loads the result
    /// and measures it against real geometry, since only Unity knows how big a prefab is. Whatever is wrong becomes a
    /// correction for the next text merge, so the saved scene never comes from Unity re-saving it. This repeats until a
    /// whole round finds nothing new, and then the walkable routes are checked.
    /// </summary>
    public static class SceneMergeRunner
    {
        const int MaximumRounds = 8;

        /// <summary>What the room planner found and decided in the last run, for diagnosing.</summary>
        public static string LastPlanLog = "";

        /// <summary>The finished merge. Everything found and fixed is in the result's report.</summary>
        public static MergeResult Run(string basePath, string otherPath, string outputPath, bool useOtherLighting)
        {
            string baseFull = Path.GetFullPath(basePath);
            string otherFull = Path.GetFullPath(otherPath);
            string outputFull = Path.GetFullPath(outputPath);
            string reportAsset = Path.ChangeExtension(outputPath, null) + ".merge-report.txt";

            // The checks below read the merged scene back from the editor. If it is open already, they would read it empty.
            Scene loaded = SceneManager.GetSceneByPath(outputPath);
            if (loaded.IsValid() && loaded.isLoaded)
                throw new InvalidOperationException("The output scene " + outputPath + " is open in the editor. Close it first, so the merge can be checked.");

            var options = new MergeOptions { UseOtherLighting = useOtherLighting, RealSizesMeasuredLater = true };
            var fixer = new SceneMergeAutoFix(otherPath, options);
            MergeResult result = null;
            try
            {
                // A first merge shows what would be added and left out. The room planner works from that, once.
                EditorUtility.DisplayProgressBar("Scene Merge", "Measuring rooms...", 0f);
                MergeResult preview = SceneMerger.Merge(SceneFile.Load(baseFull), SceneFile.Load(otherFull), new MergeOptions { UseOtherLighting = useOtherLighting, RealSizesMeasuredLater = true });
                try
                {
                    var rooms = new Dictionary<long, Vector4>();
                    LastPlanLog = RoomPlanner.Plan(basePath, otherPath, preview, options, rooms);
                    // Kept beside the project for tracing a placement: what room each object went with and why.
                    try
                    {
                        System.IO.Directory.CreateDirectory("Temp/SceneMerge");
                        System.IO.File.WriteAllText("Temp/SceneMerge/room-plan.log", LastPlanLog);
                    }
                    catch (System.IO.IOException) { }
                    fixer.PlannedRooms = rooms;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    options.RoomNotes.Add("Room fitting failed and was skipped: " + e.Message);
                }

                for (int round = 1; round <= MaximumRounds; round++)
                {
                    EditorUtility.DisplayProgressBar("Scene Merge", "Merging and checking, round " + round + "...", (round - 1f) / MaximumRounds);
                    result = SceneMerger.Merge(SceneFile.Load(baseFull), SceneFile.Load(otherFull), options);
                    result.Save(outputFull, baseFull, otherFull);
                    AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceSynchronousImport);
                    RoomPlanner.Feedback(options, result);

                    // On the last round nothing can be checked afterwards, so nudges stop and only removals are allowed.
                    bool lastRound = round == MaximumRounds;
                    if (!fixer.CheckRound(outputPath, result, lastRound)) break;
                    if (lastRound)
                    {
                        result = SceneMerger.Merge(SceneFile.Load(baseFull), SceneFile.Load(otherFull), options);
                        result.Save(outputFull, baseFull, otherFull);
                        AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceSynchronousImport);
                    }
                }

                EditorUtility.DisplayProgressBar("Scene Merge", "Final checks...", 1f);
                fixer.WriteNotes(outputPath, result);

                // The notes belong in the report, so build it once more. The scene comes out identical.
                result = SceneMerger.Merge(SceneFile.Load(baseFull), SceneFile.Load(otherFull), options);
                fixer.Fill(result);
                result.Save(outputFull, baseFull, otherFull);
                AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ImportAsset(reportAsset);
                return result;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }

    /// <summary>An oriented box around a renderer or collider, in world space.</summary>
    internal sealed class Box
    {
        public Vector3 Center;
        public Vector3 AxisX, AxisY, AxisZ;
        public Vector3 Half;
        public Bounds World;

        public static Box From(Bounds local, Matrix4x4 toWorld)
        {
            Vector3 x = toWorld.MultiplyVector(Vector3.right);
            Vector3 y = toWorld.MultiplyVector(Vector3.up);
            Vector3 z = toWorld.MultiplyVector(Vector3.forward);
            var box = new Box
            {
                Center = toWorld.MultiplyPoint3x4(local.center),
                AxisX = x.normalized,
                AxisY = y.normalized,
                AxisZ = z.normalized,
                Half = new Vector3(local.extents.x * x.magnitude, local.extents.y * y.magnitude, local.extents.z * z.magnitude),
            };
            Vector3 reach = new Vector3(
                Mathf.Abs(box.AxisX.x) * box.Half.x + Mathf.Abs(box.AxisY.x) * box.Half.y + Mathf.Abs(box.AxisZ.x) * box.Half.z,
                Mathf.Abs(box.AxisX.y) * box.Half.x + Mathf.Abs(box.AxisY.y) * box.Half.y + Mathf.Abs(box.AxisZ.y) * box.Half.z,
                Mathf.Abs(box.AxisX.z) * box.Half.x + Mathf.Abs(box.AxisY.z) * box.Half.y + Mathf.Abs(box.AxisZ.z) * box.Half.z);
            box.World = new Bounds(box.Center, reach * 2);
            return box;
        }

        public static Box FromRenderer(Renderer r)
        {
            return From(r.localBounds, r.transform.localToWorldMatrix);
        }

        public static Box FromCollider(Collider c)
        {
            Matrix4x4 m = c.transform.localToWorldMatrix;
            switch (c)
            {
                case BoxCollider b: return From(new Bounds(b.center, b.size), m);
                case MeshCollider mesh when mesh.sharedMesh != null: return From(mesh.sharedMesh.bounds, m);
                default: return From(c.bounds, Matrix4x4.identity);
            }
        }

        public float Volume { get { return 8 * Mathf.Max(Half.x, 0.001f) * Mathf.Max(Half.y, 0.001f) * Mathf.Max(Half.z, 0.001f); } }
        public float SmallestHalf { get { return Mathf.Min(Half.x, Mathf.Min(Half.y, Half.z)); } }

        public bool Contains(Vector3 point)
        {
            Vector3 d = point - Center;
            return Mathf.Abs(Vector3.Dot(d, AxisX)) <= Half.x && Mathf.Abs(Vector3.Dot(d, AxisY)) <= Half.y && Mathf.Abs(Vector3.Dot(d, AxisZ)) <= Half.z;
        }

        public IEnumerable<Vector3> SamplePoints(int perAxis)
        {
            for (int i = 0; i < perAxis; i++)
                for (int j = 0; j < perAxis; j++)
                    for (int k = 0; k < perAxis; k++)
                    {
                        float a = (i + 0.5f) / perAxis * 2 - 1, b = (j + 0.5f) / perAxis * 2 - 1, c = (k + 0.5f) / perAxis * 2 - 1;
                        yield return Center + AxisX * (a * Half.x) + AxisY * (b * Half.y) + AxisZ * (c * Half.z);
                    }
        }

        /// <summary>The shortest way to push this box out of another: a separating-axis test. False if they don't overlap.</summary>
        public bool Penetration(Box other, out Vector3 push)
        {
            push = Vector3.zero;
            float best = float.MaxValue;
            Vector3 between = other.Center - Center;
            Vector3[] mine = { AxisX, AxisY, AxisZ };
            Vector3[] theirs = { other.AxisX, other.AxisY, other.AxisZ };

            bool Test(Vector3 axis, ref Vector3 result, ref float depth)
            {
                float length = axis.sqrMagnitude;
                if (length < 1e-6f) return true;
                axis /= Mathf.Sqrt(length);
                float a = Mathf.Abs(Vector3.Dot(AxisX, axis)) * Half.x + Mathf.Abs(Vector3.Dot(AxisY, axis)) * Half.y + Mathf.Abs(Vector3.Dot(AxisZ, axis)) * Half.z;
                float b = Mathf.Abs(Vector3.Dot(other.AxisX, axis)) * other.Half.x + Mathf.Abs(Vector3.Dot(other.AxisY, axis)) * other.Half.y + Mathf.Abs(Vector3.Dot(other.AxisZ, axis)) * other.Half.z;
                float distance = Vector3.Dot(between, axis);
                float overlap = a + b - Mathf.Abs(distance);
                if (overlap <= 0) return false;
                if (overlap < depth)
                {
                    depth = overlap;
                    result = distance > 0 ? -axis * overlap : axis * overlap;
                }
                return true;
            }

            foreach (Vector3 axis in mine.Concat(theirs))
                if (!Test(axis, ref push, ref best)) return false;
            foreach (Vector3 a in mine)
                foreach (Vector3 b in theirs)
                    if (!Test(Vector3.Cross(a, b), ref push, ref best)) return false;
            return true;
        }

        /// <summary>The distance down or up a vertical ray until it enters this box. Negative if it never does.</summary>
        public float RayTo(Vector3 origin, Vector3 direction)
        {
            float near = float.MinValue, far = float.MaxValue;
            Vector3 d = origin - Center;
            Vector3[] axes = { AxisX, AxisY, AxisZ };
            float[] half = { Half.x, Half.y, Half.z };
            for (int i = 0; i < 3; i++)
            {
                float e = Vector3.Dot(axes[i], d);
                float f = Vector3.Dot(axes[i], direction);
                if (Mathf.Abs(f) < 1e-5f)
                {
                    if (Mathf.Abs(e) > half[i]) return -1;
                    continue;
                }
                float t1 = (-half[i] - e) / f, t2 = (half[i] - e) / f;
                if (t1 > t2)
                {
                    float held = t1;
                    t1 = t2;
                    t2 = held;
                }
                near = Mathf.Max(near, t1);
                far = Mathf.Min(far, t2);
                if (near > far) return -1;
            }
            return far < 0 ? -1 : Mathf.Max(near, 0);
        }
    }

    /// <summary>One thing added from the other scene, as Unity sees it after loading the merge.</summary>
    internal sealed class AddedThing
    {
        public GameObject Go;
        public long OtherId;
        public List<Box> Visuals = new List<Box>();
        public List<Box> Solids = new List<Box>();
        public HashSet<Box> Own = new HashSet<Box>();
        public Bounds All;
        public bool HasVisuals;
        public string Kind;
    }

    /// <summary>What an added object was like in the other scene, so overlaps the artist intended are left alone.</summary>
    internal sealed class Baseline
    {
        public float Buried;
        public float Deepest;
        public bool PokesThrough;
        public float GapBelow = float.NaN;
        public float GapAbove = float.NaN;
        public Vector3 Source;
        public bool InTheWay;
    }

    internal sealed class SceneGeometry
    {
        public readonly List<AddedThing> Added = new List<AddedThing>();
        public readonly List<Box> BaseSolids = new List<Box>();
        public readonly List<Box> BaseVisuals = new List<Box>();
        public readonly List<Box> Gameplay = new List<Box>();
        public readonly List<Box> Footprints = new List<Box>();
        public readonly List<Box> SpawnClearance = new List<Box>();
        public readonly HashSet<Type> BaseScriptTypes = new HashSet<Type>();
        public int MissingScripts;
        public int MissingPrefabs;

        const float MinimumFloorWidth = 1.5f;
        const float DoorClearance = 0.6f;

        /// <summary>Names of the added objects. Looking up an ID is slow, so only objects with such a name get the lookup.</summary>
        public HashSet<string> AddedNames;

        List<Box> thick;

        /// <summary>Solids that are more than a wall or slab: something a thing can really be sunk into.</summary>
        public List<Box> ThickSolids
        {
            get
            {
                if (thick == null) thick = BaseSolids.Where(s => s.SmallestHalf > 0.75f).ToList();
                return thick;
            }
        }

        public void Load(Scene scene, Dictionary<long, long> addedIds)
        {
            foreach (GameObject root in scene.GetRootGameObjects()) Walk(root, addedIds, null);
        }

        void Walk(GameObject go, Dictionary<long, long> addedIds, AddedThing owner)
        {
            if (owner == null && addedIds != null && (AddedNames == null || AddedNames.Contains(go.name)) && addedIds.TryGetValue(SceneMergeAutoFix.IdOf(go), out long otherId))
            {
                owner = new AddedThing { Go = go, OtherId = otherId, Kind = SceneMergeAutoFix.KindOf(go) };
                Added.Add(owner);
            }

            MissingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
            if (PrefabUtility.IsPrefabAssetMissing(go)) MissingPrefabs++;

            Renderer renderer = go.GetComponent<Renderer>();
            Box visual = renderer != null && renderer.enabled && go.activeInHierarchy ? Box.FromRenderer(renderer) : null;
            Collider collider = go.GetComponent<Collider>();
            bool solid = collider != null && collider.enabled && !collider.isTrigger && go.activeInHierarchy;
            Box solidBox = solid ? Box.FromCollider(collider) : null;

            if (owner != null)
            {
                if (visual != null)
                {
                    owner.Visuals.Add(visual);
                    owner.All = owner.HasVisuals ? Encapsulate(owner.All, visual.World) : visual.World;
                    owner.HasVisuals = true;
                }
                if (solidBox != null) owner.Solids.Add(solidBox);
            }
            else if (!IsActor(go))
            {
                if (solidBox != null && IsTrulySolid(collider, solidBox)) BaseSolids.Add(solidBox);
                if (visual != null)
                {
                    BaseVisuals.Add(visual);
                    if (Mathf.Min(visual.World.size.x, visual.World.size.z) >= MinimumFloorWidth) Footprints.Add(visual);
                }
                else if (solidBox != null && Mathf.Min(solidBox.World.size.x, solidBox.World.size.z) >= MinimumFloorWidth)
                {
                    Footprints.Add(solidBox);
                }

                foreach (MonoBehaviour script in go.GetComponents<MonoBehaviour>())
                    if (script != null && SceneMergeAutoFix.IsGameplayScript(script)) BaseScriptTypes.Add(script.GetType());

                if ((solidBox != null || visual != null) && IsGameplay(go))
                {
                    Box used = solidBox ?? visual;
                    bool door = DoorName.StartsWithWord(go.name, "Door");
                    Gameplay.Add(door ? Grow(used, DoorClearance) : used);
                }
                if (go.GetComponent("Checkpoint") != null) SpawnClearance.Add(CapsuleAt(go.transform.position, 0.5f, 2f));
            }
            else if (go.CompareTag("Player"))
            {
                float radius = 0.5f, height = 2f;
                var controller = go.GetComponent<CharacterController>();
                var capsule = go.GetComponent<CapsuleCollider>();
                if (controller != null)
                {
                    radius = controller.radius * go.transform.lossyScale.x;
                    height = controller.height * go.transform.lossyScale.y;
                }
                else if (capsule != null)
                {
                    radius = capsule.radius * go.transform.lossyScale.x;
                    height = capsule.height * go.transform.lossyScale.y;
                }
                SpawnClearance.Add(CapsuleAt(go.transform.position, radius, height));
            }

            foreach (Transform child in go.transform)
                Walk(child.gameObject, addedIds, owner);
        }

        /// <summary>Hollow shapes such as a room shell fill their whole box without being solid inside. Thin slabs and real boxes are.</summary>
        static bool IsTrulySolid(Collider collider, Box box)
        {
            return collider is BoxCollider || box.SmallestHalf <= 0.75f;
        }

        static bool IsActor(GameObject go)
        {
            for (Transform t = go.transform; t != null; t = t.parent)
                if (!t.CompareTag("Untagged") && (t.CompareTag("Player") || t.CompareTag("MainCamera"))) return true;
            return go.GetComponentInParent<Canvas>(true) != null;
        }

        static bool IsGameplay(GameObject go)
        {
            if (DoorName.StartsWithWord(go.name, "Door")) return true;
            foreach (MonoBehaviour script in go.GetComponents<MonoBehaviour>())
                if (script != null && SceneMergeAutoFix.IsGameplayScript(script)) return true;
            return false;
        }

        static Box Grow(Box box, float by)
        {
            return Box.From(new Bounds(Vector3.zero, (box.Half + Vector3.one * by) * 2), Matrix4x4.TRS(box.Center, Quaternion.LookRotation(box.AxisZ, box.AxisY), Vector3.one));
        }

        static Box CapsuleAt(Vector3 feetOrCenter, float radius, float height)
        {
            return Box.From(new Bounds(feetOrCenter, new Vector3(radius * 2, height, radius * 2)), Matrix4x4.identity);
        }

        static Bounds Encapsulate(Bounds a, Bounds b)
        {
            a.Encapsulate(b);
            return a;
        }
    }

    /// <summary>The measuring and correcting. Each round looks at the latest merge and says what to change for the next one.</summary>
    public sealed class SceneMergeAutoFix
    {
        const float MostlyBuried = 0.6f;
        const float ToleratedDepth = 0.03f;
        const float LargestNudge = 0.75f;
        const float MostOfThickness = 0.6f;
        const float PartlyBuriedLimit = 0.3f;
        const float RestingGap = 0.25f;
        const float LargestSettle = 1.5f;
        const float SettleTolerance = 0.02f;
        const float SameFaceDistance = 0.012f;
        const float FlickerArea = 0.02f;
        const float FlickerNudge = 0.015f;
        const float FloorMargin = 1f;
        const float MostlyOverFloor = 0.8f;
        const float DuplicateDistance = 0.05f;
        const float SinkAllowed = 0.5f;
        const float ThinSolid = 0.75f;
        const float PokeDistance = 0.05f;
        const float LargestSlide = 1.5f;
        const float VisibleCut = 0.25f;
        const int NudgesAllowed = 3;

        // Planned objects were put where the room fit says. They are moved very little, and judged more gently.
        const float PlannedNudge = 0.15f;
        const float PlannedInTheWay = 0.25f;
        const float PlannedBuriedMargin = 0.3f;
        const float PlannedPoke = 0.3f;
        const float PlannedDepthMargin = 0.15f;
        const float SameSourceDistance = 0.5f;

        readonly string otherPath;
        readonly MergeOptions options;
        readonly Dictionary<long, int> nudgeCounts = new Dictionary<long, int>();
        Dictionary<long, Baseline> baselines;
        bool routesChecked;

        /// <summary>For each planned object (by ID in the other scene) the room it was planned into: x0, x1, z0, z1. Filled by the room planner.</summary>
        internal Dictionary<long, Vector4> PlannedRooms;
        int pushedClear, settled, flickerFixed, rounds, routesRepaired, stillBuried, stillOverlapping, missing;

        /// <summary>Copies what was fixed and found onto the finished result, for the window to show.</summary>
        public void Fill(MergeResult result)
        {
            result.Rounds = rounds;
            result.MovedClear = pushedClear;
            result.Settled = settled;
            result.FlickerFixed = flickerFixed;
            result.RoutesRepaired = routesRepaired;
            result.RouteSummary = routeSummary;
            result.StillBuried = stillBuried;
            result.StillOverlapping = stillOverlapping;
            result.MissingReferences = missing;
        }

        public SceneMergeAutoFix(string otherPath, MergeOptions options)
        {
            this.otherPath = otherPath;
            this.options = options;
        }

        internal static long IdOf(GameObject go)
        {
            GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(go);
            return id.targetPrefabId != 0 ? (long)id.targetPrefabId : (long)id.targetObjectId;
        }

        internal static string KindOf(GameObject go)
        {
            if (PrefabUtility.IsAnyPrefabInstanceRoot(go)) return "prefab:" + PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
            var filter = go.GetComponent<MeshFilter>();
            return filter != null && filter.sharedMesh != null ? "mesh:" + filter.sharedMesh.name : "name:" + go.name;
        }

        internal static bool IsGameplayScript(MonoBehaviour script)
        {
            Type type = script.GetType();
            string name = type.Name;
            if (name.StartsWith("ProBuilder", StringComparison.Ordinal) || name.StartsWith("Outline", StringComparison.Ordinal)) return false;
            string space = type.Namespace ?? "";
            return !space.StartsWith("Unity", StringComparison.Ordinal) && !space.StartsWith("TMPro", StringComparison.Ordinal);
        }

        /// <summary>True if something changed and the merge has to run again.</summary>
        public bool CheckRound(string mergedPath, MergeResult merged, bool lastRound)
        {
            rounds++;
            if (baselines == null) baselines = MeasureOtherScene(merged);

            var addedIds = new Dictionary<long, long>();
            foreach (AddedObject o in merged.Added) addedIds[o.MergedId] = o.OtherId;

            bool changed = false;
            WithScene(mergedPath, scene =>
            {
                var geometry = new SceneGeometry { AddedNames = NamesOf(merged) };
                geometry.Load(scene, addedIds);
                if (geometry.Added.Count < merged.Added.Count)
                {
                    // A name did not match what the merge wrote, so look every object up.
                    geometry = new SceneGeometry();
                    geometry.Load(scene, addedIds);
                }
                if (merged.Added.Count > 0 && geometry.Added.Count == 0)
                    throw new InvalidOperationException("The merge added " + merged.Added.Count + " objects, but none of them were found in the loaded scene, so nothing could be checked. The merged scene may be open in the editor.");
                changed = FixObjects(geometry, lastRound);
                if (!changed)
                {
                    var roomOf = new Dictionary<long, int>();
                    foreach (AddedObject o in merged.Added) roomOf[o.OtherId] = o.Room;
                    changed = SeparateRooms(geometry, roomOf);
                }

                // Routes only get checked once objects have stopped changing, because every rebuild takes a while.
                if (!changed && !routesChecked)
                {
                    routesChecked = true;
                    changed = RepairRoutes(geometry);
                }
            });
            return changed;
        }

        static HashSet<string> NamesOf(MergeResult merged)
        {
            var names = new HashSet<string>();
            foreach (AddedObject o in merged.Added)
            {
                if (string.IsNullOrEmpty(o.Path)) return null;
                int slash = o.Path.LastIndexOf('/');
                names.Add(slash >= 0 ? o.Path.Substring(slash + 1) : o.Path);
            }
            return names;
        }

        /// <summary>
        /// An object the room planner placed on purpose, fitted or moved with its matched room. Its place is not the merge's
        /// guess, so the checks go easy on it (the hand merge never nudges what moves with its room).
        /// </summary>
        bool IsPlanned(long otherId)
        {
            return options.Fits.ContainsKey(otherId) || options.Keep.Contains(otherId) || (PlannedRooms != null && PlannedRooms.ContainsKey(otherId));
        }

        /// <summary>Whether an object ended up outside the room the planner put it in, or off every floor if the planner has no say.</summary>
        bool OutsideItsRoom(AddedThing a, SceneGeometry g, bool planned)
        {
            Vector3 centre = a.HasVisuals ? a.All.center : a.Go.transform.position;
            if (PlannedRooms != null && PlannedRooms.TryGetValue(a.OtherId, out Vector4 r) && r.x <= r.y)
                return centre.x < r.x - FloorMargin || centre.x > r.y + FloorMargin || centre.z < r.z - FloorMargin || centre.z > r.w + FloorMargin;
            // Placed by a matched room's own move: its centre only has to be near a floor, since long pieces reach past the room.
            if (PlannedRooms != null && PlannedRooms.ContainsKey(a.OtherId)) return !IsOverFloor(centre, g.Footprints, 2f * FloorMargin);
            return a.HasVisuals ? !IsOverBaseScene(a, g.Footprints) : !IsOverFloor(centre, g.Footprints);
        }

        bool FixObjects(SceneGeometry g, bool lastRound)
        {
            bool changed = false;
            var seenKinds = new Dictionary<string, List<AddedThing>>();

            foreach (AddedThing a in g.Added.OrderBy(x => x.OtherId))
            {
                baselines.TryGetValue(a.OtherId, out Baseline before);
                bool planned = IsPlanned(a.OtherId);
                before = before ?? new Baseline();

                if (HasBrokenAssets(a))
                {
                    LeaveOut(a, LeftOutReason.BrokenLinks);
                    changed = true;
                    continue;
                }

                // A grabbable or puzzle object is gameplay, not dressing, and an extra one can change how a puzzle plays.
                if (a.Go.GetComponentsInChildren<MonoBehaviour>(true).Any(s => s != null && IsGameplayScript(s) && g.BaseScriptTypes.Contains(s.GetType())))
                {
                    LeaveOut(a, LeftOutReason.GameplayObject);
                    changed = true;
                    continue;
                }

                // Two rooms can be shifted onto the same spot, which would stack identical dressing.
                // Pieces that sat on top of each other in the other scene already (a doubled pipe) are not a duplicate.
                if (!seenKinds.TryGetValue(a.Kind, out List<AddedThing> same)) seenKinds[a.Kind] = same = new List<AddedThing>();
                if (same.Any(s => ((s.Go.transform.position - a.Go.transform.position).sqrMagnitude < DuplicateDistance * DuplicateDistance && !SameInOther(s, a, before)) || IsExactTwin(s, a, before)))
                {
                    LeaveOut(a, LeftOutReason.Duplicate);
                    changed = true;
                    continue;
                }
                same.Add(a);

                if (!a.HasVisuals)
                {
                    Vector3 place = a.Go.transform.position;
                    if (!planned && g.BaseSolids.Any(s => s.Contains(place)))
                    {
                        LeaveOut(a, LeftOutReason.InsideBaseObject);
                        changed = true;
                    }
                    else if (OutsideItsRoom(a, g, planned))
                    {
                        LeaveOut(a, LeftOutReason.NothingNearby);
                        changed = true;
                    }
                    continue;
                }

                // Touching a door's clearance counts only if it did not already in the other scene, and planned objects may graze it.
                if (!before.InTheWay && IsInTheWay(a, g, planned ? PlannedInTheWay : ToleratedDepth))
                {
                    LeaveOut(a, LeftOutReason.InTheWay);
                    changed = true;
                    continue;
                }

                if (OutsideItsRoom(a, g, planned))
                {
                    LeaveOut(a, LeftOutReason.NothingNearby);
                    changed = true;
                    continue;
                }

                // Planned objects are tested against thick solids only: dressing sunk into a thin wall is flush with it, as in the other scene.
                float buried = BuriedShare(a.Visuals, planned ? g.ThickSolids : g.BaseSolids);
                if (buried >= MostlyBuried && buried > before.Buried + (planned ? PlannedBuriedMargin : 0.1f))
                {
                    LeaveOut(a, LeftOutReason.InsideBaseObject);
                    changed = true;
                    continue;
                }

                FixPlacement(a, before, g, buried, lastRound, planned, ref changed);
            }
            return changed;
        }

        /// <summary>Two objects that stood in the same spot in the other scene with the same rotation and scale: a pasted copy, not a pair of pieces.</summary>
        bool IsExactTwin(AddedThing x, AddedThing y, Baseline yBefore)
        {
            if (!baselines.TryGetValue(x.OtherId, out Baseline xBefore)) return false;
            if ((xBefore.Source - yBefore.Source).sqrMagnitude >= DuplicateDistance * DuplicateDistance) return false;
            Transform tx = x.Go.transform, ty = y.Go.transform;
            return Quaternion.Angle(tx.rotation, ty.rotation) < 0.5f && (tx.lossyScale - ty.lossyScale).sqrMagnitude < 0.0001f;
        }

        /// <summary>Whether two added objects were already within half a metre of each other in the other scene.</summary>
        bool SameInOther(AddedThing x, AddedThing y, Baseline yBefore)
        {
            if (!baselines.TryGetValue(x.OtherId, out Baseline xBefore)) return false;
            return (xBefore.Source - yBefore.Source).sqrMagnitude < SameSourceDistance * SameSourceDistance;
        }

        static bool HasBrokenAssets(AddedThing a)
        {
            foreach (Transform t in a.Go.GetComponentsInChildren<Transform>(true))
            {
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0) return true;
                if (PrefabUtility.IsPrefabAssetMissing(t.gameObject)) return true;
            }
            return false;
        }

        /// <summary>Tries each kind of placement correction. True if this object was changed or removed.</summary>
        bool FixPlacement(AddedThing a, Baseline before, SceneGeometry g, float buried, bool lastRound, bool planned, ref bool changed)
        {
            nudgeCounts.TryGetValue(a.OtherId, out int used);
            bool mayNudge = !lastRound && used < NudgesAllowed;

            // Resting on a floor or hanging from a ceiling: keep the same gap as in the other scene.
            // A planned object was put where the room fit says, and is not moved from there.
            bool rests = !planned && !float.IsNaN(before.GapBelow) && Mathf.Abs(before.GapBelow) <= RestingGap;
            bool hangs = !planned && !rests && !float.IsNaN(before.GapAbove) && Mathf.Abs(before.GapAbove) <= RestingGap;
            if (rests || hangs)
            {
                Vector3 towards = rests ? Vector3.down : Vector3.up;
                float was = rests ? before.GapBelow : before.GapAbove;
                float gap = Gap(a, g, towards);
                if (float.IsNaN(gap) || gap - was > LargestSettle)
                {
                    // In a room the planner matched, its support may simply be missing from the base scene, as in the hand merge.
                    if (PlannedRooms == null || !PlannedRooms.ContainsKey(a.OtherId))
                    {
                        LeaveOut(a, LeftOutReason.NothingToRestOn);
                        changed = true;
                        return true;
                    }
                    gap = was;
                }
                float correction = gap - was;
                if (Mathf.Abs(correction) > SettleTolerance && Mathf.Abs(correction) <= LargestSettle && mayNudge)
                {
                    Nudge(a, towards * correction);
                    settled++;
                    changed = true;
                    return true;
                }
            }

            // Pushed partly into something solid: move it clear by the shortest way, if that's a small move.
            if (Deepest(a.Visuals, g.BaseSolids, out Vector3 push, out Box worst))
            {
                float depth = push.magnitude;
                if (depth > ToleratedDepth && depth > before.Deepest + ToleratedDepth)
                {
                    float thickness = Thickness(a, push.normalized);
                    float most = planned ? PlannedNudge : LargestNudge;
                    if (mayNudge && depth <= most && depth <= thickness * MostOfThickness)
                    {
                        Nudge(a, push * 1.02f);
                        pushedClear++;
                        changed = true;
                        return true;
                    }
                }
            }

            // A long pipe with just its tip out of the far side of a wall can slide back until the tip is hidden.
            if (mayNudge && !planned && !before.PokesThrough && TipThroughWall(a.Visuals, g.BaseSolids, out Vector3 slide))
            {
                Nudge(a, slide);
                pushedClear++;
                changed = true;
                return true;
            }

            // What a nudge couldn't solve: going right through a wall, or visibly cutting into something.
            if (IsBadOverlap(a, before, g, buried, planned))
            {
                LeaveOut(a, LeftOutReason.ThroughSomething);
                changed = true;
                return true;
            }

            // Flicker: a face exactly on top of a base face, facing the same way.
            if (mayNudge && FlickerFace(a, g.BaseVisuals, out Vector3 normal))
            {
                Nudge(a, normal * FlickerNudge);
                flickerFixed++;
                changed = true;
                return true;
            }
            return false;
        }

        /// <summary>
        /// An overlap that would show, and wasn't there in the other scene. The end of a pipe tucked into a wall is
        /// hidden, so it's fine. The same pipe sticking out of the far side, or a crate cut in half by a thick block, isn't.
        /// A planned object gets more room: a tip of up to PlannedPoke out of the far side is accepted, and a deeper cut.
        /// </summary>
        static bool IsBadOverlap(AddedThing a, Baseline before, SceneGeometry g, float buried, bool planned)
        {
            // A planned pipe run is laid from room to room, so crossing the wall between them is what it is meant to do.
            bool run = planned && IsLongRun(a.Visuals);
            if (!run && !before.PokesThrough && PokesThrough(a.Visuals, g.BaseSolids, planned ? PlannedPoke : PokeDistance)) return true;
            if (!planned && buried >= PartlyBuriedLimit && buried > before.Buried + 0.1f) return true;
            if (!Deepest(a.Visuals, g.BaseSolids, out Vector3 push, out Box worst)) return false;
            float depth = push.magnitude;
            return worst.SmallestHalf > ThinSolid && depth > VisibleCut && depth > before.Deepest + (planned ? PlannedDepthMargin : ToleratedDepth);
        }

        /// <summary>A long thin horizontal object, such as a pipe: longer than 2.5 one way and under 1 the other two.</summary>
        static bool IsLongRun(List<Box> parts)
        {
            if (parts.Count == 0) return false;
            Bounds b = parts[0].World;
            foreach (Box p in parts) b.Encapsulate(p.World);
            Vector3 s = b.size;
            return s.y < 1f && ((s.x > 2.5f && s.z < 1f) || (s.z > 2.5f && s.x < 1f));
        }

        /// <summary>Whether part of an object sticks out of both sides of a wall or floor it passes through.</summary>
        static bool PokesThrough(List<Box> parts, List<Box> solids, float poke = PokeDistance)
        {
            foreach (Box part in parts)
                foreach (Box solid in solids)
                {
                    if (solid.SmallestHalf > ThinSolid || !part.World.Intersects(solid.World) || !part.Penetration(solid, out Vector3 push)) continue;

                    Vector3 normal = solid.Half.x <= solid.Half.y && solid.Half.x <= solid.Half.z ? solid.AxisX
                        : solid.Half.y <= solid.Half.z ? solid.AxisY : solid.AxisZ;
                    float reach = Mathf.Abs(Vector3.Dot(part.AxisX, normal)) * part.Half.x + Mathf.Abs(Vector3.Dot(part.AxisY, normal)) * part.Half.y + Mathf.Abs(Vector3.Dot(part.AxisZ, normal)) * part.Half.z;
                    float center = Vector3.Dot(part.Center - solid.Center, normal);
                    if (center - reach < -solid.SmallestHalf - poke && center + reach > solid.SmallestHalf + poke) return true;
                }
            return false;
        }

        /// <summary>
        /// Finds a part sticking out of both sides of a thin solid by only a little on one side, and the move that
        /// pulls that little bit back inside. A part that sticks out a long way on both sides really does go through.
        /// </summary>
        static bool TipThroughWall(List<Box> parts, List<Box> solids, out Vector3 slide)
        {
            slide = Vector3.zero;
            float smallest = LargestSlide;
            foreach (Box part in parts)
                foreach (Box solid in solids)
                {
                    if (solid.SmallestHalf > ThinSolid || !part.World.Intersects(solid.World) || !part.Penetration(solid, out Vector3 push)) continue;

                    Vector3 normal = solid.Half.x <= solid.Half.y && solid.Half.x <= solid.Half.z ? solid.AxisX
                        : solid.Half.y <= solid.Half.z ? solid.AxisY : solid.AxisZ;
                    float reach = Mathf.Abs(Vector3.Dot(part.AxisX, normal)) * part.Half.x + Mathf.Abs(Vector3.Dot(part.AxisY, normal)) * part.Half.y + Mathf.Abs(Vector3.Dot(part.AxisZ, normal)) * part.Half.z;
                    float center = Vector3.Dot(part.Center - solid.Center, normal);
                    float pastFar = center + reach - solid.SmallestHalf;
                    float pastNear = -(center - reach) - solid.SmallestHalf;
                    if (pastFar <= PokeDistance || pastNear <= PokeDistance) continue;

                    // Pull back the shorter end, and keep the part still mostly on its own side.
                    float shorter = Mathf.Min(pastFar, pastNear);
                    if (shorter >= smallest || shorter >= Mathf.Max(pastFar, pastNear) * 0.5f) continue;
                    smallest = shorter;
                    slide = (pastFar < pastNear ? -normal : normal) * (shorter + PokeDistance);
                }
            return slide != Vector3.zero;
        }

        /// <summary>Dressing from two rooms that moved differently can land on each other, which nothing in the other scene shows.</summary>
        bool SeparateRooms(SceneGeometry g, Dictionary<long, int> roomOf)
        {
            bool changed = false;
            List<AddedThing> ordered = g.Added.Where(a => a.Solids.Count > 0).OrderBy(a => a.OtherId).ToList();
            var removed = new HashSet<AddedThing>();
            for (int i = 0; i < ordered.Count; i++)
                for (int j = i + 1; j < ordered.Count; j++)
                {
                    AddedThing x = ordered[i], y = ordered[j];
                    if (removed.Contains(x) || removed.Contains(y)) continue;
                    roomOf.TryGetValue(x.OtherId, out int roomX);
                    roomOf.TryGetValue(y.OtherId, out int roomY);
                    if (roomX == roomY) continue;
                    if (!x.All.Intersects(y.All)) continue;
                    foreach (Box s in x.Solids)
                        foreach (Box t in y.Solids)
                            if (!removed.Contains(y) && s.World.Intersects(t.World) && s.Penetration(t, out Vector3 push) && push.magnitude > VisibleCut)
                            {
                                LeaveOut(y, LeftOutReason.Duplicate);
                                removed.Add(y);
                                changed = true;
                            }
                }
            return changed;
        }

        void Nudge(AddedThing a, Vector3 world)
        {
            if (!options.Nudges.TryGetValue(a.OtherId, out double[] held)) options.Nudges[a.OtherId] = held = new double[3];
            held[0] += world.x;
            held[1] += world.y;
            held[2] += world.z;
            nudgeCounts.TryGetValue(a.OtherId, out int used);
            nudgeCounts[a.OtherId] = used + 1;
        }

        void LeaveOut(AddedThing a, LeftOutReason reason)
        {
            options.LeaveOut[a.OtherId] = reason;
            options.Nudges.Remove(a.OtherId);
        }

        static float Thickness(AddedThing a, Vector3 direction)
        {
            Vector3 size = a.All.size;
            return Mathf.Abs(direction.x) * size.x + Mathf.Abs(direction.y) * size.y + Mathf.Abs(direction.z) * size.z;
        }

        static bool IsInTheWay(AddedThing a, SceneGeometry g, float depth)
        {
            foreach (Box mine in a.Solids)
            {
                foreach (Box other in g.Gameplay)
                    if (mine.World.Intersects(other.World) && mine.Penetration(other, out Vector3 push) && push.magnitude > depth && !IsOwn(a, other)) return true;
                foreach (Box spawn in g.SpawnClearance)
                    if (mine.World.Intersects(spawn.World) && mine.Penetration(spawn, out Vector3 push) && push.magnitude > depth && !IsOwn(a, spawn)) return true;
            }
            return false;
        }

        /// <summary>A gameplay box that belongs to the object itself (a door that is part of it), which does not count as in its way.</summary>
        static bool IsOwn(AddedThing a, Box other)
        {
            foreach (Box v in a.Visuals) if ((v.Center - other.Center).sqrMagnitude < 0.0001f) return true;
            foreach (Box s in a.Solids) if ((s.Center - other.Center).sqrMagnitude < 0.0001f) return true;
            return false;
        }

        static bool IsOverBaseScene(AddedThing a, List<Box> footprints)
        {
            // A long pipe can have its middle over a room and half its length out of the level, so test along its length.
            int over = 0, total = 0;
            for (int x = 0; x < 5; x++)
                for (int z = 0; z < 5; z++)
                {
                    total++;
                    var point = new Vector3(Mathf.Lerp(a.All.min.x, a.All.max.x, x / 4f), a.All.center.y, Mathf.Lerp(a.All.min.z, a.All.max.z, z / 4f));
                    if (IsOverFloor(point, footprints)) over++;
                }
            return over >= total * MostlyOverFloor;
        }

        static bool IsOverFloor(Vector3 point, List<Box> footprints, float margin = FloorMargin)
        {
            foreach (Box floor in footprints)
            {
                Bounds b = floor.World;
                if (point.x >= b.min.x - margin && point.x <= b.max.x + margin && point.z >= b.min.z - margin && point.z <= b.max.z + margin)
                    return true;
            }
            return false;
        }

        /// <summary>The share of an object's volume inside solid things, by sampling points through each part.</summary>
        static float BuriedShare(List<Box> parts, List<Box> solids)
        {
            float total = 0, hidden = 0;
            foreach (Box part in parts)
            {
                var nearby = solids.Where(s => s.World.Intersects(part.World)).ToList();
                int inside = 0, count = 0;
                foreach (Vector3 p in part.SamplePoints(4))
                {
                    count++;
                    if (nearby.Any(s => s.Contains(p))) inside++;
                }
                float volume = part.Volume;
                total += volume;
                hidden += volume * inside / count;
            }
            return total > 0 ? hidden / total : 0;
        }

        static bool Deepest(List<Box> parts, List<Box> solids, out Vector3 push, out Box worst)
        {
            push = Vector3.zero;
            worst = null;
            float deepest = 0;
            foreach (Box part in parts)
                foreach (Box solid in solids)
                {
                    if (!part.World.Intersects(solid.World) || !part.Penetration(solid, out Vector3 p)) continue;
                    if (p.magnitude > deepest)
                    {
                        deepest = p.magnitude;
                        push = p;
                        worst = solid;
                    }
                }
            return worst != null;
        }

        /// <summary>
        /// The gap between an object and the first thing below or above it. Negative means it's sunk in by that much.
        /// Not a number if there's nothing there. Big hollow shapes don't count, because only their box is known.
        /// </summary>
        static float Gap(AddedThing a, SceneGeometry g, Vector3 direction)
        {
            Vector3 start = a.All.center;
            float surface = direction.y < 0 ? a.All.min.y : a.All.max.y;
            float best = float.NaN;
            // A floor whose renderer is switched off still holds things up through its collider.
            IEnumerable<Box> others = g.BaseVisuals.Concat(g.BaseSolids).Concat(g.Added.Where(x => x != a).SelectMany(x => x.Visuals));
            foreach (Box box in others)
            {
                Bounds w = box.World;
                if (start.x < w.min.x || start.x > w.max.x || start.z < w.min.z || start.z > w.max.z) continue;
                if (box.SmallestHalf > 0.75f && w.size.y > 3f) continue;

                // Measure to the box's facing surface. A ray starting inside a box would otherwise report no distance.
                float facing = direction.y < 0 ? w.max.y : w.min.y;
                if (box.RayTo(new Vector3(start.x, facing - direction.y * 0.01f, start.z), direction) < 0) continue;
                float gap = direction.y < 0 ? surface - facing : facing - surface;
                if (gap < -SinkAllowed) continue;
                if (float.IsNaN(best) || gap < best) best = gap;
            }
            return best;
        }

        static bool FlickerFace(AddedThing a, List<Box> baseVisuals, out Vector3 normal)
        {
            normal = Vector3.zero;
            foreach (Box mine in a.Visuals)
            {
                Bounds grown = mine.World;
                grown.Expand(SameFaceDistance * 2);
                foreach (Box other in baseVisuals)
                {
                    if (!grown.Intersects(other.World)) continue;
                    if (SharesFace(mine, other, out normal)) return true;
                }
            }
            return false;
        }

        static bool SharesFace(Box a, Box b, out Vector3 normal)
        {
            normal = Vector3.zero;
            Vector3[] axesA = { a.AxisX, a.AxisY, a.AxisZ };
            float[] halfA = { a.Half.x, a.Half.y, a.Half.z };
            Vector3[] axesB = { b.AxisX, b.AxisY, b.AxisZ };
            float[] halfB = { b.Half.x, b.Half.y, b.Half.z };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    float dot = Vector3.Dot(axesA[i], axesB[j]);
                    if (Mathf.Abs(dot) < 0.999f) continue;
                    Vector3 axisB = dot > 0 ? axesB[j] : -axesB[j];
                    foreach (float side in new[] { 1f, -1f })
                    {
                        Vector3 n = axesA[i] * side;
                        Vector3 nB = axisB * side;
                        Vector3 pointA = a.Center + n * halfA[i];
                        Vector3 pointB = b.Center + nB * halfB[j];
                        if (Mathf.Abs(Vector3.Dot(pointA - pointB, n)) > SameFaceDistance) continue;
                        if (OverlapOnFace(a, b, i, n, pointA) < FlickerArea) continue;
                        normal = n;
                        return true;
                    }
                }
            return false;
        }

        static float OverlapOnFace(Box a, Box b, int axisIndex, Vector3 n, Vector3 onFace)
        {
            Vector3[] axesA = { a.AxisX, a.AxisY, a.AxisZ };
            float[] halfA = { a.Half.x, a.Half.y, a.Half.z };
            Vector3 u = axesA[(axisIndex + 1) % 3], v = axesA[(axisIndex + 2) % 3];
            float hu = halfA[(axisIndex + 1) % 3], hv = halfA[(axisIndex + 2) % 3];

            // Measure b's reach along a's two face directions, and the overlap with a's face.
            float reachU = Mathf.Abs(Vector3.Dot(b.AxisX, u)) * b.Half.x + Mathf.Abs(Vector3.Dot(b.AxisY, u)) * b.Half.y + Mathf.Abs(Vector3.Dot(b.AxisZ, u)) * b.Half.z;
            float reachV = Mathf.Abs(Vector3.Dot(b.AxisX, v)) * b.Half.x + Mathf.Abs(Vector3.Dot(b.AxisY, v)) * b.Half.y + Mathf.Abs(Vector3.Dot(b.AxisZ, v)) * b.Half.z;
            Vector3 between = b.Center - a.Center;
            float cu = Vector3.Dot(between, u), cv = Vector3.Dot(between, v);
            float overlapU = Mathf.Min(hu, cu + reachU) - Mathf.Max(-hu, cu - reachU);
            float overlapV = Mathf.Min(hv, cv + reachV) - Mathf.Max(-hv, cv - reachV);
            return overlapU <= 0 || overlapV <= 0 ? 0 : overlapU * overlapV;
        }

        // ---------------------------------------------------------------- the other scene, for comparison

        Dictionary<long, Baseline> MeasureOtherScene(MergeResult merged)
        {
            var found = new Dictionary<long, Baseline>();
            var ids = new Dictionary<long, long>();
            foreach (AddedObject o in merged.Added) ids[o.OtherId] = o.OtherId;

            WithScene(otherPath, scene =>
            {
                var everything = new SceneGeometry();
                everything.Load(scene, null);

                var added = new SceneGeometry();
                added.Load(scene, ids);

                foreach (AddedThing a in added.Added)
                {
                    var baseline = new Baseline { Source = a.Go.transform.position };
                    if (a.HasVisuals)
                    {
                        // Its own colliders are in that list too, so ignore anything that matches its own parts.
                        List<Box> notMine = everything.BaseSolids.Where(s => !a.Solids.Any(m => (m.Center - s.Center).sqrMagnitude < 0.0001f)).ToList();
                        baseline.Buried = BuriedShare(a.Visuals, notMine);
                        if (Deepest(a.Visuals, notMine, out Vector3 push, out Box worst)) baseline.Deepest = push.magnitude;
                        baseline.PokesThrough = PokesThrough(a.Visuals, notMine);
                        var view = new SceneGeometry();
                        view.BaseVisuals.AddRange(everything.BaseVisuals.Where(v => !a.Visuals.Any(m => (m.Center - v.Center).sqrMagnitude < 0.0001f)));
                        view.BaseSolids.AddRange(everything.BaseSolids.Where(v => !a.Solids.Any(m => (m.Center - v.Center).sqrMagnitude < 0.0001f)));
                        view.Gameplay.AddRange(everything.Gameplay);
                        view.SpawnClearance.AddRange(everything.SpawnClearance);
                        baseline.InTheWay = IsInTheWay(a, view, ToleratedDepth);
                        baseline.GapBelow = Gap(a, view, Vector3.down);
                        baseline.GapAbove = Gap(a, view, Vector3.up);
                    }
                    found[a.OtherId] = baseline;
                }
            });
            return found;
        }

        internal static void WithScene(string path, Action<Scene> work)
        {
            Scene already = SceneManager.GetSceneByPath(path);
            bool wasOpen = already.IsValid() && already.isLoaded;
            Scene scene = wasOpen ? already : EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                work(scene);
            }
            finally
            {
                if (!wasOpen) EditorSceneManager.CloseScene(scene, true);
            }
        }

        // ---------------------------------------------------------------- walkable routes

        bool RepairRoutes(SceneGeometry g)
        {
            WalkableRoutes.Result routes = WalkableRoutes.FindBlockers(g.Added);
            routeSummary = routes.Summary;
            if (routes.Blockers.Count == 0) return false;
            foreach (AddedThing blocker in routes.Blockers)
            {
                LeaveOut(blocker, LeftOutReason.BlocksPath);
                routesRepaired++;
            }
            routesChecked = false;
            return true;
        }

        string routeSummary = "Walkable routes were not checked.";

        // ---------------------------------------------------------------- final numbers

        /// <summary>Measures the finished scene and writes the report's summary of what was fixed.</summary>
        public void WriteNotes(string mergedPath, MergeResult merged)
        {
            var addedIds = new Dictionary<long, long>();
            foreach (AddedObject o in merged.Added) addedIds[o.MergedId] = o.OtherId;

            int missingScripts = 0, missingPrefabs = 0;
            var remaining = new List<string>();
            int tucked = 0;
            stillBuried = 0;
            stillOverlapping = 0;
            WithScene(mergedPath, scene =>
            {
                var g = new SceneGeometry { AddedNames = NamesOf(merged) };
                g.Load(scene, addedIds);
                if (g.Added.Count < merged.Added.Count)
                {
                    g = new SceneGeometry();
                    g.Load(scene, addedIds);
                }
                missingScripts = g.MissingScripts;
                missingPrefabs = g.MissingPrefabs;
                foreach (AddedThing a in g.Added)
                {
                    if (!a.HasVisuals) continue;
                    baselines.TryGetValue(a.OtherId, out Baseline before);
                    before = before ?? new Baseline();
                    bool planned = IsPlanned(a.OtherId);
                    float buried = BuriedShare(a.Visuals, planned ? g.ThickSolids : g.BaseSolids);
                    if (buried >= MostlyBuried && buried > before.Buried + (planned ? PlannedBuriedMargin : 0.1f))
                    {
                        stillBuried++;
                        remaining.Add(a.Go.name + ": " + Mathf.RoundToInt(buried * 100) + "% buried");
                    }
                    else if (IsBadOverlap(a, before, g, buried, planned))
                    {
                        stillOverlapping++;
                        remaining.Add(a.Go.name + ": still overlaps something, at " + a.Go.transform.position);
                    }
                    else if (Deepest(a.Visuals, g.BaseSolids, out Vector3 push, out Box worst) && push.magnitude > before.Deepest + ToleratedDepth)
                    {
                        tucked++;
                    }
                }
            });

            options.FixNotes.Clear();
            options.FixNotes.AddRange(remaining);
            options.FixNotes.Add("Ends tucked out of sight inside a wall or floor, left as they are: " + tucked);
            options.FixNotes.Add("Rounds of checking: " + rounds);
            options.FixNotes.Add("Moved clear of something solid: " + pushedClear);
            options.FixNotes.Add("Settled back onto a floor or ceiling: " + settled);
            options.FixNotes.Add("Flickering faces separated: " + flickerFixed);
            options.FixNotes.Add("Removed because they cut off a walkable route: " + routesRepaired);
            options.FixNotes.Add(routeSummary);
            options.FixNotes.Add("Missing scripts in the new scene: " + missingScripts + ". Missing prefabs: " + missingPrefabs + ".");
            options.FixNotes.Add("Added objects still mostly inside something solid: " + stillBuried + ". Still visibly overlapping or poking through: " + stillOverlapping + ".");
            options.FixNotes.Add("Not checked by any tool: jumps, scaling puzzles, and whether it looks good.");
            missing = missingScripts + missingPrefabs;
        }
    }
}
