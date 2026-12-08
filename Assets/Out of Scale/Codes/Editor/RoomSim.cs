using System.Collections.Generic;
using System.Globalization;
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
    // Exports data for the browser lighting simulator (Docs/Lighting Simulator).
    // Copies a few real rooms (walls, floor, ceiling, props, lamp fixtures, lamp lights, the room's fill light) into a
    // scratch scene, bakes them twice (1: lamps + ambient + emission; 2: only the fill at brightness 1) and renders
    // each room from a corner both times. Baked light is linear, so the simulator can mix
    // picture = lamps x L + fill x brightness x colour for any setting without another bake.
    // The level is saved first if it has unsaved changes, and reopened at the end. Its lightmaps are not touched.
    //
    // Temp/ClaudeCommands/roomsim.txt (optional):
    //   rooms=<part of fill name>|...     default: R48 (green), WallLight R69 (metal), and the brick room with most lamps
    // Output: Docs/Lighting Simulator/data/<i>_lamps.png, <i>_fill.png (log encoded), rooms.json
    // Progress: Temp/ClaudeCommands/RoomSim.progress ("done" last). Report: RoomSim.report
    public static class RoomSim
    {
        const string Cfg = "Temp/ClaudeCommands/roomsim.txt";
        const string ReportPath = "Temp/ClaudeCommands/RoomSim.report";
        const string ProgressPath = "Temp/ClaudeCommands/RoomSim.progress";
        const string Parent = "Assets/Out of Scale/Lighting";
        const string Folder = Parent + "/_RoomSim";
        const string OutDir = "Docs/Lighting Simulator/data";
        const int PicW = 960, PicH = 540;
        const string ActiveKey = "RoomSim.active", LevelKey = "RoomSim.level";

        class Room
        {
            public string fillName, kind; public float ff, intensity; public Color fillCol;
            public Vector3 centre, right, fwd, fillPos; public Quaternion fillRot; public float W, D, H, floorY, ceilY;
            public Vector3 offset; public Vector3[] camPos = new Vector3[2]; public Quaternion[] camRot = new Quaternion[2];
            public Light fill; public List<Light> lamps = new List<Light>(); public List<MeshRenderer> rends = new List<MeshRenderer>();
            public ReflectionProbe probe; public Color[][] lampsImg = new Color[2][], fillImg = new Color[2][]; public int lampCount, propCount;
        }

        static StringBuilder sb;
        static List<Room> rooms;
        static string levelPath;
        static int phase;
        static (AmbientMode, Color, Color, Color, Color, float, Material) ambient;
        static Dictionary<Material, Material> noEmission;
        static readonly Dictionary<Material, Material> matCopies = new Dictionary<Material, Material>();

        [MenuItem("Tools/Out of Scale/Lighting/Room Sim/Export")]
        static void Run()
        {
            rooms = null; levelPath = null; sb = new StringBuilder();
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ProgressPath, $"started {System.DateTime.Now:HH:mm:ss}\n");
            if (Lightmapping.isRunning || SessionState.GetBool(ActiveKey, false))
            { sb.AppendLine("A bake or a sim export is already running; nothing done."); Write(); return; }
            try { Begin(); }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); Finish(); }
        }

        static void Progress(string s) => File.AppendAllText(ProgressPath, $"{s} ({System.DateTime.Now:HH:mm:ss})\n");
        static void Write() { File.WriteAllText(ReportPath, sb.ToString()); Progress("done"); }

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
                Directory.CreateDirectory("Temp/ClaudeCommands");
                File.WriteAllText(ReportPath, "Scripts reloaded during the export, so it was aborted. The level was reopened.\n");
                File.AppendAllText(ProgressPath, "aborted: scripts reloaded\ndone\n");
            };
        }

        static void Begin()
        {
            string[] wanted = null;
            if (File.Exists(Cfg))
                foreach (var line in File.ReadAllLines(Cfg))
                    if (line.StartsWith("rooms=")) wanted = line.Substring(6).Split('|').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();

            Scene level = SceneManager.GetActiveScene();
            levelPath = level.path;
            if (SceneManager.sceneCount > 1) { sb.AppendLine("more than one scene open; nothing done."); Write(); return; }
            if (level.isDirty) { EditorSceneManager.SaveScene(level); sb.AppendLine($"{level.name} had unsaved changes: saved first."); }

            var lights = level.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(false)).Where(l => l.enabled).ToList();
            var fills = lights.Where(l => l.type == LightType.Rectangle).ToList();
            var lampLights = lights.Where(l => (l.type == LightType.Point || l.type == LightType.Spot) && l.lightmapBakeType != LightmapBakeType.Realtime).ToList();
            var allRends = level.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(false)).Where(r => r.enabled).ToList();

            var measured = fills.Select(f => Measure(f)).Where(r => r != null).ToList();
            rooms = new List<Room>();
            if (wanted != null) foreach (var w in wanted) { var r = measured.FirstOrDefault(m => m.fillName.Contains(w)); if (r != null) rooms.Add(r); else sb.AppendLine($"room '{w}' not found"); }
            else
            {
                var g = measured.FirstOrDefault(m => m.fillName.Contains("Room at Chandelier R48"));
                var m2 = measured.FirstOrDefault(m => m.fillName.Contains("Room at WallLight R69"));
                foreach (var r in new[] { g, m2 }) if (r != null) rooms.Add(r);
                var brick = measured.Where(m => m.kind == "brick").OrderByDescending(m => lampLights.Count(l => Inside(m, l.transform.position, 0.3f))).FirstOrDefault();
                if (brick != null) rooms.Add(brick);
            }
            if (rooms.Count == 0) { sb.AppendLine("no rooms"); Write(); return; }

            // collect what is in each room while the level is open
            foreach (var r in rooms)
            {
                r.rends = allRends.Where(x => Keep(x) && Overlaps(r, x.bounds) && x.bounds.size.magnitude < 45f).ToList();
                r.lamps = lampLights.Where(l => Inside(r, l.transform.position, 0.3f)).ToList();
                sb.AppendLine("   materials: " + string.Join(", ", r.rends.SelectMany(x => x.sharedMaterials).Where(m => m).GroupBy(m => m.name).OrderByDescending(g => g.Count()).Take(12).Select(g => $"{g.Key} {g.Count()}")));
                var near = allRends.Where(x => x.sharedMaterials.Any(m => m && m.name.Contains("MetalWall")) && (x.bounds.center - r.centre).magnitude < 12f).Take(4);
                foreach (var x in near) sb.AppendLine($"   metal near: {Path(x.transform)} keep {Keep(x)} overlap {Overlaps(r, x.bounds)} centre {x.bounds.center} size {x.bounds.size}");
                sb.AppendLine($"{r.kind} | {r.fillName} | {r.W:0.#} x {r.D:0.#} x {r.H:0.#} m | {r.rends.Count} objects | {r.lamps.Count} lamp lights | fill intensity {r.intensity:0.##} (brightness {r.intensity * r.ff:0.#})");
            }

            ambient = (RenderSettings.ambientMode, RenderSettings.ambientLight, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.ambientIntensity, RenderSettings.skybox);
            Lightmapping.TryGetLightingSettings(out var srcSettings);

            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder(Parent, "_RoomSim");
            SessionState.SetBool(ActiveKey, true); SessionState.SetString(LevelKey, levelPath);

            // build the copies in a new scene while the level is still loaded, then close the level
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            var meshCopies = new Dictionary<Mesh, Mesh>(); matCopies.Clear();
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                r.offset = new Vector3(i * 250f, -1000f, 0f) - r.centre;
                Build(r, i, meshCopies);
            }
            EditorSceneManager.CloseScene(level, true);
            SetAmbient(true);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = null;

            var settings = srcSettings ? Object.Instantiate(srcSettings) : new LightingSettings();
            settings.lightmapResolution = 20; settings.lightmapMaxSize = 1024; settings.directSampleCount = 64; settings.indirectSampleCount = 256;
            settings.environmentSampleCount = 64; settings.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU; settings.realtimeGI = false; settings.bakedGI = true; settings.autoGenerate = false;
            AssetDatabase.CreateAsset(settings, Folder + "/RoomSim.lighting");
            Lightmapping.lightingSettings = settings;
            EditorSceneManager.SaveScene(scene, Folder + "/RoomSim.unity");

            foreach (var r in rooms) { r.fill.enabled = false; foreach (var l in r.lamps) l.enabled = true; }
            phase = 1;
            StartBake();
        }

        // the renderer's bounds reach at least 2 cm into the room box (in the room's own axes)
        static bool Overlaps(Room r, Bounds b)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector3 c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, b.center.y, (i & 2) == 0 ? b.min.z : b.max.z) - r.centre;
                float x = Vector3.Dot(c, r.right), z = Vector3.Dot(c, r.fwd);
                minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minZ = Mathf.Min(minZ, z); maxZ = Mathf.Max(maxZ, z);
            }
            const float t = -0.3f; // walls stand just outside the fill panel
            return maxX > -r.W / 2 + t && minX < r.W / 2 - t && maxZ > -r.D / 2 + t && minZ < r.D / 2 - t
                && b.max.y > r.floorY - 0.3f && b.min.y < r.ceilY + 0.3f;
        }

        static bool Keep(MeshRenderer r)
        {
            string n = Path(r.transform);
            if (n.Contains("Blocker") || n.Contains("Checkpoint") || n.Contains("guideline") || n.Contains("Moonlight Volume")) return false;
            if (r.sharedMaterials.Any(m => m && m.shader && (m.shader.name.Contains("Moonlight") || m.shader.name.StartsWith("Hidden") || m.name.Contains("NoObject") || m.name.Contains("Checkpoint")))) return false;
            var mf = r.GetComponent<MeshFilter>();
            return mf && mf.sharedMesh;
        }

        static bool Inside(Room r, Vector3 p, float margin)
        {
            Vector3 q = p - r.centre;
            return Mathf.Abs(Vector3.Dot(q, r.right)) <= r.W / 2 + margin && Mathf.Abs(Vector3.Dot(q, r.fwd)) <= r.D / 2 + margin
                && p.y >= r.floorY - 0.6f && p.y <= r.ceilY + 0.6f;
        }

        static void Build(Room r, int i, Dictionary<Mesh, Mesh> meshCopies)
        {
            var root = new GameObject($"Room {i} {r.fillName}");
            foreach (var src in r.rends)
            {
                var t = src.transform;
                var go = new GameObject(src.name);
                go.transform.SetParent(root.transform, false);
                go.transform.SetPositionAndRotation(t.position + r.offset, t.rotation);
                go.transform.localScale = t.lossyScale;
                var mesh = src.GetComponent<MeshFilter>().sharedMesh;
                if (!EditorUtility.IsPersistent(mesh))
                {
                    if (!meshCopies.TryGetValue(mesh, out var copy))
                    {
                        copy = Object.Instantiate(mesh);
                        AssetDatabase.CreateAsset(copy, $"{Folder}/mesh{meshCopies.Count}.asset");
                        meshCopies[mesh] = copy;
                    }
                    mesh = copy;
                }
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var mats = src.sharedMaterials;
                for (int k = 0; k < mats.Length; k++)
                    if (mats[k] && !EditorUtility.IsPersistent(mats[k]))
                    {
                        if (!matCopies.TryGetValue(mats[k], out var mc)) { mc = new Material(mats[k]); AssetDatabase.CreateAsset(mc, $"{Folder}/mat{matCopies.Count}.mat"); matCopies[mats[k]] = mc; }
                        mats[k] = mc;
                    }
                mr.sharedMaterials = mats;
                mr.shadowCastingMode = src.shadowCastingMode; mr.receiveGI = src.receiveGI; mr.scaleInLightmap = src.scaleInLightmap;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(src.gameObject));
                r.propCount++;
            }
            var lamps = new List<Light>();
            foreach (var l in r.lamps)
            {
                var go = new GameObject("Lamp Light"); go.transform.SetParent(root.transform, false);
                go.transform.SetPositionAndRotation(l.transform.position + r.offset, l.transform.rotation);
                var nl = go.AddComponent<Light>();
                EditorUtility.CopySerialized(l, nl);
                nl.lightmapBakeType = LightmapBakeType.Baked; nl.enabled = true;
                lamps.Add(nl);
            }
            r.lampCount = lamps.Count; r.lamps = lamps;

            var fgo = new GameObject("Fill"); fgo.transform.SetParent(root.transform, false);
            fgo.transform.SetPositionAndRotation(r.fillPos + r.offset, r.fillRot);
            r.fill = fgo.AddComponent<Light>();
            r.fill.type = LightType.Rectangle; r.fill.areaSize = new Vector2(r.W - 0.06f, r.D - 0.06f);
            r.fill.color = Color.white; r.fill.intensity = 1f / r.ff; r.fill.lightmapBakeType = LightmapBakeType.Baked;

            // light probes for the non-static props
            var pg = new GameObject("Light Probes").AddComponent<LightProbeGroup>();
            pg.transform.SetParent(root.transform, false);
            var pts = new List<Vector3>();
            for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) for (int c = 0; c < 3; c++)
                        pts.Add(r.centre + r.offset + r.right * ((a / 3f - 0.5f) * (r.W - 0.6f)) + r.fwd * ((b / 3f - 0.5f) * (r.D - 0.6f)) + Vector3.up * (0.3f + c / 2f * (r.H - 0.6f)));
            pg.probePositions = pts.ToArray();

            var probe = r.probe = new GameObject("Reflection Probe").AddComponent<ReflectionProbe>();
            probe.transform.SetParent(root.transform, false);
            probe.transform.position = r.centre + r.offset + Vector3.up * (r.H / 2);
            probe.mode = ReflectionProbeMode.Custom; probe.size = new Vector3(r.W + r.D, r.H + 1f, r.W + r.D); probe.boxProjection = false;
            probe.clearFlags = ReflectionProbeClearFlags.SolidColor; probe.backgroundColor = Color.black; probe.resolution = 256;

            // camera: a corner at eye height, looking at the far corner
            for (int v = 0; v < 2; v++)
            {
                float sgn = v == 0 ? -1f : 1f;
                Vector3 from = r.centre + (r.right * (r.W / 2 - 0.7f) + r.fwd * (r.D / 2 - 0.7f)) * sgn + Vector3.up * Mathf.Min(1.7f, r.H - 0.4f);
                Vector3 to = r.centre - (r.right * (r.W / 2) + r.fwd * (r.D / 2)) * sgn + Vector3.up * Mathf.Min(1.9f, r.H * 0.4f);
                r.camPos[v] = from; r.camRot[v] = Quaternion.LookRotation(to - from);
            }
        }

        static void StartBake()
        {
            Progress(phase == 1 ? "bake 1 of 2: lamps + ambient" : "bake 2 of 2: fills only");
            Lightmapping.bakeCompleted -= Baked;
            Lightmapping.bakeCompleted += Baked;
            if (!Lightmapping.BakeAsync()) { Lightmapping.bakeCompleted -= Baked; sb.AppendLine("bake did not start"); Finish(); }
        }

        static void Baked() { Lightmapping.bakeCompleted -= Baked; EditorApplication.delayCall += AfterBake; }

        static void AfterBake()
        {
            try
            {
                if (SceneManager.GetActiveScene().path != Folder + "/RoomSim.unity") throw new System.Exception("scene changed during the bake");
                if (LightmapSettings.lightmaps.Length == 0) throw new System.Exception("bake produced no lightmaps (cancelled or failed)");
                BakeProbes();
                if (phase == 1)
                {
                    foreach (var r in rooms) for (int v = 0; v < 2; v++) r.lampsImg[v] = Render(r, v);
                    foreach (var r in rooms) { r.fill.enabled = true; foreach (var l in r.lamps) l.enabled = false; }
                    SetAmbient(false);
                    SetEmission(false);
                    EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
                    phase = 2;
                    EditorApplication.delayCall += StartBake;
                    return;
                }
                foreach (var r in rooms) for (int v = 0; v < 2; v++) r.fillImg[v] = Render(r, v);
                Export();
                Finish();
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); Finish(); }
        }

        // phase 2: emissive materials swapped for copies without emission (it is already in the lamps picture)
        static void SetEmission(bool on)
        {
            noEmission = new Dictionary<Material, Material>();
            foreach (var mr in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                var mats = mr.sharedMaterials; bool changed = false;
                for (int k = 0; k < mats.Length; k++)
                {
                    var m = mats[k];
                    if (!m || !(m.IsKeywordEnabled("_EMISSION") || (m.HasProperty("_EmissionColor") && m.GetColor("_EmissionColor").maxColorComponent > 0.001f))) continue;
                    if (!noEmission.TryGetValue(m, out var c))
                    {
                        c = new Material(m); c.DisableKeyword("_EMISSION");
                        if (c.HasProperty("_EmissionColor")) c.SetColor("_EmissionColor", Color.black);
                        c.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                        AssetDatabase.CreateAsset(c, $"{Folder}/noem{noEmission.Count}.mat");
                        noEmission[m] = c;
                    }
                    mats[k] = c; changed = true;
                }
                if (changed) mr.sharedMaterials = mats;
            }
            sb.AppendLine($"emissive materials muted for the fill bake: {noEmission.Count}");
        }

        static void BakeProbes()
        {
            for (int i = 0; i < rooms.Count; i++)
            {
                string path = $"{Folder}/probe{i}_p{phase}.exr";
                if (!Lightmapping.BakeReflectionProbe(rooms[i].probe, path)) throw new System.Exception("reflection probe bake failed");
                rooms[i].probe.customBakedTexture = AssetDatabase.LoadAssetAtPath<Texture>(path);
            }
        }

        static Color[] Render(Room r, int v)
        {
            var go = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>(); cam.fieldOfView = 62f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 200f; cam.allowHDR = true;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
            cam.transform.SetPositionAndRotation(r.camPos[v] + r.offset, r.camRot[v]);
            var rt = new RenderTexture(PicW, PicH, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { antiAliasing = 4 };
            cam.targetTexture = rt; cam.Render();
            var resolved = new RenderTexture(PicW, PicH, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            Graphics.Blit(rt, resolved);
            var prev = RenderTexture.active; RenderTexture.active = resolved;
            var tex = new Texture2D(PicW, PicH, TextureFormat.RGBAFloat, false, true);
            tex.ReadPixels(new Rect(0, 0, PicW, PicH), 0, 0); tex.Apply();
            var px = tex.GetPixels();
            RenderTexture.active = prev; cam.targetTexture = null;
            Object.DestroyImmediate(rt); Object.DestroyImmediate(resolved); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
            return px;
        }

        // log-encoded 8-bit PNG per image: code = 255 * log2(1 + v/eps) / log2(1 + max/eps), eps = max / 4096
        static void Export()
        {
            Directory.CreateDirectory(OutDir);
            var js = new StringBuilder("{\n  \"rooms\": [\n");
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                var views = new List<string>();
                for (int v = 0; v < 2; v++)
                {
                    float lm = Save(r.lampsImg[v], $"{OutDir}/{i}_{v}_lamps.png"), fm = Save(r.fillImg[v], $"{OutDir}/{i}_{v}_fill.png");
                    views.Add($"{{\"lampsImg\": \"data/{i}_{v}_lamps.png\", \"lampsMax\": {N(lm)}, \"fillImg\": \"data/{i}_{v}_fill.png\", \"fillMax\": {N(fm)}}}");
                }
                js.Append($"    {{\"name\": \"{r.fillName.Replace("\"", "'")}\", \"kind\": \"{r.kind}\", \"ff\": {N(r.ff)}, \"intensity\": {N(r.intensity)}, " +
                          $"\"color\": [{N(r.fillCol.r)}, {N(r.fillCol.g)}, {N(r.fillCol.b)}], \"size\": [{N(r.W)}, {N(r.D)}, {N(r.H)}], \"lamps\": {r.lampCount}, \"objects\": {r.propCount}, " +
                          $"\"views\": [{string.Join(", ", views)}], \"w\": {PicW}, \"h\": {PicH}}}{(i < rooms.Count - 1 ? "," : "")}\n");
            }
            js.Append("  ]\n}\n");
            File.WriteAllText($"{OutDir}/rooms.json", js.ToString());
            sb.AppendLine($"exported {rooms.Count} rooms to {OutDir}");
        }

        static float Save(Color[] px, string file)
        {
            var lum = px.Select(c => Mathf.Max(c.r, Mathf.Max(c.g, c.b))).OrderBy(v => v).ToArray();
            float max = Mathf.Max(lum[(int)(lum.Length * 0.9995f)] * 2f, 1e-4f);
            float eps = max / 4096f, denom = Mathf.Log(1 + max / eps, 2);
            var tex = new Texture2D(PicW, PicH, TextureFormat.RGB24, false, true);
            var o = new Color32[px.Length];
            byte E(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(255f * Mathf.Log(1 + Mathf.Max(v, 0) / eps, 2) / denom), 0, 255);
            for (int k = 0; k < px.Length; k++) o[k] = new Color32(E(px[k].r), E(px[k].g), E(px[k].b), 255);
            // Unity rows go bottom-up; flip for the browser
            var f = new Color32[o.Length];
            for (int y = 0; y < PicH; y++) System.Array.Copy(o, y * PicW, f, (PicH - 1 - y) * PicW, PicW);
            tex.SetPixels32(f); tex.Apply();
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return max;
        }

        static string N(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

        static void Finish()
        {
            try
            {
                if (!string.IsNullOrEmpty(levelPath) && SceneManager.GetActiveScene().path != levelPath)
                    EditorSceneManager.OpenScene(levelPath, OpenSceneMode.Single);
                if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
            }
            catch (System.Exception e) { sb.AppendLine("finish failed: " + e); }
            SessionState.EraseBool(ActiveKey); SessionState.EraseString(LevelKey);
            Write();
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

        // ---------------------------------------------------------------- measuring (as Fill Calibrate)

        static Room Measure(Light f)
        {
            Vector3 p = f.transform.position;
            if (!Hit(p + Vector3.down * 0.1f, Vector3.down, 15f, out RaycastHit fh, h => h.normal.y > 0.9f)) return null;
            float floorY = fh.point.y;
            bool hasCeil = Hit(new Vector3(p.x, floorY + 1f, p.z), Vector3.up, 15f, out RaycastHit ch, h => h.normal.y < -0.9f && h.point.y >= p.y - 0.3f);
            float ceilY = hasCeil ? ch.point.y : p.y + 0.05f;
            int green = 0, metal = 0, brick = 0;
            for (int a = 0; a < 16; a++)
            {
                Vector3 d = Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward;
                if (!Hit(new Vector3(p.x, floorY + 1.5f, p.z), d, 25f, out RaycastHit h, x => Mathf.Abs(x.normal.y) < 0.3f)) continue;
                var m = RendererOf(h.collider)?.sharedMaterial; if (!m) continue;
                if (m.name.Contains("WallShade")) green++; else if (m.name.Contains("MetalWall")) metal++; else if (m.name.Contains("Brick")) brick++;
            }
            int best = Mathf.Max(green, Mathf.Max(metal, brick));
            var r = new Room
            {
                fillName = f.name, kind = best == 0 ? "other" : best == green ? "green" : best == metal ? "metal" : "brick",
                intensity = f.intensity, fillCol = f.color, fillPos = p, fillRot = f.transform.rotation,
                right = Flat(f.transform.right), fwd = Flat(f.transform.up), centre = new Vector3(p.x, floorY, p.z),
                W = f.areaSize.x + 0.06f, D = f.areaSize.y + 0.06f, H = Mathf.Max(ceilY - floorY, 2f), floorY = floorY, ceilY = ceilY,
            };
            r.ff = SumFF(f.areaSize.x, f.areaSize.y, Mathf.Max(p.y - (floorY + 1f), 0.5f));
            return r;
        }

        static bool Hit(Vector3 o, Vector3 d, float dist, out RaycastHit best, System.Func<RaycastHit, bool> ok)
        {
            best = default;
            foreach (var h in Physics.RaycastAll(o, d, dist, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                if (RendererOf(h.collider) && ok(h)) { best = h; return true; }
            return false;
        }

        static Renderer RendererOf(Collider c)
        {
            var r = c.GetComponent<Renderer>();
            if (r) return r;
            r = c.GetComponentInParent<Renderer>();
            return r ? r : null;
        }

        static string Path(Transform t) => t.parent ? Path(t.parent) + "/" + t.name : t.name;

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.normalized; }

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
