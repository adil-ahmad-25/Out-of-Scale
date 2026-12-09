using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Fits every ceiling fill light (rectangle / disc area lights) exactly to the room or hallway leg it is in.
    //   Inventory   lists the fill lights as they are now. Changes nothing.
    //   Fit         for each fill light: finds floor and ceiling around it, maps the walls on a 0.25 m grid (a wall
    //               blocks both 1 m above the floor and 0.5 m below the ceiling, so furniture, pipes, doors and
    //               windows don't count), takes the largest wall-free rectangle that contains the light, refines each
    //               edge to the real wall with rays, and sets the panel to that rectangle (3 cm in from the walls),
    //               centred, 5 cm under the lowest ceiling over it, facing down. Two lights in one L-shaped hallway take
    //               one leg each. Intensity from the fill strength (Temp/ClaudeCommands/roomfill.strength). No light is
    //               added or deleted. One Undo step; does NOT save.
    //   Check       independent checks of every panel: corners inside the room, every edge against a wall, ceiling
    //               right above every corner, no overlaps, facing down. Changes nothing.
    //   Contact Sheet   one picture per panel from below (panel drawn magenta), tiled into one image.
    public static class FillFit
    {
        const string ReportPath = "Temp/ClaudeCommands/FillFit.report";
        const float Cell = 0.25f, Reach = 20f, Margin = 0.03f, MaxIntensity = 20f;

        static List<Light> Fills(Scene scene) => scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
            .Where(l => l.type == LightType.Rectangle || l.type == LightType.Disc).OrderBy(l => Path(l.transform), System.StringComparer.Ordinal).ToList();

        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Inventory")]
        static void Inventory()
        {
            var fills = Fills(SceneManager.GetActiveScene());
            var sb = new StringBuilder($"fill lights: {fills.Count}\n");
            foreach (var g in fills.GroupBy(l => l.transform.parent ? Path(l.transform.parent) : "(root)")) sb.AppendLine($"  under {Clean(g.Key)}: {g.Count()}");
            foreach (var l in fills)
                sb.AppendLine($"  {l.name}: {l.type} {l.areaSize.x:0.00} x {l.areaSize.y:0.00} at {l.transform.position:F2} rot {l.transform.rotation.eulerAngles:F0} int {l.intensity:0.##} {l.lightmapBakeType} enabled {l.enabled && l.gameObject.activeInHierarchy}");
            Write(sb.ToString());
        }

        // ------------------------------------------------------------------ measuring

        struct Room { public float floorY, ceilY; public bool ok; public string note; }

        static bool WallCol(Collider c, float roomH)
        {
            if (c.isTrigger || c.attachedRigidbody != null) return false;
            var s = c.bounds.size;
            return Mathf.Max(s.x, Mathf.Max(s.y, s.z)) > 0.4f;   // pipe rings, bolts etc. never make walls
        }

        static readonly Collider[] buf = new Collider[64];
        static bool Blocked(Vector3 p, float roomH)
        {
            int n = Physics.OverlapBoxNonAlloc(p, new Vector3(Cell * 0.45f, 0.05f, Cell * 0.45f), buf, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (WallCol(buf[i], roomH)) return true;
            return false;
        }

        static float RayDist(Vector3 p, Vector3 d, float max, float roomH)
        {
            float best = max;
            foreach (var h in Physics.RaycastAll(p, d, max, ~0, QueryTriggerInteraction.Ignore))
                if (h.distance < best && WallCol(h.collider, roomH)) best = h.distance;
            return best;
        }

        // upper height of the wall test: 2.7 m up (partitions that stop below the ceiling still count; furniture
        // rarely reaches it), or 0.5 m under a low ceiling
        static float HighY(Room r) => r.floorY + Mathf.Min(2.7f, r.ceilY - r.floorY - 0.5f);

        static float Median(List<float> v) { v.Sort(); return v.Count == 0 ? float.NaN : v[v.Count / 2]; }

        static Room FloorCeil(Vector3 seed)
        {
            var floors = new List<float>(); var ceils = new List<float>();
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    Vector3 p = seed + new Vector3(i * 0.6f, 0f, j * 0.6f);
                    if (Physics.Raycast(p + Vector3.down * 0.3f, Vector3.down, out RaycastHit f, 40f, ~0, QueryTriggerInteraction.Ignore)) floors.Add(f.point.y);
                }
            var r = new Room();
            if (floors.Count < 3) { r.note = "no floor under it"; return r; }
            r.floorY = Median(floors);
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    Vector3 p = new Vector3(seed.x + i * 0.6f, r.floorY + 1.5f, seed.z + j * 0.6f);
                    if (Physics.Raycast(p, Vector3.up, out RaycastHit c, 40f, ~0, QueryTriggerInteraction.Ignore)) ceils.Add(c.point.y);
                }
            if (ceils.Count < 3) { r.note = "no ceiling over it"; return r; }
            r.ceilY = Median(ceils);
            r.ok = r.ceilY - r.floorY > 1.8f;
            if (!r.ok) r.note = $"room only {r.ceilY - r.floorY:0.0} m tall";
            return r;
        }

        class Grid
        {
            public int n; public float x0, z0; public bool[,] wall;
            public Vector3 World(int ix, int iz, float y) => new Vector3(x0 + (ix + 0.5f) * Cell, y, z0 + (iz + 0.5f) * Cell);
        }

        static Grid MapWalls(Vector3 seed, Room room)
        {
            var g = new Grid { n = Mathf.CeilToInt(2f * Reach / Cell) };
            g.x0 = seed.x - Reach; g.z0 = seed.z - Reach;
            g.wall = new bool[g.n, g.n];
            float lo = room.floorY + 1.0f, hi = HighY(room), h = room.ceilY - room.floorY;
            for (int ix = 0; ix < g.n; ix++)
                for (int iz = 0; iz < g.n; iz++)
                    g.wall[ix, iz] = Blocked(g.World(ix, iz, lo), h) && Blocked(g.World(ix, iz, hi), h);
            return g;
        }

        struct Rect { public int x0, x1, z0, z1; public int Area => (x1 - x0 + 1) * (z1 - z0 + 1); public bool Valid => x1 >= x0 && z1 >= z0; }

        // largest wall-free rectangles containing the seed cell: overall best, best longer along x, best longer along z
        static (Rect best, Rect alongX, Rect alongZ) Largest(Grid g, int sx, int sz)
        {
            int n = g.n;
            var L = new int[n]; var R = new int[n]; var ok = new bool[n];
            for (int z = 0; z < n; z++)
            {
                if (g.wall[sx, z]) continue;
                int a = sx, b = sx;
                while (a > 0 && !g.wall[a - 1, z]) a--;
                while (b < n - 1 && !g.wall[b + 1, z]) b++;
                L[z] = a; R[z] = b; ok[z] = true;
            }
            Rect best = default, ax = default, az = default; best.x1 = ax.x1 = az.x1 = -1;
            int lAcc = int.MinValue, rAcc = int.MaxValue;
            for (int t = sz; t >= 0 && ok[t]; t--)
            {
                lAcc = Mathf.Max(lAcc, L[t]); rAcc = Mathf.Min(rAcc, R[t]);
                int l = lAcc, r = rAcc;
                for (int b = sz; b < n && ok[b]; b++)
                {
                    if (b > sz) { l = Mathf.Max(l, L[b]); r = Mathf.Min(r, R[b]); }
                    var c = new Rect { x0 = l, x1 = r, z0 = t, z1 = b };
                    if (c.Area > (best.Valid ? best.Area : 0)) best = c;
                    bool longX = (r - l) >= (b - t);
                    if (longX && c.Area > (ax.Valid ? ax.Area : 0)) ax = c;
                    if (!longX && c.Area > (az.Valid ? az.Area : 0)) az = c;
                }
            }
            return (best, ax, az);
        }

        struct Box { public float xmin, xmax, zmin, zmax; public float W => xmax - xmin; public float D => zmax - zmin; }

        static Box ToBox(Grid g, Rect r) => new Box { xmin = g.x0 + r.x0 * Cell, xmax = g.x0 + (r.x1 + 1) * Cell, zmin = g.z0 + r.z0 * Cell, zmax = g.z0 + (r.z1 + 1) * Cell };

        static float IoU(Box a, Box b)
        {
            float w = Mathf.Min(a.xmax, b.xmax) - Mathf.Max(a.xmin, b.xmin), d = Mathf.Min(a.zmax, b.zmax) - Mathf.Max(a.zmin, b.zmin);
            if (w <= 0 || d <= 0) return 0f;
            float i = w * d; return i / (a.W * a.D + b.W * b.D - i);
        }

        // move each edge to the real wall: rays outward at 5 points along the edge, low and high; a wall is where both
        // heights hit (the farther of the two), median over the points; never more than 0.3 m in or 0.45 m out
        static Box Refine(Box b, Room room)
        {
            float lo = room.floorY + 1.0f, hi = HighY(room), h = room.ceilY - room.floorY;
            float Edge(Vector3 dir, float at, bool alongX)
            {
                var ds = new List<float>();
                for (int k = 1; k <= 5; k++)
                {
                    float f = Mathf.Lerp(0.15f, 0.85f, (k - 1) / 4f);
                    float x = alongX ? Mathf.Lerp(b.xmin, b.xmax, f) : at, z = alongX ? at : Mathf.Lerp(b.zmin, b.zmax, f);
                    Vector3 start = new Vector3(x, 0f, z) - dir * 0.3f;
                    float dl = RayDist(new Vector3(start.x, lo, start.z), dir, 1.05f, h), dh = RayDist(new Vector3(start.x, hi, start.z), dir, 1.05f, h);
                    ds.Add(Mathf.Max(dl, dh) - 0.3f);
                }
                return Mathf.Clamp(Median(ds), -0.3f, 0.45f);
            }
            var o = b;
            o.xmax = b.xmax + Edge(Vector3.right, b.xmax, false);
            o.xmin = b.xmin - Edge(Vector3.left, b.xmin, false);
            o.zmax = b.zmax + Edge(Vector3.forward, b.zmax, true);
            o.zmin = b.zmin - Edge(Vector3.back, b.zmin, true);
            return o;
        }

        // ------------------------------------------------------------------ fit

        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Undo Fit")]
        static void UndoFit()
        {
            var m = typeof(Undo).GetMethod("GetRecords", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                                           null, new[] { typeof(List<string>), typeof(List<string>) }, null);
            var u = new List<string>(); var r = new List<string>();
            m?.Invoke(null, new object[] { u, r });
            string top = u.Count > 0 ? u[u.Count - 1] : "";
            if (top != "Fit Fill Lights") { Write($"newest Undo step is '{top}', not the fit; nothing undone"); return; }
            Undo.PerformUndo();
            Write("undid 'Fit Fill Lights'");
        }

        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Fit")]
        static void Fit()
        {
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;   // ceilings and walls are one-sided meshes: rays from inside must still hit them
            try { FitInner(); } finally { Physics.queriesHitBackfaces = backfaces; }
        }

        static void FitInner()
        {
            Scene scene = SceneManager.GetActiveScene();
            Physics.SyncTransforms();
            float strength = 4f;
            const string sf = "Temp/ClaudeCommands/roomfill.strength";
            if (File.Exists(sf)) float.TryParse(File.ReadAllText(sf).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out strength);

            var fills = Fills(scene);
            var sb = new StringBuilder();
            var plan = new List<(Light l, Room room, Box box, Box alt, bool hasAlt, bool open)>();
            foreach (var l in fills)
            {
                Vector3 seed = l.transform.position;
                Room room = FloorCeil(seed);
                if (!room.ok) { sb.AppendLine($"  ! {l.name}: left as is ({room.note})"); continue; }
                var g = MapWalls(seed, room);
                int sx = Mathf.Clamp(Mathf.FloorToInt((seed.x - g.x0) / Cell), 0, g.n - 1), sz = Mathf.Clamp(Mathf.FloorToInt((seed.z - g.z0) / Cell), 0, g.n - 1);
                if (g.wall[sx, sz])
                {   // nearest free cell
                    int bestD = int.MaxValue, bx = sx, bz = sz;
                    for (int dx = -8; dx <= 8; dx++) for (int dz = -8; dz <= 8; dz++)
                        {
                            int x = sx + dx, z = sz + dz;
                            if (x < 0 || z < 0 || x >= g.n || z >= g.n || g.wall[x, z]) continue;
                            if (dx * dx + dz * dz < bestD) { bestD = dx * dx + dz * dz; bx = x; bz = z; }
                        }
                    if (bestD == int.MaxValue) { sb.AppendLine($"  ! {l.name}: left as is (inside a wall)"); continue; }
                    sx = bx; sz = bz;
                }
                var (best, ax, az) = Largest(g, sx, sz);
                if (!best.Valid) { sb.AppendLine($"  ! {l.name}: left as is (no free space)"); continue; }
                bool open = best.x0 == 0 || best.z0 == 0 || best.x1 == g.n - 1 || best.z1 == g.n - 1;
                Rect other = (best.x1 - best.x0) >= (best.z1 - best.z0) ? az : ax;
                plan.Add((l, room, ToBox(g, best), other.Valid ? ToBox(g, other) : default, other.Valid && other.Area >= best.Area / 4, open));
            }

            // two lights that found the same space: one takes the other leg (L-shaped hallways)
            var chosen = plan.Select(p => p.box).ToList();
            for (int i = 0; i < plan.Count; i++)
                for (int j = 0; j < i; j++)
                    if (Mathf.Abs(plan[i].room.floorY - plan[j].room.floorY) < 1f && IoU(chosen[i], chosen[j]) > 0.5f && plan[i].hasAlt && IoU(plan[i].alt, chosen[j]) < 0.3f)
                    { chosen[i] = plan[i].alt; sb.AppendLine($"  {plan[i].l.name}: shares a space with {plan[j].l.name}, takes the other leg"); }

            for (int i = 0; i < plan.Count; i++)
                for (int j = 0; j < i; j++)
                    if (Mathf.Abs(plan[i].room.floorY - plan[j].room.floorY) < 1f && IoU(chosen[i], chosen[j]) > 0.5f)
                        sb.AppendLine($"  ! {plan[i].l.name} and {plan[j].l.name} are in the same room (one fill per room): both fitted to it, neither deleted");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Fit Fill Lights");
            for (int i = 0; i < plan.Count; i++)
            {
                var p = plan[i];
                Box b = Refine(chosen[i], p.room);
                float w = b.W - 2f * Margin, d = b.D - 2f * Margin;
                // lowest ceiling over the panel (beams), 5 x 5 samples
                var cs = new List<float>();
                for (int a = 0; a < 5; a++) for (int c = 0; c < 5; c++)
                    {
                        Vector3 q = new Vector3(Mathf.Lerp(b.xmin + 0.1f, b.xmax - 0.1f, a / 4f), p.room.floorY + 1.5f, Mathf.Lerp(b.zmin + 0.1f, b.zmax - 0.1f, c / 4f));
                        if (Physics.Raycast(q, Vector3.up, out RaycastHit hit, 40f, ~0, QueryTriggerInteraction.Ignore)) cs.Add(hit.point.y);
                    }
                var near = cs.Where(y => Mathf.Abs(y - p.room.ceilY) < 0.75f).ToList();   // pipes, beams, chandeliers don't count
                float ceil = near.Count > 0 ? Median(near) : p.room.ceilY;
                Vector3 pos = new Vector3((b.xmin + b.xmax) / 2f, ceil - 0.05f, (b.zmin + b.zmax) / 2f);
                float hgt = Mathf.Max(ceil - 0.05f - (p.room.floorY + 1f), 0.5f);
                float intensity = Mathf.Min(strength / Mathf.Max(SumFF(w, d, hgt), 0.02f), MaxIntensity);

                var l = p.l;
                Undo.RecordObject(l, "Fit Fill Lights");
                Undo.RecordObject(l.transform, "Fit Fill Lights");
                string was = $"{l.areaSize.x:0.0} x {l.areaSize.y:0.0} at {l.transform.position:F1}";
                l.type = LightType.Rectangle;
                l.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(Vector3.down, Vector3.forward));
                l.areaSize = new Vector2(w, d);
                l.intensity = intensity;
                l.lightmapBakeType = LightmapBakeType.Baked;
                EditorUtility.SetDirty(l);
                sb.AppendLine($"  {l.name}: {was} -> {w:0.00} x {d:0.00} at {pos:F2}, room {p.room.ceilY - p.room.floorY:0.0} m tall, intensity {intensity:0.##}{(p.open ? "  (OPEN: no wall found within 20 m on a side)" : "")}");
            }
            Undo.CollapseUndoOperations(group);
            Write($"fill lights: {fills.Count}; fitted {plan.Count}; strength {strength:0.##}\n{sb}Not saved.");
        }

        // ∫ cos·cos / r² over the panel, seen from h below its centre (illuminance per unit radiance)
        static float SumFF(float w, float d, float h)
        {
            const int n = 16; float sum = 0f, dA = w / n * (d / n);
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
                {
                    float x = (i + 0.5f) / n * w - w / 2f, z = (j + 0.5f) / n * d - d / 2f, r2 = x * x + z * z + h * h;
                    sum += h * h / (r2 * r2) * dA;
                }
            return sum;
        }

        // ------------------------------------------------------------------ check

        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Check")]
        static void Check()
        {
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            try { CheckInner(); } finally { Physics.queriesHitBackfaces = backfaces; }
        }

        static void CheckInner()
        {
            Scene scene = SceneManager.GetActiveScene();
            Physics.SyncTransforms();
            var fills = Fills(scene);
            var sb = new StringBuilder();
            int pass = 0;
            var boxes = new List<(Light l, Box b, float y)>();
            foreach (var l in fills)
            {
                var issues = new List<string>();
                Vector3 c = l.transform.position;
                if (Vector3.Dot(l.transform.forward, Vector3.down) < 0.999f) issues.Add("not facing straight down");
                Vector3 right = l.transform.right, up = l.transform.up;   // area x / y axes
                float hw = l.areaSize.x / 2f, hd = l.areaSize.y / 2f;
                var b = new Box { xmin = c.x - Mathf.Abs(right.x * hw) - Mathf.Abs(up.x * hd), xmax = c.x + Mathf.Abs(right.x * hw) + Mathf.Abs(up.x * hd),
                                  zmin = c.z - Mathf.Abs(right.z * hw) - Mathf.Abs(up.z * hd), zmax = c.z + Mathf.Abs(right.z * hw) + Mathf.Abs(up.z * hd) };
                boxes.Add((l, b, c.y));
                Room room = FloorCeil(new Vector3(c.x, c.y - 0.2f, c.z));
                if (!room.ok) { issues.Add(room.note); }
                else
                {
                    float h = room.ceilY - room.floorY, hi = HighY(room), lo = room.floorY + 1f;
                    // 1 corners inside: from the centre to each corner (8 cm in) nothing wall-like at either height
                    foreach (var k in new[] { (b.xmin, b.zmin), (b.xmin, b.zmax), (b.xmax, b.zmin), (b.xmax, b.zmax) })
                    {
                        Vector3 corner = new Vector3(Mathf.MoveTowards(k.Item1, c.x, 0.08f), 0, Mathf.MoveTowards(k.Item2, c.z, 0.08f));
                        {   // a wall = blocked at both heights (same rule as the fit), so furniture and pipes don't count
                            Vector3 a = new Vector3(c.x, 0f, c.z), e = new Vector3(corner.x, 0f, corner.z);
                            float dist = (e - a).magnitude;
                            if (dist > 0.01f)
                            {
                                Vector3 dir = (e - a) / dist;
                                float dl = RayDist(new Vector3(a.x, lo, a.z), dir, dist, h), dh = RayDist(new Vector3(a.x, hi, a.z), dir, dist, h);
                                if (Mathf.Max(dl, dh) < dist - 0.35f) issues.Add($"corner ({k.Item1:0.0},{k.Item2:0.0}) behind a wall ({Mathf.Max(dl, dh):0.0} of {dist:0.0} m)");
                            }
                        }
                        // 3 ceiling right above the corner
                        if (Physics.Raycast(new Vector3(corner.x, c.y - 0.02f, corner.z), Vector3.up, out RaycastHit top, 2f, ~0, QueryTriggerInteraction.Ignore))
                        { if (top.distance > 0.4f) issues.Add($"corner ({k.Item1:0.0},{k.Item2:0.0}) ceiling {top.distance:0.00} m above (gap)"); }
                        else issues.Add($"corner ({k.Item1:0.0},{k.Item2:0.0}) no ceiling above");
                    }
                    // 2 each edge has a wall right behind it (within 0.25 m) at most sample points
                    foreach (var (dir, name) in new[] { (Vector3.right, "east"), (Vector3.left, "west"), (Vector3.forward, "north"), (Vector3.back, "south") })
                    {
                        int hits = 0;
                        for (int k = 0; k < 5; k++)
                        {
                            float f = Mathf.Lerp(0.15f, 0.85f, k / 4f);
                            float x = dir.x > 0 ? b.xmax : dir.x < 0 ? b.xmin : Mathf.Lerp(b.xmin, b.xmax, f);
                            float z = dir.z > 0 ? b.zmax : dir.z < 0 ? b.zmin : Mathf.Lerp(b.zmin, b.zmax, f);
                            Vector3 s = new Vector3(x, 0, z) - dir * 0.2f;
                            float dl = RayDist(new Vector3(s.x, lo, s.z), dir, 0.45f, h), dh = RayDist(new Vector3(s.x, hi, s.z), dir, 0.45f, h);
                            if (Mathf.Max(dl, dh) < 0.45f) hits++;
                        }
                        if (hits < 3) issues.Add($"{name} edge: wall behind it at only {hits}/5 points (opening or not tight)");
                    }
                }
                if (issues.Count == 0) pass++;
                else sb.AppendLine($"  {l.name} ({l.areaSize.x:0.0} x {l.areaSize.y:0.0} at {c:F1}): {string.Join("; ", issues)}");
            }
            // 4 overlaps on the same level
            for (int i = 0; i < boxes.Count; i++)
                for (int j = 0; j < i; j++)
                    if (Mathf.Abs(boxes[i].y - boxes[j].y) < 2f && IoU(boxes[i].b, boxes[j].b) > 0.02f)
                        sb.AppendLine($"  overlap: {boxes[i].l.name} and {boxes[j].l.name} ({IoU(boxes[i].b, boxes[j].b):P0})");
            Write($"fill lights checked: {fills.Count}; no issues: {pass}\n{sb}");
        }

        // ------------------------------------------------------------------ fix-up after the fit
        //   Fix Up   1 panels named in Temp/ClaudeCommands/fillfit.restore go back to their size and place in
        //              Temp/ClaudeCommands/fill_inventory_before.txt (spaces the fit can't read: no floor, open atrium)
        //            2 two panels on the same rectangle (two lights, one room): split it in half between them
        //            3 hallway legs overlapping at a corner: the leg that the overlap crosses fully is cut back so the
        //              two meet edge to edge
        //            4 a corner with no ceiling over it (opening, stairwell): edges pulled in until every corner has one
        //            then intensity recomputed from the fill strength. No light added or deleted. One Undo step; not saved.
        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Fix Up")]
        static void FixUp()
        {
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            try { FixUpInner(); } finally { Physics.queriesHitBackfaces = backfaces; }
        }

        static Box BoxOf(Light l)
        {
            Vector3 c = l.transform.position;
            return new Box { xmin = c.x - l.areaSize.x / 2f, xmax = c.x + l.areaSize.x / 2f, zmin = c.z - l.areaSize.y / 2f, zmax = c.z + l.areaSize.y / 2f };
        }

        static void SetBox(Light l, Box b, float y)
        {
            l.transform.SetPositionAndRotation(new Vector3((b.xmin + b.xmax) / 2f, y, (b.zmin + b.zmax) / 2f), Quaternion.LookRotation(Vector3.down, Vector3.forward));
            l.areaSize = new Vector2(b.W, b.D);
        }

        static bool CeilingOver(float x, float z, float y) =>
            Physics.Raycast(new Vector3(x, y - 0.02f, z), Vector3.up, out RaycastHit h, 2f, ~0, QueryTriggerInteraction.Ignore) && h.distance <= 0.4f;

        static void FixUpInner()
        {
            Scene scene = SceneManager.GetActiveScene();
            Physics.SyncTransforms();
            var fills = Fills(scene);
            var sb = new StringBuilder();
            float strength = 4f;
            const string sf = "Temp/ClaudeCommands/roomfill.strength";
            if (File.Exists(sf)) float.TryParse(File.ReadAllText(sf).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out strength);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Fix Up Fill Lights");
            foreach (var l in fills) { Undo.RecordObject(l, "Fix Up Fill Lights"); Undo.RecordObject(l.transform, "Fix Up Fill Lights"); }

            // 1 restore
            var restored = new HashSet<Light>();
            const string rf = "Temp/ClaudeCommands/fillfit.restore", inv = "Temp/ClaudeCommands/fill_inventory_before.txt";
            if (File.Exists(rf) && File.Exists(inv))
            {
                var names = File.ReadAllLines(rf).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                var rx = new System.Text.RegularExpressions.Regex(@"^\s+(.+?): Rectangle ([\d.]+) x ([\d.]+) at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)");
                foreach (var line in File.ReadAllLines(inv))
                {
                    var m = rx.Match(line);
                    if (!m.Success || !names.Contains(m.Groups[1].Value)) continue;
                    var ci = System.Globalization.CultureInfo.InvariantCulture;
                    float F(int i) => float.Parse(m.Groups[i].Value, ci);
                    var l = fills.FirstOrDefault(f => f.name == m.Groups[1].Value && !restored.Contains(f));
                    if (l == null) continue;
                    l.transform.SetPositionAndRotation(new Vector3(F(4), F(5), F(6)), Quaternion.LookRotation(Vector3.down, Vector3.forward));
                    l.areaSize = new Vector2(F(2), F(3));
                    restored.Add(l);
                    sb.AppendLine($"  {l.name}: restored to your {F(2):0.0} x {F(3):0.0} at ({F(4):0.0}, {F(5):0.0}, {F(6):0.0})");
                }
            }
            var work = fills.Where(l => !restored.Contains(l)).ToList();

            // 2 same rectangle -> split in half along the longer side
            for (int i = 0; i < work.Count; i++)
                for (int j = 0; j < i; j++)
                {
                    Box a = BoxOf(work[i]), b = BoxOf(work[j]);
                    if (Mathf.Abs(work[i].transform.position.y - work[j].transform.position.y) > 1f || IoU(a, b) < 0.8f) continue;
                    float y = work[j].transform.position.y;
                    Box h1 = b, h2 = b;
                    if (b.W >= b.D) { float mid = (b.xmin + b.xmax) / 2f; h1.xmax = mid - Margin; h2.xmin = mid + Margin; }
                    else { float mid = (b.zmin + b.zmax) / 2f; h1.zmax = mid - Margin; h2.zmin = mid + Margin; }
                    SetBox(work[j], h1, y); SetBox(work[i], h2, y);
                    sb.AppendLine($"  {work[j].name} + {work[i].name}: one room, split in half ({h1.W:0.0} x {h1.D:0.0} each)");
                }

            // 3 hallway corners: cut back the leg the overlap crosses fully
            for (int i = 0; i < work.Count; i++)
                for (int j = 0; j < i; j++)
                {
                    if (Mathf.Abs(work[i].transform.position.y - work[j].transform.position.y) > 1f) continue;
                    Box a = BoxOf(work[i]), b = BoxOf(work[j]);
                    float ix0 = Mathf.Max(a.xmin, b.xmin), ix1 = Mathf.Min(a.xmax, b.xmax), iz0 = Mathf.Max(a.zmin, b.zmin), iz1 = Mathf.Min(a.zmax, b.zmax);
                    if (ix1 - ix0 <= 0.05f || iz1 - iz0 <= 0.05f) continue;
                    bool Cut(Light l, Box r)
                    {
                        float y = l.transform.position.y;
                        bool fullZ = iz0 <= r.zmin + 0.3f && iz1 >= r.zmax - 0.3f, fullX = ix0 <= r.xmin + 0.3f && ix1 >= r.xmax - 0.3f;
                        if (fullZ && r.W > r.D) { if (ix0 - r.xmin > r.xmax - ix1) r.xmax = ix0 - Margin; else r.xmin = ix1 + Margin; }
                        else if (fullX && r.D > r.W) { if (iz0 - r.zmin > r.zmax - iz1) r.zmax = iz0 - Margin; else r.zmin = iz1 + Margin; }
                        else return false;
                        if (r.W < 0.5f || r.D < 0.5f) return false;
                        SetBox(l, r, y); return true;
                    }
                    // cut the longer leg (keeps the corner square with the shorter one)
                    bool aLonger = Mathf.Max(a.W, a.D) >= Mathf.Max(b.W, b.D);
                    bool done = aLonger ? (Cut(work[i], a) || Cut(work[j], b)) : (Cut(work[j], b) || Cut(work[i], a));
                    sb.AppendLine(done ? $"  {work[i].name} / {work[j].name}: overlapped at a corner, now meet edge to edge" : $"  ! {work[i].name} / {work[j].name}: overlap left (not a hallway corner)");
                }

            // 4 corners without ceiling: pull edges in (0.25 m steps, at most 40% per side)
            foreach (var l in work)
            {
                Box b = BoxOf(l), start = b; float y = l.transform.position.y;
                for (int step = 0; step < 40; step++)
                {
                    bool c00 = CeilingOver(b.xmin + 0.08f, b.zmin + 0.08f, y), c01 = CeilingOver(b.xmin + 0.08f, b.zmax - 0.08f, y);
                    bool c10 = CeilingOver(b.xmax - 0.08f, b.zmin + 0.08f, y), c11 = CeilingOver(b.xmax - 0.08f, b.zmax - 0.08f, y);
                    if (c00 && c01 && c10 && c11) break;
                    if (!c00 && !c01 && b.W > start.W * 0.6f) b.xmin += Cell;
                    else if (!c10 && !c11 && b.W > start.W * 0.6f) b.xmax -= Cell;
                    else if (!c00 && !c10 && b.D > start.D * 0.6f) b.zmin += Cell;
                    else if (!c01 && !c11 && b.D > start.D * 0.6f) b.zmax -= Cell;
                    else if (!c00 || !c01 || !c10 || !c11) { if (b.W >= b.D) { if (!c00 || !c01) b.xmin += Cell; else b.xmax -= Cell; } else { if (!c00 || !c10) b.zmin += Cell; else b.zmax -= Cell; } }
                }
                if (Mathf.Abs(b.W - start.W) > 0.01f || Mathf.Abs(b.D - start.D) > 0.01f)
                { SetBox(l, b, y); sb.AppendLine($"  {l.name}: opening in the ceiling, panel pulled in to {b.W:0.0} x {b.D:0.0}"); }
            }

            // intensity for everyone from the strength
            foreach (var l in fills)
            {
                Vector3 c = l.transform.position;
                Room room = FloorCeil(c + Vector3.down * 0.2f);
                float floorY = room.ok ? room.floorY : c.y - 5f;
                float hgt = Mathf.Max(c.y - (floorY + 1f), 0.5f);
                l.intensity = Mathf.Min(strength / Mathf.Max(SumFF(l.areaSize.x, l.areaSize.y, hgt), 0.02f), MaxIntensity);
                EditorUtility.SetDirty(l);
            }
            Undo.CollapseUndoOperations(group);
            Write($"fix-up of {fills.Count} fill lights, strength {strength:0.##}\n{sb}Not saved.");
        }

        //   Adjust   per-room changes from Temp/ClaudeCommands/fillfit.adjust, one "name|factor" per line: the fill's
        //   intensity is multiplied by factor; factor 0 removes that fill. One Undo step; does NOT save.
        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Adjust")]
        static void Adjust()
        {
            var fills = Fills(SceneManager.GetActiveScene());
            var sb = new StringBuilder();
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Adjust Fill Lights");
            foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/fillfit.adjust"))
            {
                var p = line.Split('|'); if (p.Length != 2) continue;
                float f = float.Parse(p[1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                var match = fills.Where(l => l != null && l.name == p[0].Trim()).ToList();
                if (match.Count != 1) { sb.AppendLine($"  {p[0]}: {match.Count} matches, skipped"); continue; }
                var l = match[0];
                if (f <= 0f) { sb.AppendLine($"  {l.name}: removed (was {l.intensity:0.##})"); Undo.DestroyObjectImmediate(l.gameObject); continue; }
                Undo.RecordObject(l, "Adjust Fill Lights");
                float was = l.intensity; l.intensity *= f; EditorUtility.SetDirty(l);
                sb.AppendLine($"  {l.name}: intensity {was:0.##} -> {l.intensity:0.##}");
            }
            Undo.CollapseUndoOperations(group);
            Write("fill adjust\n" + sb + "Not saved.");
        }

        //   Floor Light   under each fill panel: what floor it lights, whether that floor is lightmapped, the baked light
        //   on it (lightmap texel, linear), and the floor material's albedo. Changes nothing.
        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Floor Light")]
        static void FloorLight()
        {
            bool back = Physics.queriesHitBackfaces; Physics.queriesHitBackfaces = false;
            var sb = new StringBuilder();
            var cache = new Dictionary<int, Texture2D>();
            try
            {
                foreach (var l in Fills(SceneManager.GetActiveScene()))
                {
                    Vector3 c = l.transform.position;
                    var hits = Physics.RaycastAll(c + Vector3.down * 0.1f, Vector3.down, 40f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance);
                    RaycastHit hit = hits.FirstOrDefault(h => h.collider.GetComponent<Renderer>() != null);
                    if (hit.collider == null) { sb.AppendLine($"  {l.name}: no floor renderer below"); continue; }
                    var r = hit.collider.GetComponent<Renderer>();
                    string light = "probe-lit";
                    if (r.lightmapIndex >= 0 && r.lightmapIndex < LightmapSettings.lightmaps.Length)
                    {
                        if (!cache.TryGetValue(r.lightmapIndex, out var tex))
                        {
                            var src = LightmapSettings.lightmaps[r.lightmapIndex].lightmapColor;
                            var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                            Graphics.Blit(src, rt); RenderTexture.active = rt;
                            tex = new Texture2D(src.width, src.height, TextureFormat.RGBAFloat, false, true);
                            tex.ReadPixels(new UnityEngine.Rect(0, 0, src.width, src.height), 0, 0); tex.Apply();
                            RenderTexture.active = null; RenderTexture.ReleaseTemporary(rt); cache[r.lightmapIndex] = tex;
                        }
                        Vector2 uv = hit.lightmapCoord;
                        Color px = tex.GetPixelBilinear(uv.x, uv.y);
                        light = $"lightmap {px.r:0.00} {px.g:0.00} {px.b:0.00} (lum {0.2126f * px.r + 0.7152f * px.g + 0.0722f * px.b:0.00})";
                    }
                    var m = r.sharedMaterial; Color alb = m == null ? Color.black : m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.color : Color.white;
                    string tx = m != null && m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") ? m.GetTexture("_BaseMap").name : "-";
                    sb.AppendLine($"  {l.name}: floor {r.name} {hit.distance:0.0} m below, {light}; material {(m ? m.name : "-")} tint {alb.r:0.00} {alb.g:0.00} {alb.b:0.00} tex {tx}");
                }
            }
            finally { Physics.queriesHitBackfaces = back; foreach (var t in cache.Values) Object.DestroyImmediate(t); }
            Write("floor light under each fill panel\n" + sb);
        }

        //   Floor Grid   Temp/ClaudeCommands/floorgrid.txt "x0 x1 z0 z1 ytop step": samples the floor straight down on a
        //   grid and prints the baked light (lightmap luminance) as a map, plus each floor renderer's bake setup.
        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Floor Grid")]
        static void FloorGrid()
        {
            var a = File.ReadAllText("Temp/ClaudeCommands/floorgrid.txt").Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries)
                        .Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            float x0 = a[0], x1 = a[1], z0 = a[2], z1 = a[3], top = a[4], st = a[5];
            var cache = new Dictionary<int, Texture2D>();
            var rs = new Dictionary<Renderer, List<float>>();
            var sb = new StringBuilder($"floor grid x {x0}..{x1}, z {z0}..{z1} (rows = z, top row = z1), step {st}: lightmap luminance, '.' <0.05, '-' no lightmap (probe-lit), ' ' nothing hit\n");
            try
            {
                for (float z = z1; z >= z0; z -= st)
                {
                    var row = new StringBuilder();
                    for (float x = x0; x <= x1; x += st)
                    {
                        var hs = Physics.RaycastAll(new Vector3(x, top, z), Vector3.down, 30f, ~0, QueryTriggerInteraction.Ignore)
                                        .Where(q => q.normal.y > 0.7f && q.collider.GetComponent<Renderer>() != null).OrderBy(q => q.distance).ToArray();
                        if (hs.Length == 0) { row.Append("    "); continue; }
                        RaycastHit h = hs[0];
                        var r = h.collider.GetComponent<Renderer>();
                        if (r == null || r.lightmapIndex < 0 || r.lightmapIndex >= LightmapSettings.lightmaps.Length) { row.Append("  - "); if (r) Add(rs, r, -1); continue; }
                        if (!cache.TryGetValue(r.lightmapIndex, out var tex))
                        {
                            var src = LightmapSettings.lightmaps[r.lightmapIndex].lightmapColor;
                            var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                            Graphics.Blit(src, rt); RenderTexture.active = rt;
                            tex = new Texture2D(src.width, src.height, TextureFormat.RGBAFloat, false, true);
                            tex.ReadPixels(new UnityEngine.Rect(0, 0, src.width, src.height), 0, 0); tex.Apply();
                            RenderTexture.active = null; RenderTexture.ReleaseTemporary(rt); cache[r.lightmapIndex] = tex;
                        }
                        Color px = tex.GetPixelBilinear(h.lightmapCoord.x, h.lightmapCoord.y);
                        float lum = 0.2126f * px.r + 0.7152f * px.g + 0.0722f * px.b;
                        Add(rs, r, lum);
                        row.Append(lum < 0.05f ? "  . " : $"{Mathf.Min(lum, 9.9f),4:0.0}");
                    }
                    sb.AppendLine($"z {z,6:0.0} |{row}");
                }
            }
            finally { foreach (var t in cache.Values) Object.DestroyImmediate(t); }
            sb.AppendLine("floor renderers hit:");
            foreach (var kv in rs)
            {
                var r = kv.Key;
                sb.AppendLine($"  {r.name} ({(r.sharedMaterial ? r.sharedMaterial.name : "-")}) at {r.bounds.center:F1} size {r.bounds.size:F1}: GI {GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)}, lightmap {r.lightmapIndex}, scale {(r is MeshRenderer mr ? mr.scaleInLightmap : 0):0.##}, samples {kv.Value.Count}, mean {(kv.Value.Any(v => v >= 0) ? kv.Value.Where(v => v >= 0).Average() : -1):0.00}");
            }
            Write(sb.ToString());
        }

        static void Add(Dictionary<Renderer, List<float>> d, Renderer r, float v) { if (!d.TryGetValue(r, out var l)) d[r] = l = new List<float>(); l.Add(v); }

        //   Room Views   one eye-height picture per fill-lit room (from a corner of the panel, looking across the room,
        //   post-processing on, like the game), tiled into Temp/ClaudeCommands/room_views.png.
        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Room Views")]
        static void RoomViews()
        {
            Scene scene = SceneManager.GetActiveScene();
            var fills = Fills(scene);
            const int tw = 480, th = 270; int cols = 5, rows = Mathf.CeilToInt(fills.Count / (float)cols);
            var sheet = new Texture2D(cols * tw, rows * th, TextureFormat.RGB24, false);
            var go = new GameObject("Room View Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.fieldOfView = 80f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 200f;
            UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam).renderPostProcessing = true;
            var rt = new RenderTexture(tw, th, 24, RenderTextureFormat.ARGB32);
            var sb = new StringBuilder();
            try
            {
                for (int i = 0; i < fills.Count; i++)
                {
                    var l = fills[i]; Box b = BoxOf(l); Vector3 c = l.transform.position;
                    float floor = Physics.Raycast(c + Vector3.down * 0.2f, Vector3.down, out RaycastHit f, 40f, ~0, QueryTriggerInteraction.Ignore) ? f.point.y : c.y - 4f;
                    Vector3 eye = new Vector3(Mathf.Lerp(b.xmin, b.xmax, 0.12f), floor + 1.7f, Mathf.Lerp(b.zmin, b.zmax, 0.12f));
                    Vector3 look = new Vector3(b.xmax, floor + 1.4f, b.zmax);
                    cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));
                    cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                    var tile = new Texture2D(tw, th, TextureFormat.RGB24, false);
                    tile.ReadPixels(new UnityEngine.Rect(0, 0, tw, th), 0, 0); tile.Apply();
                    sheet.SetPixels((i % cols) * tw, (rows - 1 - i / cols) * th, tw, th, tile.GetPixels());
                    Object.DestroyImmediate(tile);
                    sb.AppendLine($"  {i + 1} (row {i / cols + 1}, col {i % cols + 1}): {l.name}");
                }
                sheet.Apply();
                File.WriteAllBytes("Temp/ClaudeCommands/room_views.png", sheet.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = null; cam.targetTexture = null;
                Object.DestroyImmediate(rt); Object.DestroyImmediate(go); Object.DestroyImmediate(sheet);
            }
            Write($"Temp/ClaudeCommands/room_views.png: {fills.Count} rooms\n{sb}");
        }

        // ------------------------------------------------------------------ pictures

        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Contact Sheet")]
        static void ContactSheet()
        {
            Scene scene = SceneManager.GetActiveScene();
            var fills = Fills(scene);
            const int tw = 384, th = 288;
            int cols = 6, rows = Mathf.CeilToInt(fills.Count / (float)cols);
            var sheet = new Texture2D(cols * tw, Mathf.Max(rows, 1) * th, TextureFormat.RGB24, false);
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.HideAndDontSave };
            mat.SetColor("_BaseColor", new Color(1f, 0f, 1f, 1f)); mat.SetFloat("_Cull", 0f);
            var quads = new List<GameObject>();
            foreach (var l in fills)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.DestroyImmediate(q.GetComponent<Collider>());
                q.hideFlags = HideFlags.HideAndDontSave;
                q.GetComponent<MeshRenderer>().sharedMaterial = mat;
                q.transform.SetPositionAndRotation(l.transform.position + Vector3.down * 0.01f, l.transform.rotation);
                q.transform.localScale = new Vector3(l.areaSize.x, l.areaSize.y, 1f);
                quads.Add(q);
            }
            var go = new GameObject("Fill Sheet Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 120f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 100f;
            var rt = new RenderTexture(tw, th, 24, RenderTextureFormat.ARGB32);
            var sb = new StringBuilder();
            try
            {
                for (int i = 0; i < fills.Count; i++)
                {
                    var l = fills[i];
                    Vector3 c = l.transform.position;
                    float floor = Physics.Raycast(c + Vector3.down * 0.2f, Vector3.down, out RaycastHit f, 40f, ~0, QueryTriggerInteraction.Ignore) ? f.point.y : c.y - 4f;
                    cam.transform.SetPositionAndRotation(new Vector3(c.x, floor + 0.3f, c.z), Quaternion.LookRotation(Vector3.up, Vector3.forward));
                    cam.targetTexture = rt; cam.Render();
                    RenderTexture.active = rt;
                    var tile = new Texture2D(tw, th, TextureFormat.RGB24, false);
                    tile.ReadPixels(new UnityEngine.Rect(0, 0, tw, th), 0, 0); tile.Apply();
                    int cx = i % cols, cy = rows - 1 - i / cols;
                    sheet.SetPixels(cx * tw, cy * th, tw, th, tile.GetPixels());
                    Object.DestroyImmediate(tile);
                    sb.AppendLine($"  tile {i + 1} (row {i / cols + 1}, col {cx + 1}): {l.name}");
                }
                sheet.Apply();
                File.WriteAllBytes("Temp/ClaudeCommands/fill_sheet.png", sheet.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = null; cam.targetTexture = null;
                Object.DestroyImmediate(rt); Object.DestroyImmediate(go); Object.DestroyImmediate(sheet); Object.DestroyImmediate(mat);
                foreach (var q in quads) Object.DestroyImmediate(q);
            }
            Write($"Temp/ClaudeCommands/fill_sheet.png: {fills.Count} tiles, from below, panel drawn magenta (north up)\n{sb}");
        }

        //   Shade Probe   Temp/ClaudeCommands/shadeprobe.txt: lines "x y z" (points on a floor) and "name" (renderers to
        //   describe). For each point: every shadow caster between it and each baked light in range. For each name: bake setup
        //   and the mesh's average normal (flipped faces show as a downward normal).
        [MenuItem("Tools/Out of Scale/Lighting/Fill Fit/Shade Probe")]
        static void ShadeProbe()
        {
            var sb = new StringBuilder();
            var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                               .Where(l => l.enabled && l.lightmapBakeType != LightmapBakeType.Realtime).ToArray();
            var rends = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                              .Where(r => r.enabled && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off).ToArray();
            foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/shadeprobe.txt"))
            {
                var parts = line.Trim().Split(' ');
                if (parts.Length == 3 && float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float px))
                {
                    var p = new Vector3(px, float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture));
                    sb.AppendLine($"point {p}:");
                    foreach (var l in lights)
                    {
                        float d = Vector3.Distance(l.transform.position, p);
                        if (l.type != LightType.Directional && d > l.range) continue;
                        Vector3 from = l.type == LightType.Directional ? p - l.transform.forward * 200f : l.transform.position;
                        var ray = new Ray(p + Vector3.up * 0.05f, (from - p).normalized);
                        float len = Vector3.Distance(from, p) - 0.3f;
                        var block = rends.Where(r => r.bounds.IntersectRay(ray, out float t) && t < len && !r.bounds.Contains(from))
                                         .Select(r => $"{r.name} [{r.shadowCastingMode}, {r.GetType().Name}]").Take(6).ToArray();
                        sb.AppendLine($"  {l.name} ({l.type}, {l.lightmapBakeType}, I {l.intensity:0.##}, range {l.range:0.#}, shadows {l.shadows}, at {l.transform.position}, d {d:0.0}): " +
                                      (block.Length == 0 ? "clear" : "bounds in the way: " + string.Join("; ", block)));
                    }
                }
                else if (line.Trim().Length > 0)
                {
                    foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(r => r.name == line.Trim()))
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        string nrm = "?";
                        if (mf && mf.sharedMesh && mf.sharedMesh.isReadable)
                        {
                            var ns = mf.sharedMesh.normals; Vector3 sum = Vector3.zero; foreach (var n in ns) sum += n;
                            nrm = (r.transform.TransformDirection(sum / Mathf.Max(1, ns.Length))).ToString();
                        }
                        else if (mf && mf.sharedMesh) nrm = "mesh not readable";
                        if (mf && mf.sharedMesh)
                        {
                            string ap = AssetDatabase.GetAssetPath(mf.sharedMesh);
                            var mi = AssetImporter.GetAtPath(ap) as ModelImporter;
                            nrm += $", asset {ap}, uv2 {mf.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1)}, " +
                                   $"generateLightmapUVs {(mi ? mi.generateSecondaryUV.ToString() : "-")}, bounds {mf.sharedMesh.bounds.size}, verts {mf.sharedMesh.vertexCount}, " +
                                   $"collider {(r.GetComponent<Collider>() ? r.GetComponent<Collider>().GetType().Name : "none")}";
                        }
                        sb.AppendLine($"{Path(r.transform)}: mesh {(mf && mf.sharedMesh ? mf.sharedMesh.name : "-")}, avg normal {nrm}, scale {r.transform.lossyScale}, " +
                                      $"static {GameObjectUtility.GetStaticEditorFlags(r.gameObject)}, cast {r.shadowCastingMode}, receive {r.receiveShadows}, GI {(r is MeshRenderer mr ? mr.receiveGI.ToString() : "-")}," +
                                      $"lmIndex {r.lightmapIndex}, lmST {r.lightmapScaleOffset}, layer {LayerMask.LayerToName(r.gameObject.layer)}, mats {string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null"))}");
                    }
                }
            }
            Write(sb.ToString());
        }

        static string Clean(string s) => s.Replace("━━━━━━ ", "").Replace(" ━━━━━━", "");
        static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
        static void Write(string text) { Directory.CreateDirectory("Temp/ClaudeCommands"); File.WriteAllText(ReportPath, text); }
    }
}
