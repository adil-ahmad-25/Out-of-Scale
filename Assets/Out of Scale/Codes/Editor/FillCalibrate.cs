using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Calibrates the ceiling fill lights (rectangle area lights) of the green (WallShade1) and metal (MetalWall) rooms
    // so every room looks as bright as a reference room, with the lamps exactly as they are (lamps are never changed).
    //
    // How: baked light is linear, so a room's picture = (lamps + ambient) + k x (its fill at brightness 1). The tool
    // builds a bare replica of every green/metal room (same size, floor/ceiling/wall materials, a copy of each lamp
    // light, the fill panel, a black-background reflection probe; no props) far apart in a scratch scene, bakes it
    // twice at low resolution (lamps only; fills only at brightness 1), renders each room from the same spot both
    // times, and solves for the fill brightness k whose combined picture has the reference room's mean brightness.
    // "Brightness" = light reaching the middle of the room 1 m above the floor (as in Fill Match); intensity = k / form factor.
    //
    // Temp/ClaudeCommands/fillcalibrate.txt (all optional):
    //   reference=<part of the reference fill's name>   default "Room at Chandelier R48"
    //   apply=true|false                                 default false (report only)
    //   max=<highest brightness allowed>                 default 45 (3x the green rooms' 15; past that it glares)
    //   ladder=<room>|<room>                             rooms to make example pictures for (default the reference)
    //   levels=15 30 60 90 150                           brightness levels for the example pictures
    // Run: refuses if the open scene has unsaved changes. Reopens the level at the end; with apply=true sets ONLY the
    // fill lights' intensity (one Undo step, NOT saved). Scratch assets go under Lighting/_FillCalibrate and are deleted.
    // Progress: Temp/ClaudeCommands/FillCalibrate.progress ("done" last). Report: FillCalibrate.report.
    // Pictures: Temp/Captures/cal_<room>_<brightness>.png.
    public static class FillCalibrate
    {
        const string Cfg = "Temp/ClaudeCommands/fillcalibrate.txt";
        const string ReportPath = "Temp/ClaudeCommands/FillCalibrate.report";
        const string ProgressPath = "Temp/ClaudeCommands/FillCalibrate.progress";
        const string Parent = "Assets/Out of Scale/Lighting";
        const string Folder = Parent + "/_FillCalibrate";
        const string Captures = "Temp/Captures";
        const int PicW = 480, PicH = 270;
        const float Spacing = 120f;

        class LampCopy { public LightType type; public Vector3 pos; public Quaternion rot; public Color col; public float intensity, range, spot, inner, bounce, temp; public bool useTemp; }

        class Room
        {
            public string fillName, kind; public float ff, currentIntensity;
            public Vector3 centre, right, fwd, fillPos; public Quaternion fillRot; public Vector2 area; public Color fillCol; public float fillBounce;
            public float W, D, H;
            public Material floorMat, ceilMat, wallMat; public Vector2 floorSize, ceilSize; public float floorY, ceilY; public string counts;
            public List<LampCopy> lamps = new List<LampCopy>();
            public Vector3 offset; public Vector3 camPos; public Quaternion camRot;
            public Light testFill; public List<Light> testLamps = new List<Light>(); public ReflectionProbe probe;
            public Color[] lampsImg, fillImg;
            public float solved; public bool capped;
        }

        static StringBuilder sb;
        static List<Room> rooms;
        static Room reference;
        static string levelPath;
        static bool apply;
        static float maxB = 45f;
        static string[] ladderRooms;
        static float[] levels = { 15, 30, 60, 90, 150 };
        static int phase;
        static bool completed;
        const string ActiveKey = "FillCal.active", LevelKey = "FillCal.level";
        static (AmbientMode, Color, Color, Color, Color, float, Material) ambient;

        [MenuItem("Tools/Out of Scale/Lighting/Fill Calibrate/Run")]
        static void Run()
        {
            rooms = null; reference = null; levelPath = null; completed = false; apply = false;
            sb = new StringBuilder();
            Directory.CreateDirectory("Temp/ClaudeCommands");
            if (Lightmapping.isRunning || SessionState.GetBool(ActiveKey, false))
            { File.WriteAllText(ReportPath, "A bake or a calibration is already running; nothing done.\n"); File.AppendAllText(ProgressPath, "done\n"); return; }
            File.WriteAllText(ProgressPath, $"started {System.DateTime.Now:HH:mm:ss}\n");
            try { Begin(); }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); Finish(); }
        }

        [InitializeOnLoadMethod]
        static void Recover()
        {
            if (!SessionState.GetBool(ActiveKey, false) || rooms != null) return;
            EditorApplication.delayCall += () =>
            {
                if (Lightmapping.isRunning) Lightmapping.Cancel();
                string lvl = SessionState.GetString(LevelKey, "");
                SessionState.EraseBool(ActiveKey); SessionState.EraseString(LevelKey);
                if (!string.IsNullOrEmpty(lvl) && SceneManager.GetActiveScene().path != lvl) EditorSceneManager.OpenScene(lvl, OpenSceneMode.Single);
                if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
                File.WriteAllText(ReportPath, "Scripts reloaded during the calibration, so it was aborted. The level was reopened; nothing was applied.\n");
                Directory.CreateDirectory("Temp/ClaudeCommands");
                File.AppendAllText(ProgressPath, "aborted: scripts reloaded\ndone\n");
            };
        }

        // bakes each room's reflection probe into its own cubemap, so each phase's picture sees only that phase's light
        static void BakeProbes()
        {
            for (int i = 0; i < rooms.Count; i++)
            {
                var pr = rooms[i].probe;
                string path = $"{Folder}/probe{i}_p{phase}.exr";
                if (!Lightmapping.BakeReflectionProbe(pr, path)) throw new System.Exception("reflection probe bake failed: " + rooms[i].fillName);
                pr.customBakedTexture = AssetDatabase.LoadAssetAtPath<Texture>(path);
            }
        }

        static void Progress(string s) => File.AppendAllText(ProgressPath, $"{s} ({System.DateTime.Now:HH:mm:ss})\n");

        static void Begin()
        {
            string refName = "Room at Chandelier R48";
            apply = false; maxB = 45f; ladderRooms = null; levels = new float[] { 15, 30, 60, 90, 150 };
            if (File.Exists(Cfg))
                foreach (var line in File.ReadAllLines(Cfg))
                {
                    int eq = line.IndexOf('='); if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "reference") refName = v;
                    else if (k == "apply") apply = v == "true";
                    else if (k == "max") maxB = F(v);
                    else if (k == "ladder") ladderRooms = v.Split('|').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                    else if (k == "levels") levels = v.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries).Select(F).ToArray();
                }

            Scene level = SceneManager.GetActiveScene();
            levelPath = level.path;
            if (SceneManager.sceneCount > 1) { sb.AppendLine("more than one scene open; open only the level and run again. Nothing done."); Finish(false); return; }
            if (level.isDirty) { sb.AppendLine($"{level.name} has unsaved changes; save it and run again. Nothing done."); Finish(false); return; }

            var all = level.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(false)).Where(l => l.enabled).ToList();
            var fills = all.Where(l => l.type == LightType.Rectangle).ToList();
            var lampLights = all.Where(l => l.type == LightType.Point || l.type == LightType.Spot).ToList();
            rooms = new List<Room>();
            foreach (var f in fills)
            {
                var r = Measure(f, lampLights);
                if (r == null) continue;
                if (r.kind == "green" || r.kind == "metal" || f.name.Contains(refName)) rooms.Add(r);
            }
            reference = rooms.FirstOrDefault(r => r.fillName.Contains(refName));
            if (reference == null) { sb.AppendLine($"reference '{refName}' not found"); Finish(false); return; }
            if (ladderRooms == null) ladderRooms = new[] { refName };
            sb.AppendLine($"reference {reference.fillName} ({reference.kind}), fill brightness now {reference.currentIntensity * reference.ff:0.#}");
            sb.AppendLine($"rooms: {rooms.Count(r => r.kind == "green")} green, {rooms.Count(r => r.kind == "metal")} metal; lamps copied {rooms.Sum(r => r.lamps.Count)} (lamps are not changed)");

            ambient = (RenderSettings.ambientMode, RenderSettings.ambientLight, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.ambientIntensity, RenderSettings.skybox);
            Lightmapping.TryGetLightingSettings(out var srcSettings);

            // ---- scratch scene
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder(Parent, "_FillCalibrate");
            SessionState.SetBool(ActiveKey, true); SessionState.SetString(LevelKey, levelPath);
            foreach (var r in rooms) r.ceilMat = r.ceilMat ? r.ceilMat : r.wallMat;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SetAmbient(true);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = null;
            var mats = new Dictionary<string, Material>();
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                r.offset = new Vector3((i % 6) * Spacing, -1000f, (i / 6) * Spacing) - r.centre;
                Build(r, i, mats);
            }
            var settings = srcSettings ? Object.Instantiate(srcSettings) : new LightingSettings();
            settings.lightmapResolution = 12; settings.lightmapMaxSize = 1024; settings.directSampleCount = 64; settings.indirectSampleCount = 256;
            settings.environmentSampleCount = 64; settings.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU; settings.realtimeGI = false; settings.bakedGI = true; settings.autoGenerate = false;
            AssetDatabase.CreateAsset(settings, Folder + "/FillCalibrate.lighting");
            Lightmapping.lightingSettings = settings;
            EditorSceneManager.SaveScene(scene, Folder + "/FillCalibrate.unity");

            // bake 1: lamps + ambient, fills off
            foreach (var r in rooms) { r.testFill.enabled = false; foreach (var l in r.testLamps) l.enabled = true; }
            phase = 1;
            StartBake();
        }

        static void StartBake()
        {
            Progress(phase == 1 ? "bake 1 of 2: lamps only" : "bake 2 of 2: fills only");
            Lightmapping.bakeCompleted -= Baked;
            Lightmapping.bakeCompleted += Baked;
            if (!Lightmapping.BakeAsync()) { Lightmapping.bakeCompleted -= Baked; sb.AppendLine("bake did not start"); Finish(); }
        }

        static void Baked()
        {
            Lightmapping.bakeCompleted -= Baked;
            EditorApplication.delayCall += AfterBake;
        }

        static void AfterBake()
        {
            try
            {
                if (SceneManager.GetActiveScene().path != Folder + "/FillCalibrate.unity") throw new System.Exception("scene changed during the bake");
                if (LightmapSettings.lightmaps.Length == 0) throw new System.Exception("bake produced no lightmaps (cancelled or failed)");
                BakeProbes();
                if (phase == 1)
                {
                    foreach (var r in rooms) r.lampsImg = Render(r);
                    foreach (var r in rooms) { r.testFill.enabled = true; r.testFill.intensity = 1f / r.ff; foreach (var l in r.testLamps) l.enabled = false; }
                    SetAmbient(false);
                    EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
                    phase = 2;
                    StartBake();
                    return;
                }
                foreach (var r in rooms) r.fillImg = Render(r);
                Solve();
                Finish();
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); Finish(); }
        }

        static void Solve()
        {
            float refB = reference.currentIntensity * reference.ff;
            float target = Mean(reference, refB);
            if (target < 0.02f) throw new System.Exception($"reference picture is black (median {target:0.####}); calibration aborted");
            foreach (var r in rooms)
                if (Mean(r, maxB) - Mean(r, 0f) < 0.005f && Stats(r, maxB).trimmed - Stats(r, 0f).trimmed < 0.005f)
                    throw new System.Exception($"the fill adds nothing to {r.fillName}'s picture; calibration aborted");
            sb.AppendLine($"target median picture brightness {target:0.###} (reference at fill brightness {refB:0.#}); max fill brightness {maxB:0.#}\n");
            sb.AppendLine("kind  | room | lamps only (median) | needed fill brightness | intensity now -> new | median / trimmed mean at new (reference trimmed " + Stats(reference, refB).trimmed.ToString("0.###") + ")");
            foreach (var r in rooms.OrderBy(r => r.kind).ThenBy(r => r.fillName))
            {
                float lo = 0f, hi = maxB;
                if (Mean(r, 0f) >= target) hi = 0f;
                else if (Mean(r, maxB) < target) { lo = maxB; r.capped = true; }
                else for (int it = 0; it < 30; it++) { float mid = (lo + hi) / 2f; if (Mean(r, mid) < target) lo = mid; else hi = mid; }
                r.solved = r.capped ? maxB : hi;
                sb.AppendLine($"{r.kind,-5} | {r.fillName} | {Mean(r, 0f):0.###} | {r.solved:0.#}{(r.capped ? " (CAPPED: cannot reach the target)" : "")} | {r.currentIntensity:0.##} -> {r.solved / r.ff:0.##} | {Stats(r, r.solved).median:0.###} / {Stats(r, r.solved).trimmed:0.###}");
            }

            // example pictures
            sb.AppendLine("\nexample pictures (bare replica, no props):");
            foreach (var name in ladderRooms)
            {
                var r = rooms.FirstOrDefault(x => x.fillName.Contains(name));
                if (r == null) { sb.AppendLine($"  {name}: not a calibrated room"); continue; }
                string tag = Safe(name);
                foreach (float b in levels.Concat(new[] { r.solved }).Distinct())
                {
                    string file = $"{Captures}/cal_{tag}_{b:0}.png";
                    Save(r, b, file);
                    sb.AppendLine($"  {r.fillName}: brightness {b:0.#} = intensity {b / r.ff:0.##} -> picture brightness {Mean(r, b):0.###}  {file}");
                }
            }
            sb.AppendLine("\nmeasured rooms (check these):");
            foreach (var r in rooms) sb.AppendLine($"  {r.fillName}: {r.kind}, floor {r.floorY:0.##}, height {r.H:0.##}, {r.W:0.#} x {r.D:0.#}, lamps {r.lamps.Count}, floor {r.floorMat.name}, ceiling {r.ceilMat.name}, wall {r.wallMat.name}, rays [{r.counts}]");
            completed = true;
        }

        static void Finish(bool reopen = true)
        {
            try
            {
                if (reopen && !string.IsNullOrEmpty(levelPath) && SceneManager.GetActiveScene().path != levelPath)
                    EditorSceneManager.OpenScene(levelPath, OpenSceneMode.Single);
                if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
                SessionState.EraseBool(ActiveKey); SessionState.EraseString(LevelKey);
                if (apply && completed && rooms != null && rooms.All(r => r.fillImg != null) && SceneManager.GetActiveScene().path == levelPath)
                {
                    var fills = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(false)).Where(l => l.type == LightType.Rectangle).ToList();
                    Undo.IncrementCurrentGroup();
                    int group = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("Fill Calibrate");
                    int n = 0;
                    foreach (var r in rooms)
                    {
                        var l = fills.FirstOrDefault(x => x.name == r.fillName && Vector3.Distance(x.transform.position, r.fillPos) < 0.01f);
                        if (!l) { sb.AppendLine($"apply: {r.fillName} not found"); continue; }
                        Undo.RecordObject(l, "Fill Calibrate");
                        l.intensity = r.solved / r.ff;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                        EditorUtility.SetDirty(l);
                        n++;
                    }
                    Undo.CollapseUndoOperations(group);
                    sb.AppendLine($"\nAPPLIED: {n} fill lights changed (only Rectangle fill lights; no lamp touched). Scene NOT saved.");
                }
                else if (apply) sb.AppendLine("\nNOT applied (run did not complete).");
            }
            catch (System.Exception e) { sb.AppendLine("finish failed: " + e); }
            File.WriteAllText(ReportPath, sb.ToString());
            Progress("done");
        }

        // ---------------------------------------------------------------- measuring the level

        static Room Measure(Light f, List<Light> lampLights)
        {
            Vector3 p = f.transform.position;
            if (!Hit(p + Vector3.down * 0.1f, Vector3.down, 15f, out RaycastHit fh, h => h.normal.y > 0.9f)) return null;
            float floorY = fh.point.y;
            bool hasCeil = Hit(new Vector3(p.x, floorY + 1f, p.z), Vector3.up, 15f, out RaycastHit ch, h => h.normal.y < -0.9f && h.point.y >= p.y - 0.3f);
            float ceilY = hasCeil ? ch.point.y : p.y + 0.05f;
            var counts = new Dictionary<Material, int>();
            for (int a = 0; a < 16; a++)
            {
                Vector3 d = Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward;
                if (!Hit(new Vector3(p.x, floorY + 1.5f, p.z), d, 25f, out RaycastHit h, x => Mathf.Abs(x.normal.y) < 0.3f)) continue;
                var wr = RendererOf(h.collider);
                if (wr && wr.sharedMaterial) counts[wr.sharedMaterial] = counts.TryGetValue(wr.sharedMaterial, out int n) ? n + 1 : 1;
            }
            int green = counts.Where(k => k.Key.name.Contains("WallShade")).Sum(k => k.Value);
            int metal = counts.Where(k => k.Key.name.Contains("MetalWall")).Sum(k => k.Value);
            int brick = counts.Where(k => k.Key.name.Contains("Brick")).Sum(k => k.Value);
            int best = Mathf.Max(green, Mathf.Max(metal, brick));
            var r = new Room
            {
                fillName = f.name, kind = best == 0 ? "other" : best == green ? "green" : best == metal ? "metal" : "brick",
                currentIntensity = f.intensity, fillPos = p, fillRot = f.transform.rotation, area = f.areaSize, fillCol = f.color, fillBounce = f.bounceIntensity,
                right = Flat(f.transform.right), fwd = Flat(f.transform.up), centre = new Vector3(p.x, floorY, p.z),
                W = f.areaSize.x + 0.06f, D = f.areaSize.y + 0.06f, H = Mathf.Max(ceilY - floorY, 2f),
            };
            r.ff = SumFF(f.areaSize.x, f.areaSize.y, Mathf.Max(p.y - (floorY + 1f), 0.5f));
            var floorR = RendererOf(fh.collider); r.floorMat = floorR ? floorR.sharedMaterial : null;
            var ceilR = hasCeil ? RendererOf(ch.collider) : null; r.ceilMat = ceilR ? ceilR.sharedMaterial : null;
            r.floorSize = floorR ? new Vector2(floorR.bounds.size.x, floorR.bounds.size.z) : Vector2.zero;
            r.ceilSize = ceilR ? new Vector2(ceilR.bounds.size.x, ceilR.bounds.size.z) : Vector2.zero;
            r.floorY = floorY; r.ceilY = ceilY;
            r.counts = string.Join(", ", counts.Select(k => $"{k.Key.name} {k.Value}"));
            string want = r.kind == "metal" ? "MetalWall" : r.kind == "green" ? "WallShade" : r.kind == "brick" ? "Brick" : "";
            r.wallMat = counts.Keys.Where(m => want.Length > 0 && m.name.Contains(want)).OrderByDescending(m => counts[m]).FirstOrDefault() ?? counts.Keys.FirstOrDefault();
            if (!r.floorMat || !r.wallMat) return null;
            foreach (var l in lampLights)
            {
                Vector3 q = l.transform.position - r.centre;
                if (l.lightmapBakeType == LightmapBakeType.Realtime) continue;
                if (Mathf.Abs(Vector3.Dot(q, r.right)) < r.W / 2 + 0.3f && Mathf.Abs(Vector3.Dot(q, r.fwd)) < r.D / 2 + 0.3f && l.transform.position.y > floorY && l.transform.position.y < ceilY + 0.2f)
                    r.lamps.Add(new LampCopy { type = l.type, pos = l.transform.position, rot = l.transform.rotation, col = l.color, intensity = l.intensity, range = l.range, spot = l.spotAngle, inner = l.innerSpotAngle, bounce = l.bounceIntensity, useTemp = l.useColorTemperature, temp = l.colorTemperature });
            }
            Vector3 along = r.W >= r.D ? r.right : r.fwd;
            float len = Mathf.Max(r.W, r.D);
            r.camPos = r.centre + Vector3.up * Mathf.Min(1.6f, r.H - 0.3f) - along * (len * 0.42f);
            r.camRot = Quaternion.LookRotation(along + Vector3.down * 0.12f);
            return r;
        }

        // ---------------------------------------------------------------- scratch replica

        static void Build(Room r, int i, Dictionary<string, Material> mats)
        {
            var root = new GameObject($"Room {i} {r.fillName}");
            Vector3 c = r.centre + r.offset;
            Material floor = TiledMat(r.floorMat, r.floorSize, r.W, r.D, mats), ceil = TiledMat(r.ceilMat, r.ceilSize, r.W, r.D, mats), wall = r.wallMat;
            Quad(root, i, "Floor", c, r.right * r.W / 2, r.fwd * r.D / 2, Vector3.up, floor, Vector2.one);
            Quad(root, i, "Ceiling", c + Vector3.up * r.H, r.right * r.W / 2, -r.fwd * r.D / 2, Vector3.down, ceil, Vector2.one);
            Quad(root, i, "WallA", c + r.right * r.W / 2 + Vector3.up * r.H / 2, r.fwd * r.D / 2, Vector3.up * r.H / 2, -r.right, wall, new Vector2(r.D, r.H));
            Quad(root, i, "WallB", c - r.right * r.W / 2 + Vector3.up * r.H / 2, -r.fwd * r.D / 2, Vector3.up * r.H / 2, r.right, wall, new Vector2(r.D, r.H));
            Quad(root, i, "WallC", c + r.fwd * r.D / 2 + Vector3.up * r.H / 2, -r.right * r.W / 2, Vector3.up * r.H / 2, -r.fwd, wall, new Vector2(r.W, r.H));
            Quad(root, i, "WallD", c - r.fwd * r.D / 2 + Vector3.up * r.H / 2, r.right * r.W / 2, Vector3.up * r.H / 2, r.fwd, wall, new Vector2(r.W, r.H));

            var fgo = new GameObject("Fill"); fgo.transform.SetParent(root.transform, true);
            fgo.transform.SetPositionAndRotation(r.fillPos + r.offset, r.fillRot);
            r.testFill = fgo.AddComponent<Light>();
            r.testFill.type = LightType.Rectangle; r.testFill.areaSize = r.area; r.testFill.color = r.fillCol;
            r.testFill.bounceIntensity = r.fillBounce; r.testFill.lightmapBakeType = LightmapBakeType.Baked;
            foreach (var l in r.lamps)
            {
                var go = new GameObject("Lamp Light"); go.transform.SetParent(root.transform, true);
                Vector3 lp = l.pos; lp.y = Mathf.Min(lp.y, r.ceilY - 0.05f);
                go.transform.SetPositionAndRotation(lp + r.offset, l.rot);
                var nl = go.AddComponent<Light>();
                nl.type = l.type; nl.color = l.col; nl.intensity = l.intensity; nl.range = l.range; nl.spotAngle = l.spot; nl.innerSpotAngle = l.inner;
                nl.useColorTemperature = l.useTemp; nl.colorTemperature = l.temp; nl.bounceIntensity = l.bounce; nl.lightmapBakeType = LightmapBakeType.Baked; nl.shadows = LightShadows.Soft;
                r.testLamps.Add(nl);
            }
            var probe = r.probe = new GameObject("Reflection Probe").AddComponent<ReflectionProbe>();
            probe.transform.SetParent(root.transform, true);
            probe.transform.position = c + Vector3.up * (r.H / 2);
            probe.mode = ReflectionProbeMode.Custom; probe.size = new Vector3(r.W + r.D, r.H, r.W + r.D) * 0.75f; probe.boxProjection = false;
            probe.clearFlags = ReflectionProbeClearFlags.SolidColor; probe.backgroundColor = Color.black; probe.resolution = 128;
        }

        static Material TiledMat(Material src, Vector2 srcSize, float w, float d, Dictionary<string, Material> cache)
        {
            if (!src.HasProperty("_BaseMap") || srcSize.x <= 0f) return src;
            Vector2 s0 = src.GetTextureScale("_BaseMap");
            Vector2 size = new Vector2(Mathf.Max(srcSize.x, 0.1f), Mathf.Max(srcSize.y, 0.1f));
            Vector2 s = new Vector2(s0.x * w / size.x, s0.y * d / size.y);
            string key = $"{src.name}_{s.x:0.0}_{s.y:0.0}";
            if (cache.TryGetValue(key, out var m)) return m;
            m = new Material(src); m.SetTextureScale("_BaseMap", s);
            AssetDatabase.CreateAsset(m, $"{Folder}/{Safe(key)}_{cache.Count}.mat");
            cache[key] = m;
            return m;
        }

        static void Quad(GameObject parent, int room, string name, Vector3 c, Vector3 a, Vector3 b, Vector3 n, Material mat, Vector2 tiles)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = new[] { c - a - b, c + a - b, c + a + b, c - a + b };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(tiles.x, 0), new Vector2(tiles.x, tiles.y), new Vector2(0, tiles.y) };
            mesh.uv2 = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            bool facesN = Vector3.Dot(Vector3.Cross(a, b), n) > 0;
            mesh.triangles = facesN ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 };
            { var v = mesh.vertices; var t = mesh.triangles; if (Vector3.Dot(Vector3.Cross(v[t[1]] - v[t[0]], v[t[2]] - v[t[0]]), n) <= 0) throw new System.Exception("quad winding wrong: " + name); }
            mesh.normals = Enumerable.Repeat(n.normalized, 4).ToArray();
            mesh.RecalculateTangents(); mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, $"{Folder}/r{room}_{name}.asset");
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat; r.receiveGI = ReceiveGI.Lightmaps; r.shadowCastingMode = ShadowCastingMode.TwoSided;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);
        }

        static void SetAmbient(bool on)
        {
            if (on) (RenderSettings.ambientMode, RenderSettings.ambientLight, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.ambientIntensity, RenderSettings.skybox) = ambient;
            else
            {
                RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = Color.black; RenderSettings.ambientIntensity = 0f;
                RenderSettings.ambientSkyColor = Color.black; RenderSettings.ambientEquatorColor = Color.black; RenderSettings.ambientGroundColor = Color.black;
                RenderSettings.skybox = null;
            }
        }

        // ---------------------------------------------------------------- pictures

        static Color[] Render(Room r)
        {
            var go = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>(); cam.fieldOfView = 70f; cam.nearClipPlane = 0.05f; cam.allowHDR = true;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
            cam.transform.SetPositionAndRotation(r.camPos + r.offset, r.camRot);
            var rt = new RenderTexture(PicW, PicH, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            cam.targetTexture = rt; cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(PicW, PicH, TextureFormat.RGBAFloat, false, true);
            tex.ReadPixels(new Rect(0, 0, PicW, PicH), 0, 0); tex.Apply();
            var px = tex.GetPixels();
            RenderTexture.active = prev; cam.targetTexture = null;
            Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
            return px;
        }

        // median display brightness (sRGB, each pixel clipped at 0.9 so lamp hotspots can't dominate) of lamps + b x fill
        static float Mean(Room r, float b) => Stats(r, b).median;

        // median, and mean without the brightest 3% of pixels
        static (float median, float trimmed) Stats(Room r, float b)
        {
            var A = r.lampsImg; var B = r.fillImg;
            var v = new float[A.Length];
            for (int i = 0; i < A.Length; i++)
            {
                Color c = A[i] + B[i] * b;
                v[i] = Mathf.Min(new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b)).gamma.grayscale, 0.9f);
            }
            System.Array.Sort(v);
            int keep = (int)(v.Length * 0.97f);
            double s = 0; for (int i = 0; i < keep; i++) s += v[i];
            return (v[v.Length / 2], (float)(s / keep));
        }

        static void Save(Room r, float b, string file)
        {
            Directory.CreateDirectory(Captures);
            var tex = new Texture2D(PicW, PicH, TextureFormat.RGB24, false);
            var px = new Color[r.lampsImg.Length];
            for (int i = 0; i < px.Length; i++) { Color c = r.lampsImg[i] + r.fillImg[i] * b; px[i] = new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b)).gamma; }
            tex.SetPixels(px); tex.Apply();
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        // ---------------------------------------------------------------- helpers

        static Renderer RendererOf(Collider c)
        {
            var r = c.GetComponent<Renderer>();
            if (r) return r;
            r = c.GetComponentInParent<Renderer>();
            return r ? r : null;
        }

        // nearest hit (triggers ignored) that has a renderer and passes the test
        static bool Hit(Vector3 o, Vector3 d, float dist, out RaycastHit best, System.Func<RaycastHit, bool> ok)
        {
            best = default;
            foreach (var h in Physics.RaycastAll(o, d, dist, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                if (RendererOf(h.collider) && ok(h)) { best = h; return true; }
            return false;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.normalized; }
        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        static string Safe(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());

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
    }
}
