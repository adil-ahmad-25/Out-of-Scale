using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Sky props (airship, balloons, floating island) seen through the level's windows.
    // Report: every model in 3D Assets/Sky Assets with its parts, materials (shader, colour, texture, emission) and size.
    // Output: Temp/ClaudeCommands/SkyProps.report
    public static class SkyProps
    {
        const string Folder = "Assets/Out of Scale/3D Assets/Sky Assets";

        [MenuItem("Tools/Out of Scale/Sky Props/Report")]
        static void Report()
        {
            var sb = new StringBuilder();
            try
            {
                foreach (var path in Directory.GetFiles(Folder, "*.fbx").Select(p => p.Replace('\\', '/')))
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    var rends = go.GetComponentsInChildren<Renderer>(true);
                    var b = new Bounds(); bool first = true;
                    foreach (var r in rends) { var mf = r.GetComponent<MeshFilter>(); var m = mf ? mf.sharedMesh : (r as SkinnedMeshRenderer)?.sharedMesh; if (!m) continue; var wb = TransformBounds(r.transform, m.bounds); if (first) { b = wb; first = false; } else b.Encapsulate(wb); }
                    sb.AppendLine($"== {path} | root scale {go.transform.localScale} | bounds size {b.size} centre {b.center} | animator {go.GetComponentInChildren<Animator>() != null}");
                    foreach (var r in rends)
                    {
                        var mf = r.GetComponent<MeshFilter>(); var m = mf ? mf.sharedMesh : (r as SkinnedMeshRenderer)?.sharedMesh;
                        sb.AppendLine($"   {r.transform.name} [{r.GetType().Name}] mesh {(m ? m.name + " v" + m.vertexCount + " sub" + m.subMeshCount : "-")} size {(m ? Vector3.Scale(m.bounds.size, r.transform.lossyScale) : Vector3.zero)} at {r.transform.position}");
                        foreach (var mat in r.sharedMaterials)
                        {
                            if (!mat) { sb.AppendLine("      mat null"); continue; }
                            string Col(string p) => mat.HasProperty(p) ? mat.GetColor(p).ToString() : "-";
                            string Tex(string p) => mat.HasProperty(p) && mat.GetTexture(p) ? mat.GetTexture(p).name : "-";
                            sb.AppendLine($"      mat {mat.name} | {mat.shader.name} | base {Col("_BaseColor")} tex {Tex("_BaseMap")} | emis {Col("_EmissionColor")} tex {Tex("_EmissionMap")} kw {mat.IsKeywordEnabled("_EMISSION")} | {AssetDatabase.GetAssetPath(mat)}");
                        }
                    }
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/SkyProps.report", sb.ToString());
        }

        // Build Prefabs: one prefab per model in Prefabs/Sky Props, scaled to real size, with
        //  - "Light" parts -> Sky_Window (warm emissive, glows with bloom), "Darkness" parts -> Sky_Silhouette (dark, lightable)
        //  - realtime point lights, no shadows, not static (never baked), range limited to the prop so they light only it
        //  - renderers: no shadows, no light/reflection probes (they sit outside the level's probe volume)
        // Settings per model: target height/length in metres, light colour. Writes SkyProps.build.report
        const string PrefabFolder = "Assets/Out of Scale/Prefabs/Sky Props";
        const string MatFolder = "Assets/Out of Scale/Prefabs/Sky Props/Materials";

        static readonly (string fbx, string prefab, float size, bool detailed)[] Models =
        {
            ("AirShip", "Sky_AirShip", 45f, true),                       // 45 m long, full materials
            ("AirShip_Lowpoly", "Sky_AirShip_Silhouette", 45f, false),
            ("balloon_Lowpoly", "Sky_Balloon", 18f, false),               // 18 m tall
            ("balloon_Windblade_Lowpoly", "Sky_Balloon_Windblade", 18f, false),
            ("Floating_Island", "Sky_FloatingIsland", 70f, false),        // 70 m tall
        };

        public static float LightScale = 1f; // multiplies all prop light intensities

        [MenuItem("Tools/Out of Scale/Sky Props/Build Prefabs")]
        static void Build()
        {
            var sb = new StringBuilder();
            try
            {
                Directory.CreateDirectory(MatFolder);
                var window = MakeMat("Sky_Window", new Color(1f, 0.72f, 0.38f), new Color(1f, 0.62f, 0.25f) * 14f, 0.3f);
                var silhouette = MakeMat("Sky_Silhouette", new Color(0.16f, 0.15f, 0.17f), Color.black, 0.25f);
                foreach (var (fbx, name, size, detailed) in Models)
                {
                    var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{fbx}.fbx");
                    var root = new GameObject(name);
                    var model = (GameObject)PrefabUtility.InstantiatePrefab(src);
                    model.transform.SetParent(root.transform, false);
                    // scale: longest side (airship) or height (balloon, island) to the target size
                    var b0 = WorldBounds(model);
                    float raw = name.Contains("AirShip") ? Mathf.Max(b0.size.x, b0.size.z) : b0.size.y;
                    float k = size / raw;
                    model.transform.localScale = Vector3.one * k;
                    var b = WorldBounds(model);
                    model.transform.localPosition = -new Vector3(b.center.x, b.min.y, b.center.z); // root at bottom centre
                    b = WorldBounds(model);
                    foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                    {
                        var mats = r.sharedMaterials;
                        for (int i = 0; i < mats.Length; i++)
                        {
                            if (!mats[i]) continue;
                            if (mats[i].name == "Light") mats[i] = window;
                            else if (mats[i].name == "Darkness") mats[i] = silhouette;
                        }
                        r.sharedMaterials = mats;
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        r.receiveShadows = false;
                        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                        r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                        GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
                    }
                    // lights: warm glow at the window cluster, plus hull lights for the detailed airship
                    var lightsRoot = new GameObject("Lights"); lightsRoot.transform.SetParent(root.transform, false);
                    var wins = model.GetComponentsInChildren<Renderer>(true).Where(r => r.sharedMaterials.Contains(window)).ToList();
                    float ext = b.extents.magnitude;
                    if (wins.Count > 0)
                    {
                        var wb = wins[0].bounds; foreach (var w in wins) wb.Encapsulate(w.bounds);
                        AddLight(lightsRoot, "Window Glow", wb.center + (wb.center - b.center).normalized * ext * 0.15f, new Color(1f, 0.66f, 0.32f), ext * 1.1f, ext * 0.5f);
                    }
                    if (name.Contains("Balloon"))
                        AddLight(lightsRoot, "Burner Glow", new Vector3(0, b.size.y * 0.3f, 0), new Color(1f, 0.5f, 0.2f), b.size.y * 0.6f, b.size.y * 0.35f);
                    if (!name.Contains("AirShip"))
                    {
                        // three soft moonlit fill lights around the prop so its outline reads from any side
                        float rad = Mathf.Max(b.size.x, b.size.z) * 0.5f + ext * 0.6f;
                        for (int i = 0; i < 3; i++)
                        {
                            float a = i * 120f * Mathf.Deg2Rad;
                            AddLight(lightsRoot, $"Moon Fill {i + 1}", b.center + new Vector3(Mathf.Cos(a), 0.35f, Mathf.Sin(a)) * rad, new Color(0.72f, 0.8f, 1f), rad * 2.2f, rad * 0.55f);
                        }
                    }
                    if (detailed || name.Contains("AirShip"))
                    {
                        float side = Mathf.Max(b.size.x, b.size.z) * 0.45f;
                        bool alongZ = b.size.z > b.size.x;
                        Vector3 across = alongZ ? Vector3.right : Vector3.forward;
                        AddLight(lightsRoot, "Hull Light L", b.center + across * side + Vector3.up * b.size.y * 0.3f, new Color(1f, 0.8f, 0.6f), side * 2.2f, side * 0.9f);
                        AddLight(lightsRoot, "Hull Light R", b.center - across * side + Vector3.up * b.size.y * 0.3f, new Color(0.75f, 0.82f, 1f), side * 2.2f, side * 0.6f);
                    }
                    // life: spinning propellers, flickering burner, blinking navigation lights
                    int spins = 0;
                    foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true).Where(m => m.name.ToLowerInvariant().Contains("blade") && m.sharedMesh))
                    {
                        var mb = mf.sharedMesh.bounds;
                        if (mb.center.magnitude > mb.size.magnitude * 0.25f) continue; // pivot not at the hub: spinning would wobble
                        mf.gameObject.AddComponent<SkySpin>().speed = 200f + 60f * (spins % 3); spins++;
                    }
                    if (name.Contains("Balloon"))
                        foreach (var w in wins)
                        {
                            var sbk = w.gameObject.AddComponent<SkyBlink>();
                            sbk.colour = new Color(1f, 0.55f, 0.2f); sbk.intensity = 14f; sbk.flicker = true; sbk.phase = Random.Range(0f, 10f);
                        }
                    if (name.Contains("AirShip"))
                    {
                        var env = model.GetComponentsInChildren<Renderer>(true).OrderByDescending(r => r.bounds.size.sqrMagnitude).First().bounds;
                        var nav = MakeMat("Sky_NavLight", Color.black, new Color(0.01f, 0.01f, 0.01f), 0.5f);
                        void Nav(string n, Vector3 p, Color c, float period, float phase)
                        {
                            var s = GameObject.CreatePrimitive(PrimitiveType.Sphere); s.name = n;
                            Object.DestroyImmediate(s.GetComponent<Collider>());
                            s.transform.SetParent(lightsRoot.transform, false); s.transform.localPosition = p; s.transform.localScale = Vector3.one * 0.9f;
                            var r = s.GetComponent<MeshRenderer>(); r.sharedMaterial = nav;
                            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                            var bl = s.AddComponent<SkyBlink>(); bl.colour = c; bl.intensity = 30f; bl.period = period; bl.onFraction = 0.25f; bl.phase = phase;
                        }
                        Nav("Nav Port (red)", env.center + Vector3.left * env.extents.x, new Color(1f, 0.08f, 0.05f), 1.6f, 0f);
                        Nav("Nav Starboard (green)", env.center + Vector3.right * env.extents.x, new Color(0.1f, 1f, 0.2f), 1.6f, 0f);
                        Nav("Nav Tail (white)", env.center + Vector3.back * env.extents.z, new Color(1f, 0.95f, 0.85f), 2.4f, 0.8f);
                    }
                    int nLights = lightsRoot.transform.GetComponentsInChildren<Light>().Length;
                    string path = $"{PrefabFolder}/{name}.prefab";
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    Object.DestroyImmediate(root);
                    sb.AppendLine($"{path}: scale {k:0.#}, size {b.size}, windows {wins.Count}, lights {nLights}, spinning parts {spins}");
                }
                AssetDatabase.SaveAssets();
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/SkyProps.build.report", sb.ToString());
        }

        // intensity from distance: the level's lamps use ~25 at ~2 m, so ~6 x d^2 gives a similar look at distance d
        static void AddLight(GameObject parent, string name, Vector3 localPos, Color c, float range, float dist)
        {
            var go = new GameObject(name); go.transform.SetParent(parent.transform, false); go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point; l.lightmapBakeType = LightmapBakeType.Realtime; l.shadows = LightShadows.None;
            l.color = c; l.range = range; l.intensity = 6f * dist * dist * LightScale;
            GameObjectUtility.SetStaticEditorFlags(go, 0);
        }

        static Material MakeMat(string name, Color baseCol, Color emission, float smooth)
        {
            string path = $"{MatFolder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", baseCol); m.SetFloat("_Smoothness", smooth); m.SetFloat("_Metallic", 0f);
            if (emission.maxColorComponent > 0) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", emission); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
            else { m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); }
            EditorUtility.SetDirty(m);
            return m;
        }

        static Bounds WorldBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        // Preview: puts each prefab 1.5 km above the level (not saved), renders it from 2.2x its size with the scene's sky and
        // post-processing, then removes it. Output: Temp/Captures/sky_<prefab>.png
        [MenuItem("Tools/Out of Scale/Sky Props/Preview")]
        static void Preview()
        {
            var sb = new StringBuilder();
            var cgo = new GameObject("skycam") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var cam = cgo.AddComponent<Camera>(); cam.fieldOfView = 40f; cam.farClipPlane = 5000f;
                cgo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>().renderPostProcessing = true;
                Directory.CreateDirectory("Temp/Captures");
                foreach (var (_, name, size, _) in Models)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabFolder}/{name}.prefab");
                    var inst = Object.Instantiate(pf); inst.hideFlags = HideFlags.DontSave;
                    inst.transform.position = new Vector3(0, 1500, 0);
                    var b = WorldBounds(inst);
                    float d = Mathf.Max(b.size.x, b.size.y, b.size.z) * 2.2f;
                    cgo.transform.position = b.center + new Vector3(0.6f, 0.15f, -1f).normalized * d;
                    cgo.transform.LookAt(b.center);
                    var rt = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
                    var res = new RenderTexture(960, 540, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
                    cam.targetTexture = rt; cam.Render(); Graphics.Blit(rt, res);
                    var prev = RenderTexture.active; RenderTexture.active = res; tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply(); RenderTexture.active = prev;
                    cam.targetTexture = null;
                    File.WriteAllBytes($"Temp/Captures/sky_{name}.png", tex.EncodeToPNG());
                    Object.DestroyImmediate(rt); Object.DestroyImmediate(res); Object.DestroyImmediate(tex); Object.DestroyImmediate(inst);
                    sb.AppendLine($"{name}: size {b.size}, camera {d:0} m away");
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Object.DestroyImmediate(cgo);
            File.WriteAllText("Temp/ClaudeCommands/SkyProps.preview.report", sb.ToString());
        }

        // Windows Report: every object whose name starts with "Window" that has renderers, with its centre, size and the
        // outward direction (of the 4 horizontal directions, the one where a ray from the window travels furthest without
        // hitting anything). Also level bounds, every camera's far clip, fog. Output: SkyProps.windows.report
        [MenuItem("Tools/Out of Scale/Sky Props/Windows Report")]
        static void WindowsReport()
        {
            var sb = new StringBuilder();
            try
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
                var statics = all.Select(t => t.GetComponent<MeshRenderer>()).Where(r => r && r.gameObject.isStatic).ToList();
                var lb = statics[0].bounds; foreach (var r in statics) lb.Encapsulate(r.bounds);
                sb.AppendLine($"level static bounds {lb.min} .. {lb.max}");
                foreach (var c in all.Select(t => t.GetComponent<Camera>()).Where(c => c)) sb.AppendLine($"camera {Path(c.transform)} far {c.farClipPlane} enabled {c.enabled}");
                sb.AppendLine($"fog {RenderSettings.fog} mode {RenderSettings.fogMode} density {RenderSettings.fogDensity} start {RenderSettings.fogStartDistance} end {RenderSettings.fogEndDistance}");
                var dirs = new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
                foreach (var t in all.Where(t => t.name.StartsWith("Window") && (!t.parent || !t.parent.name.StartsWith("Window"))))
                {
                    var rs = t.GetComponentsInChildren<Renderer>(true); if (rs.Length == 0) continue;
                    var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                    string best = ""; float bestD = -1;
                    foreach (var d in dirs)
                    {
                        var o = b.center + d * 0.3f;
                        float dist = Physics.RaycastAll(o, d, 500f, ~0, QueryTriggerInteraction.Ignore).Where(h => !h.collider.transform.IsChildOf(t)).Select(h => h.distance).DefaultIfEmpty(500f).Min();
                        float back = Physics.RaycastAll(b.center - d * 0.3f, -d, 500f, ~0, QueryTriggerInteraction.Ignore).Where(h => !h.collider.transform.IsChildOf(t)).Select(h => h.distance).DefaultIfEmpty(500f).Min();
                        if (dist >= 400f && back < 60f && dist > bestD) { bestD = dist; best = $"{d.x:0},{d.z:0} (room behind {back:0.0} m)"; }
                    }
                    sb.AppendLine($"{Path(t)} | centre {b.center} size {b.size} | outward {(best == "" ? "none" : best)} | active {t.gameObject.activeInHierarchy}");
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/SkyProps.windows.report", sb.ToString());
        }

        // Place: reads skyplace.txt lines "prefab|x,y,z|yaw" and puts prefab instances under the root "== SKY PROPS =="
        // (replaces any instance of the same prefab already there). One Undo step; saves the scene.
        [MenuItem("Tools/Out of Scale/Sky Props/Place")]
        static void Place()
        {
            var sb = new StringBuilder();
            try
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                Undo.IncrementCurrentGroup(); int grp = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Place Sky Props");
                var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "== SKY PROPS ==");
                if (!root) { root = new GameObject("== SKY PROPS =="); Undo.RegisterCreatedObjectUndo(root, "sky root"); }
                foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/skyplace.txt").Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")))
                {
                    var a = line.Split('|');
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabFolder}/{a[0]}.prefab");
                    foreach (Transform old in root.transform.Cast<Transform>().Where(c => c.name == a[0]).ToList()) Undo.DestroyObjectImmediate(old.gameObject);
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(pf, root.transform);
                    Undo.RegisterCreatedObjectUndo(inst, "sky prop");
                    var p = a[1].Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    inst.transform.SetPositionAndRotation(new Vector3(p[0], p[1], p[2]), Quaternion.Euler(0, float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture), 0));
                    sb.AppendLine($"{a[0]} at {inst.transform.position} yaw {a[2]}");
                }
                Undo.CollapseUndoOperations(grp);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                sb.AppendLine("scene saved");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/SkyProps.place.report", sb.ToString());
        }

        // Populate: replaces everything under "== SKY PROPS ==" with the props listed in skypopulate.txt:
        //   centre|x,z                                   loop centre for drifting props
        //   drift|prefab|scale|radius|speed|startAngle|height|bob|climb   (SkyDrift: slow loop around the level)
        //   float|prefab|scale|angle|radius|y|yaw                         (SkyBob: bobs and sways in place)
        // Angles: 0 = north (+z), 90 = east (+x). Each prop is left at its start pose so it shows while editing.
        // Also reports, per prop, the closest it gets to the level and to every other prop (clearance between bounds).
        // One Undo step; saves the scene. Output: SkyProps.populate.report
        [MenuItem("Tools/Out of Scale/Sky Props/Populate")]
        static void Populate()
        {
            var sb = new StringBuilder();
            try
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                float Fl(string s) => float.Parse(s, inv);
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                Undo.IncrementCurrentGroup(); int grp = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Populate Sky");
                var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "== SKY PROPS ==");
                if (!root) { root = new GameObject("== SKY PROPS =="); Undo.RegisterCreatedObjectUndo(root, "sky root"); }
                foreach (Transform c in root.transform.Cast<Transform>().ToList()) Undo.DestroyObjectImmediate(c.gameObject);
                Vector3 centre = Vector3.zero;
                // path samples per prop for the clearance check: (name, list of (time-free) world bounds along its path)
                var paths = new List<(string name, List<Bounds> boxes, bool moving)>();
                int n = 0;
                foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/skypopulate.txt").Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")))
                {
                    var a = line.Split('|');
                    if (a[0] == "centre") { var c = a[1].Split(','); centre = new Vector3(Fl(c[0]), 0, Fl(c[1])); continue; }
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabFolder}/{a[1]}.prefab");
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(pf, root.transform);
                    Undo.RegisterCreatedObjectUndo(inst, "sky prop");
                    inst.name = $"{a[1]} {++n:00}";
                    inst.transform.localScale = Vector3.one * Fl(a[2]);
                    var boxes = new List<Bounds>();
                    if (a[0] == "drift")
                    {
                        var d = inst.AddComponent<SkyDrift>();
                        d.centre = centre; d.radius = Fl(a[3]); d.speed = Fl(a[4]); d.startAngle = Fl(a[5]); d.height = Fl(a[6]); d.bobAmount = Fl(a[7]); d.climb = Fl(a[8]);
                        d.bobSpeed = 0.2f + 0.05f * (n % 3);
                        for (int s = 0; s <= 72; s++)
                        {
                            float ang = (d.startAngle + s * 5f) * Mathf.Deg2Rad;
                            Vector3 p = centre + new Vector3(Mathf.Sin(ang), 0, Mathf.Cos(ang)) * d.radius;
                            Vector3 tan = new Vector3(Mathf.Cos(ang), 0, -Mathf.Sin(ang)) * Mathf.Sign(d.speed);
                            inst.transform.SetPositionAndRotation(p + Vector3.up * d.height, Quaternion.LookRotation(tan));
                            var bb = WorldBounds(inst); bb.Expand(new Vector3(0, 2 * (d.bobAmount + Mathf.Abs(d.climb)), 0)); boxes.Add(bb);
                        }
                        float a0 = d.startAngle * Mathf.Deg2Rad;
                        inst.transform.SetPositionAndRotation(centre + new Vector3(Mathf.Sin(a0), 0, Mathf.Cos(a0)) * d.radius + Vector3.up * d.height,
                            Quaternion.LookRotation(new Vector3(Mathf.Cos(a0), 0, -Mathf.Sin(a0)) * Mathf.Sign(d.speed)));
                    }
                    else
                    {
                        float ang = Fl(a[3]) * Mathf.Deg2Rad;
                        inst.transform.SetPositionAndRotation(centre + new Vector3(Mathf.Sin(ang), 0, Mathf.Cos(ang)) * Fl(a[4]) + Vector3.up * Fl(a[5]), Quaternion.Euler(0, Fl(a[6]), 0));
                        var bob = inst.AddComponent<SkyBob>(); bob.phase = n * 1.7f;
                        var bb = WorldBounds(inst); bb.Expand(new Vector3(bb.size.x * 0.1f, 2 * bob.bobAmount, bb.size.z * 0.1f)); boxes.Add(bb);
                    }
                    paths.Add((inst.name, boxes, a[0] == "drift"));
                }
                // clearance: level static bounds vs every box, and every pair of props (moving pairs compared over all path samples: conservative)
                var statics = scene.GetRootGameObjects().Where(g => g != root).SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)).Where(r => r.gameObject.isStatic).ToList();
                var lb = statics[0].bounds; foreach (var r in statics) lb.Encapsulate(r.bounds);
                float Gap(Bounds x, Bounds y)
                {
                    Vector3 d = Vector3.Max(Vector3.zero, Vector3.Max(x.min - y.max, y.min - x.max));
                    return d.magnitude;
                }
                foreach (var p in paths)
                {
                    float toLevel = p.boxes.Min(b => Gap(b, lb));
                    var worst = paths.Where(o => o.name != p.name).Select(o => (o.name, gap: p.boxes.Min(b => o.boxes.Min(c => Gap(b, c))))).OrderBy(o => o.gap).FirstOrDefault();
                    sb.AppendLine($"{p.name}: closest to level {toLevel:0} m; closest prop {worst.name} {worst.gap:0.#} m {(worst.gap <= 0 && (p.moving && paths.First(o => o.name == worst.name).moving) ? "(paths cross)" : worst.gap <= 0 ? "OVERLAP" : "")}");
                }
                Undo.CollapseUndoOperations(grp);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                sb.AppendLine($"{n} props placed, scene saved");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/SkyProps.populate.report", sb.ToString());
        }

        // Window Views: reads skyviews.txt lines "label|x,y,z|lookx,looky,lookz" (camera inside a room, looking at a point
        // outside) and renders each like the player camera (fov 60, far 1000, post-processing, fog).
        // Output: Temp/Captures/skyview_<label>.png
        [MenuItem("Tools/Out of Scale/Sky Props/Window Views")]
        static void WindowViews()
        {
            var sb = new StringBuilder();
            var cgo = new GameObject("viewcam") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var cam = cgo.AddComponent<Camera>(); cam.fieldOfView = 60f; cam.farClipPlane = 1000f; cam.nearClipPlane = 0.05f;
                cgo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>().renderPostProcessing = true;
                foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/skyviews.txt").Select(l => l.Trim()).Where(l => l.Length > 0))
                {
                    var a = line.Split('|');
                    Vector3 P3(string s) { var v = s.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); return new Vector3(v[0], v[1], v[2]); }
                    cgo.transform.position = P3(a[1]); cgo.transform.LookAt(P3(a[2]));
                    bool fogWas = RenderSettings.fog; if (a[0].StartsWith("nofog")) RenderSettings.fog = false; // overview only, restored below
                    cam.farClipPlane = a[0].StartsWith("nofog") ? 3000f : 1000f;
                    var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
                    var res = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                    cam.targetTexture = rt; cam.Render(); Graphics.Blit(rt, res);
                    var prev = RenderTexture.active; RenderTexture.active = res; tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply(); RenderTexture.active = prev;
                    cam.targetTexture = null;
                    RenderSettings.fog = fogWas;
                    File.WriteAllBytes($"Temp/Captures/skyview_{a[0]}.png", tex.EncodeToPNG());
                    Object.DestroyImmediate(rt); Object.DestroyImmediate(res); Object.DestroyImmediate(tex);
                    sb.AppendLine($"{a[0]} ok");
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Object.DestroyImmediate(cgo);
            File.WriteAllText("Temp/ClaudeCommands/SkyProps.views.report", sb.ToString());
        }

        static string Path(Transform t) => t.parent ? Path(t.parent) + "/" + t.name : t.name;

        static Bounds TransformBounds(Transform t, Bounds lb)
        {
            var b = new Bounds(t.TransformPoint(lb.center), Vector3.zero);
            for (int i = 0; i < 8; i++) b.Encapsulate(t.TransformPoint(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
            return b;
        }
    }
}
