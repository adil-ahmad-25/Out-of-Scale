using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Lights the open level from lamps that make sense for each room.
    //   Map Rooms                finds the walkable rooms (floor grid, split at doorways), writes a report and a
    //                            top-down map per floor to Temp/Captures/rooms_*.png. Changes nothing.
    //   Capture Lamp Models      close-up of one instance of each lamp model, Temp/Captures/model_*.png.
    public static class LevelLampLayout
    {
        const string ReportPath = "Temp/ClaudeCommands/LevelLampLayout.report";
        const string CaptureFolder = "Temp/Captures";
        const float Cell = 1f;              // grid spacing (m)
        const float MinHeadroom = 2.1f;     // floor needs this much space above it to count as walkable
        const float StepHeight = 0.35f;     // neighbouring cells within this height are the same floor
        const float WallCheckHeight = 1.1f; // a wall is anything blocking a ray at this height between cells
        const int MinRoomCells = 6;

        internal class Room
        {
            public int Id;
            public List<Vector2Int> Cells = new List<Vector2Int>();
            public float Floor, Ceiling;
            public Bounds Bounds;
            public Vector3 Centre;
        }

        internal class Grid
        {
            public Vector3 Origin;
            public int W, H;
            // per column: the walkable floors found, each with its ceiling
            public List<(float floor, float ceiling)>[,] Floors;
            public Dictionary<(int x, int z, int i), int> RoomOf = new Dictionary<(int, int, int), int>();
            public Vector3 World(int x, int z, float y) => new Vector3(Origin.x + (x + 0.5f) * Cell, y, Origin.z + (z + 0.5f) * Cell);
        }

        static Bounds LevelBounds(Scene scene)
        {
            var cols = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Collider>(false)).Where(c => c.enabled && !c.isTrigger).ToList();
            Bounds b = cols[0].bounds;
            foreach (var c in cols) b.Encapsulate(c.bounds);
            return b;
        }

        internal static Grid BuildGrid(Scene scene)
        {
            Physics.SyncTransforms();
            Bounds lb = LevelBounds(scene);
            var g = new Grid
            {
                Origin = new Vector3(Mathf.Floor(lb.min.x), lb.min.y, Mathf.Floor(lb.min.z)),
                W = Mathf.CeilToInt(lb.size.x / Cell) + 1,
                H = Mathf.CeilToInt(lb.size.z / Cell) + 1,
            };
            g.Floors = new List<(float, float)>[g.W, g.H];
            float top = lb.max.y + 1f;
            for (int x = 0; x < g.W; x++)
                for (int z = 0; z < g.H; z++)
                {
                    var list = new List<(float, float)>();
                    Vector3 start = g.World(x, z, top);
                    var hits = Physics.RaycastAll(start, Vector3.down, top - lb.min.y + 1f, ~0, QueryTriggerInteraction.Ignore);
                    foreach (var h in hits.OrderBy(h => h.point.y))
                    {
                        if (h.normal.y < 0.7f) continue;
                        if (!Physics.Raycast(h.point + Vector3.up * 0.05f, Vector3.up, out RaycastHit up, 15f, ~0, QueryTriggerInteraction.Ignore)) continue; // open sky: outdoors / roof
                        float headroom = up.point.y - h.point.y;
                        if (headroom < MinHeadroom) continue;
                        if (list.Any(f => Mathf.Abs(f.Item1 - h.point.y) < 0.2f)) continue;
                        list.Add((h.point.y, up.point.y));
                    }
                    g.Floors[x, z] = list;
                }
            return g;
        }

        static bool Connected(Grid g, int x, int z, float y, int nx, int nz, out int ni)
        {
            ni = -1;
            if (nx < 0 || nz < 0 || nx >= g.W || nz >= g.H) return false;
            var list = g.Floors[nx, nz];
            for (int i = 0; i < list.Count; i++)
            {
                if (Mathf.Abs(list[i].floor - y) > StepHeight) continue;
                Vector3 a = g.World(x, z, y + WallCheckHeight), b = g.World(nx, nz, list[i].floor + WallCheckHeight);
                if (Physics.Linecast(a, b, ~0, QueryTriggerInteraction.Ignore) || Physics.Linecast(b, a, ~0, QueryTriggerInteraction.Ignore)) return false;
                ni = i;
                return true;
            }
            return false;
        }

        static readonly Vector2Int[] N4 = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

        // Rooms: erode the walkable area by one cell so doorways close, label the cores, then grow them back
        internal static List<Room> FindRooms(Grid g)
        {
            var nodes = new List<(int x, int z, int i)>();
            var links = new Dictionary<(int, int, int), List<(int, int, int)>>();
            for (int x = 0; x < g.W; x++)
                for (int z = 0; z < g.H; z++)
                    for (int i = 0; i < g.Floors[x, z].Count; i++)
                    {
                        var key = (x, z, i);
                        nodes.Add(key);
                        var l = new List<(int, int, int)>();
                        foreach (var d in N4)
                            if (Connected(g, x, z, g.Floors[x, z][i].floor, x + d.x, z + d.y, out int ni)) l.Add((x + d.x, z + d.y, ni));
                        links[key] = l;
                    }
            // core = all 4 neighbours walkable and connected, and their neighbours too (erode by 1)
            var interior = new HashSet<(int, int, int)>(nodes.Where(n => links[n].Count == 4));
            var core = new HashSet<(int, int, int)>(interior.Where(n => links[n].All(interior.Contains)));

            var label = new Dictionary<(int, int, int), int>();
            int next = 0;
            foreach (var seed in core)
            {
                if (label.ContainsKey(seed)) continue;
                var q = new Queue<(int, int, int)>();
                q.Enqueue(seed);
                label[seed] = next;
                while (q.Count > 0)
                {
                    var n = q.Dequeue();
                    foreach (var m in links[n]) if (core.Contains(m) && !label.ContainsKey(m)) { label[m] = next; q.Enqueue(m); }
                }
                next++;
            }
            // grow labels back over the rest of the walkable cells (breadth-first, so doorways split evenly)
            var frontier = new Queue<(int, int, int)>(label.Keys);
            while (frontier.Count > 0)
            {
                var n = frontier.Dequeue();
                foreach (var m in links[n]) if (!label.ContainsKey(m)) { label[m] = label[n]; frontier.Enqueue(m); }
            }

            var rooms = new List<Room>();
            foreach (var grp in label.GroupBy(kv => kv.Value))
            {
                var cells = grp.Select(kv => kv.Key).ToList();
                if (cells.Count < MinRoomCells) continue;
                var r = new Room { Id = rooms.Count };
                var floors = cells.Select(c => g.Floors[c.Item1, c.Item2][c.Item3].floor).OrderBy(v => v).ToList();
                var ceils = cells.Select(c => g.Floors[c.Item1, c.Item2][c.Item3].ceiling).OrderBy(v => v).ToList();
                r.Floor = floors[floors.Count / 2];
                r.Ceiling = ceils[ceils.Count / 2];
                r.Cells = cells.Select(c => new Vector2Int(c.Item1, c.Item2)).ToList();
                var pts = cells.Select(c => g.World(c.Item1, c.Item2, g.Floors[c.Item1, c.Item2][c.Item3].floor)).ToList();
                r.Bounds = new Bounds(pts[0], Vector3.zero);
                foreach (var p in pts) r.Bounds.Encapsulate(p);
                r.Centre = pts.Aggregate(Vector3.zero, (a, b) => a + b) / pts.Count;
                foreach (var c in cells) g.RoomOf[c] = r.Id;
                rooms.Add(r);
            }
            return rooms;
        }

        [MenuItem("Tools/Out of Scale/Lighting/Map Rooms")]
        static void MapRoomsMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var g = BuildGrid(scene);
            var rooms = FindRooms(g);
            var sb = new StringBuilder();
            sb.AppendLine($"Grid {g.W}x{g.H} origin {g.Origin:F1}; rooms {rooms.Count}");

            var lamps = LampLights.FindLampsPublic(scene);
            foreach (var r in rooms.OrderBy(r => r.Floor).ThenBy(r => r.Centre.x))
            {
                var inside = lamps.Where(l => RoomAt(g, rooms, l.transform.position) == r).ToList();
                sb.AppendLine($"R{r.Id}: floor {r.Floor:F1} ceil {r.Ceiling:F1} (h {r.Ceiling - r.Floor:F1}) cells {r.Cells.Count} size {r.Bounds.size.x:F0}x{r.Bounds.size.z:F0} centre {r.Centre:F1} lamps [{string.Join(", ", inside.Select(l => l.name))}]");
            }
            // top-down maps, one per floor level band
            Directory.CreateDirectory(CaptureFolder);
            foreach (string old in Directory.GetFiles(CaptureFolder, "rooms_*.png")) File.Delete(old);
            var bands = rooms.Select(r => Mathf.Round(r.Floor / 3f) * 3f).Distinct().OrderBy(v => v).ToList();
            const int S = 8;
            foreach (float band in bands)
            {
                var tex = new Texture2D(g.W * S, g.H * S, TextureFormat.RGB24, false);
                var px = Enumerable.Repeat(new Color(0.08f, 0.08f, 0.08f), tex.width * tex.height).ToArray();
                foreach (var r in rooms.Where(r => Mathf.Round(r.Floor / 3f) * 3f == band))
                {
                    Random.InitState(r.Id * 7919);
                    Color c = Color.HSVToRGB(Random.value, 0.55f, 0.85f);
                    foreach (var cell in r.Cells)
                        for (int dx = 0; dx < S - 1; dx++) for (int dz = 0; dz < S - 1; dz++)
                                px[(cell.y * S + dz) * tex.width + cell.x * S + dx] = c;
                }
                foreach (var l in lamps)
                {
                    Vector3 p = l.transform.position;
                    if (Mathf.Abs(p.y - band) > 6f) continue;
                    int cx = Mathf.FloorToInt((p.x - g.Origin.x) / Cell) * S + S / 2, cz = Mathf.FloorToInt((p.z - g.Origin.z) / Cell) * S + S / 2;
                    for (int dx = -3; dx <= 3; dx++) for (int dz = -3; dz <= 3; dz++)
                        {
                            int X = cx + dx, Z = cz + dz;
                            if (X >= 0 && Z >= 0 && X < tex.width && Z < tex.height) px[Z * tex.width + X] = Color.white;
                        }
                }
                tex.SetPixels(px);
                tex.Apply();
                File.WriteAllBytes($"{CaptureFolder}/rooms_{band:00}.png", tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            sb.AppendLine($"maps: {string.Join(", ", bands.Select(b => $"rooms_{b:00}.png"))}  (x right, z up; white = existing lamp)");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        internal static Room RoomAt(Grid g, List<Room> rooms, Vector3 p)
        {
            int x = Mathf.FloorToInt((p.x - g.Origin.x) / Cell), z = Mathf.FloorToInt((p.z - g.Origin.z) / Cell);
            Room best = null;
            float bestD = float.MaxValue;
            for (int dx = -2; dx <= 2; dx++)
                for (int dz = -2; dz <= 2; dz++)
                {
                    int X = x + dx, Z = z + dz;
                    if (X < 0 || Z < 0 || X >= g.W || Z >= g.H) continue;
                    var list = g.Floors[X, Z];
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (p.y < list[i].floor - 0.5f || p.y > list[i].ceiling + 0.5f) continue;
                        if (!g.RoomOf.TryGetValue((X, Z, i), out int id)) continue;
                        float d = dx * dx + dz * dz;
                        if (d < bestD) { bestD = d; best = rooms[id]; }
                    }
                }
            return best;
        }

        // ---------------------------------------------------------------- relight

        const string LightFolder = "Assets/Out of Scale/3D Assets/Light/";
        const string LanternPath = "Assets/Out of Scale/3D Assets/Lmap.prefab";
        const float LanternScale = 0.39f;
        const string OldAddedRoot = "Added Lamps";
        const string NewRoot = "Level Lamps";
        static readonly Color Incandescent = new Color(1f, 0.82f, 0.58f);

        // What each lamp model gives off. Dim on purpose: pools of warm light, not flat brightness.
        class LampKind { public float Intensity, Range; public bool Shadows; public float Drop; }
        static readonly Dictionary<string, LampKind> Kinds = new Dictionary<string, LampKind>
        {
            { "Chandelier",    new LampKind { Intensity = 110f, Range = 13f, Shadows = true,  Drop = 0.35f } },
            { "WallLight",     new LampKind { Intensity = 34f, Range = 9f,   Shadows = true,  Drop = 0f } },
            { "WallLightHang", new LampKind { Intensity = 20f, Range = 7f,   Shadows = true,  Drop = 0f } },
            { "BegLamp",       new LampKind { Intensity = 4f,  Range = 3f,   Shadows = false, Drop = 0f } },
            { "StandLmap",     new LampKind { Intensity = 4f,  Range = 3f,   Shadows = false, Drop = 0f } },
            { "Lmap",          new LampKind { Intensity = 5f,  Range = 4f,   Shadows = false, Drop = 0f } },
        };

        // Layout rules
        const float ChandelierMaxCeiling = 7f;   // taller ceilings: a chandelier would float far overhead
        const float ChandelierMinWidth = 7f;     // narrower spaces are corridors or nooks: wall lamps only
        // wall lamps sit high on the wall, like the designer's lanterns: ~62% of the ceiling height, 3-4.2 m up
        static float SconceHeight(float floorY, float ceilY) => Mathf.Clamp((ceilY - floorY) * 0.62f, 3.0f, 4.2f);
        const float SconceSpacingWithChandelier = 6f, SconceSpacingAlone = 4.5f;
        const float MinWallRun = 2.5f;           // shorter stretches of solid wall get no lamp
        const int MaxSconcesPerRoom = 8, MaxTableLampsPerRoom = 2;
        internal const int MinLitRoomCells = 15;          // smaller areas borrow light from their neighbours
        const float LanternSpacing = 7f;

        static string KindOf(GameObject lamp) =>
            Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(lamp));

        static GameObject Asset(string kind) =>
            AssetDatabase.LoadAssetAtPath<GameObject>(kind == "Lmap" ? LanternPath : $"{LightFolder}{kind}.fbx");

        [MenuItem("Tools/Out of Scale/Lighting/Relight Level From Lamps")]
        static void RelightMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty)
            {
                File.WriteAllText(ReportPath, $"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again.");
                return;
            }
            Random.InitState(1234);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Relight Level From Lamps");

            // 1. clear: earlier generated lamps, then every light left in the scene
            foreach (var root in SceneOrganizer.FindAllAnywhere(scene, OldAddedRoot).Concat(SceneOrganizer.FindAllAnywhere(scene, NewRoot)).ToList())
            {
                sb.AppendLine($"deleted {root.name} ({root.transform.childCount} lamps)");
                Undo.DestroyObjectImmediate(root);
            }
            int removed = 0;
            foreach (var l in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => !SceneOrganizer.IsUnder(l.transform, "Sky World") && !SceneOrganizer.IsUnder(l.transform, MoonWindowLight.GroupName)).ToList()) // moonlight stays
            {
                RemoveLight(l);
                removed++;
            }
            sb.AppendLine($"removed {removed} lights");

            // 2. rooms, split indoors / outdoors
            var g = BuildGrid(scene);
            var rooms = FindRooms(g);
            var outdoor = new HashSet<Room>(rooms.Where(r => r.Cells.Count >= MinLitRoomCells && RoomIsOutdoor(g, r)));
            var designer = LampLights.FindLampsPublic(scene);
            sb.AppendLine($"{rooms.Count} rooms ({outdoor.Count} outdoors), {designer.Count} designer lamps");

            // 3. designer lamps get the light their model calls for
            var lightsAt = new List<(Vector3 pos, LampKind kind)>();
            var roomHas = new Dictionary<Room, HashSet<string>>();
            foreach (var lamp in designer)
            {
                string k = KindOf(lamp);
                if (!Kinds.TryGetValue(k, out var kind)) { sb.AppendLine($"  unknown lamp model {k} on {lamp.name}: skipped"); continue; }
                Vector3 p = AddLampLight(lamp, kind);
                lightsAt.Add((p, kind));
                var room = RoomAt(g, rooms, p);
                if (room != null) { if (!roomHas.TryGetValue(room, out var s)) roomHas[room] = s = new HashSet<string>(); s.Add(k); }
            }

            var newRoot = new GameObject(NewRoot);
            Undo.RegisterCreatedObjectUndo(newRoot, "Relight Level From Lamps");
            SceneOrganizer.PlaceInSection(newRoot, SceneOrganizer.Lighting);
            var counts = new Dictionary<string, int>();
            void Count(string k) => counts[k] = (counts.TryGetValue(k, out int c) ? c : 0) + 1;
            GameObject Add(string kind, Vector3 pos, Quaternion rot, string name)
            {
                var lamp = Place(Asset(kind), newRoot.transform, pos, rot, name);
                if (kind == "Lmap") lamp.transform.localScale = Vector3.one * LanternScale;
                if (kind == "Lmap" || kind == "BegLamp" || kind == "StandLmap")
                {
                    // stand it on the surface: base of the model at the target height
                    var rs = lamp.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length > 0)
                    {
                        float bottom = rs.Min(r => r.bounds.min.y);
                        lamp.transform.position += Vector3.up * (pos.y - bottom);
                    }
                }
                foreach (var own in lamp.GetComponentsInChildren<Light>(true)) RemoveLight(own); // the lantern prefab brings its own
                lightsAt.Add((AddLampLight(lamp, Kinds[kind]), Kinds[kind]));
                Count(kind);
                return lamp;
            }

            // 4. indoor rooms
            int tableToggle = 0;
            foreach (var room in rooms.Where(r => r.Cells.Count >= MinLitRoomCells && !outdoor.Contains(r)).OrderBy(r => r.Floor))
            {
                roomHas.TryGetValue(room, out var has);
                has = has ?? new HashSet<string>();
                float height = room.Ceiling - room.Floor;
                Vector2 size = new Vector2(room.Bounds.size.x + Cell, room.Bounds.size.z + Cell);
                float width = Mathf.Min(size.x, size.y), length = Mathf.Max(size.x, size.y);
                var added = new List<string>();

                // chandelier: centred in a proper room; two along the length of a big long room
                bool chandelierRoom = height <= ChandelierMaxCeiling && width >= ChandelierMinWidth;
                if (chandelierRoom && !has.Contains("Chandelier"))
                {
                    // an even grid of chandeliers: about one per 110 m², up to 2 along the length and 2 across
                    var spots = new List<Vector3>();
                    Vector3 c = new Vector3(room.Bounds.center.x, room.Floor, room.Bounds.center.z);
                    Vector3 along = size.x > size.y ? Vector3.right : Vector3.forward;
                    Vector3 across = size.x > size.y ? Vector3.forward : Vector3.right;
                    int want = Mathf.Clamp(Mathf.RoundToInt(room.Cells.Count / 110f), 1, 4);
                    int nAlong = want >= 2 ? 2 : 1, nAcross = want >= 4 && width >= 14f ? 2 : 1;
                    for (int i = 0; i < nAlong; i++)
                        for (int j = 0; j < nAcross; j++)
                            spots.Add(c + along * length * ((i + 0.5f) / nAlong - 0.5f) + across * width * ((j + 0.5f) / nAcross - 0.5f));
                    foreach (var s in spots)
                    {
                        Vector3 spot = NearestCell(g, room, s);
                        if ((spot - s).magnitude > 1.5f) continue; // centre isn't floor (L-shaped room): skip rather than hang off-centre
                        if (!ChandelierMount(spot, room, out Vector3 mount)) continue;
                        Add("Chandelier", mount, Quaternion.Euler(0f, size.x > size.y ? 0f : 90f, 0f), $"Chandelier R{room.Id}");
                        added.Add("Chandelier");
                    }
                }
                bool lit = added.Contains("Chandelier") || has.Contains("Chandelier");

                // wall lamps: evenly along each solid stretch of wall, centred, so they flank doors and windows
                string sconce = "WallLight";
                float spacing = lit ? SconceSpacingWithChandelier : SconceSpacingAlone;
                bool corridor = width < ChandelierMinWidth && length >= 2f * width;
                int placed = 0, runsUsed = 0;
                int maxHere = lit ? 4 : (height > ChandelierMaxCeiling ? 6 : 4);
                foreach (var run in WallRuns(g, room).OrderByDescending(r => r.length))
                {
                    if (placed >= maxHere || (lit && runsUsed >= 2)) break;
                    runsUsed++;
                    if (run.length < (lit ? 4f : MinWallRun)) continue;
                    if (corridor && Mathf.Abs(Vector3.Dot(run.normal, size.x > size.y ? Vector3.forward : Vector3.right)) < 0.7f) continue; // corridor: long walls only
                    int n = Mathf.Max(1, Mathf.FloorToInt(run.length / spacing));
                    for (int i = 0; i < n && placed < maxHere; i++)
                    {
                        float t = (i + 0.5f) / n;
                        Vector3 target = Vector3.Lerp(run.start, run.end, t);
                        var spot = run.spots.OrderBy(s => (s.pos - target).sqrMagnitude).First();
                        if ((spot.pos - target).magnitude > 0.8f) continue;
                        if (lightsAt.Any(q => (q.pos - spot.pos).sqrMagnitude < 2.5f * 2.5f)) continue;
                        Add(sconce, spot.pos, Quaternion.LookRotation(spot.normal, Vector3.up), $"{sconce} R{room.Id}");
                        added.Add(sconce);
                        placed++;
                    }
                }

                // table lamps: on the room's real desks and cabinets, set toward the back
                var tops = FurnitureTops(scene, room).Take(MaxTableLampsPerRoom);
                foreach (var top in tops)
                {
                    string kind = tableToggle++ % 2 == 0 ? "BegLamp" : "StandLmap";
                    Vector3 back = BackOfTop(top, room.Centre);
                    if (designer.Any(d => (d.transform.position - back).sqrMagnitude < 1.5f * 1.5f)) continue;
                    if (lightsAt.Any(q => (q.pos - back).sqrMagnitude < 1.5f * 1.5f)) continue;
                    Vector3 face = room.Centre - back; face.y = 0;
                    Add(kind, back, Quaternion.LookRotation(face.sqrMagnitude > 0.01f ? face.normalized : Vector3.forward), $"{kind} R{room.Id}");
                    added.Add(kind);
                }

                sb.AppendLine($"  R{room.Id} floor {room.Floor:F1} h {height:F1} {size.x:F0}x{size.y:F0} m{(corridor ? " corridor" : "")}: " +
                    (added.Count == 0 ? "nothing added" : string.Join(", ", added.GroupBy(a => a).Select(gr => $"{gr.Count()} {gr.Key}"))));
            }

            // 5. outdoor terraces and rooftops: lanterns on the floor along walls and railings
            foreach (var room in outdoor)
            {
                int n = 0;
                var spots = WallRuns(g, room, floorLevel: true).SelectMany(r => r.spots).ToList();
                foreach (var s in spots.OrderBy(s => s.pos.x).ThenBy(s => s.pos.z))
                {
                    if (n >= 6) break;
                    if (lightsAt.Any(q => (q.pos - s.pos).sqrMagnitude < LanternSpacing * LanternSpacing)) continue;
                    Vector3 p = s.pos + s.normal * 0.35f;
                    Add("Lmap", p, Quaternion.LookRotation(s.normal), $"Lantern R{room.Id}");
                    n++;
                }
                sb.AppendLine($"  R{room.Id} floor {room.Floor:F1} outdoors: {n} lanterns");
            }

            // 6. measure light on indoor floors; hang a wall lantern only where a patch would otherwise be near black
            var indoorCells = g.RoomOf.Where(kv => rooms[kv.Value].Cells.Count >= MinLitRoomCells && !outdoor.Contains(rooms[kv.Value]))
                .Where(kv => !IsOutdoor(g.World(kv.Key.x, kv.Key.z, g.Floors[kv.Key.x, kv.Key.z][kv.Key.i].floor))).ToList();
            var cells = indoorCells.Select(kv => g.World(kv.Key.x, kv.Key.z, g.Floors[kv.Key.x, kv.Key.z][kv.Key.i].floor) + Vector3.up * 0.4f).ToList();
            var ceilOf = indoorCells.Select(kv => g.Floors[kv.Key.x, kv.Key.z][kv.Key.i]).ToList();
            var E = new float[cells.Count];
            foreach (var s in lightsAt) AddIlluminance(cells, E, s.pos, s.kind.Intensity, s.kind.Range);
            int darkBefore = E.Count(e => e < DarkThreshold);
            int fill = 0;
            var tried = new HashSet<int>();
            while (fill < MaxFillLamps)
            {
                int bestIdx = DarkestPatch(cells, E, tried, out int score);
                if (bestIdx < 0 || score < MinDarkPatch) break;
                tried.Add(bestIdx);
                Vector3 c = cells[bestIdx];
                if (!NearestWallSpot(new Vector3(c.x, ceilOf[bestIdx].floor, c.z), ceilOf[bestIdx].floor, ceilOf[bestIdx].ceiling, out Vector3 wp, out Vector3 wn)) continue;
                if (lightsAt.Any(q => (q.pos - wp).sqrMagnitude < 3f * 3f)) continue;
                Add("WallLight", wp, Quaternion.LookRotation(wn, Vector3.up), "WallLight (fill)");
                AddIlluminance(cells, E, lightsAt[lightsAt.Count - 1].pos, Kinds["WallLight"].Intensity, Kinds["WallLight"].Range);
                fill++;
            }
            int darkAfter = E.Count(e => e < DarkThreshold);
            sb.AppendLine($"near-black indoor floor cells: {darkBefore} -> {darkAfter} of {cells.Count} after {fill} fill lamps");
            sb.AppendLine("added: " + string.Join(", ", counts.Select(kv => $"{kv.Value} {kv.Key}")));

            // 7. lamp meshes don't cast shadows (they would block their own light)
            foreach (var lamp in LampLights.FindLampsPublic(scene))
                foreach (var r in lamp.GetComponentsInChildren<Renderer>(true))
                    if (r.shadowCastingMode != ShadowCastingMode.Off)
                    {
                        Undo.RecordObject(r, "Relight Level From Lamps");
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                    }

            RenderSettings.sun = null;
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static void RemoveLight(Light l)
        {
            GameObject go = l.gameObject;
            bool onlyLight = go.transform.childCount == 0 && go.GetComponents<Component>().All(c => c is Transform || c is Light || c is UniversalAdditionalLightData);
            if (onlyLight && !PrefabUtility.IsPartOfPrefabInstance(go)) { Undo.DestroyObjectImmediate(go); return; }
            var data = go.GetComponent<UniversalAdditionalLightData>();
            if (data) Undo.DestroyObjectImmediate(data);
            Undo.DestroyObjectImmediate(l);
        }

        static Vector3 NearestCell(Grid g, Room room, Vector3 p) =>
            room.Cells.Select(c => g.World(c.x, c.y, room.Floor)).OrderBy(q => (q - p).sqrMagnitude).First();

        // Outdoors (rooftops, terraces under an overhang): rays from head height escape to open sky in several directions
        static bool IsOutdoor(Vector3 floorPoint)
        {
            Vector3 o = floorPoint + Vector3.up * 1.5f;
            int escapes = 0;
            for (int a = 0; a < 360; a += 45)
                foreach (float elev in new[] { 0f, 35f })
                {
                    Vector3 dir = Quaternion.Euler(-elev, a, 0) * Vector3.forward;
                    if (!Physics.Raycast(o, dir, 60f, ~0, QueryTriggerInteraction.Ignore)) escapes++;
                }
            return escapes > 3; // a window or open doorway lets one or two through; open air lets many
        }

        internal static bool RoomIsOutdoor(Grid g, Room room)
        {
            var sample = room.Cells.Where((c, i) => i % 3 == 0).ToList();
            int outside = sample.Count(c => IsOutdoor(g.World(c.x, c.y, room.Floor)));
            return outside > sample.Count * 0.4f;
        }

        const float DarkThreshold = 1.5f;   // rough floor illuminance below which a spot reads as black, not just dim
        const int MinDarkPatch = 12;        // dark cells within 4 m needed before a fill lamp is worth adding
        const int MaxFillLamps = 90;

        // URP point light falloff: intensity / d², faded to zero at range; only where the light can see the point
        static void AddIlluminance(List<Vector3> cells, float[] E, Vector3 lp, float intensity, float range)
        {
            float r2 = range * range;
            for (int i = 0; i < cells.Count; i++)
            {
                float d2 = (cells[i] - lp).sqrMagnitude;
                if (d2 > r2) continue;
                if (Physics.Linecast(lp, cells[i], ~0, QueryTriggerInteraction.Ignore)) continue;
                float f = d2 / r2;
                float window = Mathf.Clamp01(1f - f * f);
                E[i] += intensity / Mathf.Max(d2, 0.25f) * window * window;
            }
        }

        // Dark cell with the most dark cells within 4 m (spatial buckets keep this fast)
        static int DarkestPatch(List<Vector3> cells, float[] E, HashSet<int> tried, out int bestScore)
        {
            int bestIdx = -1;
            bestScore = 0;
            var buckets = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < cells.Count; i++)
            {
                if (E[i] >= DarkThreshold) continue;
                var key = (Mathf.FloorToInt(cells[i].x / 4f), Mathf.FloorToInt(cells[i].y / 2f), Mathf.FloorToInt(cells[i].z / 4f));
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<int>();
                list.Add(i);
            }
            foreach (var kv in buckets)
                foreach (int i in kv.Value)
                {
                    if (tried.Contains(i)) continue;
                    int score = 0;
                    for (int bx = -1; bx <= 1; bx++)
                        for (int by = -1; by <= 1; by++)
                            for (int bz = -1; bz <= 1; bz++)
                                if (buckets.TryGetValue((kv.Key.Item1 + bx, kv.Key.Item2 + by, kv.Key.Item3 + bz), out var nb))
                                    foreach (int j in nb)
                                        if (Mathf.Abs(cells[j].y - cells[i].y) < 1f && (cells[j] - cells[i]).sqrMagnitude < 16f) score++;
                    if (score > bestScore) { bestScore = score; bestIdx = i; }
                }
            return bestIdx;
        }

        // Closest solid wall within 4 m of a floor point that a wall lamp can hang on, at the standard height
        static bool NearestWallSpot(Vector3 floorPoint, float floorY, float ceilY, out Vector3 pos, out Vector3 normal)
        {
            pos = normal = default;
            float best = float.MaxValue;
            for (int a = 0; a < 360; a += 30)
            {
                Vector3 dir = Quaternion.Euler(0, a, 0) * Vector3.forward;
                if (WallSpotAlong(new Vector3(floorPoint.x, floorY, floorPoint.z), dir, 4f, false, SconceHeight(floorY, ceilY), out Vector3 p, out Vector3 n, out float d) && d < best)
                {
                    best = d;
                    pos = p;
                    normal = n;
                }
            }
            return best < float.MaxValue;
        }

        // A spot on solid wall (not a door, window or railing) along dir from a floor point, with room in front for the lamp
        static bool WallSpotAlong(Vector3 floorPoint, Vector3 dir, float maxDist, bool floorLevel, float wallMountH, out Vector3 pos, out Vector3 normal, out float dist)
        {
            pos = normal = default;
            dist = 0;
            float mountH = floorLevel ? 0.6f : wallMountH;
            Vector3 o = floorPoint + Vector3.up * mountH;
            if (!Physics.Raycast(o, dir, out RaycastHit hit, maxDist, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (Mathf.Abs(hit.normal.y) > 0.2f || Vector3.Dot(hit.normal, -dir) < 0.85f) return false;
            if (IsWindowOrGlass(hit.collider.transform)) return false; // a window's glass collider is not wall
            float[] checks = floorLevel ? new[] { 0.3f } : new[] { 1.0f, 1.7f, mountH - 0.5f, mountH + 0.5f };
            foreach (float h in checks)
                if (!Physics.Raycast(floorPoint + Vector3.up * h, dir, out RaycastHit other, hit.distance + 0.4f, ~0, QueryTriggerInteraction.Ignore) || Mathf.Abs(other.distance - hit.distance) > 0.2f)
                    return false;
            Vector3 n = new Vector3(hit.normal.x, 0, hit.normal.z).normalized;
            Vector3 p = hit.point + n * 0.01f;
            // room for the lamp (WallLight is ~0.9 m tall, 0.45 m deep) plus 0.4 m clear below it, so it never sits on a ledge or platform
            Vector3 box = floorLevel ? new Vector3(0.25f, 0.25f, 0.25f) : new Vector3(0.3f, 0.7f, 0.3f);
            Vector3 boxCentre = floorLevel ? p + n * 0.4f + Vector3.down * 0.25f : p + n * 0.33f + Vector3.down * 0.2f;
            if (Physics.CheckBox(boxCentre, box, Quaternion.LookRotation(n), ~0, QueryTriggerInteraction.Ignore)) return false;
            pos = floorLevel ? new Vector3(p.x, floorPoint.y, p.z) : p;
            normal = n;
            dist = hit.distance;
            return true;
        }

        static bool IsWindowOrGlass(Transform t)
        {
            for (; t != null && !SceneOrganizer.IsOrganizerGroup(t); t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("window") || n.Contains("glass")) return true;
            }
            return false;
        }

        class WallRun { public Vector3 normal, start, end; public float length; public List<(Vector3 pos, Vector3 normal)> spots = new List<(Vector3, Vector3)>(); }

        // The room's solid wall stretches: wall spots grouped by wall plane, split where a door/window/gap breaks them
        static List<WallRun> WallRuns(Grid g, Room room, bool floorLevel = false)
        {
            var spots = new List<(Vector3 pos, Vector3 normal)>();
            foreach (var c in room.Cells)
                foreach (var d in N4)
                {
                    Vector3 dir = new Vector3(d.x, 0, d.y);
                    if (WallSpotAlong(g.World(c.x, c.y, room.Floor), dir, 1.2f, floorLevel, SconceHeight(room.Floor, room.Ceiling), out Vector3 p, out Vector3 n, out _)) spots.Add((p, n));
                }
            var runs = new List<WallRun>();
            foreach (var plane in spots.GroupBy(s => (Mathf.RoundToInt(s.normal.x), Mathf.RoundToInt(s.normal.z), Mathf.RoundToInt(Vector3.Dot(s.pos, s.normal) / 0.3f))))
            {
                Vector3 n = new Vector3(plane.Key.Item1, 0, plane.Key.Item2).normalized;
                if (n == Vector3.zero) continue;
                Vector3 tangent = Vector3.Cross(Vector3.up, n);
                var sorted = plane.OrderBy(s => Vector3.Dot(s.pos, tangent)).ToList();
                WallRun cur = null;
                float last = 0;
                foreach (var s in sorted)
                {
                    float t = Vector3.Dot(s.pos, tangent);
                    if (cur == null || t - last > Cell * 1.5f)
                    {
                        cur = new WallRun { normal = n, start = s.pos };
                        runs.Add(cur);
                    }
                    cur.spots.Add(s);
                    cur.end = s.pos;
                    last = t;
                }
            }
            foreach (var r in runs) r.length = Vector3.Distance(r.start, r.end) + Cell;
            return runs;
        }

        struct TableTop { public Vector3 centre, size; public float y; }

        // Static desk/table tops in the room: flat surfaces 0.55-1.25 m above the floor, 0.5-4 m across, clear above,
        // and not part of anything the player can move or resize
        static List<TableTop> TableTops(Grid g, Room room)
        {
            const float step = 0.25f;
            var hits = new Dictionary<(int, int), float>();
            Bounds b = room.Bounds;
            for (float x = b.min.x - 0.5f; x <= b.max.x + 0.5f; x += step)
                for (float z = b.min.z - 0.5f; z <= b.max.z + 0.5f; z += step)
                {
                    Vector3 o = new Vector3(x, room.Floor + 1.6f, z);
                    if (!Physics.Raycast(o, Vector3.down, out RaycastHit h, 1.4f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    float above = h.point.y - room.Floor;
                    if (h.normal.y < 0.95f || above < 0.55f || above > 1.25f) continue;
                    if (h.collider.attachedRigidbody != null || h.collider.GetComponentInParent<ResizableObject>() || h.collider.GetComponentInParent<MoveableObject>()) continue;
                    if (RoomAtCell(g, room, new Vector3(x, room.Floor, z)) == false) continue;
                    hits[(Mathf.RoundToInt(x / step), Mathf.RoundToInt(z / step))] = h.point.y;
                }
            var tops = new List<TableTop>();
            var seen = new HashSet<(int, int)>();
            foreach (var start in hits.Keys)
            {
                if (seen.Contains(start)) continue;
                var q = new Queue<(int, int)>();
                var part = new List<(int, int)>();
                q.Enqueue(start);
                seen.Add(start);
                while (q.Count > 0)
                {
                    var c = q.Dequeue();
                    part.Add(c);
                    foreach (var d in N4)
                    {
                        var m = (c.Item1 + d.x, c.Item2 + d.y);
                        if (hits.ContainsKey(m) && !seen.Contains(m) && Mathf.Abs(hits[m] - hits[c]) < 0.04f) { seen.Add(m); q.Enqueue(m); }
                    }
                }
                float minX = part.Min(p => p.Item1) * step, maxX = part.Max(p => p.Item1) * step;
                float minZ = part.Min(p => p.Item2) * step, maxZ = part.Max(p => p.Item2) * step;
                Vector3 size = new Vector3(maxX - minX + step, 0, maxZ - minZ + step);
                if (size.x < 0.5f || size.z < 0.5f || size.x > 4f || size.z > 4f) continue;
                if (part.Count < size.x * size.z / (step * step) * 0.6f) continue; // ragged: clutter, not a tabletop
                float y = hits[part[0]];
                Vector3 centre = new Vector3((minX + maxX) / 2f, y, (minZ + maxZ) / 2f);
                if (Physics.CheckBox(centre + Vector3.up * 0.45f, new Vector3(0.2f, 0.4f, 0.2f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) continue;
                tops.Add(new TableTop { centre = centre, size = size, y = y });
            }
            return tops;
        }

        static readonly string[] FurnitureWords = { "desk", "table", "cabinet", "counter", "dresser", "nightstand" };

        // Desks, tables and cabinets standing in the room (found by name, so props without colliders count too)
        static List<TableTop> FurnitureTops(Scene scene, Room room)
        {
            var tops = new List<TableTop>();
            Bounds area = room.Bounds;
            area.Expand(new Vector3(1f, 0f, 1f));
            foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(false)))
            {
                string n = t.name.ToLowerInvariant();
                if (!FurnitureWords.Any(n.Contains) || n.Contains("carcass")) continue;
                if (t.parent != null && FurnitureWords.Any(w => t.parent.name.ToLowerInvariant().Contains(w))) continue; // count each piece once
                var rs = t.GetComponentsInChildren<Renderer>(false);
                if (rs.Length == 0) continue;
                Bounds b = rs[0].bounds;
                foreach (var r in rs) b.Encapsulate(r.bounds);
                float above = b.max.y - room.Floor;
                if (above < 0.55f || above > 1.4f || b.min.y > room.Floor + 0.3f) continue;
                if (b.center.x < area.min.x || b.center.x > area.max.x || b.center.z < area.min.z || b.center.z > area.max.z) continue;
                if (b.size.x < 0.5f || b.size.z < 0.4f) continue;
                tops.Add(new TableTop { centre = new Vector3(b.center.x, b.max.y, b.center.z), size = b.size, y = b.max.y });
            }
            return tops.OrderByDescending(t => t.size.x * t.size.z).ToList();
        }

        static bool RoomAtCell(Grid g, Room room, Vector3 p)
        {
            int x = Mathf.FloorToInt((p.x - g.Origin.x) / Cell), z = Mathf.FloorToInt((p.z - g.Origin.z) / Cell);
            return room.Cells.Contains(new Vector2Int(x, z));
        }

        // Point on the tabletop toward its back (the side facing away from the room centre), inset from the edge
        static Vector3 BackOfTop(TableTop top, Vector3 roomCentre)
        {
            Vector3 away = top.centre - roomCentre;
            away.y = 0;
            if (away.sqrMagnitude < 0.01f) return top.centre;
            away.Normalize();
            float ix = Mathf.Max(0f, top.size.x / 2f - 0.3f), iz = Mathf.Max(0f, top.size.z / 2f - 0.3f);
            return top.centre + new Vector3(away.x * ix, 0, away.z * iz);
        }

        static GameObject Place(GameObject asset, Transform parent, Vector3 pos, Quaternion rot, string name)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, "Relight Level From Lamps");
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, rot);
            return go;
        }

        static Vector3 AddLampLight(GameObject lamp, LampKind kind)
        {
            var go = new GameObject("Lamp Light");
            Undo.RegisterCreatedObjectUndo(go, "Relight Level From Lamps");
            go.transform.SetParent(lamp.transform, false);
            go.transform.position = LampLights.BulbPositionPublic(lamp) + Vector3.down * kind.Drop;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = Incandescent;
            l.intensity = kind.Intensity;
            l.range = kind.Range;
            l.shadows = kind.Shadows ? LightShadows.Soft : LightShadows.None;
            l.lightmapBakeType = LightmapBakeType.Baked;   // lamps are baked (Bake Lamps); re-bake after relighting
            if (kind.Shadows) l.shapeRadius = 0.08f;
            var data = go.AddComponent<UniversalAdditionalLightData>();
            var so = new SerializedObject(data);
            var tier = so.FindProperty("m_AdditionalLightsShadowResolutionTier");
            if (tier != null) { tier.intValue = 0; so.ApplyModifiedPropertiesWithoutUndo(); }
            return go.transform.position;
        }

        // Ceiling point above the spot with room for a chandelier (no pipes or beams in the way)
        static bool ChandelierMount(Vector3 spot, Room room, out Vector3 mount)
        {
            mount = default;
            foreach (Vector3 off in new[] { Vector3.zero, Vector3.right * 0.5f, Vector3.left * 0.5f, Vector3.forward * 0.5f, Vector3.back * 0.5f, Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
            {
                Vector3 from = spot + off + Vector3.up * 1.5f;
                if (!Physics.Raycast(from, Vector3.up, out RaycastHit hit, room.Ceiling - room.Floor + 0.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(hit.point.y - room.Ceiling) > 0.8f) continue; // hit a beam or pipe, not the ceiling
                Vector3 centre = hit.point + Vector3.down * 0.75f;
                if (Physics.CheckBox(centre, new Vector3(0.75f, 0.6f, 0.75f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) continue;
                mount = hit.point;
                return true;
            }
            return false;
        }

        // One view per room (the listed rooms, or a spread of 16): from the room cell farthest from the centre,
        // at eye height, looking at the centre. Temp/Captures/room_R<id>.png
        [MenuItem("Tools/Out of Scale/Lighting/Capture Room Views")]
        static void CaptureRoomsMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var g = BuildGrid(scene);
            var rooms = FindRooms(g);
            string listFile = "Temp/ClaudeCommands/rooms.list";
            List<Room> pick;
            if (File.Exists(listFile))
            {
                var ids = File.ReadAllText(listFile).Split(new[] { ',', ' ', '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
                pick = rooms.Where(r => ids.Contains(r.Id)).ToList();
            }
            else pick = rooms.Where(r => r.Cells.Count >= MinLitRoomCells).OrderBy(r => r.Floor).Where((r, i) => i % 4 == 0).Take(16).ToList();

            Directory.CreateDirectory(CaptureFolder);
            foreach (string old in Directory.GetFiles(CaptureFolder, "room_*.png")) File.Delete(old);
            var go = new GameObject("Room Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.fieldOfView = 80f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 500f;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            var rt = new RenderTexture(1280, 720, 24);
            var sb = new StringBuilder();
            try
            {
                foreach (var r in pick)
                {
                    var pts = r.Cells.Select(c => g.World(c.x, c.y, r.Floor)).ToList();
                    // stand away from the centre, but not against a wall
                    Vector3 stand = pts.OrderByDescending(p => (p - r.Centre).sqrMagnitude).Skip(pts.Count / 6).First();
                    Vector3 eye = stand + Vector3.up * 1.7f;
                    Vector3 target = r.Centre + Vector3.up * 2.2f;
                    cam.transform.position = eye;
                    cam.transform.LookAt(target);
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    File.WriteAllBytes($"{CaptureFolder}/room_R{r.Id}.png", tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    sb.AppendLine($"room_R{r.Id}.png floor {r.Floor:F1} h {r.Ceiling - r.Floor:F1} eye {eye:F1}");
                }
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(go);
            }
            File.WriteAllText(ReportPath, sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Lighting/Capture Lamp Models")]
        static void CaptureModelsMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var lamps = LampLights.FindLampsPublic(scene);
            var bySource = lamps.GroupBy(l => Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(l))).Select(gr => gr.First()).ToList();
            Directory.CreateDirectory(CaptureFolder);
            var go = new GameObject("Model Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.fieldOfView = 40f;
            cam.nearClipPlane = 0.01f;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            var lightGo = new GameObject("Model Capture Light") { hideFlags = HideFlags.HideAndDontSave };
            var key = lightGo.AddComponent<Light>();
            key.type = LightType.Point;
            key.intensity = 8f;
            key.range = 10f;
            var rt = new RenderTexture(640, 640, 24);
            var sb = new StringBuilder();
            try
            {
                foreach (var lamp in bySource)
                {
                    var rs = lamp.GetComponentsInChildren<Renderer>();
                    if (rs.Length == 0) continue;
                    Bounds b = rs[0].bounds;
                    foreach (var r in rs) b.Encapsulate(r.bounds);
                    float size = Mathf.Max(b.size.x, b.size.y, b.size.z);
                    Vector3 dir = (lamp.transform.forward + Vector3.down * 0.15f).normalized;
                    // look from the open side: pick the horizontal direction with the most free space
                    float bestFree = -1;
                    for (int a = 0; a < 360; a += 45)
                    {
                        Vector3 d = Quaternion.Euler(0, a, 0) * Vector3.forward;
                        float free = Physics.Raycast(b.center, d, out RaycastHit h, 10f) ? h.distance : 10f;
                        if (free > bestFree) { bestFree = free; dir = (d + Vector3.down * 0.15f).normalized; }
                    }
                    float dist = size / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) * 1.6f;
                    cam.transform.position = b.center + dir * dist;
                    cam.transform.LookAt(b.center);
                    lightGo.transform.position = cam.transform.position + Vector3.up * 0.3f;
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    string name = Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(lamp));
                    File.WriteAllBytes($"{CaptureFolder}/model_{name}.png", tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    sb.AppendLine($"model_{name}.png: {LampLights.PathOfPublic(lamp.transform)} size {b.size:F2} rot {lamp.transform.eulerAngles:F0} scale {lamp.transform.lossyScale:F2}");
                }
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(lightGo);
            }
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
