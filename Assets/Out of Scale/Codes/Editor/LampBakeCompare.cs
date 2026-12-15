using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace OutOfScale
{
    // Bakes the fixed lamps of OutOfScale Final and proves the difference.
    //   Before   pictures and render times of Final and Final NoLight from the same fixed viewpoints. Changes nothing.
    //   Switch   every Mixed light and the desk moonbeam become Baked, except the protected lamps. Checks nothing else changed, then saves.
    //   After    the same pictures and times for Final. Changes nothing.
    // Output goes to Backups/LampBake (git-ignored).
    public static class LampBakeCompare
    {
        const string Final = "Assets/Out of Scale/OutOfScale Final.unity";
        const string NoLight = "Assets/Out of Scale/OutOfScale Final NoLight.unity";
        const string Out = "Backups/LampBake";
        const string ViewsPath = Out + "/views.txt";
        const string Menu = "Tools/Out of Scale/Lighting/Lamp Bake Compare/";
        const float ProtectRadius = 1.5f;

        // The lamps the user asked to leave alone (top-level objects)
        static readonly string[] ProtectedNames = { "Lmap (2)", "Lmap (3)", "Lmap (4)", "Lmap (5)", "WallLightHang", "WallLightHang (1)" };

        static List<Light> Lights(Scene s) => s.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToList();
        static List<GameObject> ProtectedLamps(Scene s) => s.GetRootGameObjects().Where(g => ProtectedNames.Contains(g.name)).ToList();

        static bool IsProtected(Light l, List<GameObject> lamps) =>
            lamps.Any(g => l.transform.IsChildOf(g.transform) || Vector3.Distance(l.transform.position, g.transform.position) < ProtectRadius);

        // Everything about a light, as serialized
        static string Dump(Light l, bool withMode)
        {
            string json = EditorJsonUtility.ToJson(l);
            if (!withMode) json = System.Text.RegularExpressions.Regex.Replace(json, "\"m_Lightmapping\":\\d+", "");
            return json + l.transform.localToWorldMatrix.ToString("R") + l.gameObject.activeInHierarchy;
        }

        static bool Ready(out string why)
        {
            why = EditorApplication.isPlayingOrWillChangePlaymode ? "leave Play mode first" : Lightmapping.isRunning ? "a bake is running" :
                Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty) ? "the open scene has unsaved edits" : null;
            return why == null;
        }

        // Work is spread over editor frames, one render each: many renders inside one frame hung the graphics card.
        static IEnumerator run;

        static void Start(IEnumerator steps)
        {
            if (run != null) return;
            run = steps;
            EditorApplication.update += Step;
        }

        static void Step()
        {
            bool more = false;
            try { more = run.MoveNext(); }
            catch (System.Exception e) { Debug.LogException(e); File.WriteAllText(Out + "/error.txt", e.ToString()); }
            if (more) { EditorApplication.QueuePlayerLoopUpdate(); return; }
            EditorApplication.update -= Step;
            run = null;
        }

        [MenuItem(Menu + "Before")]
        static void Before()
        {
            if (!Ready(out string why)) { Write("before", "STOPPED: " + why + "\nDONE"); return; }
            Start(BeforeSteps());
        }

        static IEnumerator BeforeSteps()
        {
            var sb = new StringBuilder();
            var s = SceneManager.GetActiveScene();
            if (s.path != Final) s = EditorSceneManager.OpenScene(Final, OpenSceneMode.Single);
            Describe(s, sb);
            MakeViews(s);
            Write("before", sb.ToString());
            var lights = Lights(s);
            var lamps = ProtectedLamps(s);
            foreach (var x in Measure("Final, as it is now", "before", sb)) yield return x;
            foreach (var x in Measure("Final, Mixed lamps off", "before", sb, lights.Where(l => l.lightmapBakeType == LightmapBakeType.Mixed && !IsProtected(l, lamps)))) yield return x;
            foreach (var x in Measure("Final, Mixed lamps + moon + town glow off", "before", sb, lights.Where(l => l.lightmapBakeType != LightmapBakeType.Baked && !IsProtected(l, lamps)))) yield return x;
            EditorSceneManager.OpenScene(NoLight, OpenSceneMode.Single);
            for (int n = 0; n < 20; n++) yield return null;
            foreach (var x in Shoot("nolight")) yield return x;
            foreach (var x in Measure("NoLight", "before", sb)) yield return x;
            EditorSceneManager.OpenScene(Final, OpenSceneMode.Single);
            sb.AppendLine("DONE");
            Write("before", sb.ToString());
        }

        [MenuItem(Menu + "Switch")]
        static void Switch()
        {
            if (!Ready(out string why)) { Write("switch", "STOPPED: " + why); return; }
            var sb = new StringBuilder();
            var s = SceneManager.GetActiveScene();
            if (s.path != Final) s = EditorSceneManager.OpenScene(Final, OpenSceneMode.Single);
            var lamps = ProtectedLamps(s);
            if (lamps.Count != ProtectedNames.Length) { Write("switch", $"STOPPED: found {lamps.Count} of {ProtectedNames.Length} protected lamps"); return; }
            var lights = Lights(s);
            var rest = lights.ToDictionary(l => l, l => Dump(l, false));
            var full = lights.Where(l => IsProtected(l, lamps)).ToDictionary(l => l, l => Dump(l, true));
            int changed = 0;
            // the desk moonbeam doesn't move and its visible ray reads the light from a script, so it can be baked too.
            // The moon (its rays need the live main light) and lights on drifting sky props stay live.
            foreach (var l in lights.Where(l => (l.lightmapBakeType == LightmapBakeType.Mixed || l.name == "Moonbeam (Half Circle desk)") && !IsProtected(l, lamps)))
            {
                l.lightmapBakeType = LightmapBakeType.Baked;
                EditorUtility.SetDirty(l);
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                changed++;
            }
            int altered = rest.Count(kv => Dump(kv.Key, false) != kv.Value);
            int touched = full.Count(kv => Dump(kv.Key, true) != kv.Value);
            sb.AppendLine($"switched to Baked: {changed}; lights with anything else changed: {altered}; protected lights changed: {touched} of {full.Count}");
            if (altered == 0 && touched == 0)
            {
                EditorSceneManager.MarkSceneDirty(s);
                sb.AppendLine("saved: " + EditorSceneManager.SaveScene(s));
            }
            else sb.AppendLine("NOT saved: something other than the mode changed");
            Describe(s, sb);
            Write("switch", sb.ToString());
        }

        [MenuItem(Menu + "After")]
        static void After()
        {
            // only reads, so unsaved edits are fine as long as Final is already the one scene open
            string why = null;
            bool finalOpen = SceneManager.sceneCount == 1 && SceneManager.GetActiveScene().path == Final && !Lightmapping.isRunning && !EditorApplication.isPlayingOrWillChangePlaymode;
            if (!finalOpen && !Ready(out why)) { Write("after", "STOPPED: " + why + "\nDONE"); return; }
            Start(AfterSteps());
        }

        static IEnumerator AfterSteps()
        {
            var sb = new StringBuilder();
            var s = SceneManager.GetActiveScene();
            sb.AppendLine($"unsaved edits: {s.isDirty}");
            if (s.path != Final) s = EditorSceneManager.OpenScene(Final, OpenSceneMode.Single);
            Describe(s, sb);
            foreach (var x in Shoot("after")) yield return x;
            // timings drift between runs, so Final and NoLight take turns in one run
            if (s.isDirty) sb.AppendLine("NoLight not timed: Final has unsaved edits");
            else
                for (int round = 1; round <= 2; round++)
                {
                    foreach (var x in Measure($"Final round {round}", "after", sb)) yield return x;
                    EditorSceneManager.OpenScene(NoLight, OpenSceneMode.Single);
                    for (int n = 0; n < 20; n++) yield return null;
                    foreach (var x in Measure($"NoLight round {round}", "after", sb)) yield return x;
                    EditorSceneManager.OpenScene(Final, OpenSceneMode.Single);
                    for (int n = 0; n < 20; n++) yield return null;
                }
            sb.AppendLine("DONE");
            Write("after", sb.ToString());
        }

        // What the Scene view camera is looking at: renderers on screen and the lights that reach them. Changes nothing.
        [MenuItem(Menu + "Inspect Scene View")]
        static void InspectView()
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) { Write("view", "no Scene view"); return; }
            var sb = new StringBuilder();
            // the view's own camera is not placed until it repaints after a script reload, so use the stored view
            Camera cam = MakeCamera(out RenderTexture rt);
            cam.fieldOfView = sv.cameraSettings.fieldOfView;
            cam.transform.SetPositionAndRotation(sv.pivot - sv.rotation * Vector3.forward * sv.cameraDistance, sv.rotation);
            for (int n = 0; n < 3; n++) cam.Render();
            RenderTexture.active = rt;
            var shot = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            shot.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            File.WriteAllBytes($"{Out}/view.jpg", shot.EncodeToJPG(90));
            Object.DestroyImmediate(shot);
            var s = SceneManager.GetActiveScene();
            sb.AppendLine($"{s.name} dirty={s.isDirty}; camera {cam.transform.position:F2} euler {cam.transform.eulerAngles:F1} fov {cam.fieldOfView:F0}; selected: {string.Join(", ", Selection.gameObjects.Select(g => LampLights.PathOfPublic(g.transform)))}");
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            Vector3 eye = cam.transform.position;
            var seen = s.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Renderer>(true))
                .Where(r => GeometryUtility.TestPlanesAABB(planes, r.bounds) && r.bounds.SqrDistance(eye) < 100f).OrderBy(r => r.bounds.SqrDistance(eye)).Take(70);
            foreach (var r in seen)
            {
                Vector3 v = cam.WorldToViewportPoint(r.bounds.center);
                var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                sb.AppendLine($"  {LampLights.PathOfPublic(r.transform)} | screen {v.x:F2},{v.y:F2} d={v.z:F1} size {r.bounds.size:F2} at {r.bounds.center:F2} | on={r.enabled && r.gameObject.activeInHierarchy} GI={(flags & StaticEditorFlags.ContributeGI) != 0} lm={r.lightmapIndex} scale={r.lightmapScaleOffset.x:F3} shadow={r.shadowCastingMode} mats={string.Join("+", r.sharedMaterials.Select(m => m ? m.name : "none"))} scripts={string.Join("+", r.GetComponentsInParent<MonoBehaviour>(true).Where(c => c).Select(c => c.GetType().Name).Distinct())}");
            }
            // everything near the point under the middle of the view, also hidden or inside walls
            Vector3 hit = Physics.Raycast(eye, cam.transform.forward, out RaycastHit rh, 30f, ~0, QueryTriggerInteraction.Ignore) ? rh.point : eye + cam.transform.forward * 5f;
            sb.AppendLine($"AROUND THE MIDDLE {hit:F2} (hit {(rh.collider ? LampLights.PathOfPublic(rh.collider.transform) : "nothing")}):");
            foreach (var r in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)).Where(r => r.bounds.SqrDistance(hit) < 1.5f * 1.5f).OrderBy(r => r.bounds.SqrDistance(hit)))
                sb.AppendLine($"  * {LampLights.PathOfPublic(r.transform)} size {r.bounds.size:F2} at {r.bounds.center:F2} on={r.enabled}/{r.gameObject.activeInHierarchy} GI={(GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0} lm={r.lightmapIndex} rect={r.lightmapScaleOffset.ToString("F4")} shadow={r.shadowCastingMode} mats={string.Join("+", r.sharedMaterials.Select(m => m ? m.name : "none"))} scripts={string.Join("+", r.GetComponentsInParent<MonoBehaviour>(true).Where(c => c).Select(c => c.GetType().Name).Distinct())}");
            sb.AppendLine("lights within reach:");
            Vector3 focus = eye + cam.transform.forward * 3f;
            foreach (var l in Lights(s).Where(l => l.type != LightType.Directional && Vector3.Distance(l.transform.position, focus) < Mathf.Min(l.range, 15f) + 2f).OrderBy(l => Vector3.Distance(l.transform.position, focus)).Take(25))
            {
                Vector3 v = cam.WorldToViewportPoint(l.transform.position);
                sb.AppendLine($"  {LampLights.PathOfPublic(l.transform)} {l.type} {l.lightmapBakeType} at {l.transform.position:F2} dir {l.transform.forward:F2} I={l.intensity:F0} R={l.range:F1} angle={l.spotAngle:F0} shadows={l.shadows} screen {v.x:F2},{v.y:F2} d={v.z:F1}");
            }
            Clean(cam, rt);
            Write("view", sb.ToString());
        }

        // Puzzle sockets are hollow one-sided boxes against walls: in the bake they spoil the wall pixels around them.
        // Takes them out of the bake (they are lit by light probes instead) and saves. Nothing else changes.
        [MenuItem(Menu + "Sockets Out Of Bake")]
        static void SocketsOutOfBake()
        {
            if (!Ready(out string why)) { Write("sockets", "STOPPED: " + why + "\nDONE"); return; }
            var s = SceneManager.GetActiveScene();
            if (s.path != Final) { Write("sockets", "STOPPED: open OutOfScale Final first\nDONE"); return; }
            var sb = new StringBuilder();
            int changed = 0;
            foreach (var r in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true))
                .Where(r => r.GetComponent<ShapeSocket>() || r.GetComponent<TagShapeSocket>() || r.sharedMaterials.Any(m => m && m.name == "ShapeSocket")))
            {
                var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                bool gi = (flags & StaticEditorFlags.ContributeGI) != 0;
                sb.AppendLine($"  {LampLights.PathOfPublic(r.transform)} at {r.bounds.center:F2} in bake before: {gi}");
                if (!gi) continue;
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags & ~StaticEditorFlags.ContributeGI);
                EditorUtility.SetDirty(r.gameObject);
                changed++;
            }
            if (changed > 0) { EditorSceneManager.MarkSceneDirty(s); sb.AppendLine("saved: " + EditorSceneManager.SaveScene(s)); }
            sb.Insert(0, $"taken out of the bake: {changed}\n");

            // the yellow spot beside the grandfather clock (view 6)
            var v = Views()[6];
            Camera cam = MakeCamera(out RenderTexture rt);
            cam.transform.SetPositionAndRotation(v.pos, Quaternion.Euler(5f, v.yaw, 0f));
            Ray ray = cam.ViewportPointToRay(new Vector3(0.352f, 0.705f, 0));
            Clean(cam, rt);
            if (Physics.Raycast(ray, out RaycastHit h, 40f, ~0, QueryTriggerInteraction.Ignore))
            {
                sb.AppendLine($"yellow spot: {LampLights.PathOfPublic(h.collider.transform)} {h.point:F2} normal {h.normal:F2}; lights and lamp parts within 1.2 m:");
                foreach (var l in Lights(s).Where(l => Vector3.Distance(l.transform.position, h.point) < 1.2f))
                    sb.AppendLine($"  light {LampLights.PathOfPublic(l.transform)} {l.lightmapBakeType} at {l.transform.position:F2} dir {l.transform.forward:F2} side {Vector3.Dot(l.transform.position - h.point, h.normal):F2} I={l.intensity:F0}");
                foreach (var r in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>()).Where(r => r.bounds.SqrDistance(h.point) < 0.16f))
                    sb.AppendLine($"  mesh {LampLights.PathOfPublic(r.transform)} size {r.bounds.size:F2} at {r.bounds.center:F2} side {Vector3.Dot(r.bounds.center - h.point, h.normal):F2} GI={(GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0} mats={string.Join("+", r.sharedMaterials.Select(m => m ? m.name + "/" + m.globalIlluminationFlags : "none"))}");
            }
            sb.AppendLine("DONE");
            Write("sockets", sb.ToString());
        }

        static void Describe(Scene s, StringBuilder sb)
        {
            var lights = Lights(s);
            var lamps = ProtectedLamps(s);
            sb.AppendLine($"{s.name}: {lights.Count} lights: " + string.Join(", ", lights.GroupBy(l => l.lightmapBakeType).Select(g => $"{g.Key} {g.Count()}")));
            sb.AppendLine($"lightmaps {LightmapSettings.lightmaps.Length}, settings {AssetDatabase.GetAssetPath(Lightmapping.lightingSettings)}");
            sb.AppendLine("protected:");
            foreach (var g in lamps)
                sb.AppendLine($"  {g.name} at {g.transform.position:F2}: " + string.Join("; ", lights.Where(l => IsProtected(l, new List<GameObject> { g }))
                    .Select(l => $"{LampLights.PathOfPublic(l.transform)} {l.lightmapBakeType} I={l.intensity} R={l.range}")));
            sb.AppendLine("live lights that are not protected:");
            foreach (var g in lights.Where(l => l.lightmapBakeType != LightmapBakeType.Baked && !IsProtected(l, lamps)).GroupBy(l => $"{l.lightmapBakeType} {l.name} {l.type}"))
                sb.AppendLine($"  {g.Key}: {g.Count()}");
            sb.AppendLine("lights on moving or puzzle objects that are not protected:");
            foreach (var kv in LightModes.Interactive(s).Where(kv => !IsProtected(kv.Key, lamps)))
                sb.AppendLine($"  {LampLights.PathOfPublic(kv.Key.transform)} {kv.Key.lightmapBakeType}: {kv.Value}");
        }

        // ---------------------------------------------------------------- viewpoints, pictures, timing

        static void MakeViews(Scene s)
        {
            if (File.Exists(ViewsPath)) return;
            Physics.SyncTransforms();
            var spots = Lights(s).Where(l => l.type == LightType.Rectangle).Select(l => l.transform.position).ToList();
            var picked = new List<Vector3>();
            while (picked.Count < 14 && spots.Count > 0)
            {
                Vector3 next = picked.Count == 0 ? spots[0] : spots.OrderByDescending(p => picked.Min(q => (q - p).sqrMagnitude)).First();
                spots.Remove(next);
                picked.Add(next);
            }
            var lines = new List<string>();
            foreach (Vector3 p in picked)
            {
                Vector3 eye = Physics.Raycast(p, Vector3.down, out RaycastHit floor, 15f, ~0, QueryTriggerInteraction.Ignore) ? floor.point + Vector3.up * 1.7f : p;
                float best = 0, far = -1;
                for (int a = 0; a < 360; a += 30)
                {
                    float d = Physics.Raycast(eye, Quaternion.Euler(0, a, 0) * Vector3.forward, out RaycastHit h, 40f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 40f;
                    if (d > far) { far = d; best = a; }
                }
                lines.Add(string.Join(",", new[] { eye.x, eye.y, eye.z, best }.Select(f => f.ToString("R", CultureInfo.InvariantCulture))));
            }
            Directory.CreateDirectory(Out);
            File.WriteAllLines(ViewsPath, lines);
        }

        static List<(Vector3 pos, float yaw)> Views() => File.ReadAllLines(ViewsPath).Select(l => l.Split(',').Select(f => float.Parse(f, CultureInfo.InvariantCulture)).ToArray())
            .Select(f => (new Vector3(f[0], f[1], f[2]), f[3])).ToList();

        static Camera MakeCamera(out RenderTexture rt)
        {
            var go = new GameObject("Lamp Bake Compare Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.fieldOfView = 70f;
            cam.enabled = false;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            return cam;
        }

        static void Clean(Camera cam, RenderTexture rt)
        {
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(cam.gameObject);
            Object.DestroyImmediate(rt);
        }

        static IEnumerable<object> Shoot(string folder)
        {
            Directory.CreateDirectory($"{Out}/{folder}");
            Camera cam = MakeCamera(out RenderTexture rt);
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            var views = Views();
            for (int i = 0; i < views.Count; i++)
            {
                cam.transform.SetPositionAndRotation(views[i].pos, Quaternion.Euler(5f, views[i].yaw, 0f));
                for (int n = 0; n < 4; n++) { cam.Render(); yield return null; }
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                RenderTexture.active = null;
                File.WriteAllBytes($"{Out}/{folder}/view_{i:00}.jpg", tex.EncodeToJPG(88));
                yield return null;
            }
            Object.DestroyImmediate(tex);
            Clean(cam, rt);
        }

        // Median time to fully render one 1080p frame (processor + graphics card) at each viewpoint, one per editor frame.
        // A one-pixel read back makes the processor wait until the graphics card has finished, before and after.
        static IEnumerable<object> Measure(string label, string report, StringBuilder sb, IEnumerable<Light> off = null)
        {
            var disabled = off?.Where(l => l.enabled).ToList() ?? new List<Light>();
            foreach (var l in disabled) l.enabled = false;
            Camera cam = MakeCamera(out RenderTexture rt);
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            void Sync() { RenderTexture.active = rt; pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); RenderTexture.active = null; }
            var times = new List<double>();
            foreach (var v in Views())
            {
                cam.transform.SetPositionAndRotation(v.pos, Quaternion.Euler(5f, v.yaw, 0f));
                var runs = new List<double>();
                for (int n = 0; n < 13; n++)
                {
                    Sync();
                    var w = Stopwatch.StartNew();
                    cam.Render();
                    Sync();
                    if (n >= 4) runs.Add(w.Elapsed.TotalMilliseconds);
                    yield return null;
                }
                times.Add(runs.OrderBy(t => t).ElementAt(runs.Count / 2));
            }
            foreach (var l in disabled) l.enabled = true;
            Object.DestroyImmediate(pixel);
            Clean(cam, rt);
            sb.AppendLine($"{label}: average {times.Average():0.00} ms, worst {times.Max():0.00} ms | " + string.Join(" ", times.Select(t => t.ToString("0.0"))));
            Write(report, sb.ToString());
        }

        static void Write(string name, string text)
        {
            Directory.CreateDirectory(Out);
            File.WriteAllText($"{Out}/{name}.txt", text);
            Debug.Log($"[LampBakeCompare] {name}\n{text}");
        }
    }
}
