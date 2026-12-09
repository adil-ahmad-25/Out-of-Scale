using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Builds the RoomRegistry ("== LIGHTING ==/Room Registry") for the Room Light Manager.
    //   Build Room List     seeds = "Room Probe N" boxes + "FL ..." manual rooms, each FITTED TO THE WALLS with raycasts
    //                       (RoomWallFit): floor/ceiling/walls from medians of architecture hits, L-shapes split into two
    //                       volumes, seeds that fit the same space merged. Lamps by containment (1 m fallback for wall lamps),
    //                       "Auto F<n> <k>" rooms seeded at lamps still in no room, neighbours only through real openings
    //                       (or stairs / vertical openings), link overrides, layer colours.
    //                       Only the registry is written. Lamps and probes are read only (checked before/after). Saves the scene,
    //                       unless it already had unsaved edits. Details: Temp/ClaudeCommands/RoomLights.build.report
    //   Fit Rooms To Walls (Dry Run)  same fit, nothing written: Temp/ClaudeCommands/RoomLights.fit.report
    //   Show Fit Debug      draws the sample rays of the last fit (green = wall hit used, red = outlier / no hit)
    //   Capture Room Views  (RoomLightCapture) PNG plans per floor + views inside rooms, Docs/Renders/room lights/
    //   Room List Report    Temp/ClaudeCommands/RoomLights.report
    //   Show Room Gizmos    toggles the scene-view boxes / labels / neighbour and lamp lines
    // Room index == position in the list; the name "Room N" uses the same N.
    public static class RoomLightRegistryBuilder
    {
        const string ScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string Dir = "Temp/ClaudeCommands";
        const string ReportPath = Dir + "/RoomLights.report", BuildReportPath = Dir + "/RoomLights.build.report";
        const string ImportReportPath = Dir + "/RoomLights.import.report", WireReportPath = Dir + "/RoomLights.wire.report", FitReportPath = Dir + "/RoomLights.fit.report";
        const string LitScenePath = "Assets/Out of Scale/OutOfScale Final Lit.unity";
        const float DuplicateOverlap = 0.5f;  // share of the smaller box's volume
        const float ClusterDist = 6f, ClusterPad = 1f;
        const string LightingRoot = "== LIGHTING ==", LampsRoot = "== LAMPS ==", RegistryName = "Room Registry";
        const string InteractiveFolder = "Interactive & Desk", NotInFinalFolder = "_Not in Final Lit";
        const string LightFolder = "Assets/Out of Scale/3D Assets/Light/";
        const string LmapPrefab = "Assets/Out of Scale/3D Assets/Lmap.prefab";
        const string HandLampFbx = "Assets/Out of Scale/3D Assets/HandLamp.fbx";
        const string MenuRoot = "Tools/Out of Scale/Lighting/Room Lights/";
        const string GizmoPref = "OutOfScale.RoomLights.ShowGizmos", FitDebugPref = "OutOfScale.RoomLights.ShowFitDebug";

        const float MaxProbeXZ = 40f;        // same filter as BrightnessFillFactors
        const float FloorBand = 6f;          // sort bands
        const float FallbackDist = 3f;       // lamp -> nearest box
        const float TouchGap = 0.6f;         // neighbour gap per axis
        const float MinSharedFace = 0.5f;    // m², side faces only (stacked rooms link through stairs only)
        const float DoorTouch = 0.3f;        // door bounds expanded by this
        const float DoorMaxXZ = 12f;         // bigger "door" objects are folders/groups, skipped
        const int MaxDoorRooms = 4;          // a door touching more rooms than this is skipped
        const int MaxColours = 7;
        const float BigRoom = 30f;
        const float LabelCull = 60f;

        // ---------------------------------------------------------------- menus

        [MenuItem(MenuRoot + "Build Room List")]
        static void BuildMenu()
        {
            var sb = new StringBuilder("BUILD ROOM LIST\n");
            Scene opened = default;
            try { opened = OpenFinalIfNeeded(sb); sb.AppendLine(Build(sb)); }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            finally { DisposeArch(); CloseIfOpened(opened, sb); }
            Write(BuildReportPath, sb.ToString());
        }

        [MenuItem(MenuRoot + "Room List Report")]
        static void ReportMenu()
        {
            var sb = new StringBuilder("ROOM LIST REPORT\n");
            Scene opened = default;
            try { opened = OpenFinalIfNeeded(sb); Report(sb); }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            finally { CloseIfOpened(opened, sb); }
            Write(ReportPath, sb.ToString());
        }

        [MenuItem(MenuRoot + "Import Room Boxes From Final Lit")]
        static void ImportMenu()
        {
            var sb = new StringBuilder("IMPORT ROOM BOXES FROM FINAL LIT\n");
            Scene opened = default;
            try { opened = OpenFinalIfNeeded(sb); sb.AppendLine(ImportFromFinalLit(sb)); }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            finally { CloseIfOpened(opened, sb); }
            Write(ImportReportPath, sb.ToString());
        }

        [MenuItem(MenuRoot + "Wire Room Light Manager")]
        static void WireMenu()
        {
            var sb = new StringBuilder("WIRE ROOM LIGHT MANAGER\n");
            Scene opened = default;
            try { opened = OpenFinalIfNeeded(sb); sb.AppendLine(WireManager(sb)); }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            finally { CloseIfOpened(opened, sb); }
            Write(WireReportPath, sb.ToString());
        }

        // If the Final scene is not loaded (another scene is open), open it additively for the run and close it after.
        // The active scene and its unsaved edits are not touched. Build saves the Final scene before it is closed.
        static Scene OpenFinalIfNeeded(StringBuilder sb)
        {
            Scene s = SceneManager.GetSceneByPath(ScenePath);
            if (s.IsValid() && s.isLoaded) return default;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return default;
            s = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            sb.AppendLine($"({ScenePath} was not open: opened additively for this run, active scene stays {SceneManager.GetActiveScene().path})");
            return s;
        }

        static void CloseIfOpened(Scene s, StringBuilder sb)
        {
            if (!s.IsValid()) return;
            if (s.isDirty) sb.AppendLine("WARNING: the additively opened Final scene was dirty at close; unsaved changes discarded");
            EditorSceneManager.CloseScene(s, true);
            sb.AppendLine("(closed the additively opened Final scene)");
        }

        [MenuItem(MenuRoot + "Show Room Gizmos")]
        static void ToggleGizmos()
        {
            EditorPrefs.SetBool(GizmoPref, !EditorPrefs.GetBool(GizmoPref, true));
            SceneView.RepaintAll();
        }

        [MenuItem(MenuRoot + "Show Room Gizmos", true)]
        static bool ToggleGizmosValidate()
        {
            Menu.SetChecked(MenuRoot + "Show Room Gizmos", EditorPrefs.GetBool(GizmoPref, true));
            return true;
        }

        // ---------------------------------------------------------------- shared scans

        class LampInfo
        {
            public GameObject go;
            public string path;
            public Vector3 point;       // bulb / renderer centre, or root position
            public bool eligible;       // active, not interactive, not parked
            public string excludedWhy;
        }

        static bool IsLampSource(string p) =>
            !string.IsNullOrEmpty(p) && (p.StartsWith(LightFolder) || p == LmapPrefab || p == HandLampFbx);

        static Transform FindAnywhere(Scene scene, string name)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == name) return root.transform;
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t;
            }
            return null;
        }

        static bool IsUnder(Transform t, Transform ancestor, string name)
        {
            for (Transform p = t.parent; p != null && p != ancestor; p = p.parent) if (p.name == name) return true;
            return false;
        }

        static List<LampInfo> ScanLamps(Scene scene, List<string> notes)
        {
            var list = new List<LampInfo>();
            // "== LAMPS ==" when the scene has it; otherwise (merged ForEnvDes layout, lamps in per-floor "Lamps" folders) the whole scene
            Transform lamps = FindAnywhere(scene, LampsRoot);
            IEnumerable<Transform> all = lamps != null
                ? lamps.GetComponentsInChildren<Transform>(true)
                : scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true));
            if (lamps == null) notes?.Add($"'{LampsRoot}' not found: lamps searched in the whole scene");
            int nested = 0;
            foreach (Transform t in all)
            {
                GameObject go = t.gameObject;
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                if (!IsLampSource(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go))) continue;
                if (IsUnder(t, null, "Sky World")) continue;
                GameObject outer = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
                if (outer != go && outer != null && IsLampSource(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(outer))) continue;
                if (outer != go) nested++;
                var li = new LampInfo { go = go, path = PathOf(t), point = LampPoint(t) };
                if (IsUnder(t, lamps, InteractiveFolder) || HasAncestorContaining(t, "Interactive")) li.excludedWhy = "interactive & desk";
                else if (IsUnder(t, lamps, NotInFinalFolder)) li.excludedWhy = "not in Final Lit";
                else if (go.GetComponentsInChildren<Light>(true).Any(x => x.lightmapBakeType == LightmapBakeType.Realtime)) li.excludedWhy = "interactive (has a Realtime light)";
                else if (!go.activeInHierarchy) li.excludedWhy = "inactive";
                li.eligible = li.excludedWhy == null;
                list.Add(li);
            }
            if (nested > 0) notes?.Add($"{nested} lamp(s) sit inside another (non-lamp) prefab instance; counted as lamps");
            return list;
        }

        static bool HasAncestorContaining(Transform t, string s)
        {
            for (Transform p = t.parent; p != null; p = p.parent)
                if (p.name.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // Centre of the bulb renderer if there is one, else of all renderers, else the root position.
        static Vector3 LampPoint(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer) && !(r is TrailRenderer) && !(r is LineRenderer)).ToList();
            var bulbs = rs.Where(r => r.name.IndexOf("bulb", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var use = bulbs.Count > 0 ? bulbs : rs;
            if (use.Count == 0) return t.position;
            Bounds b = use[0].bounds;
            foreach (var r in use.Skip(1)) b.Encapsulate(r.bounds);
            return b.center;
        }

        static List<ReflectionProbe> RoomProbes(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(true))
                .Where(p => p.name.StartsWith("Room Probe") && p.size.x < MaxProbeXZ && p.size.z < MaxProbeXZ).ToList();

        // Box projection is world axis-aligned (Unity ignores probe rotation for the box). Scale does apply in
        // ReflectionProbe.bounds, so use that and report any probe where it differs from position+center / size.
        static Bounds ProbeBox(ReflectionProbe p) => p.bounds;

        // ---------------------------------------------------------------- build (fit to walls)

        // Working room during a build (before sorting / numbering).
        class WRoom
        {
            public string label = "";              // source names, e.g. "Room Probe 12 + FL Room Probe 3"
            public string probe = "";              // sourceProbe (first real probe)
            public List<string> keys = new List<string>();   // probe / manual names, for overrides
            public List<Bounds> vols = new List<Bounds>();
            public Bounds seed;
            public bool fitted, split, merged, auto, fallback;
            public string info = "";
            public List<string> suspect = new List<string>();
            public List<GameObject> lamps = new List<GameObject>();
            public Bounds B
            {
                get { var b = vols[0]; for (int i = 1; i < vols.Count; i++) b.Encapsulate(vols[i]); return b; }
            }
        }

        static RoomWallFit.ArchSet activeArch;
        static void DisposeArch() { if (activeArch != null) { activeArch.Dispose(); activeArch = null; } }

        // rays of the last fit (Show Fit Debug), editor session only
        internal static readonly List<RoomWallFit.DebugRay> LastDebug = new List<RoomWallFit.DebugRay>();

        const float MergeShare = 0.8f;       // fitted rooms sharing more than this (of the smaller) are one room
        const float LShare = 0.4f;           // same floor: more than this shared = two arms of one open (L-shaped) space
        const float LampFallback = 1f;       // wall lamps whose centre sits in the wall
        const float WallThickness = 0.8f;    // max gap between neighbouring rooms
        const float SuspectMove = 2f, SuspectTall = 8f;
        const int MaxAutoRooms = 30;

        [MenuItem(MenuRoot + "Fit Rooms To Walls (Dry Run)")]
        static void FitDryRunMenu()
        {
            var sb = new StringBuilder("FIT ROOMS TO WALLS (DRY RUN: registry and scene unchanged)\n");
            Scene opened = default;
            try { opened = OpenFinalIfNeeded(sb); sb.AppendLine(Build(sb, true)); }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            finally { DisposeArch(); CloseIfOpened(opened, sb); }
            Write(FitReportPath, sb.ToString());
        }

        static readonly System.Text.RegularExpressions.Regex FloorRx =
            new System.Text.RegularExpressions.Regex(@"^FLOOR (\d+) · (?:below (\d+(?:\.\d+)?) m|(\d+(?:\.\d+)?)-(\d+(?:\.\d+)?) m|(\d+(?:\.\d+)?) m and up)");

        // floor bands from the "FLOOR N · a-b m" folders; fallback to the known layout
        internal static List<(int n, float lo, float hi)> Floors(Scene scene)
        {
            var list = new List<(int, float, float)>();
            foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)))
            {
                var m = FloorRx.Match(t.name);
                if (!m.Success) continue;
                int n = int.Parse(m.Groups[1].Value);
                if (list.Any(f => f.Item1 == n)) continue;
                float P(int g) => float.Parse(m.Groups[g].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (m.Groups[2].Success) list.Add((n, -1000f, P(2)));
                else if (m.Groups[3].Success) list.Add((n, P(3), P(4)));
                else list.Add((n, P(5), 1000f));
            }
            if (list.Count == 0)
                list.AddRange(new[] { (1, -1000f, 6f), (2, 6f, 13f), (3, 13f, 20f), (4, 20f, 28f), (5, 28f, 37f), (6, 37f, 43f), (7, 43f, 1000f) });
            return list.OrderBy(f => f.Item1).ToList();
        }

        internal static int FloorOf(List<(int n, float lo, float hi)> floors, float y)
        {
            foreach (var f in floors) if (y >= f.lo && y < f.hi) return f.n;
            return y < floors[0].lo ? floors[0].n : floors[floors.Count - 1].n;
        }

        const string NotSavedDirty = "NOT saved: scene had unsaved edits before the build, save it yourself";

        static string Build(StringBuilder sb, bool dry = false)
        {
            string busy = Busy(); if (busy != null) return busy;
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded) return $"failed: {ScenePath} is not open (active scene: {SceneManager.GetActiveScene().path}). Open it and run again.";
            bool dirtyBefore = scene.isDirty;
            sb.AppendLine($"scene {scene.path} (dirty before: {dirtyBefore})");

            var notes = new List<string>();
            var lamps = ScanLamps(scene, notes);
            var probes = RoomProbes(scene);
            var snapshot = Snapshot(scene, lamps, probes);
            int probesAll = AllProbeCount(scene);
            var floors = Floors(scene);

            Transform lighting = FindAnywhere(scene, LightingRoot);
            if (lighting == null) return $"failed: '{LightingRoot}' not found";
            RoomRegistry reg = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<RoomRegistry>(true)).FirstOrDefault();
            var manual = reg != null ? reg.manualRooms.Where(m => m != null && m.bounds.size.sqrMagnitude > 0f).ToList() : new List<RoomRegistry.ManualRoom>();

            // ---- architecture
            var arch = RoomWallFit.Collect(scene);
            activeArch = arch;   // disposed by the menu (closes the preview physics scene)
            sb.AppendLine(arch.Stats());
            string Root(string p) { string n = p.Substring(p.LastIndexOf('/') + 1); int i = n.IndexOf(" ("); return i > 0 ? n.Substring(0, i) : n; }
            if (arch.boxNames.Count > 0) sb.AppendLine("  AABB renderers by name: " + string.Join(", ", arch.boxNames.GroupBy(Root).OrderByDescending(g => g.Count()).Take(25).Select(g => $"{g.Key} x{g.Count()}")));
            if (arch.archColliders == 0 && arch.meshCopies == 0) return "failed: no architecture colliders or renderers found, nothing to fit to";
            var dbg = new List<RoomWallFit.DebugRay>();

            // ---- seeds -> fitted rooms
            var W = new List<WRoom>();
            WRoom FitSeed(string label, string probe, Bounds seed, Bounds clamp, bool auto)
            {
                var f = RoomWallFit.Fit(arch, seed, clamp);
                dbg.AddRange(f.debug);
                var w = new WRoom { label = label, probe = probe, seed = seed, fitted = true, split = f.split, auto = auto, vols = f.volumes };
                w.keys.Add(label);
                Bounds fb = w.B;
                w.info = $"{label}: seed {seed.center:F1}/{seed.size:F1} -> {fb.center:F1}/{fb.size:F1}; faces {f.FaceText()}" + (f.note.Length > 0 ? "; " + f.note.TrimEnd(' ', ';') : "");
                string[] axn = { "x", "y", "z" };
                if (!auto)
                    for (int a = 0; a < 3; a++)
                    {
                        float dmin = fb.min[a] - seed.min[a], dmax = fb.max[a] - seed.max[a];
                        if (Mathf.Abs(dmin) > SuspectMove) w.suspect.Add($"{label} min {axn[a]} moved {dmin:+0.0;-0.0} m");
                        if (Mathf.Abs(dmax) > SuspectMove) w.suspect.Add($"{label} max {axn[a]} moved {dmax:+0.0;-0.0} m");
                    }
                if (fb.size.y > SuspectTall) w.suspect.Add($"{label} {fb.size.y:F1} m tall");
                string[] fn = { "-x", "+x", "floor", "ceiling", "-z", "+z" };
                for (int i = 0; i < 6; i++) if (f.how[i] != "wall") w.suspect.Add($"{label} {fn[i]}: no consistent wall ({f.how[i]}, {f.hits[i]} hits{(f.how[i] == "seed" ? ", seed face kept" : ", median of scattered hits")})");
                return w;
            }
            foreach (var p in probes)
            {
                Bounds s = ProbeBox(p);
                W.Add(FitSeed(p.name, p.name, s, new Bounds(s.center, s.size * 3f), false));
            }
            foreach (var m in manual)
            {
                string nm = string.IsNullOrEmpty(m.name) ? "manual" : m.name;
                if (nm.StartsWith("FL ")) W.Add(FitSeed(nm, "", m.bounds, new Bounds(m.bounds.center, m.bounds.size * 3f), false));
                else
                {
                    var w = new WRoom { label = nm, seed = m.bounds, info = $"{nm}: manual room, used as given (not fitted)" };
                    w.keys.Add(nm); w.vols.Add(m.bounds); W.Add(w);
                }
            }
            int seeds = W.Count, splits = W.Count(w => w.split);

            // ---- merge seeds that fitted to the same space
            var merges = new List<string>();
            W = MergeRooms(W, merges);

            // ---- lamps
            var eligible = lamps.Where(l => l.eligible).ToList();
            var fallbackLog = new List<string>();
            var owner = new Dictionary<GameObject, int>();
            void AssignAll()
            {
                foreach (var l in eligible)
                {
                    if (owner.ContainsKey(l.go)) continue;
                    int best = -1; float bestV = float.MaxValue;
                    for (int i = 0; i < W.Count; i++)
                    {
                        if (!RoomWallFit.ContainsPoint(W[i].vols, l.point) && !RoomWallFit.ContainsPoint(W[i].vols, l.go.transform.position)) continue;
                        float v = RoomWallFit.TotalVol(W[i].vols);
                        if (v < bestV) { bestV = v; best = i; }
                    }
                    if (best >= 0) { owner[l.go] = best; continue; }
                    float bd = LampFallback; int near = -1;
                    for (int i = 0; i < W.Count; i++)
                    {
                        float d = RoomWallFit.Distance(W[i].vols, l.point);
                        if (d <= bd) { bd = d; near = i; }
                    }
                    if (near >= 0) { owner[l.go] = near; W[near].fallback = true; fallbackLog.Add($"{l.path} -> {W[near].label} ({bd:F2} m from its volume)"); }
                }
            }
            AssignAll();

            // ---- auto rooms for lamps still in no room
            var autoLog = new List<string>();
            var autoCount = new Dictionary<int, int>();
            foreach (var l in eligible.OrderBy(l => l.path, StringComparer.Ordinal))
            {
                if (owner.ContainsKey(l.go)) continue;
                if (W.Count(w => w.auto) >= MaxAutoRooms) { notes.Add($"auto room limit {MaxAutoRooms} reached"); break; }
                Vector3 b = l.point, rp = l.go.transform.position, v = b - rp; v.y = 0f;
                Vector3 p = b;
                if (v.magnitude > 0.1f) p = b + v.normalized * 1f;
                else
                {
                    float best = 2f; Vector3 wd = Vector3.zero;
                    foreach (var d in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                        if (arch.Hit(b, d, 2f, out float hd) && hd < best) { best = hd; wd = d; }
                    if (wd != Vector3.zero) p = b - wd * 1f;
                }
                int fl = FloorOfLamp(l, floors);
                autoCount[fl] = autoCount.TryGetValue(fl, out int c0) ? c0 + 1 : 1;
                string nm = $"Auto F{fl} {autoCount[fl]}";
                // grow the seed from the lamp side of the wall out to the walls (a 2 m seed next to a wall samples
                // mostly wall trim); 90% of the free distance each way, capped at 15 m / 6 m
                float Free(Vector3 d, float cap) => arch.Hit(p, d, cap, out float hd) ? hd : cap;
                var mn = new Vector3(p.x - 0.9f * Free(Vector3.left, 15f), p.y - 0.9f * Free(Vector3.down, 6f), p.z - 0.9f * Free(Vector3.back, 15f));
                var mx = new Vector3(p.x + 0.9f * Free(Vector3.right, 15f), p.y + 0.9f * Free(Vector3.up, 6f), p.z + 0.9f * Free(Vector3.forward, 15f));
                var seed = new Bounds(); seed.SetMinMax(Vector3.Min(mn, p - Vector3.one), Vector3.Max(mx, p + Vector3.one));
                var w = FitSeed(nm, "", seed, new Bounds(seed.center, Vector3.Max(seed.size * 1.5f, new Vector3(30f, 12f, 30f))), true);
                w.info += $"; seeded at lamp {l.go.name} ({p:F1})";
                int dup = -1;
                for (int i = 0; i < W.Count; i++) if (RoomWallFit.OverlapShare(W[i].vols, w.vols) > MergeShare) { dup = i; break; }
                if (dup >= 0)
                {
                    autoLog.Add($"{nm} (lamp {l.go.name}) fitted to the same space as {W[dup].label}: merged into it");
                    MergeInto(W[dup], w);
                }
                else { W.Add(w); autoLog.Add($"{nm}: from lamp {l.path}, {w.B.center:F1}/{w.B.size:F1}, {w.vols.Count} volume(s)"); }
                AssignAll();
            }
            // second pass: auto rooms may now cover seeds; arms of one L (same floor, > LShare of the smaller) become one room
            int before2 = W.Count;
            W = MergeRooms(W, merges);
            if (W.Count != before2) { owner.Clear(); fallbackLog.Clear(); foreach (var w in W) w.fallback = false; AssignAll(); }
            int unassigned = eligible.Count(l => !owner.ContainsKey(l.go));

            // ---- lamp overrides
            int lampOv = 0;
            if (reg != null)
                foreach (var o in reg.lampOverrides)
                {
                    if (o == null || o.lamp == null) { notes.Add("lamp override with no lamp, ignored"); continue; }
                    owner.Remove(o.lamp);
                    if (string.IsNullOrEmpty(o.roomProbe)) { lampOv++; continue; }
                    int ri = W.FindIndex(w => w.keys.Contains(o.roomProbe));
                    if (ri < 0) { notes.Add($"lamp override {o.lamp.name}: room '{o.roomProbe}' not found (lamp left out)"); continue; }
                    owner[o.lamp] = ri; lampOv++;
                }
            foreach (var kv in owner) W[kv.Value].lamps.Add(kv.Key);

            // ---- neighbours from real openings
            var links = new Dictionary<(int, int), (Vector3 at, string why)>();
            var dropped = new List<string>();
            void Link(int a, int b, Vector3 at, string why)
            {
                if (a == b) return;
                var k = a < b ? (a, b) : (b, a);
                if (links.TryGetValue(k, out var e)) links[k] = (e.at, e.why + ", " + why); else links[k] = (at, why);
            }
            for (int a = 0; a < W.Count; a++)
                for (int b = a + 1; b < W.Count; b++)
                {
                    bool touch = false;
                    if (Opening(arch, W[a], W[b], out Vector3 at, out string why, ref touch)) Link(a, b, at, why);
                    else if (touch) dropped.Add($"{W[a].label} - {W[b].label}: {why}");
                }
            // stairs objects joining floors
            int stairLinks = 0;
            foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(false)))
            {
                if (!t.name.Contains("Stair") || !ObjectBounds(t, out Bounds sbox)) continue;
                sbox.Expand(0.6f);
                var touched = Enumerable.Range(0, W.Count).Where(i => W[i].vols.Any(v => v.Intersects(sbox))).ToList();
                for (int x = 0; x < touched.Count; x++)
                    for (int y = x + 1; y < touched.Count; y++)
                    {
                        var A = W[touched[x]].B; var Bb = W[touched[y]].B;
                        if (Mathf.Abs(A.min.y - Bb.min.y) < 2.5f) continue;   // same floor: openings decide
                        Link(touched[x], touched[y], sbox.center, "stairs " + t.name); stairLinks++;
                    }
            }
            // vertical openings (stairwells, atria): unblocked ray from just under A's ceiling to just above B's floor
            for (int a = 0; a < W.Count; a++)
                for (int b = 0; b < W.Count; b++)
                {
                    if (a == b) continue;
                    if (VerticalOpening(arch, W[a], W[b], out Vector3 at)) Link(a, b, at, "vertical opening");
                }

            int linkOv = 0;
            if (reg != null)
                foreach (var o in reg.linkOverrides)
                {
                    if (o == null) continue;
                    int a = W.FindIndex(w => w.keys.Contains(o.probeA)), b = W.FindIndex(w => w.keys.Contains(o.probeB));
                    if (a < 0 || b < 0 || a == b) { notes.Add($"link override '{o.probeA}' - '{o.probeB}': room not found"); continue; }
                    var k = a < b ? (a, b) : (b, a);
                    if (o.connected) Link(a, b, 0.5f * (W[a].B.center + W[b].B.center), "override");
                    else links.Remove(k);
                    linkOv++;
                }

            // ---- number: floor, then z, then x
            var order = Enumerable.Range(0, W.Count)
                .OrderBy(i => FloorOf(floors, W[i].B.min.y + 0.5f))
                .ThenBy(i => Mathf.Round(W[i].B.center.z * 100f))
                .ThenBy(i => Mathf.Round(W[i].B.center.x * 100f))
                .ThenBy(i => W[i].label, StringComparer.Ordinal).ToList();
            var newIndex = new int[W.Count];
            for (int k = 0; k < order.Count; k++) newIndex[order[k]] = k;
            var rooms = new List<RoomRegistry.Room>();
            for (int k = 0; k < order.Count; k++)
            {
                var w = W[order[k]];
                string flags = (w.merged ? " MERGED" : "") + (w.split ? " SPLIT" : "") + (w.auto ? " AUTO" : "") + (w.fallback ? " FALLBACK-LAMPS" : "");
                rooms.Add(new RoomRegistry.Room
                {
                    index = k,
                    name = $"Room {k} ({w.label})",
                    sourceProbe = w.probe,
                    bounds = w.B,
                    volumes = new List<Bounds>(w.vols),
                    lamps = w.lamps.OrderBy(g => g.name, StringComparer.Ordinal).ToList(),
                    lampsFromFallback = w.fallback,
                    fitInfo = (flags.Length > 0 ? "[" + flags.Trim() + "] " : "") + w.info + (w.suspect.Count > 0 ? " | SUSPECT: " + string.Join("; ", w.suspect) : ""),
                });
            }
            foreach (var kv in links.OrderBy(k => newIndex[k.Key.Item1]).ThenBy(k => newIndex[k.Key.Item2]))
            {
                int a = newIndex[kv.Key.Item1], b = newIndex[kv.Key.Item2];
                rooms[a].neighbours.Add(b); rooms[a].openings.Add(kv.Value.at);
                rooms[b].neighbours.Add(a); rooms[b].openings.Add(kv.Value.at);
            }
            foreach (var r in rooms)
            {
                var pairs = r.neighbours.Zip(r.openings, (n, o) => (n, o)).OrderBy(x => x.n).ToList();
                r.neighbours = pairs.Select(x => x.n).ToList(); r.openings = pairs.Select(x => x.o).ToList();
            }

            // ---- colours
            int[] col2 = Colour(rooms, true, out int n2);
            bool useD2 = n2 <= MaxColours;
            int[] col = useD2 ? col2 : Colour(rooms, false, out _);
            int nColours = col.Length == 0 ? 0 : col.Max() + 1;
            for (int i = 0; i < rooms.Count; i++) rooms[i].layerColour = col[i];

            int assigned = rooms.Sum(r => r.lamps.Count);
            int nAuto = W.Count(w => w.auto), nMerged = W.Count(w => w.merged), nSplit = W.Count(w => w.split);
            string summary = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | fitted to walls | rooms {rooms.Count} ({seeds} seeds: {probes.Count} probe + {manual.Count} manual; {nMerged} merged, {nSplit} split, {nAuto} auto) | lamps {assigned}/{eligible.Count} assigned ({fallbackLog.Count} wall fallback <= {LampFallback:0} m, {unassigned} in no room, {lampOv} overridden) | neighbour pairs {links.Count} ({stairLinks} stair links), dropped touch-only {dropped.Count} | colours {nColours} ({(useD2 ? "distance-2" : $"distance-1 + soft distance-2, strict distance-2 needed {n2}")})";

            // ---- report body
            sb.AppendLine($"\nfloors: {string.Join(", ", floors.Select(f => $"F{f.n} {f.lo:0}..{f.hi:0}"))}");
            sb.AppendLine("\nROOMS (index | name | volumes | lamps | neighbours | colour | fit)");
            foreach (var r in rooms)
                sb.AppendLine($"  {r.index,3} | {r.name} | {string.Join(" + ", r.volumes.Select(v => $"{v.center:F1}/{v.size:F1}"))} | {r.lamps.Count} | [{string.Join(",", r.neighbours)}] | {r.layerColour}\n        {r.fitInfo}");
            sb.AppendLine($"\nMERGES ({merges.Count})"); foreach (var s in merges) sb.AppendLine("  " + s);
            sb.AppendLine($"\nAUTO ROOMS ({autoLog.Count})"); foreach (var s in autoLog) sb.AppendLine("  " + s);
            sb.AppendLine($"\nWALL-LAMP FALLBACKS ({fallbackLog.Count})"); foreach (var s in fallbackLog) sb.AppendLine("  " + s);
            var none = eligible.Where(l => !owner.ContainsKey(l.go)).ToList();
            sb.AppendLine($"\nLAMPS IN NO ROOM ({none.Count})"); foreach (var l in none) sb.AppendLine($"  {l.path} at {l.point:F2}");
            sb.AppendLine($"\nNEIGHBOUR PAIRS ({links.Count})");
            foreach (var kv in links.OrderBy(k => newIndex[k.Key.Item1]).ThenBy(k => newIndex[k.Key.Item2]))
                sb.AppendLine($"  {newIndex[kv.Key.Item1]} - {newIndex[kv.Key.Item2]}: {kv.Value.why} at {kv.Value.at:F1}");
            sb.AppendLine($"\n{DroppedHeader} ({dropped.Count})"); foreach (var s in dropped) sb.AppendLine("  " + s);
            var sus = rooms.Where(r => r.fitInfo.Contains("SUSPECT:")).ToList();
            sb.AppendLine($"\n{SuspectHeader} ({sus.Count})");
            foreach (var r in sus) sb.AppendLine($"  {r.name}: {r.fitInfo.Substring(r.fitInfo.IndexOf("SUSPECT:") + 9)}");
            sb.AppendLine("\nNOTES"); foreach (var n in notes) sb.AppendLine("  " + n); if (notes.Count == 0) sb.AppendLine("  (none)");

            LastDebug.Clear(); LastDebug.AddRange(dbg);
            SceneView.RepaintAll();

            if (dry)
            {
                sb.AppendLine("\nOLD (registry) vs NEW (fitted) BOXES");
                if (reg != null)
                    foreach (var old in reg.rooms)
                    {
                        string key = old.name.Substring(old.name.IndexOf('(') + 1).TrimEnd(')');
                        var nw = rooms.FirstOrDefault(r => r.name.Contains("(" + key + ")") || r.name.Contains(key + " +") || r.name.Contains("+ " + key));
                        sb.AppendLine($"  {key}: old {old.bounds.center:F1}/{old.bounds.size:F1} -> {(nw != null ? $"{nw.name}: {nw.bounds.center:F1}/{nw.bounds.size:F1}, {nw.volumes.Count} volume(s)" : "no room")}");
                    }
                sb.AppendLine(summary);
                return "done: dry run, nothing written";
            }

            // ---- write registry
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Build Room List");
            int group = Undo.GetCurrentGroup();
            if (reg == null)
            {
                Transform holder = lighting.Cast<Transform>().FirstOrDefault(c => c.name == RegistryName);
                GameObject go;
                if (holder != null) go = holder.gameObject;
                else
                {
                    go = new GameObject(RegistryName);
                    Undo.RegisterCreatedObjectUndo(go, "Build Room List");
                    Undo.SetTransformParent(go.transform, lighting, "Build Room List");
                    go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
                    sb.AppendLine($"created {LightingRoot}/{RegistryName}");
                }
                reg = Undo.AddComponent<RoomRegistry>(go);
            }
            Undo.RecordObject(reg, "Build Room List");
            reg.rooms = rooms;
            reg.colourCount = nColours;
            reg.lastBuild = summary;
            if (reg.hasRoute) reg.ComputeRouteOrder(reg.routeStart);   // keep the spawn route numbers after a rebuild
            EditorUtility.SetDirty(reg);
            Undo.CollapseUndoOperations(group);

            Physics.SyncTransforms();
            var errs = CompareSnapshot(snapshot, Snapshot(scene, ScanLamps(scene, null), RoomProbes(scene)));
            if (AllProbeCount(scene) != probesAll) errs.Add($"probe count {probesAll} -> {AllProbeCount(scene)}");
            if (errs.Count > 0)
            {
                foreach (var e in errs) sb.AppendLine("CHANGED: " + e);
                Undo.RevertAllDownToGroup(group);
                return "failed: lamps or probes changed, registry change undone, scene NOT saved";
            }
            sb.AppendLine($"\nverified: {snapshot.Count - 1} lamp/probe transforms, probe count {probesAll}, light count unchanged");
            sb.AppendLine(summary);
            if (dirtyBefore) { sb.AppendLine(NotSavedDirty); return "done: " + NotSavedDirty; }
            EditorSceneManager.MarkSceneDirty(scene);
            return EditorSceneManager.SaveScene(scene) ? "done: saved" : "failed: SaveScene returned false";
        }

        const string DroppedHeader = "DROPPED TOUCH-ONLY LINKS (volumes within wall thickness, no opening found)";
        const string SuspectHeader = "SUSPECT ROOMS (face moved > 2 m from the seed, taller than 8 m, or < 3 wall hits on a face)";

        static int FloorOfLamp(LampInfo l, List<(int n, float lo, float hi)> floors)
        {
            for (Transform p = l.go.transform.parent; p != null; p = p.parent)
            {
                var m = FloorRx.Match(p.name);
                if (m.Success) return int.Parse(m.Groups[1].Value);
            }
            return FloorOf(floors, l.point.y);
        }

        static void MergeInto(WRoom keep, WRoom other)
        {
            keep.vols = PruneVolumes(keep.vols.Concat(other.vols).ToList());
            keep.keys.AddRange(other.keys);
            keep.label += " + " + other.label;
            if (string.IsNullOrEmpty(keep.probe)) keep.probe = other.probe;
            keep.merged = true;
            keep.split |= other.split; keep.fallback |= other.fallback;
            keep.info += " | " + other.info;
            keep.suspect.AddRange(other.suspect);
        }

        // drop volumes that are (almost) inside another one, largest first
        static List<Bounds> PruneVolumes(List<Bounds> vols)
        {
            var keep = new List<Bounds>();
            foreach (var v in vols.OrderByDescending(RoomWallFit.Vol))
                if (!keep.Any(k => RoomWallFit.Intersect(k, v) > 0.95f * RoomWallFit.Vol(v))) keep.Add(v);
            return keep;
        }

        static List<WRoom> MergeRooms(List<WRoom> W, List<string> log)
        {
            int n = W.Count;
            var parent = Enumerable.Range(0, n).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    float s = RoomWallFit.OverlapShare(W[a].vols, W[b].vols);
                    bool sameFloor = Mathf.Abs(W[a].B.min.y - W[b].B.min.y) < 1f;
                    if (s > MergeShare) { parent[Find(b)] = Find(a); log.Add($"{W[a].label} + {W[b].label}: {s:P0} of the smaller fitted room shared (same space)"); }
                    else if (sameFloor && s > LShare) { parent[Find(b)] = Find(a); log.Add($"{W[a].label} + {W[b].label}: {s:P0} shared on the same floor (two arms of one open space)"); }
                }
            var result = new List<WRoom>();
            foreach (var g in Enumerable.Range(0, n).GroupBy(Find))
            {
                var items = g.Select(i => W[i]).OrderBy(w => string.IsNullOrEmpty(w.probe) ? 1 : 0).ThenBy(w => w.label, StringComparer.Ordinal).ToList();
                var keep = items[0];
                foreach (var o in items.Skip(1)) MergeInto(keep, o);
                result.Add(keep);
            }
            return result;
        }

        // Same-floor neighbours: volumes overlap (shared space) or face each other within wall thickness and an unblocked
        // ray at 1.2 m crosses the shared face (two adjacent samples 0.5 m apart, so a seam between wall meshes does not count).
        static bool Opening(RoomWallFit.ArchSet arch, WRoom A, WRoom B, out Vector3 at, out string why, ref bool touch)
        {
            at = Vector3.zero; why = "";
            foreach (var va in A.vols)
                foreach (var vb in B.vols)
                {
                    Vector3 d = Vector3.Min(va.max, vb.max) - Vector3.Max(va.min, vb.min);   // overlap per axis, negative = gap
                    if (d.x > 0.2f && d.y > 1f && d.z > 0.2f)
                    {
                        var ib = new Bounds(); ib.SetMinMax(Vector3.Max(va.min, vb.min), Vector3.Min(va.max, vb.max));
                        at = ib.center; why = "shared space"; touch = true; return true;
                    }
                    foreach (int axis in new[] { 0, 2 })
                    {
                        int other = 2 - axis;
                        float gap = -d[axis];
                        if (gap < -0.2f || gap > WallThickness || d[other] < 0.6f || d.y < 1.5f) continue;
                        touch = true;
                        bool aLow = va.center[axis] < vb.center[axis];
                        float sign = aLow ? 1f : -1f;
                        float faceA = aLow ? va.max[axis] : va.min[axis], faceB = aLow ? vb.min[axis] : vb.max[axis];
                        float y = Mathf.Max(va.min.y, vb.min.y) + 1.2f;
                        if (y > Mathf.Min(va.max.y, vb.max.y) - 0.1f) continue;
                        float lo = Mathf.Max(va.min[other], vb.min[other]) + 0.3f, hi = Mathf.Min(va.max[other], vb.max[other]) - 0.3f;
                        if (hi < lo) { lo = hi = 0.5f * (lo + hi); }
                        int n = Mathf.Clamp(Mathf.CeilToInt((hi - lo) / 0.5f) + 1, 2, 40);
                        float inA = Mathf.Min(0.4f, 0.45f * va.size[axis]), inB = Mathf.Min(0.4f, 0.45f * vb.size[axis]);
                        int run = 0, bestRun = 0; Vector3 bestMid = Vector3.zero; int runStart = 0;
                        var pts = new List<Vector3>();
                        for (int k = 0; k < n; k++)
                        {
                            float t = n == 1 ? lo : Mathf.Lerp(lo, hi, k / (float)(n - 1));
                            var s = new Vector3(); s[axis] = faceA - sign * inA; s[other] = t; s.y = y;
                            var e = new Vector3(); e[axis] = faceB + sign * inB; e[other] = t; e.y = y;
                            bool blocked = arch.Blocked(s, e);
                            Vector3 mid = 0.5f * (s + e);
                            pts.Add(mid);
                            if (!blocked) { if (run == 0) runStart = k; run++; if (run > bestRun) { bestRun = run; bestMid = 0.5f * (pts[runStart] + mid); } }
                            else run = 0;
                        }
                        if (bestRun >= 2 || (n == 2 && bestRun >= 1))
                        {
                            at = bestMid; why = $"opening {bestRun * 0.5f:0.0} m wide (gap {gap:F2} m)"; return true;
                        }
                        var sMid = new Vector3(); sMid[axis] = faceA - sign * inA; sMid[other] = 0.5f * (lo + hi); sMid.y = y;
                        var eMid = new Vector3(); eMid[axis] = faceB + sign * inB; eMid[other] = 0.5f * (lo + hi); eMid.y = y;
                        why = $"faces {gap:F2} m apart, {n} rays blocked, e.g. by {arch.Blocker(sMid, eMid) ?? "?"}";
                    }
                }
            return false;
        }

        // A below B, footprints overlap, B's floor within 1.5 m above A's ceiling: an unblocked vertical ray links them.
        static bool VerticalOpening(RoomWallFit.ArchSet arch, WRoom A, WRoom B, out Vector3 at)
        {
            at = Vector3.zero;
            foreach (var va in A.vols)
                foreach (var vb in B.vols)
                {
                    float vgap = vb.min.y - va.max.y;
                    if (vgap < -0.5f || vgap > 1.5f) continue;
                    float x0 = Mathf.Max(va.min.x, vb.min.x), x1 = Mathf.Min(va.max.x, vb.max.x);
                    float z0 = Mathf.Max(va.min.z, vb.min.z), z1 = Mathf.Min(va.max.z, vb.max.z);
                    if (x1 - x0 < 1f || z1 - z0 < 1f) continue;
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                        {
                            float x = Mathf.Lerp(x0 + 0.3f, x1 - 0.3f, i / 2f), z = Mathf.Lerp(z0 + 0.3f, z1 - 0.3f, j / 2f);
                            var s = new Vector3(x, va.max.y - 0.3f, z); var e = new Vector3(x, vb.min.y + 0.3f, z);
                            if (!arch.Blocked(s, e)) { at = 0.5f * (s + e); return true; }
                        }
                }
            return false;
        }

        static int SmallestContaining(List<RoomRegistry.Room> rooms, Vector3 p)
        {
            int best = -1; float bestVol = float.MaxValue;
            for (int i = 0; i < rooms.Count; i++)
            {
                Bounds b = rooms[i].bounds;
                if (!b.Contains(p)) continue;
                float v = b.size.x * b.size.y * b.size.z;
                if (v < bestVol) { bestVol = v; best = i; }
            }
            return best;
        }

        // key = probe name, or a manual room's name
        static int FindByKey(List<RoomRegistry.Room> rooms, List<(string name, string probe, Bounds box)> src, string key)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            for (int i = 0; i < rooms.Count; i++) if (rooms[i].sourceProbe == key) return i;
            for (int i = 0; i < rooms.Count; i++) if (rooms[i].sourceProbe == "" && src[i].name == key) return i;
            return -1;
        }

        // Gap <= TouchGap on every axis and a shared SIDE face (vertical overlap x horizontal overlap) of at least MinSharedFace.
        static bool Touching(Bounds a, Bounds b, out float area)
        {
            area = 0f;
            Vector3 o = Vector3.zero;
            for (int i = 0; i < 3; i++)
            {
                float lo = Mathf.Max(a.min[i], b.min[i]), hi = Mathf.Min(a.max[i], b.max[i]);
                if (lo - hi > TouchGap) return false;
                o[i] = Mathf.Max(0f, hi - lo);
            }
            area = o.y * Mathf.Max(o.x, o.z);
            return area >= MinSharedFace;
        }

        static bool ObjectBounds(Transform t, out Bounds b)
        {
            b = default;
            bool has = false;
            foreach (var r in t.GetComponentsInChildren<Renderer>(false))
            {
                if (r is ParticleSystemRenderer) continue;
                if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
            }
            if (has) return true;
            foreach (var c in t.GetComponentsInChildren<Collider>(false))
            {
                if (!has) { b = c.bounds; has = true; } else b.Encapsulate(c.bounds);
            }
            return has;
        }

        // Greedy colouring, rooms in descending degree. distance2: neighbours of neighbours must differ too (hard).
        // distance-1 mode: neighbours must differ (hard); within MaxColours a colour that no neighbour-of-neighbour
        // uses is preferred (soft), so distance-2 clashes are avoided where possible.
        static int[] Colour(List<RoomRegistry.Room> rooms, bool distance2, out int count)
        {
            int n = rooms.Count;
            var adj = new List<HashSet<int>>();
            var adj2 = new List<HashSet<int>>();
            for (int i = 0; i < n; i++)
            {
                var s2 = new HashSet<int>(rooms[i].neighbours);
                foreach (int j in rooms[i].neighbours) foreach (int k in rooms[j].neighbours) if (k != i) s2.Add(k);
                adj2.Add(s2);
                adj.Add(distance2 ? s2 : new HashSet<int>(rooms[i].neighbours));
            }
            var col = Enumerable.Repeat(-1, n).ToArray();
            foreach (int i in Enumerable.Range(0, n).OrderByDescending(i => adj[i].Count).ThenBy(i => i))
            {
                var used = new HashSet<int>(adj[i].Where(j => col[j] >= 0).Select(j => col[j]));
                int c = -1;
                if (!distance2)
                {
                    var used2 = new HashSet<int>(adj2[i].Where(j => col[j] >= 0).Select(j => col[j]));
                    for (int k = 0; k < MaxColours && c < 0; k++) if (!used2.Contains(k)) c = k;
                }
                if (c < 0) { c = 0; while (used.Contains(c)) c++; }
                col[i] = c;
            }
            count = n == 0 ? 0 : col.Max() + 1;
            return col;
        }

        // ---------------------------------------------------------------- read-only check

        static List<(UnityEngine.Object obj, string desc)> Snapshot(Scene scene, List<LampInfo> lamps, List<ReflectionProbe> probes)
        {
            var list = new List<(UnityEngine.Object, string)>();
            foreach (var l in lamps)
            {
                var t = l.go.transform;
                list.Add((l.go, $"{t.name}|{(t.parent ? PathOf(t.parent) : "")}|{t.position.x:F5},{t.position.y:F5},{t.position.z:F5}|{t.rotation.eulerAngles:F4}|{t.lossyScale:F4}|{l.go.activeSelf}"));
            }
            foreach (var p in probes)
            {
                var t = p.transform;
                list.Add((p, $"{t.name}|{t.position:F5}|{p.center:F5}|{p.size:F5}|{p.enabled}|{p.gameObject.activeSelf}"));
            }
            list.Add((null, "lights " + scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<Light>(true).Length)));
            return list;
        }

        static List<string> CompareSnapshot(List<(UnityEngine.Object obj, string desc)> a, List<(UnityEngine.Object obj, string desc)> b)
        {
            var errs = new List<string>();
            if (a.Count != b.Count) errs.Add($"lamp/probe count {a.Count - 1} -> {b.Count - 1}");
            var map = new Dictionary<UnityEngine.Object, string>();
            foreach (var x in b) if (x.obj != null) map[x.obj] = x.desc;
            foreach (var x in a)
            {
                if (x.obj == null) { var y = b.FirstOrDefault(q => q.obj == null).desc; if (y != x.desc) errs.Add($"{x.desc} -> {y}"); continue; }
                if (!map.TryGetValue(x.obj, out string d)) errs.Add($"gone: {x.desc}");
                else if (d != x.desc) errs.Add($"{x.desc} -> {d}");
            }
            return errs;
        }

        // ---------------------------------------------------------------- report

        static void Report(StringBuilder sb)
        {
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded) { sb.AppendLine($"{ScenePath} is not open (active scene: {SceneManager.GetActiveScene().path})"); return; }
            sb.AppendLine($"scene {scene.path}");
            RoomRegistry reg = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<RoomRegistry>(true)).FirstOrDefault();
            if (reg == null) { sb.AppendLine("no RoomRegistry in the scene, run Build Room List"); return; }
            var rooms = reg.rooms;
            sb.AppendLine($"registry {PathOf(reg.transform)}\nlast build: {reg.lastBuild}\n");

            sb.AppendLine("ROOMS (index | name | centre | size | volumes | lamps | neighbours | colour | fallback)");
            foreach (var r in rooms)
            {
                sb.AppendLine($"  {r.index,3} | {r.name} | {r.bounds.center:F1} | {r.bounds.size:F1} | vols {string.Join(" + ", (r.volumes ?? new List<Bounds>()).Select(v => $"{v.center:F1}/{v.size:F1}"))} | {r.lamps.Count(l => l)} | [{string.Join(",", r.neighbours)}] | {r.layerColour} | {(r.lampsFromFallback ? "FALLBACK" : "")}");
                if (!string.IsNullOrEmpty(r.fitInfo)) sb.AppendLine("        fit: " + r.fitInfo);
            }

            var lamps = ScanLamps(scene, null);
            var inRoom = new HashSet<GameObject>(rooms.SelectMany(r => r.lamps).Where(g => g));
            var excludedByOverride = new HashSet<GameObject>(reg.lampOverrides.Where(o => o != null && o.lamp && string.IsNullOrEmpty(o.roomProbe)).Select(o => o.lamp));
            var eligible = lamps.Where(l => l.eligible).ToList();
            var none = eligible.Where(l => !inRoom.Contains(l.go) && !excludedByOverride.Contains(l.go)).ToList();
            sb.AppendLine($"\nLAMPS IN NO ROOM ({none.Count})");
            foreach (var l in none) sb.AppendLine($"  {l.path} at {l.go.transform.position:F2} (bulb {l.point:F2})");
            if (excludedByOverride.Count > 0) sb.AppendLine($"  ({excludedByOverride.Count} excluded on purpose by lamp overrides)");
            var missingRefs = rooms.Sum(r => r.lamps.Count(l => !l));
            if (missingRefs > 0) sb.AppendLine($"  WARNING: {missingRefs} lamp references in rooms are missing (deleted lamps), rebuild");
            int exFolder = lamps.Count(l => l.excludedWhy == "interactive & desk");
            int exRealtime = lamps.Count(l => l.excludedWhy != null && l.excludedWhy.StartsWith("interactive ("));
            int exParked = lamps.Count(l => l.excludedWhy == "not in Final Lit"), exInactive = lamps.Count(l => l.excludedWhy == "inactive");
            sb.AppendLine($"  excluded from rooms: {exFolder} in an Interactive folder, {exRealtime} with a Realtime light, {exParked} not in Final Lit, {exInactive} inactive");
            SuggestBoxes(sb, none);

            var desk = eligible.Where(l => { string s = Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(l.go)); return s == "BegLamp" || s == "StandLmap" || s == "Lmap" || s == "HandLamp"; }).ToList();
            sb.AppendLine($"\nDESK-TYPE LAMPS TREATED AS ROOM LAMPS ({desk.Count}; not under an 'Interactive' folder; check they are not interactive)");
            foreach (var l in desk) sb.AppendLine($"  {l.path} -> {(rooms.FirstOrDefault(r => r.lamps.Contains(l.go))?.name ?? "no room")}");
            string Modes(GameObject g)
            {
                var ls = g.GetComponentsInChildren<Light>(true);
                return ls.Length == 0 ? "no light" : string.Join("+", ls.Select(x => x.lightmapBakeType.ToString()).Distinct().OrderBy(s => s));
            }
            sb.AppendLine("\nLAMP LIGHT MODES (eligible lamps; interactive lamps are expected to be Realtime)");
            foreach (var g in eligible.GroupBy(l => Modes(l.go)).OrderBy(g => g.Key))
                sb.AppendLine($"  {g.Count(),3}  {g.Key}{(g.Key.Contains("Realtime") && g.Count() <= 12 ? ": " + string.Join(", ", g.Select(l => l.go.name)) : "")}");
            foreach (var g in lamps.Where(l => !l.eligible).GroupBy(l => l.excludedWhy))
                sb.AppendLine($"  excluded ({g.Key}): {string.Join(", ", g.Select(l => $"{l.path} [{Modes(l.go)}]"))}");
            sb.AppendLine("\nELIGIBLE LAMPS PER FOLDER");
            foreach (var g in eligible.GroupBy(l => l.go.transform.parent ? PathOf(l.go.transform.parent) : "(root)").OrderBy(g => g.Key))
                sb.AppendLine($"  {g.Count(),3}  {g.Key}");

            var noLamps = rooms.Where(r => r.lamps.Count(l => l) == 0).ToList();
            sb.AppendLine($"\nROOMS WITH NO LAMPS ({noLamps.Count})");
            foreach (var r in noLamps) sb.AppendLine($"  {r.name} centre {r.bounds.center:F1} size {r.bounds.size:F1}");
            var lonely = rooms.Where(r => r.neighbours.Count == 0).ToList();
            sb.AppendLine($"\nROOMS WITH NO NEIGHBOURS ({lonely.Count})");
            foreach (var r in lonely) sb.AppendLine($"  {r.name} centre {r.bounds.center:F1} size {r.bounds.size:F1}");
            var big = rooms.Where(r => r.bounds.size.x > BigRoom || r.bounds.size.y > BigRoom || r.bounds.size.z > BigRoom).ToList();
            sb.AppendLine($"\nBIG ROOMS > {BigRoom:0} m ({big.Count})");
            foreach (var r in big) sb.AppendLine($"  {r.name} size {r.bounds.size:F1}");
            sb.AppendLine("\nROOM INSIDE ANOTHER ROOM");
            int nested = 0;
            foreach (var a in rooms) foreach (var b in rooms)
                    if (a != b && b.bounds.Contains(a.bounds.min) && b.bounds.Contains(a.bounds.max)) { nested++; sb.AppendLine($"  {a.name} is inside {b.name}"); }
            if (nested == 0) sb.AppendLine("  (none)");

            var used = new HashSet<ReflectionProbe>(RoomProbes(scene));
            var unused = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(true)).Where(p => !used.Contains(p)).ToList();
            sb.AppendLine($"\nREFLECTION PROBES NOT USED AS ROOMS ({unused.Count}; rooms need name 'Room Probe*' and box x,z < {MaxProbeXZ:0})");
            foreach (var p in unused) sb.AppendLine($"  {PathOf(p.transform)} centre {p.bounds.center:F1} size {p.bounds.size:F1} active {p.gameObject.activeInHierarchy}");

            sb.AppendLine("\nCOLOURS");
            for (int c = 0; c < reg.colourCount; c++) sb.AppendLine($"  colour {c}: rooms [{string.Join(",", rooms.Where(r => r.layerColour == c).Select(r => r.index))}]");
            int clashes = rooms.Sum(r => r.neighbours.Count(j => j < rooms.Count && rooms[j].layerColour == r.layerColour)) / 2;
            int d2clash = 0;
            foreach (var r in rooms) foreach (int j in r.neighbours) foreach (int k in rooms[j].neighbours)
                        if (k != r.index && k > r.index && rooms[k].layerColour == r.layerColour) d2clash++;
            sb.AppendLine($"  neighbour colour clashes: {clashes}; distance-2 clashes: {d2clash}");

            // coverage
            var fps = UnityEngine.Object.FindObjectsByType<FPSController>(FindObjectsInactive.Include).Where(x => x.gameObject.scene == scene).ToArray();
            GameObject player = fps.Select(f => f.gameObject).FirstOrDefault(g => g.CompareTag("Player")) ?? fps.Select(f => f.gameObject).FirstOrDefault();
            if (player == null) player = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject).FirstOrDefault(g => g.CompareTag("Player"));
            string spawn;
            if (player == null) spawn = "player not found";
            else
            {
                Vector3 p = player.transform.position;
                int ri = reg.FindRoom(p);
                if (ri < 0) ri = reg.FindRoom(p + Vector3.up * 1f);
                spawn = ri >= 0 ? $"{player.name} at {p:F2} is in {rooms[ri].name}" : $"{player.name} at {p:F2} is in NO room";
            }
            float frac = eligible.Count == 0 ? 0f : (float)(eligible.Count - none.Count) / eligible.Count;
            sb.AppendLine($"\nCOVERAGE: lamps assigned {eligible.Count - none.Count}/{eligible.Count} ({frac:P0}); player spawn: {spawn}");
            int nProbe = rooms.Count(r => !string.IsNullOrEmpty(r.sourceProbe)), nFL = rooms.Count(r => string.IsNullOrEmpty(r.sourceProbe) && r.name.Contains("(FL "));
            bool Flag(RoomRegistry.Room r, string f) => r.fitInfo != null && r.fitInfo.StartsWith("[") && r.fitInfo.Substring(0, Math.Max(0, r.fitInfo.IndexOf(']'))).Contains(f);
            int nMerged = rooms.Count(r => Flag(r, "MERGED")), nSplit = rooms.Count(r => Flag(r, "SPLIT")), nAuto = rooms.Count(r => Flag(r, "AUTO"));
            var mgr = reg.GetComponent<RoomLightManager>();
            string mgrState = mgr == null ? "no RoomLightManager on the registry"
                : "RoomLightManager on " + PathOf(reg.transform) + ", registry " + (mgr.registry == reg ? "wired" : "NOT wired (auto-finds sibling at runtime)");
            string playerTag = player == null ? "no player" : player.name + " tag " + player.tag;
            sb.AppendLine("\nMANAGER: " + mgrState + "; " + playerTag);

            // sections only the build knows (from the last Build Room List report)
            if (File.Exists(BuildReportPath))
            {
                var lines = File.ReadAllLines(BuildReportPath);
                foreach (string head in new[] { DroppedHeader, "MERGES", "AUTO ROOMS", "WALL-LAMP FALLBACKS" })
                {
                    int i = Array.FindIndex(lines, l => l.StartsWith(head));
                    if (i < 0) continue;
                    sb.AppendLine("\n" + lines[i] + "   [from the last build]");
                    for (int k = i + 1; k < lines.Length && lines[k].StartsWith("  "); k++) sb.AppendLine(lines[k]);
                }
            }
            sb.AppendLine("\nOVERLAPPING ROOMS (> 20 % of the smaller room; the smaller wins in FindRoom)");
            int nOver = 0;
            for (int a = 0; a < rooms.Count; a++)
                for (int b = a + 1; b < rooms.Count; b++)
                {
                    var va = rooms[a].volumes != null && rooms[a].volumes.Count > 0 ? rooms[a].volumes : new List<Bounds> { rooms[a].bounds };
                    var vb = rooms[b].volumes != null && rooms[b].volumes.Count > 0 ? rooms[b].volumes : new List<Bounds> { rooms[b].bounds };
                    float sh = RoomWallFit.OverlapShare(va, vb);
                    if (sh > 0.2f) { nOver++; sb.AppendLine($"  {rooms[a].name} / {rooms[b].name}: {sh:P0}"); }
                }
            if (nOver == 0) sb.AppendLine("  (none)");
            var suspectRooms = rooms.Where(r => r.fitInfo != null && r.fitInfo.Contains("SUSPECT:")).ToList();
            sb.AppendLine($"\nSUSPECT ROOMS IN THE REGISTRY ({suspectRooms.Count})");
            foreach (var r in suspectRooms) sb.AppendLine($"  {r.name}: {r.fitInfo.Substring(r.fitInfo.IndexOf("SUSPECT:") + 9)}");
            sb.AppendLine($"\nSUMMARY: rooms {rooms.Count} ({nProbe} with a probe, {nFL} Final Lit only, {nAuto} auto; {nMerged} merged, {nSplit} split), lamps assigned {eligible.Count - none.Count}/{eligible.Count}, in no room {none.Count}, rooms without lamps {noLamps.Count}, rooms without neighbours {lonely.Count}, big rooms {big.Count}, nested {nested}, colours {reg.colourCount}, neighbour clashes {clashes}, spawn {(spawn.Contains("NO room") || player == null ? "NOT covered" : "covered")}");
        }

        // ---------------------------------------------------------------- import from Final Lit

        static float OverlapOfSmaller(Bounds a, Bounds b)
        {
            Vector3 d = Vector3.Min(a.max, b.max) - Vector3.Max(a.min, b.min);
            if (d.x <= 0f || d.y <= 0f || d.z <= 0f) return 0f;
            float va = a.size.x * a.size.y * a.size.z, vb = b.size.x * b.size.y * b.size.z;
            float vMin = Mathf.Min(va, vb);
            return vMin <= 0f ? 0f : d.x * d.y * d.z / vMin;
        }

        static string Busy()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "failed: play mode";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "failed: editor busy, try again";
            if (PrefabStageUtility.GetCurrentPrefabStage() != null) return "failed: a prefab stage is open";
            return null;
        }

        static int AllProbeCount(Scene s) => s.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<ReflectionProbe>(true).Length);

        // Adds Final Lit "Room Probe" boxes that Final does not already cover as RoomRegistry.manualRooms ("FL <probe>").
        // Final Lit is read only: opened additively and closed without saving, or read in place if already open.
        static string ImportFromFinalLit(StringBuilder sb)
        {
            string busy = Busy(); if (busy != null) return busy;
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded) return $"failed: {ScenePath} is not open";
            RoomRegistry reg = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<RoomRegistry>(true)).FirstOrDefault();
            if (reg == null) return "failed: no RoomRegistry in Final, run Build Room List first";
            if (!File.Exists(LitScenePath)) return $"failed: {LitScenePath} not found";

            bool dirtyBefore = scene.isDirty;
            var snap = Snapshot(scene, ScanLamps(scene, null), RoomProbes(scene));
            int probesBefore = AllProbeCount(scene);
            var info0 = new FileInfo(LitScenePath);
            long size0 = info0.Length; DateTime time0 = info0.LastWriteTimeUtc;

            Scene lit = SceneManager.GetSceneByPath(LitScenePath);
            bool wasOpen = lit.IsValid() && lit.isLoaded;
            bool litDirty0 = wasOpen && lit.isDirty;
            var boxes = new List<(string name, Bounds box)>();
            try
            {
                if (!wasOpen) lit = EditorSceneManager.OpenScene(LitScenePath, OpenSceneMode.Additive);
                if (!lit.IsValid() || !lit.isLoaded) return "failed: could not load Final Lit";
                boxes = RoomProbes(lit).Select(p => (p.name, p.bounds)).OrderBy(b => b.name, StringComparer.Ordinal).ToList();
            }
            finally
            {
                if (!wasOpen && lit.IsValid()) EditorSceneManager.CloseScene(lit, true);
            }
            var info1 = new FileInfo(LitScenePath);
            bool litSame = info1.Length == size0 && info1.LastWriteTimeUtc == time0;
            sb.AppendLine($"Final Lit {(wasOpen ? $"was already open (read in place, left open, dirty {litDirty0} -> {lit.isDirty})" : "opened additively and closed without saving")}");
            sb.AppendLine($"Final Lit file: {size0} bytes {time0:O} -> {info1.Length} bytes {info1.LastWriteTimeUtc:O}: {(litSame ? "UNCHANGED" : "CHANGED !!!")}");
            if (!litSame) return "failed: Final Lit file changed on disk, nothing imported";
            sb.AppendLine($"Final Lit room probe boxes (x,z < {MaxProbeXZ:0}): {boxes.Count}");

            var finalBoxes = RoomProbes(scene).Select(p => (p.name, p.bounds)).ToList();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Import Room Boxes From Final Lit");
            int group = Undo.GetCurrentGroup();
            Undo.RecordObject(reg, "Import Room Boxes From Final Lit");
            var added = new List<string>(); var skipped = new List<string>();
            foreach (var (name, box) in boxes)
            {
                string nm = "FL " + name;
                var sameName = reg.manualRooms.FirstOrDefault(m => m != null && m.name == nm);
                if (sameName != null) { skipped.Add($"{nm}: already a manual room with that name"); continue; }
                var dupManual = reg.manualRooms.Where(m => m != null).Select(m => (m.name, f: OverlapOfSmaller(m.bounds, box))).OrderByDescending(x => x.f).FirstOrDefault();
                if (dupManual.name != null && dupManual.f > DuplicateOverlap) { skipped.Add($"{nm}: duplicates manual room '{dupManual.name}' ({dupManual.f:P0} of the smaller box)"); continue; }
                var dupProbe = finalBoxes.Select(f => (f.name, f: OverlapOfSmaller(f.bounds, box))).OrderByDescending(x => x.f).FirstOrDefault();
                if (dupProbe.name != null && dupProbe.f > DuplicateOverlap) { skipped.Add($"{nm}: overlaps Final '{dupProbe.name}' ({dupProbe.f:P0} of the smaller box)"); continue; }
                reg.manualRooms.Add(new RoomRegistry.ManualRoom { name = nm, bounds = box });
                added.Add($"{nm}: centre {box.center:F1} size {box.size:F1}{(dupProbe.f > 0f ? $" (overlaps {dupProbe.name} {dupProbe.f:P0})" : "")}");
            }
            EditorUtility.SetDirty(reg);
            Undo.CollapseUndoOperations(group);

            sb.AppendLine($"\nADDED ({added.Count})"); foreach (var s in added) sb.AppendLine("  " + s);
            sb.AppendLine($"\nSKIPPED ({skipped.Count})"); foreach (var s in skipped) sb.AppendLine("  " + s);

            var errs = CompareSnapshot(snap, Snapshot(scene, ScanLamps(scene, null), RoomProbes(scene)));
            if (AllProbeCount(scene) != probesBefore) errs.Add($"probe count {probesBefore} -> {AllProbeCount(scene)}");
            if (errs.Count > 0)
            {
                foreach (var e in errs) sb.AppendLine("CHANGED: " + e);
                Undo.RevertAllDownToGroup(group);
                return "failed: scene changed outside the registry, undone, not saved";
            }
            sb.AppendLine($"\nverified: lamps, probes ({probesBefore}), light count unchanged; Final Lit file unchanged");
            sb.AppendLine("manual rooms take effect on the next Build Room List");
            EditorSceneManager.MarkSceneDirty(scene);
            if (dirtyBefore) { sb.AppendLine(NotSavedDirty); return $"done: added {added.Count}, skipped {skipped.Count}; " + NotSavedDirty; }
            return EditorSceneManager.SaveScene(scene) ? $"done: added {added.Count}, skipped {skipped.Count}, saved" : "failed: SaveScene returned false";
        }

        // ---------------------------------------------------------------- wiring

        static string WireManager(StringBuilder sb)
        {
            string busy = Busy(); if (busy != null) return busy;
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded) return $"failed: {ScenePath} is not open";
            RoomRegistry reg = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<RoomRegistry>(true)).FirstOrDefault();
            if (reg == null) return "failed: no RoomRegistry in Final, run Build Room List first";
            bool dirtyBefore = scene.isDirty;
            var snap = Snapshot(scene, ScanLamps(scene, null), RoomProbes(scene));
            int probesBefore = AllProbeCount(scene);

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Wire Room Light Manager");
            int group = Undo.GetCurrentGroup();
            var mgr = reg.GetComponent<RoomLightManager>();
            if (mgr == null) { mgr = Undo.AddComponent<RoomLightManager>(reg.gameObject); sb.AppendLine($"added RoomLightManager to {PathOf(reg.transform)} (defaults kept)"); }
            else sb.AppendLine($"RoomLightManager already on {PathOf(reg.transform)}");
            if (mgr.registry != reg) { Undo.RecordObject(mgr, "Wire Room Light Manager"); mgr.registry = reg; EditorUtility.SetDirty(mgr); sb.AppendLine("registry field -> Room Registry"); }
            int managers = scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<RoomLightManager>(true).Length);
            if (managers > 1) sb.AppendLine($"WARNING: {managers} RoomLightManagers in the scene");
            Undo.CollapseUndoOperations(group);

            // Player tag: report only
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject).ToList();
            var fps = all.Where(g => g.GetComponent<FPSController>() != null).ToList();
            var tagged = all.Where(g => g.CompareTag("Player")).ToList();
            foreach (var g in fps) sb.AppendLine($"FPSController on {PathOf(g.transform)}: tag '{g.tag}' {(g.CompareTag("Player") ? "OK" : "NOT Player (not changed)")}, active {g.activeInHierarchy}");
            if (fps.Count == 0) sb.AppendLine("no FPSController in Final");
            sb.AppendLine($"objects tagged Player: {tagged.Count} [{string.Join(", ", tagged.Select(g => PathOf(g.transform)))}]");
            bool tagOk = fps.Count == 1 && fps[0].CompareTag("Player") && tagged.Count == 1;
            sb.AppendLine($"PLAYER TAG: {(tagOk ? "OK" : "CHECK (manager uses FindGameObjectWithTag(\"Player\"))")}");

            var errs = CompareSnapshot(snap, Snapshot(scene, ScanLamps(scene, null), RoomProbes(scene)));
            if (AllProbeCount(scene) != probesBefore) errs.Add($"probe count {probesBefore} -> {AllProbeCount(scene)}");
            if (errs.Count > 0)
            {
                foreach (var e in errs) sb.AppendLine("CHANGED: " + e);
                Undo.RevertAllDownToGroup(group);
                return "failed: scene changed outside the registry object, undone, not saved";
            }
            sb.AppendLine($"verified: lamps, probes ({probesBefore}), light count unchanged");
            EditorSceneManager.MarkSceneDirty(scene);
            if (dirtyBefore) { sb.AppendLine(NotSavedDirty); return "done: " + NotSavedDirty; }
            return EditorSceneManager.SaveScene(scene) ? "done: saved" : "failed: SaveScene returned false";
        }

        // Clusters of uncovered lamps (same floor, linked within ClusterDist), bounds of their points padded by ClusterPad.
        static void SuggestBoxes(StringBuilder sb, List<LampInfo> none)
        {
            sb.AppendLine($"\nSUGGESTED BOXES FOR LAMPS IN NO ROOM (not added; lamps within {ClusterDist:0} m on the same floor, padded {ClusterPad:0} m; add as manualRooms if right)");
            if (none.Count == 0) { sb.AppendLine("  (none needed)"); return; }
            string FloorOf(LampInfo l)
            {
                for (Transform p = l.go.transform.parent; p != null; p = p.parent)
                    if (p.name.StartsWith("FLOOR ")) return p.name;
                return $"y band {Mathf.FloorToInt(l.point.y / FloorBand) * FloorBand:0}-{(Mathf.FloorToInt(l.point.y / FloorBand) + 1) * FloorBand:0} m";
            }
            foreach (var fl in none.GroupBy(FloorOf).OrderBy(g => g.Min(l => l.point.y)))
            {
                var items = fl.ToList();
                var cluster = new int[items.Count];
                for (int i = 0; i < cluster.Length; i++) cluster[i] = -1;
                int nc = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (cluster[i] >= 0) continue;
                    var stack = new Stack<int>(); stack.Push(i); cluster[i] = nc;
                    while (stack.Count > 0)
                    {
                        int a = stack.Pop();
                        for (int b = 0; b < items.Count; b++)
                            if (cluster[b] < 0 && Vector3.Distance(items[a].point, items[b].point) <= ClusterDist) { cluster[b] = nc; stack.Push(b); }
                    }
                    nc++;
                }
                sb.AppendLine($"  {fl.Key}: {items.Count} lamp(s), {nc} box(es)");
                for (int c = 0; c < nc; c++)
                {
                    var mem = Enumerable.Range(0, items.Count).Where(i => cluster[i] == c).Select(i => items[i]).ToList();
                    var b = new Bounds(mem[0].point, Vector3.zero);
                    foreach (var m in mem) b.Encapsulate(m.point);
                    b.Expand(ClusterPad * 2f);
                    sb.AppendLine($"    box centre {b.center:F1} size {b.size:F1}  ({mem.Count}: {string.Join(", ", mem.Select(m => m.go.name).Take(8))}{(mem.Count > 8 ? ", ..." : "")})");
                }
            }
        }

        // ---------------------------------------------------------------- gizmos

        static readonly Color[] Palette =
        {
            new Color(1f, 0.35f, 0.3f), new Color(0.3f, 0.85f, 0.35f), new Color(0.35f, 0.55f, 1f), new Color(1f, 0.85f, 0.2f),
            new Color(0.9f, 0.4f, 1f), new Color(0.2f, 0.9f, 0.9f), new Color(1f, 0.6f, 0.2f), new Color(0.75f, 0.75f, 0.75f),
        };
        static GUIStyle labelStyle;

        [DrawGizmo(GizmoType.NonSelected | GizmoType.Selected)]
        static void DrawRegistry(RoomRegistry reg, GizmoType type)
        {
            if (reg.rooms == null) return;
            Color keep = Gizmos.color;
            if (EditorPrefs.GetBool(FitDebugPref, false))
                foreach (var d in LastDebug) { Gizmos.color = d.ok ? new Color(0.2f, 1f, 0.2f, 0.5f) : new Color(1f, 0.2f, 0.2f, 0.6f); Gizmos.DrawLine(d.a, d.b); }
            if (!EditorPrefs.GetBool(GizmoPref, true)) { Gizmos.color = keep; return; }
            Camera cam = SceneView.currentDrawingSceneView != null ? SceneView.currentDrawingSceneView.camera : Camera.current;
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            if (labelStyle == null) labelStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter };
            var rooms = reg.rooms;
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                Color c = Palette[Mathf.Abs(r.layerColour) % Palette.Length];
                Gizmos.color = c;
                if (r.volumes != null && r.volumes.Count > 0) foreach (var v in r.volumes) Gizmos.DrawWireCube(v.center, v.size);
                else Gizmos.DrawWireCube(r.bounds.center, r.bounds.size);
                Vector3 centre = LabelPoint(r);
                Gizmos.color = new Color(c.r, c.g, c.b, 0.6f);
                foreach (var l in r.lamps) if (l) Gizmos.DrawLine(centre, l.transform.position);
                // doorway links at the opening: a short white bar through the wall plus a small sphere
                for (int k = 0; k < r.neighbours.Count; k++)
                {
                    int j = r.neighbours[k];
                    if (j <= i || j >= rooms.Count) continue;
                    Vector3 at = r.openings != null && k < r.openings.Count ? r.openings[k] : 0.5f * (centre + LabelPoint(rooms[j]));
                    Gizmos.color = Color.white;
                    Gizmos.DrawWireSphere(at, 0.25f);
                    Vector3 toA = centre - at, toB = LabelPoint(rooms[j]) - at;
                    Gizmos.DrawLine(at, at + Vector3.ClampMagnitude(toA, 1.2f));
                    Gizmos.DrawLine(at, at + Vector3.ClampMagnitude(toB, 1.2f));
                }
                if (cam == null || (centre - camPos).sqrMagnitude < LabelCull * LabelCull)
                {
                    labelStyle.normal.textColor = c;
                    Handles.Label(centre, r.index.ToString(), labelStyle);
                }
            }
            Gizmos.color = keep;
        }

        // centre of the largest volume (the AABB centre of an L-shape can sit outside the room)
        internal static Vector3 LabelPoint(RoomRegistry.Room r)
        {
            if (r.volumes == null || r.volumes.Count == 0) return r.bounds.center;
            return r.volumes.OrderByDescending(RoomWallFit.Vol).First().center;
        }

        [MenuItem(MenuRoot + "Show Fit Debug")]
        static void ToggleFitDebug()
        {
            EditorPrefs.SetBool(FitDebugPref, !EditorPrefs.GetBool(FitDebugPref, false));
            SceneView.RepaintAll();
        }

        [MenuItem(MenuRoot + "Show Fit Debug", true)]
        static bool ToggleFitDebugValidate()
        {
            Menu.SetChecked(MenuRoot + "Show Fit Debug", EditorPrefs.GetBool(FitDebugPref, false));
            return true;
        }

        // ---------------------------------------------------------------- helpers

        static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            Debug.Log($"[RoomLights] report: {Path.GetFullPath(path)}\n{string.Join("\n", text.Split('\n').Reverse().Take(3).Reverse())}");
        }
    }
}
