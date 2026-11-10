using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale.SceneMerge
{
    /// <summary>How points of one room of the other scene map onto the matching room of the base scene.</summary>
    internal sealed class RoomMap
    {
        public RoomRect S, T;
        public float Dy;
        public bool Mirrored, FlipX, FlipZ, Pure;
        public Vector3 Shift;
        public string How;

        /// <summary>The room move the match was found with, if any.</summary>
        public Vector3? GivenShift;

        /// <summary>Source to target pairs along each axis where a shared wall changes the stretch, sorted by source.</summary>
        public readonly List<Vector2> KnotsX = new List<Vector2>();
        public readonly List<Vector2> KnotsZ = new List<Vector2>();

        public float MapX(float x)
        {
            return Pure ? x + Shift.x : Piecewise(x, S.X0, S.X1, T.X0, T.X1, FlipX, KnotsX);
        }

        public float MapZ(float z)
        {
            return Pure ? z + Shift.z : Piecewise(z, S.Z0, S.Z1, T.Z0, T.Z1, FlipZ, KnotsZ);
        }

        public Vector3 Map(Vector3 p)
        {
            return new Vector3(MapX(p.x), p.y + Dy, MapZ(p.z));
        }

        const float EdgeBand = 0.5f;

        static float Piecewise(float v, float s0, float s1, float t0, float t1, bool flip, List<Vector2> knots)
        {
            var nodes = new List<Vector2> { new Vector2(s0, flip ? t1 : t0) };
            if (!flip)
                foreach (Vector2 k in knots.OrderBy(k => k.x))
                {
                    Vector2 last = nodes[nodes.Count - 1];
                    if (k.x > last.x + 0.05f && k.x < s1 - 0.05f && k.y > last.y + 0.05f && k.y < t1 - 0.05f) nodes.Add(k);
                }
            nodes.Add(new Vector2(s1, flip ? t0 : t1));

            // Within EdgeBand of each wall, distances to the wall are kept as they are: what stands against a wall (a door, a
            // cabinet, a pipe along it) stays against it, and only the middle of the room stretches.
            float sign = flip ? -1f : 1f;
            if (s1 - s0 > 4f * EdgeBand && Mathf.Abs(t1 - t0) > 4f * EdgeBand)
            {
                var first = new Vector2(s0 + EdgeBand, nodes[0].y + sign * EdgeBand);
                var last = new Vector2(s1 - EdgeBand, nodes[nodes.Count - 1].y - sign * EdgeBand);
                if (first.x < nodes[1].x - 0.05f && (flip ? first.y > nodes[1].y + 0.05f : first.y < nodes[1].y - 0.05f)) nodes.Insert(1, first);
                Vector2 before = nodes[nodes.Count - 2];
                if (last.x > before.x + 0.05f && (flip ? last.y < before.y - 0.05f : last.y > before.y + 0.05f)) nodes.Insert(nodes.Count - 1, last);
            }

            int at = 0;
            while (at < nodes.Count - 2 && v > nodes[at + 1].x) at++;
            float run = nodes[at + 1].x - nodes[at].x;
            float slope = Mathf.Abs(run) > 0.001f ? (nodes[at + 1].y - nodes[at].y) / run : 1f;
            return nodes[at].y + (v - nodes[at].x) * slope;
        }
    }

    /// <summary>
    /// Plans how the other scene's rooms fit into the base scene's: which rooms match, where each object goes and how
    /// big it gets, which plain walls are swapped for the other scene's wall kit, and what closes the gaps that leaves.
    /// It only reads the two scenes. Everything it decides goes into the merge options.
    /// </summary>
    internal sealed class RoomPlanner
    {
        const float MatchLeast = 0.33f;
        const float FloorSlack = 1.2f;
        // A room whose edges moved by more than this is fitted, not just moved. 0.6 treated a room whose edge moved 0.4 as a pure shift.
        const float PureEdge = 0.2f;
        const float RoomHeight = 14f;
        const float MatchEdge = 0.6f;
        const float NearReach = 20f;
        const float LevelReach = 11f;
        const float ReachShare = 0.3f;
        const float DifferentShift = 3f;
        const float StretchShare = 0.5f;
        const float FloorTop = 0.6f;
        const float FloorCovered = 0.9f;
        const float StretchOver = 2.5f;
        const float KitShare = 0.35f;
        const float RoomMargin = 0.8f;

        // The spec says 1.5 m. A bigger distance keeps a wide room from being bent by a corridor that only touches its edge.
        const float KnotReach = 5f;


        readonly MergeOptions plan = new MergeOptions();
        readonly MergeResult first;
        readonly StringBuilder log = new StringBuilder();
        readonly Dictionary<long, AddedObject> added = new Dictionary<long, AddedObject>();
        readonly Dictionary<long, LeftOutObject> left = new Dictionary<long, LeftOutObject>();
        readonly List<RoomMap> maps = new List<RoomMap>();
        readonly Dictionary<RoomMap, int> mapped = new Dictionary<RoomMap, int>();
        readonly Dictionary<RoomRect, float> ceilingTop = new Dictionary<RoomRect, float>();
        readonly Dictionary<long, List<RoomMap>> kitAlong = new Dictionary<long, List<RoomMap>>();
        readonly HashSet<string> kitKinds = new HashSet<string>();
        readonly HashSet<RoomMap> kitMaps = new HashSet<RoomMap>();
        readonly HashSet<long> swapped = new HashSet<long>();
        readonly Dictionary<long, Vector4> spots = new Dictionary<long, Vector4>();
        readonly Dictionary<long, PlanUnit> kitUnits = new Dictionary<long, PlanUnit>();
        bool zeroSection;
        Vector3 kitInward = Vector3.zero;
        SceneScan src, tgt;
        PlanUnit kitRef;
        Bounds kitLocal;
        int kitLongIndex = 2;
        int swaps, resizes, strips, floorsReplaced;

        RoomPlanner(MergeResult first)
        {
            this.first = first;
        }

        /// <summary>Plans the room fit and copies it into the options. Returns a log of what was found and decided.</summary>
        public static string Plan(string basePath, string otherPath, MergeResult first, MergeOptions options, Dictionary<long, Vector4> targetRooms = null)
        {
            var planner = new RoomPlanner(first);
            SceneMergeAutoFix.WithScene(basePath, baseScene =>
                SceneMergeAutoFix.WithScene(otherPath, otherScene => planner.Run(baseScene, otherScene)));
            planner.Commit(options);
            if (targetRooms != null)
                foreach (KeyValuePair<long, Vector4> s in planner.spots) targetRooms[s.Key] = s.Value;
            return planner.log.ToString();
        }

        /// <summary>
        /// What the merge made of the planned wall swaps. It can refuse a swap the planner thought was fine, and then the plain
        /// wall stays. The report says how many really happened, and which walls stayed.
        /// </summary>
        public static void Feedback(MergeOptions options, MergeResult result)
        {
            const string prefix = "Wall swaps made by the merge: ";
            options.RoomNotes.RemoveAll(n => n.StartsWith(prefix, StringComparison.Ordinal));
            if (options.WallSwaps.Count == 0) return;
            int refused = result.WallsRefused.Count + result.WallsKept.Count;
            string text = prefix + result.WallsReplaced + " of " + options.WallSwaps.Count + " planned.";
            if (refused > 0) text += " " + refused + " stayed as plain walls (refused or referred to by something); their wall-kit pieces are not placed.";
            options.RoomNotes.Add(text);
        }

        void Commit(MergeOptions options)
        {
            foreach (KeyValuePair<long, ObjectFit> f in plan.Fits) options.Fits[f.Key] = f.Value;
            options.Keep.UnionWith(plan.Keep);
            foreach (KeyValuePair<long, LeftOutReason> l in plan.LeaveOut) options.LeaveOut[l.Key] = l.Value;
            options.WallSwaps.AddRange(plan.WallSwaps);
            options.BaseResizes.AddRange(plan.BaseResizes);
            options.PlainStrips.AddRange(plan.PlainStrips);
            options.HideRenderers.AddRange(plan.HideRenderers);
            options.AllowedWallScripts.UnionWith(plan.AllowedWallScripts);
            options.RoomNotes.AddRange(plan.RoomNotes);
        }

        void Run(Scene baseScene, Scene otherScene)
        {
            foreach (AddedObject a in first.Added) added[a.OtherId] = a;
            foreach (LeftOutObject l in first.LeftOut) left[l.OtherId] = l;

            tgt = SceneScan.Of(baseScene);
            src = SceneScan.Of(otherScene);
            log.AppendLine("base rooms " + tgt.Rooms.Count + ", other rooms " + src.Rooms.Count);
            foreach (RoomRect r in src.Rooms) log.AppendLine("  other " + r.Index + ": " + r + " doors " + r.Doors.Count);
            foreach (RoomRect r in tgt.Rooms) log.AppendLine("  base " + r.Index + ": " + r + " doors " + r.Doors.Count);

            Match();
            if (maps.Count == 0)
            {
                log.AppendLine("no rooms matched");
                return;
            }
            FollowRoomMoves();
            AddKnots();
            foreach (RoomMap m in maps) log.AppendLine("match " + m.How + (m.Pure ? " shift " + m.Shift : "") + (m.Mirrored ? " mirrored" : "") + ": other " + m.S.Index + " " + m.S + " -> base " + m.T.Index + " " + m.T + " knotsX " + m.KnotsX.Count + " knotsZ " + m.KnotsZ.Count);

            FindKit();
            ProcessCandidates(otherScene);
            PlanWalls();
            FinishPipes();
            PushOffWalls();
            WriteNotes();
        }

        // ---------------------------------------------------------------- matching

        List<PlanUnit> pairedUnits;

        /// <summary>
        /// A match has to make sense: neither side stretched by more than 2 or less than 0.5, and either two edges that line up
        /// after the shift or at least one object of the base scene that the merge paired by ID inside the target room.
        /// </summary>
        bool Sane(RoomRect s, RoomRect t, Vector3 shift, bool needAnchor, bool adjacent = false)
        {
            float sx = t.Width / Mathf.Max(0.01f, s.Width), sz = t.Depth / Mathf.Max(0.01f, s.Depth);
            if (sx < 0.33f || sx > 3f || sz < 0.33f || sz > 3f) return false;
            bool plain = sx >= 0.5f && sx <= 2f && sz >= 0.5f && sz <= 2f;

            int edges = 0;
            if (Mathf.Abs(s.X0 + shift.x - t.X0) <= MatchEdge) edges++;
            if (Mathf.Abs(s.X1 + shift.x - t.X1) <= MatchEdge) edges++;
            if (Mathf.Abs(s.Z0 + shift.z - t.Z0) <= MatchEdge) edges++;
            if (Mathf.Abs(s.Z1 + shift.z - t.Z1) <= MatchEdge) edges++;
            // A room stretched by more than 2 needs an anchor to be believed; so does a match that has nothing to go by.
            bool anchored = edges >= 2 || adjacent;
            if (anchored && plain) return true;

            if (pairedUnits == null) pairedUnits = tgt.Units.Where(u => first.PairedBase.Contains(u.Id)).ToList();
            foreach (PlanUnit u in pairedUnits)
            {
                Vector3 c = u.Bounds.center;
                if (t.Contains(c.x, c.z, 0f) && c.y >= t.Floor - 1f && c.y <= t.Floor + RoomHeight)
                {
                    anchored = true;
                    break;
                }
            }
            return plain ? (anchored || !needAnchor) : anchored;
        }

        static float Iou(RoomRect s, Vector3 shift, RoomRect t)
        {
            float ix = Mathf.Min(s.X1 + shift.x, t.X1) - Mathf.Max(s.X0 + shift.x, t.X0);
            float iz = Mathf.Min(s.Z1 + shift.z, t.Z1) - Mathf.Max(s.Z0 + shift.z, t.Z0);
            if (ix <= 0 || iz <= 0) return 0;
            float inter = ix * iz;
            return inter / (s.Area + t.Area - inter);
        }

        bool IsMatchedSource(RoomRect r) { return maps.Any(m => m.S == r); }
        bool IsMatchedTarget(RoomRect r) { return maps.Any(m => m.T == r); }

        RoomMap Link(RoomRect s, RoomRect t, Vector3? shift, string how)
        {
            var m = new RoomMap { S = s, T = t, How = how, GivenShift = shift };
            Vector3 sh = shift ?? new Vector3(t.Middle.x - s.Middle.x, t.Floor - s.Floor, t.Middle.y - s.Middle.y);
            m.Pure = Mathf.Abs(s.X0 + sh.x - t.X0) <= PureEdge && Mathf.Abs(s.X1 + sh.x - t.X1) <= PureEdge
                && Mathf.Abs(s.Z0 + sh.z - t.Z0) <= PureEdge && Mathf.Abs(s.Z1 + sh.z - t.Z1) <= PureEdge;
            if (m.Pure) m.Shift = shift.HasValue ? sh : new Vector3(sh.x, t.Floor - s.Floor, sh.z);
            m.Dy = m.Pure ? m.Shift.y : t.Floor - s.Floor;
            maps.Add(m);
            return m;
        }

        void Match()
        {
            var shifts = new List<Vector3>();
            foreach (RoomMove move in first.RoomMoves)
                if (move.ShiftValues != null && move.ShiftValues.Length == 3)
                {
                    var v = new Vector3((float)move.ShiftValues[0], (float)move.ShiftValues[1], (float)move.ShiftValues[2]);
                    if (v.sqrMagnitude < 0.0001f) zeroSection = true;
                    shifts.Add(v);
                }

            // Standing still is only a candidate if the aligner found a part of the scene that did not move.
            if (zeroSection && !shifts.Any(v => v.sqrMagnitude < 0.0001f)) shifts.Add(Vector3.zero);

            var candidates = new List<(float iou, RoomRect s, RoomRect t, Vector3 shift)>();
            foreach (RoomRect s in src.Rooms)
                foreach (RoomRect t in tgt.Rooms)
                    foreach (Vector3 shift in shifts)
                    {
                        if (Mathf.Abs(s.Floor + shift.y - t.Floor) > FloorSlack) continue;
                        float iou = Iou(s, shift, t);
                        if (iou >= MatchLeast && Sane(s, t, shift, true)) candidates.Add((iou, s, t, shift));
                    }

            foreach (var c in candidates.OrderByDescending(x => x.iou).ThenBy(x => x.shift.sqrMagnitude))
                if (!IsMatchedSource(c.s) && !IsMatchedTarget(c.t)) Link(c.s, c.t, c.shift, "overlap " + c.iou.ToString("0.00"));

            CarveRooms(shifts);
            MirrorRooms();
        }

        /// <summary>
        /// A room of the base scene next to a matched one that the other scene's room cutting split differently: cut the
        /// other scene's open floor again, to the shape of the base room moved back, and match what comes out.
        /// </summary>
        void CarveRooms(List<Vector3> shifts)
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                FollowDoors();
                foreach (RoomRect t in tgt.Rooms.Where(r => !IsMatchedTarget(r) && r.Area >= 15f).OrderByDescending(r => r.Area).ToList())
                {
                    RoomMap neighbour = maps.FirstOrDefault(m => !m.Mirrored && Touching(t, m.T, true) >= 0);
                    if (neighbour == null) continue;

                    var tries = new List<Vector3>(shifts);
                    tries.Add(new Vector3(neighbour.T.Middle.x - neighbour.S.Middle.x, neighbour.T.Floor - neighbour.S.Floor, neighbour.T.Middle.y - neighbour.S.Middle.y));
                    SceneScan.CarveResult best = null;
                    Vector3 bestShift = Vector3.zero;
                    float bestIou = 0.25f;
                    foreach (Vector3 s in tries)
                    {
                        SceneScan.CarveResult c = src.FindCarve(t.X0 - s.x, t.X1 - s.x, t.Z0 - s.z, t.Z1 - s.z, t.Floor - s.y, IsMatchedSource);
                        if (c == null) continue;
                        float iou = Iou(c.Rect, s, t);
                        log.AppendLine("carve try base " + t.Index + " shift " + s + " -> " + c.Rect + " iou " + iou.ToString("0.00"));
                        if (iou > bestIou)
                        {
                            best = c;
                            bestShift = s;
                            bestIou = iou;
                        }
                    }
                    if (best == null) continue;

                    // Next to the matched neighbour on the same side in both scenes is anchor enough.
                    int sideInBase = Touching(t, neighbour.T, true), sideInOther = Touching(best.Rect, neighbour.S, true);
                    if (!Sane(best.Rect, t, bestShift, true, sideInBase >= 0 && sideInBase == sideInOther)) continue;

                    RoomRect room = src.ApplyCarve(best, IsMatchedSource);
                    Link(room, t, bestShift, "cut again " + bestIou.ToString("0.00"));
                    changed = true;
                    break;
                }
            }
        }

        /// <summary>An unmatched room behind a door on the same side of both rooms of a matched pair is matched too.</summary>
        void FollowDoors()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (RoomMap m in maps.ToList())
                {
                    if (m.Mirrored) continue;
                    foreach (RoomDoor ds in m.S.Doors)
                    {
                        RoomRect s2 = src.PastRoom(m.S, ds);
                        if (s2 == null || IsMatchedSource(s2)) continue;

                        RoomRect bestRoom = null;
                        float best = 3f;
                        Vector3 mappedDoor = m.Map(ds.Center);
                        foreach (RoomDoor dt in m.T.Doors)
                        {
                            if (dt.Side != ds.Side) continue;
                            RoomRect t2 = tgt.PastRoom(m.T, dt);
                            if (t2 == null || IsMatchedTarget(t2) || Mathf.Abs(s2.Floor + m.Dy - t2.Floor) > 1.5f) continue;
                            float distance = ds.Side < 2 ? Mathf.Abs(mappedDoor.z - dt.Center.z) : Mathf.Abs(mappedDoor.x - dt.Center.x);
                            if (distance < best)
                            {
                                best = distance;
                                bestRoom = t2;
                            }
                        }
                        if (bestRoom == null || !Sane(s2, bestRoom, Vector3.zero, false)) continue;
                        Link(s2, bestRoom, null, "through a door");
                        changed = true;
                    }
                }
            }
        }

        /// <summary>A room that runs the other way in the base scene: mapped mirrored, and only its ceilings and lights are taken.</summary>
        void MirrorRooms()
        {
            foreach (RoomRect u in src.Rooms)
            {
                if (IsMatchedSource(u)) continue;
                bool done = false;
                foreach (RoomMap m in maps.Where(x => !x.Mirrored).ToList())
                {
                    int side = Touching(u, m.S);
                    if (side < 0) continue;
                    foreach (RoomDoor dt in m.T.Doors)
                    {
                        if (dt.Side != (side ^ 1)) continue;
                        RoomRect t2 = tgt.PastRoom(m.T, dt);
                        if (t2 == null || IsMatchedTarget(t2) || Mathf.Abs(u.Floor + m.Dy - t2.Floor) > 1.5f) continue;
                        RoomMap mirror = Link(u, t2, null, "mirrored");
                        mirror.Pure = false;
                        mirror.Mirrored = true;
                        mirror.FlipX = side < 2;
                        mirror.FlipZ = side >= 2;
                        mirror.Dy = t2.Floor - u.Floor;
                        done = true;
                        break;
                    }
                    if (done) break;
                }
            }
        }

        /// <summary>Which side of the matched room the other rectangle touches (0 low x, 1 high x, 2 low z, 3 high z), or -1.</summary>
        static int Touching(RoomRect u, RoomRect s, bool anyFloor = false)
        {
            if (!anyFloor && Mathf.Abs(u.Floor - s.Floor) > 1.5f) return -1;
            float overlapZ = Mathf.Min(u.Z1, s.Z1) - Mathf.Max(u.Z0, s.Z0);
            float overlapX = Mathf.Min(u.X1, s.X1) - Mathf.Max(u.X0, s.X0);
            if (overlapZ >= 1.5f && Mathf.Abs(u.X1 - s.X0) <= RoomMargin) return 0;
            if (overlapZ >= 1.5f && Mathf.Abs(u.X0 - s.X1) <= RoomMargin) return 1;
            if (overlapX >= 1.5f && Mathf.Abs(u.Z1 - s.Z0) <= RoomMargin) return 2;
            if (overlapX >= 1.5f && Mathf.Abs(u.Z0 - s.Z1) <= RoomMargin) return 3;
            return -1;
        }

        static float Lo(RoomRect r, int axis) { return axis == 0 ? r.X0 : r.Z0; }
        static float Hi(RoomRect r, int axis) { return axis == 0 ? r.X1 : r.Z1; }

        /// <summary>
        /// A room found with a room move that a few other rooms of the same part simply follow is moved like them,
        /// even if the base scene cuts that part's rooms differently.
        /// </summary>
        void FollowRoomMoves()
        {
            foreach (RoomMap m in maps)
            {
                if (m.Pure || m.Mirrored || !m.GivenShift.HasValue || m.GivenShift.Value.sqrMagnitude < 0.25f) continue;
                Vector3 g = m.GivenShift.Value;
                if (maps.Count(o => o.Pure && (o.Shift - g).sqrMagnitude < 0.01f) < 3) continue;
                m.Pure = true;
                m.Shift = g;
                m.Dy = g.y;
            }
        }

        /// <summary>
        /// A long room next to a shorter one whose end is almost level with it (within 0.7 m) ends at the same wall: the
        /// long room's end, often just where its floor stops, is moved to the other room's.
        /// </summary>
        static void AlignEnds(RoomRect a, RoomRect b)
        {
            for (int p = 0; p < 2; p++)
            {
                int q = 1 - p;
                if (Mathf.Abs(Hi(a, p) - Lo(b, p)) > 1.2f && Mathf.Abs(Hi(b, p) - Lo(a, p)) > 1.2f) continue;
                if (Mathf.Min(Hi(a, q), Hi(b, q)) - Mathf.Max(Lo(a, q), Lo(b, q)) < 1.5f) continue;

                if (Hi(a, q) - Lo(a, q) < Hi(b, q) - Lo(b, q)) continue;
                RoomRect longer = a;
                RoomRect shorter = b;
                for (int end = 0; end < 2; end++)
                {
                    float from = end == 0 ? Lo(longer, q) : Hi(longer, q), to = end == 0 ? Lo(shorter, q) : Hi(shorter, q);
                    if (Mathf.Abs(from - to) <= 0.02f || Mathf.Abs(from - to) > 0.7f) continue;
                    if (q == 0)
                    {
                        if (end == 0) longer.X0 = to;
                        else longer.X1 = to;
                    }
                    else
                    {
                        if (end == 0) longer.Z0 = to;
                        else longer.Z1 = to;
                    }
                }
            }
        }

        /// <summary>
        /// Where two matched rooms share a wall, the wall's ends are knots: a long room next to it is stretched
        /// differently either side, so a pipe running through that wall stays in line.
        /// </summary>
        void AddKnots()
        {

            foreach (RoomMap a in maps.Where(m => !m.Mirrored && !m.Pure))
                foreach (RoomMap b in maps.Where(m => !m.Mirrored))
                    if (a != b) AlignEnds(a.S, b.S);

            foreach (RoomMap a in maps.Where(m => !m.Mirrored))
                foreach (RoomMap b in maps.Where(m => !m.Mirrored))
                {
                    if (a == b) continue;
                    for (int p = 0; p < 2; p++)
                    {
                        int q = 1 - p;
                        if (Mathf.Abs(Hi(a.S, p) - Lo(b.S, p)) > 1.2f || Mathf.Abs(Hi(a.T, p) - Lo(b.T, p)) > 1.2f) continue;
                        float sLo = Mathf.Max(Lo(a.S, q), Lo(b.S, q)), sHi = Mathf.Min(Hi(a.S, q), Hi(b.S, q));
                        float tLo = Mathf.Max(Lo(a.T, q), Lo(b.T, q)), tHi = Mathf.Min(Hi(a.T, q), Hi(b.T, q));
                        if (sHi - sLo < 1.5f || tHi - tLo < 1.5f) continue;

                        for (int end = 0; end < 2; end++)
                        {
                            float es = end == 0 ? sLo : sHi, et = end == 0 ? tLo : tHi;
                            foreach (RoomMap room in new[] { a, b })
                            {
                                if (room.Pure) continue;
                                if (es - Lo(room.S, q) <= KnotReach || Hi(room.S, q) - es <= KnotReach) continue;
                                if (et - Lo(room.T, q) <= 0.3f || Hi(room.T, q) - et <= 0.3f) continue;
                                List<Vector2> knots = q == 0 ? room.KnotsX : room.KnotsZ;
                                if (!knots.Any(k => Mathf.Abs(k.x - es) < 0.1f)) knots.Add(new Vector2(es, et));
                            }
                        }
                    }
                }
        }

        /// <summary>Whether a base floor lies under a point, on about the level the point is on.</summary>
        bool FloorUnder(Vector3 p, float margin)
        {
            foreach (FloorSlab f in tgt.Floors)
            {
                if (p.x < f.B.min.x - margin || p.x > f.B.max.x + margin || p.z < f.B.min.z - margin || p.z > f.B.max.z + margin) continue;
                if (f.B.max.y <= p.y + 0.5f && f.B.max.y >= p.y - LevelReach) return true;
            }
            return false;
        }

        /// <summary>The nearest matched room that is only moved (not resized), within reach and on about the same level, with a base floor where it lands.</summary>
        RoomMap NearestMovedRoom(Vector3 p)
        {
            RoomMap best = null;
            float bestDistance = NearReach;
            foreach (RoomMap m in maps)
            {
                if (m.Mirrored || !m.Pure || m.Shift.sqrMagnitude < 0.25f) continue;
                if (p.y < m.S.Floor - 5f || p.y > m.S.Floor + RoomHeight) continue;
                float dx = Mathf.Max(m.S.X0 - p.x, p.x - m.S.X1, 0f), dz = Mathf.Max(m.S.Z0 - p.z, p.z - m.S.Z1, 0f);
                float distance = Mathf.Sqrt(dx * dx + dz * dz);
                // Something hung under a floor (a vent below a room) counts too: a base floor just above it shows the part is there.
                if (distance >= bestDistance || (!FloorUnder(p + m.Shift, NearReach) && !FloorUnder(p + m.Shift + Vector3.up * 5f, NearReach))) continue;
                bestDistance = distance;
                best = m;
            }
            return best;
        }

        static bool SameShift(RoomMap m, Vector3 shift)
        {
            Vector3 own = m.GivenShift ?? (m.Pure ? m.Shift : new Vector3(float.NaN, 0, 0));
            return !float.IsNaN(own.x) && (own - shift).sqrMagnitude < 0.0025f;
        }

        static float Overlap(Bounds b, RoomRect r, float margin = 0f)
        {
            float ix = Mathf.Min(b.max.x, r.X1 + margin) - Mathf.Max(b.min.x, r.X0 - margin), iz = Mathf.Min(b.max.z, r.Z1 + margin) - Mathf.Max(b.min.z, r.Z0 - margin);
            return ix > 0 && iz > 0 ? ix * iz : 0f;
        }

        /// <summary>
        /// The matched room a point of the other scene belongs to. Where it is within reach of two rooms (an object sitting at the
        /// shared edge), the room clearly holding most of the object wins, then the room the point is inside, then the room
        /// moved the way the merge's aligner moved the object, then the larger share. A point far above a room's floor (a roof
        /// slab) is not in that room.
        /// </summary>
        RoomMap MapAt(Vector3 p, bool mirrored, Vector3? preferred = null, Bounds? size = null)
        {
            var candidates = new List<RoomMap>();
            var away = new Dictionary<RoomMap, float>();
            foreach (RoomMap m in maps)
            {
                if (m.Mirrored != mirrored || m.S.Floor > p.y + 0.5f || p.y > m.S.Floor + RoomHeight) continue;
                // An object that reaches into a room counts as being in it, even if its centre is not.
                bool reaches = size.HasValue && Overlap(size.Value, m.S, RoomMargin) > 0.25f && Overlap(size.Value, m.S, RoomMargin) >= ReachShare * Mathf.Max(0.01f, size.Value.size.x * size.Value.size.z);
                if (!m.S.Contains(p.x, p.z, RoomMargin) && !(reaches && preferred.HasValue && SameShift(m, preferred.Value))) continue;
                candidates.Add(m);
                away[m] = Mathf.Max(0f, Mathf.Max(m.S.X0 - p.x, p.x - m.S.X1, m.S.Z0 - p.z, p.z - m.S.Z1));
            }
            if (candidates.Count == 0) return null;
            if (candidates.Count == 1) return candidates[0];

            // An object that clearly lies in one room goes with that room, whatever shift the aligner guessed for it
            // (a pipe along the wall between two parts that move differently).
            if (size.HasValue)
            {
                float area = Mathf.Max(0.01f, size.Value.size.x * size.Value.size.z);
                RoomMap most = null;
                float first = 0f, second = 0f;
                foreach (RoomMap m in candidates)
                {
                    float share = Overlap(size.Value, m.S) / area;
                    if (share > first) { second = first; first = share; most = m; }
                    else if (share > second) second = share;
                }
                if (most != null && first >= 0.6f && second <= first * 0.5f) return most;
            }

            // A room the point is inside beats one it is only close to; among those, the aligner's shift breaks the tie.
            List<RoomMap> pool = candidates;
            List<RoomMap> inside = candidates.Where(m => away[m] <= 0.001f).ToList();
            if (inside.Count > 0) pool = inside;
            if (preferred.HasValue && pool.Count > 1)
            {
                List<RoomMap> same = pool.Where(m => SameShift(m, preferred.Value)).ToList();
                if (same.Count > 0) pool = same;
            }
            if (pool.Count == 1) return pool[0];

            RoomMap best = null;
            float bestOverlap = 0f;
            foreach (RoomMap m in pool)
            {
                float overlap = size.HasValue ? Overlap(size.Value, m.S) : 0f;
                bool better = best == null || overlap > bestOverlap + 0.05f
                    || (Mathf.Abs(overlap - bestOverlap) <= 0.05f && (away[m] < away[best] - 0.01f || (Mathf.Abs(away[m] - away[best]) <= 0.01f && m.S.Floor > best.S.Floor)));
                if (!better) continue;
                best = m;
                bestOverlap = overlap;
            }
            return best;
        }

        // ---------------------------------------------------------------- walls and the wall kit

        /// <summary>The side of a room a wall runs along, or -1. lo and hi are the stretch of the room's edge it covers.</summary>
        static int SideOf(Bounds w, RoomRect r, float bottomHighest, out float lo, out float hi, float minOverlap = 0.5f)
        {
            lo = hi = 0;
            if (w.min.y < r.Floor - FloorSlack || w.min.y > r.Floor + bottomHighest) return -1;
            bool alongZ = w.size.z >= w.size.x;
            for (int side = 0; side < 4; side++)
            {
                bool xEdge = side < 2;
                if (xEdge != alongZ) continue;
                float center = xEdge ? w.center.x : w.center.z;
                if (Mathf.Abs(center - r.Line(side)) > RoomMargin) continue;
                float a0 = xEdge ? w.min.z : w.min.x, a1 = xEdge ? w.max.z : w.max.x;
                float e0 = xEdge ? r.Z0 : r.X0, e1 = xEdge ? r.Z1 : r.X1;
                lo = Mathf.Max(a0, e0);
                hi = Mathf.Min(a1, e1);
                if (hi - lo >= minOverlap) return side;
            }
            return -1;
        }

        static bool IsWall(PlanUnit u, float minHeight)
        {
            if (!u.HasSolid) return false;
            Bounds b = u.WallBounds;
            return b.size.y >= minHeight && Mathf.Min(b.size.x, b.size.z) <= 0.9f && Mathf.Max(b.size.x, b.size.z) >= 1.4f;
        }

        /// <summary>Solid and too big to be dressing: a side of 1.5 m or more with a height of 1.5 m or more, or a volume of 2 m3 or more that is not a flat slab.</summary>
        static bool IsBulkySolid(PlanUnit u)
        {
            if (!u.HasSolid) return false;
            Vector3 s = u.Solid.size;
            float side = Mathf.Max(s.x, s.z);
            return (side >= 1.5f && s.y >= 1.5f) || (s.y >= 1f && s.x * s.y * s.z >= 2f);
        }

        static bool NamedLikeOpening(PlanUnit u)
        {
            return u.Name.StartsWith("Door", StringComparison.OrdinalIgnoreCase) || u.Name.IndexOf("Window", StringComparison.OrdinalIgnoreCase) >= 0
                || u.Materials.Any(m => m.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static bool WorldAxes(Quaternion q, int[] axes)
        {
            for (int i = 0; i < 3; i++)
            {
                Vector3 d = q * (i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward);
                float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
                if (ax > 0.99f) axes[i] = 0;
                else if (ay > 0.99f) axes[i] = 1;
                else if (az > 0.99f) axes[i] = 2;
                else return false;
            }
            return true;
        }

        static float Factor(float size, float target)
        {
            return size > 0.001f ? target / size : 1f;
        }

        /// <summary>
        /// The pivot and local scale that make an upright, axis-aligned object fill a box. The object's rotation stays.
        /// False if it is slanted, in which case it is only moved.
        /// </summary>
        static bool FitTo(PlanUnit u, Bounds target, out Vector3 pivot, out Vector3 scale)
        {
            Bounds b = u.Bounds;
            scale = u.LocalScale;
            var axes = new int[3];
            if (!WorldAxes(u.Rotation, axes))
            {
                pivot = u.Pivot + (target.center - b.center);
                return false;
            }
            var f = new Vector3(Factor(b.size.x, target.size.x), Factor(b.size.y, target.size.y), Factor(b.size.z, target.size.z));
            pivot = target.center - Vector3.Scale(b.center - u.Pivot, f);
            for (int i = 0; i < 3; i++) scale[i] *= f[axes[i]];
            return true;
        }

        /// <summary>The direction into a room from one of its sides (0 low x, 1 high x, 2 low z, 3 high z).</summary>
        static Vector3 Inward(int side)
        {
            return side == 0 ? Vector3.right : side == 1 ? Vector3.left : side == 2 ? Vector3.forward : Vector3.back;
        }

        static bool Upright(PlanUnit u)
        {
            return WorldAxes(u.Rotation, new int[3]) && (u.Rotation * Vector3.up).y > 0.99f;
        }

        void FindKit()
        {
            var byKind = new Dictionary<string, List<PlanUnit>>();
            foreach (PlanUnit u in src.Units)
            {
                if (!u.IsPrefab || !IsWall(u, StretchOver) || NamedLikeOpening(u)) continue;
                var along = new List<RoomMap>();
                foreach (RoomMap m in maps)
                    if (SideOf(u.WallBounds, m.S, 1.5f, out float lo, out float hi) >= 0) along.Add(m);
                if (along.Count == 0) continue;
                kitAlong[u.Id] = along;
                kitUnits[u.Id] = u;
                if (!byKind.TryGetValue(u.Kind, out List<PlanUnit> list)) byKind[u.Kind] = list = new List<PlanUnit>();
                list.Add(u);
            }

            string best = null;
            foreach (KeyValuePair<string, List<PlanUnit>> kv in byKind)
            {
                if (kv.Value.Count < 3 || tgt.PrefabKinds.Contains(kv.Key)) continue;
                kitKinds.Add(kv.Key);

                // The reference copied for every swap has to stand upright and square to the world.
                if (!kv.Value.Any(Upright)) continue;
                if (best == null || kv.Value.Count > byKind[best].Count) best = kv.Key;
            }
            if (best == null)
            {
                log.AppendLine("no wall kit found");
                return;
            }

            kitRef = byKind[best].First(Upright);
            log.AppendLine("wall kit: " + best + ", " + byKind[best].Count + " pieces along matched rooms");

            // The kit's size in its own units, so a copy can be fitted to any length and height. Copies are made whole, as the
            // prefab makes them (the merge drops parts a piece had removed), so the size is measured on a whole copy of the prefab.
            GameObject asset = PrefabUtility.GetCorrespondingObjectFromSource(kitRef.Go);
            GameObject whole = asset != null ? (GameObject)PrefabUtility.InstantiatePrefab(asset, kitRef.Go.scene) : null;
            GameObject measured = whole ?? kitRef.Go;
            if (whole != null)
            {
                whole.hideFlags = HideFlags.HideAndDontSave;
                whole.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                whole.transform.localScale = Vector3.one;
            }
            Matrix4x4 toLocal = measured.transform.worldToLocalMatrix;
            bool any = false;
            foreach (Renderer r in measured.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                Box box = Box.FromRenderer(r);
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = box.Center + box.AxisX * (((i & 1) == 0 ? -1 : 1) * box.Half.x) + box.AxisY * (((i & 2) == 0 ? -1 : 1) * box.Half.y) + box.AxisZ * (((i & 4) == 0 ? -1 : 1) * box.Half.z);
                    Vector3 local = toLocal.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        kitLocal = new Bounds(local, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        kitLocal.Encapsulate(local);
                    }
                }
            }
            if (whole != null) UnityEngine.Object.DestroyImmediate(whole);
            if (!any)
            {
                kitRef = null;
                return;
            }
            kitLongIndex = kitLocal.size.x * Mathf.Abs(kitRef.LocalScale.x) > kitLocal.size.z * Mathf.Abs(kitRef.LocalScale.z) ? 0 : 2;

            // Copies keep the prefab's own facing, turned only to lie along the wall they replace, as the other scene's
            // pieces do. (Turning each copy to face "into" its room flipped half the walls against the reference merge.)
            kitInward = Vector3.zero;

            // A room uses the kit if kit pieces cover enough of its edges.
            foreach (RoomMap m in maps)
            {
                var spans = new List<Vector2>[4];
                for (int i = 0; i < 4; i++) spans[i] = new List<Vector2>();
                foreach (KeyValuePair<long, List<RoomMap>> kv in kitAlong)
                {
                    if (!kv.Value.Contains(m)) continue;
                    PlanUnit u = kitUnits[kv.Key];
                    if (!kitKinds.Contains(u.Kind)) continue;
                    int side = SideOf(u.WallBounds, m.S, 1.5f, out float lo, out float hi);
                    if (side >= 0) spans[side].Add(new Vector2(lo, hi));
                }
                float covered = 0;
                for (int i = 0; i < 4; i++)
                {
                    float end = float.MinValue;
                    foreach (Vector2 s in spans[i].OrderBy(s => s.x))
                    {
                        float from = Mathf.Max(s.x, end);
                        if (s.y > from) covered += s.y - from;
                        end = Mathf.Max(end, s.y);
                    }
                }
                float perimeter = 2 * (m.S.Width + m.S.Depth);
                if (covered / perimeter >= KitShare) kitMaps.Add(m);
                log.AppendLine("kit cover of other room " + m.S.Index + ": " + (covered / perimeter).ToString("0.00"));
            }
        }

        // ---------------------------------------------------------------- objects

        static void CollectCandidates(Transform t, HashSet<long> wanted, List<PlanUnit> found)
        {
            GameObject go = t.gameObject;
            bool root = PrefabUtility.IsAnyPrefabInstanceRoot(go) && PrefabUtility.GetOutermostPrefabInstanceRoot(go) == go;
            if (PrefabUtility.IsPartOfPrefabInstance(go) && !root) return;
            if (wanted.Contains(SceneMergeAutoFix.IdOf(go)))
            {
                PlanUnit u = PlanUnit.Of(go, true);
                u.IsPrefab = root;
                found.Add(u);
                return;
            }
            if (root) return;
            foreach (Transform child in t) CollectCandidates(child, wanted, found);
        }

        static bool IsFloorSlab(PlanUnit u)
        {
            return u.HasRenderer && u.Render.size.y <= 1.2f && u.Render.size.x >= 1.5f && u.Render.size.z >= 1.5f && !u.CeilingLike;
        }

        /// <summary>The shift the merge's aligner gave an object, or null if it was in no section.</summary>
        Vector3? AlignerShift(AddedObject ao)
        {
            if (ao == null || ao.Room < 0 || ao.Room >= first.RoomMoves.Count) return null;
            double[] s = first.RoomMoves[ao.Room].ShiftValues;
            return s != null && s.Length == 3 ? new Vector3((float)s[0], (float)s[1], (float)s[2]) : (Vector3?)null;
        }

        void ProcessCandidates(Scene otherScene)
        {
            var wanted = new HashSet<long>(added.Keys);
            wanted.UnionWith(left.Keys);
            var found = new List<PlanUnit>();
            foreach (GameObject root in otherScene.GetRootGameObjects()) CollectCandidates(root.transform, wanted, found);
            var seen = new HashSet<long>();

            foreach (PlanUnit u in found)
            {
                if (!seen.Add(u.Id)) continue;
                added.TryGetValue(u.Id, out AddedObject ao);
                left.TryGetValue(u.Id, out LeftOutObject lo);
                if (ao == null && lo != null && lo.Reason != LeftOutReason.BaseDecidesLayout && lo.Reason != LeftOutReason.NothingNearby) continue;

                Vector3 center = u.Bounds.center;
                Vector3? preferred = AlignerShift(ao);
                RoomMap m = MapAt(center, false, preferred, u.Bounds);

                // The other scene's wall kit is replaced by copies, and its other tall walls are the base scene's to decide.
                if (u.IsPrefab && kitKinds.Contains(u.Kind))
                {
                    bool replaced = kitAlong.TryGetValue(u.Id, out List<RoomMap> along) && along.Any(x => kitMaps.Contains(x));
                    plan.LeaveOut[u.Id] = replaced ? LeftOutReason.ReplacedBaseWall : LeftOutReason.BaseDecidesLayout;
                    continue;
                }
                if (kitAlong.ContainsKey(u.Id) || (m != null && ao != null && IsWall(u, StretchOver) && !NamedLikeOpening(u)))
                {
                    if (ao != null) plan.LeaveOut[u.Id] = LeftOutReason.BaseDecidesLayout;
                    continue;
                }
                if (u.Gameplay) continue;

                // A big free-standing solid block with no script (a crate wall, a machine body) is structure, so the base scene decides.
                // Dressing models (shelves, desks, statues, clocks, lights) have no solid collider and never get here. Wall-kit pieces (corners) are left to the wall rules.
                if (m != null && ao != null && IsBulkySolid(u) && !IsFloorSlab(u) && !NamedLikeOpening(u) && u.Name.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    plan.LeaveOut[u.Id] = LeftOutReason.BaseDecidesLayout;
                    continue;
                }

                if (m != null && IsFloorSlab(u) && SlabShare(u, m) >= 0.3f && Mathf.Abs(u.Render.max.y - m.S.Floor) <= FloorTop)
                {
                    PlanFloor(u, m, ao != null);
                    continue;
                }

                // A big flat slab that is not a room's floor (a roof) is the base scene's to decide.
                if (m != null && IsFloorSlab(u) && u.Render.size.x * u.Render.size.z >= 20f)
                {
                    if (ao != null) plan.LeaveOut[u.Id] = LeftOutReason.BaseDecidesLayout;
                    continue;
                }

                if (m == null)
                {
                    log.AppendLine("no room for " + u.Name + " at " + center.ToString("0.00") + (ao != null ? " (added)" : " (left out: " + (lo != null ? lo.Reason.ToString() : "?") + ")"));
                    RoomMap mirror = MapAt(center, true, null, u.Bounds);
                    if (mirror != null)
                    {
                        // Only the ceiling and lights of a room that runs the other way fit.
                        if (u.CeilingLike || (u.HasLight && !u.HasRenderer)) FitIn(u, mirror, lo != null, ao, null);
                        else if (ao != null) plan.LeaveOut[u.Id] = LeftOutReason.NothingNearby;
                        continue;
                    }
                    // A big flat slab (a roof, a floor) is only ever placed by a room it belongs to.
                    if (IsFloorSlab(u) && u.Render.size.x * u.Render.size.z >= 20f)
                    {
                        if (ao != null) plan.LeaveOut[u.Id] = LeftOutReason.NothingNearby;
                        continue;
                    }

                    // Outside every matched room but close to a part that only moves, with a base floor where it lands: it moves the same way.
                    RoomMap near = NearestMovedRoom(center);
                    if (near != null)
                    {
                        bool dressing0 = (u.HasRenderer && !u.HasSolid) || u.CeilingLike || (u.HasLight && !u.HasRenderer && !u.HasSolid);
                        if (ao != null || dressing0) FitIn(u, near, lo != null, ao, null, false);
                        continue;
                    }
                    if (ao != null)
                    {
                        Vector3 landed = center + (preferred ?? Vector3.zero);
                        if (!FloorUnder(landed, 1f)) plan.LeaveOut[u.Id] = LeftOutReason.NothingNearby;
                    }
                    continue;
                }

                if (lo != null)
                {
                    // Left out for a reason that no longer holds inside a matched room: dressing is kept. Solid structure is not dressing.
                    bool dressing = (u.HasRenderer && !u.HasSolid) || u.CeilingLike || (u.HasLight && !u.HasRenderer && !u.HasSolid);
                    if (!dressing) continue;
                }
                FitIn(u, m, lo != null, ao, preferred);
            }
            placedUnits = found;
        }

        List<PlanUnit> placedUnits = new List<PlanUnit>();

        /// <summary>The box each fitted or moved object fills where it lands.</summary>
        readonly Dictionary<long, Bounds> placedBox = new Dictionary<long, Bounds>();

        /// <summary>The base walls swapped for the kit: the old wall's box, the room side it faces, and its new top.</summary>
        readonly List<(Bounds Wall, int Side, float Top)> newWalls = new List<(Bounds, int, float)>();

        const float FlatDepth = 0.9f;
        const float MostPushOut = 0.4f;

        /// <summary>
        /// A flat piece (a door with its frame, a panel, a picture) whose back sinks into the face of a swapped wall is pushed
        /// out until it sits on the wall. In the other scene its back often filled a gap in that scene's wall, which the base
        /// wall does not have, so the new wall would cover it.
        /// </summary>
        void PushOffWalls()
        {
            foreach (PlanUnit u in placedUnits)
            {
                if (!placedBox.TryGetValue(u.Id, out Bounds box) || plan.LeaveOut.ContainsKey(u.Id)) continue;
                if (!plan.Fits.ContainsKey(u.Id) && !spots.ContainsKey(u.Id)) continue;
                foreach (var (wall, side, top) in newWalls)
                {
                    int n = side < 2 ? 0 : 2, along = 2 - n;
                    if (box.size[n] >= FlatDepth || box.size[along] < 0.5f) continue;
                    if (box.min.y >= top || box.max.y <= wall.min.y) continue;
                    float overlap = Mathf.Min(box.max[along], wall.max[along]) - Mathf.Max(box.min[along], wall.min[along]);
                    if (overlap < 0.5f * box.size[along]) continue;

                    float d = Inward(side)[n];
                    // The new wall is the kit panel, centred where the old wall was: its face is at most 0.1 from that centre.
                    float front = wall.center[n] + d * Mathf.Min(wall.size[n] / 2f, 0.1f);
                    // Its middle goes just in front of the wall face: a thin panel then rests on the wall, and a door with deep
                    // posts keeps them set into the wall, as in the reference merge.
                    float face = d > 0 ? box.max[n] : box.min[n];
                    float stand = Mathf.Min(box.size[n] / 2f + 0.01f, 0.06f);
                    float sunk = (front + d * stand - box.center[n]) * d;
                    if (sunk <= 0.01f || sunk > MostPushOut || (face - front) * d <= 0f) continue;

                    Vector3 move = Vector3.zero;
                    move[n] = d * (sunk + 0.01f);
                    if (plan.Fits.TryGetValue(u.Id, out ObjectFit fit) && fit.Place != null)
                        fit.Place = new double[] { fit.Place[0] + move.x, fit.Place[1] + move.y, fit.Place[2] + move.z };
                    else
                        plan.Fits[u.Id] = new ObjectFit { Place = D(u.Pivot + (box.center - u.Render.center) + move) };
                    box.center += move;
                    placedBox[u.Id] = box;
                    if (spots.TryGetValue(u.Id, out Vector4 spot) && spot.x > spot.y) spots[u.Id] = new Vector4(box.min.x - 1f, box.max.x + 1f, box.min.z - 1f, box.max.z + 1f);
                    log.AppendLine("pushed off wall: " + u.Name + " by " + (sunk + 0.01f).ToString("0.00"));
                }
            }
        }

        /// <summary>A long thin piece (pipe, trim) as fitted: its ends in the other scene and in the base scene.</summary>
        sealed class PipeRun
        {
            public PlanUnit U;
            public Bounds Source;
            public Vector3 C0, C1, Middle;
            public int Axis;
        }

        readonly Dictionary<long, PipeRun> pipeRuns = new Dictionary<long, PipeRun>();

        /// <summary>How high each swapped or raised base wall reaches now.</summary>
        readonly Dictionary<long, float> wallTop = new Dictionary<long, float>();

        /// <summary>Where a pipe's end was in the other scene, and where it ends up.</summary>
        sealed class PipeEnd
        {
            public long Pipe;
            public Vector3 Source, Target;
        }

        readonly Dictionary<string, PipeEnd> pipeEnds = new Dictionary<string, PipeEnd>();

        /// <summary>
        /// Once the walls are known, each kept pipe's loose ends are run to a wall or drawn back out of one, and the fit is
        /// redone if they moved. Then fittings are kept on the pipe ends they sat on.
        /// </summary>
        void FinishPipes()
        {
            foreach (PipeRun r in pipeRuns.Values)
            {
                PlanUnit u = r.U;
                if (!plan.Fits.ContainsKey(u.Id) && !spots.ContainsKey(u.Id)) continue;
                if (plan.LeaveOut.ContainsKey(u.Id)) continue;
                Vector3 c0 = r.C0, c1 = r.C1;
                ReachWalls(u, r.Source, ref c0, ref c1, r.Axis, r.Middle);

                // Only round runs (pipes) carry fittings; trim and skirting do not.
                int across = r.Axis == 0 ? 2 : 0;
                bool round = Mathf.Abs(r.Source.size.y - r.Source.size[across]) < 0.05f;
                for (int end = 0; round && end < 2; end++)
                {
                    Vector3 from = r.Source.center, to = r.Middle;
                    from[r.Axis] = end == 0 ? r.Source.min[r.Axis] : r.Source.max[r.Axis];
                    to[r.Axis] = end == 0 ? c0[r.Axis] : c1[r.Axis];
                    to.y = (c0.y + c1.y) / 2f;
                    pipeEnds[u.Id + ":" + end] = new PipeEnd { Pipe = u.Id, Source = from, Target = to };
                }
                if (Mathf.Abs(c0[r.Axis] - r.C0[r.Axis]) < 0.001f && Mathf.Abs(c1[r.Axis] - r.C1[r.Axis]) < 0.001f) continue;

                Vector3 size = r.Source.size;
                size[r.Axis] = Mathf.Abs(c1[r.Axis] - c0[r.Axis]);
                var target = new Bounds((c0 + c1) / 2f, size);
                bool aligned = FitTo(u, target, out Vector3 pivot, out Vector3 scale);
                if (!aligned) continue;
                plan.Fits[u.Id] = new ObjectFit { Place = D(pivot), Scale = D(scale) };
                if (!spots.TryGetValue(u.Id, out Vector4 spot) || spot.x > spot.y)
                    spots[u.Id] = new Vector4(target.min.x - 1f, target.max.x + 1f, target.min.z - 1f, target.max.z + 1f);
            }
            KeepJoints(placedUnits);
        }

        /// <summary>
        /// A small fitting (elbow, valve, gauge) that sat on a pipe's end in the other scene stays on that end: it can lie in
        /// another room than the pipe, whose own fit would pull the joint apart.
        /// </summary>
        void KeepJoints(List<PlanUnit> found)
        {
            foreach (PlanUnit u in found)
            {
                if (!u.HasRenderer || !plan.Fits.ContainsKey(u.Id) && !spots.ContainsKey(u.Id)) continue;
                Vector3 s = u.Render.size;
                if (Mathf.Max(s.x, Mathf.Max(s.y, s.z)) > 1f) continue;
                var probe = new Bounds(u.Render.center, u.Render.size + Vector3.one * 0.1f);

                PipeEnd best = null;
                float bestDistance = float.MaxValue;
                foreach (PipeEnd e in pipeEnds.Values)
                {
                    if (e.Pipe == u.Id || !probe.Contains(e.Source)) continue;
                    float d = (e.Source - u.Render.center).sqrMagnitude;
                    if (d < bestDistance) { bestDistance = d; best = e; }
                }
                if (best == null) continue;

                Vector3 centre = best.Target + (u.Render.center - best.Source);
                ObjectFit fit = plan.Fits.TryGetValue(u.Id, out ObjectFit held) ? held : null;
                Vector3 now = fit != null && fit.Place != null ? u.Render.center + (new Vector3((float)fit.Place[0], (float)fit.Place[1], (float)fit.Place[2]) - u.Pivot) : u.Render.center + PureShiftOf(u);
                if ((now - centre).sqrMagnitude < 0.0025f) continue;
                Vector3 place = u.Pivot + (centre - u.Render.center);
                plan.Fits[u.Id] = new ObjectFit { Place = D(place), Scale = fit?.Scale };
                if (!spots.TryGetValue(u.Id, out Vector4 spot) || spot.x > spot.y) spots[u.Id] = new Vector4(centre.x - 2f, centre.x + 2f, centre.z - 2f, centre.z + 2f);
                log.AppendLine("joint kept: " + u.Name + " follows its pipe's end, moved " + (centre - now).magnitude.ToString("0.00"));
            }
        }

        /// <summary>The shift an object gets from the room it moves with, when it has no fit of its own.</summary>
        Vector3 PureShiftOf(PlanUnit u)
        {
            RoomMap m = MapAt(u.Bounds.center, false, null, u.Bounds);
            return m != null ? m.Map(u.Pivot) - u.Pivot : Vector3.zero;
        }

        void FitIn(PlanUnit u, RoomMap m, bool keep, AddedObject ao, Vector3? preferred, bool inRoom = true)
        {
            ObjectFit fit = MakeFit(u, m, preferred, out Bounds box);
            placedBox[u.Id] = box;

            // Where the checks expect to find it: in its target room, or for an object that only moves with a part of the scene, around where it lands.
            float reach = 1f + Mathf.Max(u.Bounds.size.x, u.Bounds.size.z);
            Vector4 spot = inRoom || fit.Place == null ? new Vector4(m.T.X0, m.T.X1, m.T.Z0, m.T.Z1)
                : new Vector4((float)fit.Place[0] - reach, (float)fit.Place[0] + reach, (float)fit.Place[2] - reach, (float)fit.Place[2] + reach);
            if (u.CeilingLike)
            {
                float top = u.Bounds.max.y + m.Dy;
                ceilingTop[m.T] = ceilingTop.TryGetValue(m.T, out float held) ? Mathf.Max(held, top) : top;
            }

            // A pure shift by the amount the merge already moves it needs no fit, and is no special case for the checks either.
            if (!keep && m.Pure && fit.Scale == null && ao != null && ao.Room >= 0 && ao.Room < first.RoomMoves.Count && first.RoomMoves[ao.Room].ShiftValues != null)
            {
                double[] s = first.RoomMoves[ao.Room].ShiftValues;
                if (Mathf.Abs((float)s[0] - m.Shift.x) < 0.02f && Mathf.Abs((float)s[1] - m.Shift.y) < 0.02f && Mathf.Abs((float)s[2] - m.Shift.z) < 0.02f)
                {
                    // Not a planned object: only its room is noted (an empty box), and an object moving with a distant part gets its landing.
                    spots[u.Id] = inRoom ? new Vector4(1f, 0f, 1f, 0f) : spot;
                    mapped[m] = mapped.TryGetValue(m, out int n0) ? n0 + 1 : 1;
                    return;
                }
            }

            plan.Fits[u.Id] = fit;
            log.AppendLine("fit " + u.Name + " -> " + (fit.Place != null ? new Vector3((float)fit.Place[0], (float)fit.Place[1], (float)fit.Place[2]).ToString("0.00") : "?") + " in base room " + m.T.Index + (keep ? " KEEP" : ""));

            // Keep only overrides the merge's own leave-out rules, so it is only needed for what the merge left out.
            if (keep) plan.Keep.Add(u.Id);
            spots[u.Id] = spot;
            mapped[m] = mapped.TryGetValue(m, out int n) ? n + 1 : 1;
        }

        static double[] D(Vector3 v) { return new double[] { v.x, v.y, v.z }; }

        /// <summary>The shift of a room as a rigid move, for comparing neighbours.</summary>
        static bool RigidShift(RoomMap m, out Vector3 shift)
        {
            shift = m.Shift;
            return m.Pure && !m.Mirrored;
        }

        static bool NamedLikeTrim(PlanUnit u)
        {
            return u.Name.IndexOf("Skirting", StringComparison.OrdinalIgnoreCase) >= 0 || u.Name.IndexOf("Trim", StringComparison.OrdinalIgnoreCase) >= 0
                || u.Name.IndexOf("Baseboard", StringComparison.OrdinalIgnoreCase) >= 0 || u.Name.IndexOf("Molding", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        ObjectFit MakeFit(PlanUnit u, RoomMap m, Vector3? preferred)
        {
            return MakeFit(u, m, preferred, out Bounds ignored);
        }

        /// <summary>The fit, and the box the object fills once fitted.</summary>
        ObjectFit MakeFit(PlanUnit u, RoomMap m, Vector3? preferred, out Bounds placed)
        {
            placed = new Bounds(m.Map(u.Pivot), Vector3.zero);
            if (!u.HasRenderer) return new ObjectFit { Place = D(m.Map(u.Pivot)) };

            Bounds b = u.Render;
            Vector3 c0 = m.Map(b.min), c1 = m.Map(b.max), middle = m.Map(b.center);
            Vector3 size = b.size;
            bool pipeX = !m.Mirrored && size.x > StretchOver && size.z < 1f && size.y < 1f;
            bool pipeZ = !m.Mirrored && size.z > StretchOver && size.x < 1f && size.y < 1f;

            // A pipe can run from one room into the next: each end follows the room it is in, and the rest stays in line.
            if (pipeX)
            {
                RoomMap e0 = MapAt(new Vector3(b.min.x, b.center.y, b.center.z), false, preferred) ?? m;
                RoomMap e1 = MapAt(new Vector3(b.max.x, b.center.y, b.center.z), false, preferred) ?? m;
                if (EndsApart(e0, e1) || EndsApart(e0, m) || EndsApart(e1, m)) e0 = e1 = m;
                c0.x = e0.MapX(b.min.x);
                c1.x = e1.MapX(b.max.x);
                c0.z = c1.z = middle.z;
            }
            else if (pipeZ)
            {
                RoomMap e0 = MapAt(new Vector3(b.center.x, b.center.y, b.min.z), false, preferred) ?? m;
                RoomMap e1 = MapAt(new Vector3(b.center.x, b.center.y, b.max.z), false, preferred) ?? m;
                if (EndsApart(e0, e1) || EndsApart(e0, m) || EndsApart(e1, m)) e0 = e1 = m;
                c0.z = e0.MapZ(b.min.z);
                c1.z = e1.MapZ(b.max.z);
                c0.x = c1.x = middle.x;
            }
            // Its ends are checked against the walls once the walls are planned (they may be raised).
            if (pipeX || pipeZ) pipeRuns[u.Id] = new PipeRun { U = u, Source = b, C0 = c0, C1 = c1, Middle = middle, Axis = pipeX ? 0 : 2 };

            // Only what is made to fit a room's length stretches: ceilings, pipes, trim, and anything that spans most of the room.
            bool shaped = u.CeilingLike || NamedLikeTrim(u);
            bool stretchX = size.x > StretchOver && (shaped || pipeX || size.x >= StretchShare * m.S.Width);
            bool stretchZ = size.z > StretchOver && (shaped || pipeZ || size.z >= StretchShare * m.S.Depth);

            Vector3 center = (c0 + c1) / 2;
            float fx = stretchX ? Factor(size.x, Mathf.Abs(c1.x - c0.x)) : 1f;
            float fz = stretchZ ? Factor(size.z, Mathf.Abs(c1.z - c0.z)) : 1f;
            if (fx < 0.01f) fx = 1f;
            if (fz < 0.01f) fz = 1f;

            var target = new Bounds(center, new Vector3(size.x * fx, size.y, size.z * fz));
            bool resized = Mathf.Abs(fx - 1f) > 0.001f || Mathf.Abs(fz - 1f) > 0.001f;
            placed = target;
            if (!resized)
                return new ObjectFit { Place = D(u.Pivot + (center - b.center)) };

            bool aligned = FitTo(u, target, out Vector3 pivot, out Vector3 scale);
            return new ObjectFit { Place = D(pivot), Scale = aligned ? D(scale) : null };
        }

        const float PipeReach = 3f;
        const float PipeTuck = 0.1f;

        /// <summary>
        /// A pipe end that was free in the other scene (not joined to an elbow, valve or other fitting) and now stops in mid-air
        /// is run on to the nearest base wall straight ahead, up to PipeReach, and tucked into it. In the other scene such an
        /// end went into a wall that the base scene has somewhere else.
        /// </summary>
        void ReachWalls(PlanUnit u, Bounds source, ref Vector3 c0, ref Vector3 c1, int axis, Vector3 middle)
        {
            for (int end = 0; end < 2; end++)
            {
                Vector3 from = source.center;
                from[axis] = end == 0 ? source.min[axis] : source.max[axis];
                if (JoinedInSource(u, from, axis)) continue;

                Vector3 at = middle;
                at[axis] = end == 0 ? c0[axis] : c1[axis];
                float dir = end == 0 ? -1f : 1f;
                float? gap = WallAhead(at, axis, dir);

                // An end just through a thin wall shows as a stub in the next room: it is drawn back into the wall.
                if (!gap.HasValue || gap.Value > 0f)
                {
                    float? back = StubThroughWall(at, axis, dir);
                    if (back.HasValue)
                    {
                        if (end == 0) c0[axis] -= back.Value * dir; else c1[axis] -= back.Value * dir;
                        log.AppendLine("pipe end drawn back into wall: " + u.Name + " by " + back.Value.ToString("0.00"));
                        continue;
                    }
                }
                if (!gap.HasValue || gap.Value <= 0f) continue;
                float moved = (gap.Value + PipeTuck) * dir;
                if (end == 0) c0[axis] += moved; else c1[axis] += moved;
                log.AppendLine("pipe end run to wall: " + u.Name + " by " + Mathf.Abs(moved).ToString("0.00"));
            }
        }

        /// <summary>
        /// How far to draw a pipe end back so it stops in the middle of a thin wall it has just passed through: the wall's far
        /// face is behind the end by at most a metre. Null if the end is not just past a wall.
        /// </summary>
        float? StubThroughWall(Vector3 p, int axis, float dir)
        {
            int a1 = axis == 0 ? 2 : 0;
            float? best = null;
            foreach (PlanUnit w in tgt.Units)
            {
                if (!w.HasSolid) continue;
                Bounds s = w.Solid;
                if (s.size[axis] > 1f || s.size[a1] < 1f) continue;
                float top = wallTop.TryGetValue(w.Id, out float raised) ? Mathf.Max(s.max.y, raised) : s.max.y;
                if (p.y < s.min.y || p.y > top || p[a1] < s.min[a1] || p[a1] > s.max[a1]) continue;
                float past = dir > 0 ? p[axis] - s.max[axis] : s.min[axis] - p[axis];
                if (past <= 0.02f || past > 1f) continue;
                float back = past + s.size[axis] / 2f;
                if (!best.HasValue || back < best.Value) best = back;
            }
            return best;
        }

        /// <summary>Whether a pipe end touches a small piece (elbow, valve, gauge) in the other scene. Walls and floors don't count.</summary>
        bool JoinedInSource(PlanUnit u, Vector3 end, int axis)
        {
            var probe = new Bounds(end, Vector3.one * 0.3f);
            foreach (PlanUnit o in src.Units)
            {
                if (o.Id == u.Id || !o.HasRenderer) continue;
                Vector3 s = o.Render.size;
                if (Mathf.Max(s.x, Mathf.Max(s.y, s.z)) > StretchOver) continue;
                if (o.Render.Intersects(probe)) return true;
            }
            return false;
        }

        /// <summary>
        /// How far ahead of a point, along an axis, the nearest solid base object starts, within PipeReach. 0 if the point is
        /// already in one, null if there is none.
        /// </summary>
        float? WallAhead(Vector3 p, int axis, float dir)
        {
            int a1 = axis == 0 ? 2 : 0;
            float? best = null;
            foreach (PlanUnit w in tgt.Units)
            {
                if (!w.HasSolid) continue;
                Bounds s = w.Solid;
                float top = wallTop.TryGetValue(w.Id, out float raised) ? Mathf.Max(s.max.y, raised) : s.max.y;
                if (p.y < s.min.y || p.y > top || p[a1] < s.min[a1] || p[a1] > s.max[a1]) continue;
                if (p[axis] >= s.min[axis] - 0.02f && p[axis] <= s.max[axis] + 0.02f) return 0f;
                float gap = dir > 0 ? s.min[axis] - p[axis] : p[axis] - s.max[axis];
                if (gap <= 0f || gap > PipeReach) continue;
                if (!best.HasValue || gap < best.Value) best = gap;
            }
            return best;
        }

        /// <summary>Two rooms moved by very different amounts: a pipe touching both is not one run, so its ends follow its own room.</summary>
        static bool EndsApart(RoomMap a, RoomMap b)
        {
            return RigidShift(a, out Vector3 sa) && RigidShift(b, out Vector3 sb) && (sa - sb).magnitude > DifferentShift;
        }

        // ---------------------------------------------------------------- floors

        /// <summary>How much of a room a flat slab covers. Small slabs, such as a machine's base, are dressing, not floors.</summary>
        static float SlabShare(PlanUnit u, RoomMap m)
        {
            Bounds b = u.Render;
            float ix = Mathf.Min(b.max.x, m.S.X1) - Mathf.Max(b.min.x, m.S.X0), iz = Mathf.Min(b.max.z, m.S.Z1) - Mathf.Max(b.min.z, m.S.Z0);
            return ix > 0 && iz > 0 ? ix * iz / m.S.Area : 0f;
        }

        void PlanFloor(PlanUnit u, RoomMap m, bool isAdded)
        {
            Bounds b = u.Render;
            float ix = Mathf.Min(b.max.x, m.S.X1) - Mathf.Max(b.min.x, m.S.X0), iz = Mathf.Min(b.max.z, m.S.Z1) - Mathf.Max(b.min.z, m.S.Z0);
            float cover = ix > 0 && iz > 0 ? ix * iz / m.S.Area : 0;

            ObjectFit fit = MakeFit(u, m, null, out Bounds placed);

            // A base slab is hidden only if it lies inside the target room and the replacement covers it.
            var baseFloors = tgt.Floors.Where(f => f.B.min.x >= m.T.X0 - 0.5f && f.B.max.x <= m.T.X1 + 0.5f && f.B.min.z >= m.T.Z0 - 0.5f && f.B.max.z <= m.T.Z1 + 0.5f
                && Mathf.Abs(f.B.max.y - m.T.Floor) <= 0.5f && Covered(f.B, placed) >= FloorCovered).ToList();
            var used = new HashSet<string>(baseFloors.SelectMany(f => f.Materials));
            bool newLook = u.Materials.Any(x => !used.Contains(x));

            if (cover >= 0.6f && newLook && baseFloors.Count > 0)
            {
                plan.Keep.Add(u.Id);
                plan.Fits[u.Id] = fit;
                spots[u.Id] = new Vector4(m.T.X0, m.T.X1, m.T.Z0, m.T.Z1);
                mapped[m] = mapped.TryGetValue(m, out int n) ? n + 1 : 1;
                foreach (FloorSlab f in baseFloors) Hide(f);
                floorsReplaced++;
                log.AppendLine("floor " + u.Name + " replaces the look of " + baseFloors.Count + " base floor(s) in base room " + m.T.Index);
            }
            else if (isAdded)
            {
                plan.LeaveOut[u.Id] = LeftOutReason.BaseDecidesLayout;
            }
        }

        /// <summary>The share of a slab's footprint that another box covers.</summary>
        static float Covered(Bounds slab, Bounds by)
        {
            float ix = Mathf.Min(slab.max.x, by.max.x) - Mathf.Max(slab.min.x, by.min.x), iz = Mathf.Min(slab.max.z, by.max.z) - Mathf.Max(slab.min.z, by.min.z);
            float area = slab.size.x * slab.size.z;
            return ix > 0 && iz > 0 && area > 0.01f ? ix * iz / area : 0f;
        }

        void Hide(FloorSlab f)
        {
            string target = null;
            if (f.Unit.IsPrefab)
            {
                Renderer source = PrefabUtility.GetCorrespondingObjectFromSource(f.Renderer);
                if (source == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long local)) return;
                target = "{fileID: " + local + ", guid: " + guid + ", type: 3}";
            }
            plan.HideRenderers.Add(new HideRenderer { BaseObject = f.Unit.Id, RendererTarget = target });
        }

        // ---------------------------------------------------------------- swapping walls

        sealed class WallInfo
        {
            public PlanUnit U;
            public RoomMap M;
            public int Side;
            public float Lo, Hi;
            public float NewTop;
        }

        void PlanWalls()
        {
            if (kitRef == null || kitMaps.Count == 0) return;

            // The base walls along each kit room's edges.
            var alongOf = new Dictionary<RoomMap, List<WallInfo>>();
            foreach (RoomMap m in kitMaps)
            {
                var along = new List<WallInfo>();
                foreach (PlanUnit u in tgt.Units)
                {
                    if (!IsWall(u, 0.5f) || NamedLikeOpening(u) || kitKinds.Contains(u.Kind)) continue;
                    Bounds wb = u.WallBounds;
                    int side = SideOf(wb, m.T, 8f, out float lo, out float hi, -0.5f);
                    if (side < 0) continue;
                    along.Add(new WallInfo { U = u, M = m, Side = side, Lo = lo, Hi = hi, NewTop = u.Bounds.max.y });
                }
                alongOf[m] = along;
            }

            // Each wall belongs to the kit room it runs along the furthest (a wall can touch the end of a neighbouring room).
            var owner = new Dictionary<long, RoomMap>();
            var ownLength = new Dictionary<long, float>();
            foreach (RoomMap m in kitMaps)
                foreach (WallInfo w in alongOf[m])
                {
                    float length = w.Hi - w.Lo;
                    if (ownLength.TryGetValue(w.U.Id, out float held) && held >= length) continue;
                    owner[w.U.Id] = m;
                    ownLength[w.U.Id] = length;
                }

            // First the walls that stand on the floor are swapped, in every room, then the ones above doors are raised.
            foreach (RoomMap m in kitMaps)
            {
                float? ceiling = ceilingTop.TryGetValue(m.T, out float c) ? c : (float?)null;
                foreach (WallInfo w in alongOf[m])
                {
                    PlanUnit u = w.U;
                    Bounds b = u.Bounds;
                    if (swapped.Contains(u.Id)) continue;
                    if (owner.TryGetValue(u.Id, out RoomMap own) && own != m) continue;
                    if (!MaySwap(u, out string why))
                    {
                        log.AppendLine("wall kept: " + u.Name + " " + why);
                        continue;
                    }
                    if (b.size.y >= StretchOver && Mathf.Abs(b.min.y - m.T.Floor) <= 1f)
                    {
                        // A wall reaches its room's ceiling, but not past the room on its far side: that room's ceiling, or
                        // its floor if it is on a higher level. It never ends up lower than it was.
                        float top = ceiling.HasValue ? ceiling.Value : b.max.y;
                        float? cap = NeighbourCap(u.WallBounds, m, w.Side);
                        if (cap.HasValue && cap.Value < top)
                        {
                            top = cap.Value;
                            log.AppendLine("wall held to the room behind it: " + u.Name + " at " + top.ToString("0.00"));
                        }
                        top = Mathf.Max(b.max.y, top);
                        SwapWall(u, b, top, w.Side);
                        newWalls.Add((b, w.Side, top));
                        w.NewTop = top;
                        wallTop[u.Id] = top;
                        swapped.Add(u.Id);
                    }
                }
            }

            foreach (RoomMap m in kitMaps)
            {
                if (!ceilingTop.TryGetValue(m.T, out float ceiling)) continue;
                foreach (WallInfo w in alongOf[m])
                {
                    PlanUnit u = w.U;
                    Bounds b = u.Bounds;
                    if (swapped.Contains(u.Id)) continue;
                    if (!MaySwap(u, out string why)) continue;
                    if (b.min.y - m.T.Floor <= 1f || ceiling <= b.max.y + 0.4f) continue;


                    var target = new Bounds(new Vector3(b.center.x, (b.min.y + ceiling) / 2, b.center.z), new Vector3(b.size.x, ceiling - b.min.y, b.size.z));
                    if (!FitTo(u, target, out Vector3 pivot, out Vector3 scale)) continue;
                    plan.BaseResizes.Add(new BaseResize { BaseObject = u.Id, Position = D(pivot), Scale = D(scale) });
                    resizes++;
                    w.NewTop = ceiling;
                    wallTop[u.Id] = ceiling;
                    swapped.Add(u.Id);
                    log.AppendLine("wall raised: " + u.Name + " to " + ceiling.ToString("0.00"));
                }
            }

            foreach (RoomMap m in kitMaps)
                if (ceilingTop.TryGetValue(m.T, out float ceiling)) PlanStrips(m, ceiling, alongOf[m]);
        }

        /// <summary>
        /// The highest a wall may reach without cutting into the room on its far side: that room's ceiling, or its floor when it
        /// lies on a higher level (a wall under a landing stops where the landing starts). Null when no matched room is there.
        /// </summary>
        float? NeighbourCap(Bounds wall, RoomMap m, int side)
        {
            int opposite = side ^ 1;
            bool alongZ = wall.size.z >= wall.size.x;
            if ((opposite < 2) != alongZ) return null;
            float line = opposite < 2 ? wall.center.x : wall.center.z;
            float a0 = alongZ ? wall.min.z : wall.min.x, a1 = alongZ ? wall.max.z : wall.max.x;
            float? cap = null;
            foreach (RoomMap other in maps)
            {
                if (other == m || other.Mirrored) continue;
                if (Mathf.Abs(line - other.T.Line(opposite)) > RoomMargin) continue;
                float e0 = alongZ ? other.T.Z0 : other.T.X0, e1 = alongZ ? other.T.Z1 : other.T.X1;
                if (Mathf.Min(a1, e1) - Mathf.Max(a0, e0) < 0.5f) continue;
                if (other.T.Floor > wall.max.y + RoomHeight || other.T.Floor < wall.min.y - FloorSlack) continue;
                float limit;
                if (other.T.Floor > wall.min.y + 1f) limit = other.T.Floor;
                else if (ceilingTop.TryGetValue(other.T, out float c)) limit = c;
                else continue;
                cap = cap.HasValue ? Mathf.Min(cap.Value, limit) : limit;
            }
            return cap;
        }

        /// <summary>
        /// The same test the merge applies: a wall on a special layer, tagged, switched off, or an instance that changes more
        /// than its shape, place and look, is refused there, so it is not planned here.
        /// </summary>
        static bool IsPlainObject(PlanUnit u)
        {
            foreach (Transform t in u.Go.GetComponentsInChildren<Transform>(true))
                if (t.gameObject.layer != 0 || !t.CompareTag("Untagged")) return false;
            if (!u.Go.activeSelf) return false;
            if (!u.IsPrefab) return true;
            PropertyModification[] mods = PrefabUtility.GetPropertyModifications(u.Go);
            if (mods == null) return true;
            foreach (PropertyModification m in mods)
                if (m.propertyPath.StartsWith("m_IsActive", StringComparison.Ordinal) || m.propertyPath.StartsWith("m_Layer", StringComparison.Ordinal)
                    || m.propertyPath.StartsWith("m_TagString", StringComparison.Ordinal) || m.propertyPath.StartsWith("m_Enabled", StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>Whether a base wall is plain enough to be replaced or reshaped. Says why not, if not.</summary>
        bool MaySwap(PlanUnit u, out string why)
        {
            why = null;
            if (u.Gameplay) why = "has a gameplay script";
            else if (!WorldAxes(u.Rotation, new int[3])) why = "is not axis-aligned";
            else if (!u.Materials.Overlaps(kitRef.Materials)) why = "has no material the kit uses";
            else if (first.PairedBase.Contains(u.Id)) why = "is paired with the other scene";
            else if (!IsPlainObject(u)) why = "is on another layer, tagged, or has changes the swap would lose";
            return why == null;
        }

        void SwapWall(PlanUnit u, Bounds b, float top, int side)
        {
            bool alongZ = b.size.z >= b.size.x;
            float length = alongZ ? b.size.z : b.size.x;
            float yaw = kitLongIndex == 2 ? (alongZ ? 0f : 270f) : (alongZ ? 90f : 0f);

            // Turn the copy so the same face looks into the room as in the other scene.
            if (kitInward != Vector3.zero)
            {
                Vector3 facing = Vector3.Scale(kitRef.LocalScale, kitInward).normalized;
                float bestDot = -2f;
                for (int turn = 0; turn < 4; turn++)
                {
                    float dot = Vector3.Dot(Quaternion.Euler(0f, turn * 90f, 0f) * facing, Inward(side));
                    if (dot > bestDot)
                    {
                        bestDot = dot;
                        yaw = turn * 90f;
                    }
                }
            }
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);

            Vector3 scale = kitRef.LocalScale;
            scale[kitLongIndex] = length / Mathf.Max(0.001f, kitLocal.size[kitLongIndex]);
            scale.y = (top - b.min.y) / Mathf.Max(0.001f, kitLocal.size.y);
            var center = new Vector3(b.center.x, (b.min.y + top) / 2, b.center.z);
            Vector3 pivot = center - rotation * Vector3.Scale(scale, kitLocal.center);

            string kitName = kitRef.Name;
            int paren = kitName.IndexOf(" (", StringComparison.Ordinal);
            if (paren > 0) kitName = kitName.Substring(0, paren);
            plan.WallSwaps.Add(new WallSwap
            {
                BaseWall = u.Id,
                KitInstance = kitRef.Id,
                Name = kitName + " for " + u.Name,
                Position = D(pivot),
                Rotation = new double[] { rotation.x, rotation.y, rotation.z, rotation.w },
                Scale = D(scale),
            });
            swaps++;

            // Walls may carry ProBuilder scripts, which the swap is allowed to drop.
            foreach (MonoBehaviour mb in u.Go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                MonoScript script = MonoScript.FromMonoBehaviour(mb);
                if (script != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(script, out string guid, out long local)) plan.AllowedWallScripts.Add(guid);
            }
        }

        /// <summary>Under the new ceiling, any stretch above a door or window that no wall covers gets a plain strip.</summary>
        void PlanStrips(RoomMap m, float ceiling, List<WallInfo> walls)
        {
            foreach (PlanUnit u in tgt.Units)
            {
                if (!NamedLikeOpening(u) || (!u.HasRenderer && !u.HasSolid)) continue;
                Bounds b = u.Bounds;
                int side = SideOf(b, m.T, 1.5f, out float lo, out float hi);
                if (side < 0 || b.max.y >= ceiling - 1.0f) continue;

                // Parts of the opening's width that no wall reaching the ceiling covers.
                var gaps = new List<Vector2> { new Vector2(lo, hi) };
                foreach (WallInfo w in walls.Where(x => x.Side == side && x.NewTop >= ceiling - 0.6f))
                {
                    var rest = new List<Vector2>();
                    foreach (Vector2 g in gaps)
                    {
                        if (w.Hi <= g.x || w.Lo >= g.y) rest.Add(g);
                        else
                        {
                            if (w.Lo > g.x) rest.Add(new Vector2(g.x, w.Lo));
                            if (w.Hi < g.y) rest.Add(new Vector2(w.Hi, g.y));
                        }
                    }
                    gaps = rest;
                }

                WallInfo copy = walls.FirstOrDefault(x => x.Side == side && WorldAxes(x.U.Rotation, new int[3])) ?? walls.FirstOrDefault(x => WorldAxes(x.U.Rotation, new int[3]));
                if (copy == null) continue;
                bool xEdge = side < 2;
                float thickness = Mathf.Min(copy.U.Bounds.size.x, copy.U.Bounds.size.z);
                float bottom = b.max.y - 0.1f;
                foreach (Vector2 g in gaps)
                {
                    if (g.y - g.x <= 0.5f) continue;
                    Vector3 center = xEdge
                        ? new Vector3(b.center.x, (bottom + ceiling) / 2, (g.x + g.y) / 2)
                        : new Vector3((g.x + g.y) / 2, (bottom + ceiling) / 2, b.center.z);
                    Vector3 size = xEdge ? new Vector3(thickness, ceiling - bottom, g.y - g.x) : new Vector3(g.y - g.x, ceiling - bottom, thickness);
                    if (!FitTo(copy.U, new Bounds(center, size), out Vector3 pivot, out Vector3 scale)) continue;
                    plan.PlainStrips.Add(new PlainStrip { CopyOf = copy.U.Id, Name = "Wall above " + u.Name, Position = D(pivot), Scale = D(scale) });
                    strips++;
                    log.AppendLine("strip above " + u.Name + " from " + g.x.ToString("0.0") + " to " + g.y.ToString("0.0") + ", y " + bottom.ToString("0.00") + ".." + ceiling.ToString("0.00"));
                }
            }
        }

        // ---------------------------------------------------------------- report

        void WriteNotes()
        {
            plan.RoomNotes.Add(maps.Count + " rooms matched between the two scenes.");
            foreach (RoomMap m in maps)
            {
                mapped.TryGetValue(m, out int n);
                string kind = m.Mirrored ? "mirrored, only ceilings and lights" : m.Pure ? "moved by " + m.Shift.ToString("0.00") : "fitted";
                plan.RoomNotes.Add("Room x " + m.S.X0.ToString("0.0") + ".." + m.S.X1.ToString("0.0") + " z " + m.S.Z0.ToString("0.0") + ".." + m.S.Z1.ToString("0.0")
                    + " -> x " + m.T.X0.ToString("0.0") + ".." + m.T.X1.ToString("0.0") + " z " + m.T.Z0.ToString("0.0") + ".." + m.T.Z1.ToString("0.0")
                    + " (" + kind + ", " + n + " objects" + (kitMaps.Contains(m) ? ", wall kit" : "") + ")");
            }
            if (kitRef != null) plan.RoomNotes.Add("Wall kit " + kitRef.Kind.Replace("prefab:", "") + ": " + swaps + " plain walls swapped, " + resizes + " raised to the new ceiling, " + strips + " strips closing gaps above doors and windows.");
            if (floorsReplaced > 0) plan.RoomNotes.Add(floorsReplaced + " floors take the other scene's look; the base floor stays for collision.");
        }
    }
}
