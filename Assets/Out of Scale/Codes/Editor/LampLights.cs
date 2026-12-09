using System.Collections.Generic;
using System.Globalization;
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
    // Puts the open level's point lights inside lamp models, so every light has a visible source.
    //   Report Lamps And Lights   lists every lamp model and light, with each light's nearest lamp. Changes nothing.
    //   Put Lights In Lamps       every lamp gets one light at its bulb. A loose light within MergeDistance of a lamp
    //                             moves into it (keeping its colour, brightness and range). A loose light further away
    //                             gets a Chandelier hung from the ceiling above it and moves into that. Lamp meshes stop
    //                             casting shadows so they don't block their own light. Point light shadows use the low
    //                             resolution tier and the renderer switches to Forward+, so every light can render and
    //                             keep its shadow. Saves the scene. Refuses to run on a scene with unsaved edits.
    //   Capture Lamp Views        renders fixed viewpoints to Temp/Captures/lamps_*.png for before/after comparison.
    public static class LampLights
    {
        const string ReportPath = "Temp/ClaudeCommands/LampLights.report";
        const string ViewsPath = "Temp/ClaudeCommands/LampLights.views";
        const string CaptureFolder = "Temp/Captures";
        const string ChandelierPath = "Assets/Out of Scale/3D Assets/Light/Chandelier.fbx";
        const string RendererPath = "Assets/Settings/URP/OutOfScale_URP_Renderer.asset";
        const string AddedRootName = "Added Lamps";
        const string LampLightName = "Lamp Light";

        const float MergeDistance = 3f;      // loose light this close to a lamp's bounds moves into that lamp
        const float CeilingSearch = 10f;     // how far up to look for a ceiling to hang a new chandelier from
        const float BulbDrop = 0.12f;        // light sits this far below the bulb's centre, clear of the glass

        // Lamp light for a lamp that had no loose light near it: a warm accent, no shadows
        static readonly Color LampColor = new Color(1f, 0.88f, 0.64f);
        const float AccentIntensity = 20f, AccentRange = 5f;

        // Lamp models: any prefab or model instance whose source asset lives here, plus Lmap.prefab
        static readonly string[] LampSources =
        {
            "Assets/Out of Scale/3D Assets/Light/",
            "Assets/Out of Scale/3D Assets/Lmap.prefab",
        };

        // Material names that mark the glowing / glass part of a lamp
        static readonly string[] BulbWords = { "glass", "light", "lit", "bulb", "emiss" };

        static bool IsLampSource(string assetPath) =>
            !string.IsNullOrEmpty(assetPath) && LampSources.Any(s => assetPath.StartsWith(s));

        static bool IsLampRoot(GameObject go) =>
            PrefabUtility.IsAnyPrefabInstanceRoot(go) && IsLampSource(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go));

        // Outermost lamp instances in the scene
        static List<GameObject> FindLamps(Scene scene)
        {
            var lamps = new List<GameObject>();
            foreach (Transform t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)))
            {
                if (!IsLampRoot(t.gameObject)) continue;
                bool nested = false;
                for (Transform p = t.parent; p != null && !nested; p = p.parent) nested = IsLampRoot(p.gameObject);
                if (!nested) lamps.Add(t.gameObject);
            }
            return lamps;
        }

        internal static List<GameObject> FindLampsPublic(Scene scene) => FindLamps(scene);
        internal static string PathOfPublic(Transform t) => PathOf(t);
        internal static Vector3 BulbPositionPublic(GameObject lamp) => BulbPosition(lamp);

        static GameObject LampOf(Transform t)
        {
            GameObject found = null;
            for (; t != null; t = t.parent) if (IsLampRoot(t.gameObject)) found = t.gameObject;
            return found;
        }

        static Bounds LampBounds(GameObject lamp)
        {
            var rs = lamp.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(lamp.transform.position, Vector3.zero);
            Bounds b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        // Centre of the lamp's glass/bulb sub-meshes in world space; the lamp's centre if it has none
        static Vector3 BulbPosition(GameObject lamp)
        {
            bool any = false;
            Bounds bulb = default;
            foreach (var mr in lamp.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = mr.GetComponent<MeshFilter>();
                Mesh mesh = mf ? mf.sharedMesh : null;
                if (mesh == null) continue;
                var mats = mr.sharedMaterials;
                for (int i = 0; i < mats.Length && i < mesh.subMeshCount; i++)
                {
                    string n = mats[i] ? mats[i].name.ToLowerInvariant() : "";
                    if (!BulbWords.Any(n.Contains)) continue;
                    Bounds local = mesh.GetSubMesh(i).bounds;
                    foreach (Vector3 c in Corners(local))
                    {
                        Vector3 w = mr.transform.TransformPoint(c);
                        if (!any) { bulb = new Bounds(w, Vector3.zero); any = true; }
                        else bulb.Encapsulate(w);
                    }
                }
            }
            Vector3 centre = any ? bulb.center : LampBounds(lamp).center;
            return centre + Vector3.down * BulbDrop;
        }

        static IEnumerable<Vector3> Corners(Bounds b)
        {
            for (int i = 0; i < 8; i++)
                yield return b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
        }

        static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static List<Light> AllLights(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToList();

        // ---------------------------------------------------------------- report

        [MenuItem("Tools/Out of Scale/Lighting/Report Lamps And Lights")]
        static void ReportMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            sb.AppendLine($"Scene: {scene.path}  dirty={scene.isDirty}");

            var lamps = FindLamps(scene);
            sb.AppendLine($"\nLAMPS: {lamps.Count}");
            foreach (var lamp in lamps)
            {
                sb.AppendLine($"- {PathOf(lamp.transform)}  src={Path.GetFileName(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(lamp))}  bulb={BulbPosition(lamp):F2}");
                foreach (var l in lamp.GetComponentsInChildren<Light>(true))
                    sb.AppendLine($"    light {l.name} pos={l.transform.position:F2} I={l.intensity:0.#} R={l.range:0.#} shadows={l.shadows}");
            }

            var lights = AllLights(scene);
            sb.AppendLine($"\nLIGHTS: {lights.Count}");
            foreach (var l in lights)
            {
                Vector3 p = l.transform.position;
                GameObject owner = LampOf(l.transform);
                string where = owner ? $"in lamp {owner.name}" : "loose";
                if (!owner && lamps.Count > 0)
                {
                    var best = lamps.OrderBy(x => LampBounds(x).SqrDistance(p)).First();
                    where += $", nearest {best.name} {Mathf.Sqrt(LampBounds(best).SqrDistance(p)):F2} m";
                }
                var data = l.GetComponent<UniversalAdditionalLightData>();
                sb.AppendLine($"- {PathOf(l.transform)} {l.type} pos={p:F2} I={l.intensity:0.#} R={l.range:0.#} shadows={l.shadows} tier={(data ? data.additionalLightsShadowResolutionTier : -9)} mode={l.lightmapBakeType} {where}");
            }

            var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            sb.AppendLine($"\nRenderer: {(rd ? rd.renderingMode.ToString() : "not found")}  Sun: {(RenderSettings.sun ? RenderSettings.sun.name : "none")}");
            Write(ReportPath, sb.ToString());
        }

        // ---------------------------------------------------------------- fix

        [MenuItem("Tools/Out of Scale/Lighting/Put Lights In Lamps")]
        static void FixMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty)
            {
                Write(ReportPath, $"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again.");
                return;
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Put Lights In Lamps");
            Physics.SyncTransforms();

            var lamps = FindLamps(scene);
            var loose = AllLights(scene).Where(l => l.type != LightType.Directional && LampOf(l.transform) == null).ToList();
            var lampLight = new Dictionary<GameObject, Light>();
            foreach (var lamp in lamps)
            {
                var own = lamp.GetComponentsInChildren<Light>(true);
                if (own.Length > 0) lampLight[lamp] = own[0];
            }
            sb.AppendLine($"Scene {scene.name}: {lamps.Count} lamps, {lampLight.Count} already lit, {loose.Count} loose lights");

            // 1. loose lights near a free lamp move into it (closest pairs first)
            var pairs = loose.SelectMany(l => lamps.Select(lamp => (l, lamp, d: Mathf.Sqrt(LampBounds(lamp).SqrDistance(l.transform.position)))))
                .Where(x => x.d <= MergeDistance).OrderBy(x => x.d).ToList();
            var placed = new HashSet<Light>();
            foreach (var (l, lamp, d) in pairs)
            {
                if (placed.Contains(l) || lampLight.ContainsKey(lamp)) continue;
                MoveInto(l, lamp);
                lampLight[lamp] = l;
                placed.Add(l);
                sb.AppendLine($"  merged {l.name} into {PathOf(lamp.transform)} (was {d:F1} m away)");
            }

            // 2. remaining loose lights get a chandelier hung from the ceiling above them
            var chandelier = AssetDatabase.LoadAssetAtPath<GameObject>(ChandelierPath);
            Transform addedRoot = null;
            int hung = 0, floating = 0;
            foreach (var l in loose.Where(l => !placed.Contains(l)))
            {
                if (addedRoot == null)
                {
                    var existing = SceneOrganizer.FindAnywhere(scene, AddedRootName);
                    if (existing == null)
                    {
                        existing = new GameObject(AddedRootName);
                        Undo.RegisterCreatedObjectUndo(existing, "Put Lights In Lamps");
                    }
                    addedRoot = existing.transform;
                }
                Vector3 p = l.transform.position;
                Vector3 mount;
                if (Physics.Raycast(p, Vector3.up, out RaycastHit hit, CeilingSearch, ~0, QueryTriggerInteraction.Ignore))
                {
                    mount = hit.point;
                    hung++;
                }
                else
                {
                    mount = p + Vector3.up * 0.3f;
                    floating++;
                    sb.AppendLine($"  no ceiling found above {l.name} at {p:F1}: its chandelier hangs in place");
                }
                var lamp = (GameObject)PrefabUtility.InstantiatePrefab(chandelier, scene);
                Undo.RegisterCreatedObjectUndo(lamp, "Put Lights In Lamps");
                lamp.name = $"Chandelier ({l.name})";
                lamp.transform.SetParent(addedRoot, false);
                lamp.transform.SetPositionAndRotation(mount, Quaternion.identity);
                MoveInto(l, lamp);
                lampLight[lamp] = l;
                placed.Add(l);
                lamps.Add(lamp);
                sb.AppendLine($"  hung chandelier for {l.name}: light {p.y:F1} -> {l.transform.position.y:F1} m");
            }
            sb.AppendLine($"Chandeliers added: {hung + floating} ({hung} on a ceiling, {floating} with no ceiling found)");

            // 3. lamps with no light get a small warm accent light
            int accents = 0;
            foreach (var lamp in lamps.Where(x => !lampLight.ContainsKey(x)))
            {
                var go = new GameObject(LampLightName);
                Undo.RegisterCreatedObjectUndo(go, "Put Lights In Lamps");
                var l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = LampColor;
                l.intensity = AccentIntensity;
                l.range = AccentRange;
                l.shadows = LightShadows.None;
                l.lightmapBakeType = LightmapBakeType.Realtime;
                MoveInto(l, lamp);
                lampLight[lamp] = l;
                accents++;
            }
            sb.AppendLine($"Accent lights added to unlit lamps: {accents}");

            // 4. lamp meshes stop casting shadows (they would block their own light), shadowed lights use the low tier
            int meshes = 0;
            foreach (var lamp in lamps)
                foreach (var r in lamp.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.shadowCastingMode == ShadowCastingMode.Off) continue;
                    Undo.RecordObject(r, "Put Lights In Lamps");
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                    meshes++;
                }
            sb.AppendLine($"Lamp meshes set to not cast shadows: {meshes}");

            int tiers = 0;
            foreach (var l in AllLights(scene).Where(l => l.type != LightType.Directional && l.shadows != LightShadows.None))
            {
                if (SetShadowTier(l, 0)) tiers++;
            }
            sb.AppendLine($"Shadowed point lights set to low shadow resolution: {tiers}");

            // 5. renderer to Forward+: no 8-lights-per-object limit
            var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (rd != null && rd.renderingMode != RenderingMode.ForwardPlus)
            {
                Undo.RecordObject(rd, "Put Lights In Lamps");
                rd.renderingMode = RenderingMode.ForwardPlus;
                EditorUtility.SetDirty(rd);
                AssetDatabase.SaveAssetIfDirty(rd);
                sb.AppendLine("Renderer: Forward -> Forward+");
            }

            // 6. brightest directional light becomes the Sun
            var sun = AllLights(scene).Where(l => l.type == LightType.Directional).OrderByDescending(l => l.intensity).FirstOrDefault();
            if (sun != null && RenderSettings.sun != sun)
            {
                RenderSettings.sun = sun;
                sb.AppendLine($"Sun: {sun.name}");
            }

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved");
            Write(ReportPath, sb.ToString());
        }

        // Lights in front of the Scene view camera, with their lamp's size and the ceiling above them:
        // collider ceiling (what the raycast hit) vs the lowest visible mesh above the light.
        [MenuItem("Tools/Out of Scale/Lighting/Report Lights In Scene View")]
        static void SceneViewReportMenu()
        {
            var sb = new StringBuilder();
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) { Write(ReportPath, "No Scene view open."); return; }
            var camGo = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
            Camera cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            cam.aspect = 1623f / 930f;
            cam.transform.rotation = sv.rotation;
            cam.transform.position = sv.pivot - sv.rotation * Vector3.forward * sv.cameraDistance;
            sb.AppendLine($"Scene view camera {cam.transform.position:F2} fwd {cam.transform.forward:F2} pivot {sv.pivot:F2}");
            Scene scene = SceneManager.GetActiveScene();
            var renderers = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Renderer>(false)).Where(r => r.enabled).ToList();
            foreach (var l in AllLights(scene))
            {
                Vector3 vp = cam.WorldToViewportPoint(l.transform.position);
                if (vp.z <= 0 || vp.z > 30 || vp.x < 0 || vp.x > 1 || vp.y < 0 || vp.y > 1) continue;
                Vector3 p = l.transform.position;
                GameObject lamp = LampOf(l.transform);
                string lampInfo = lamp ? $"{PathOf(lamp.transform)} lampBounds={LampBounds(lamp).center:F2}/{LampBounds(lamp).size:F2}" : "no lamp";
                string col = Physics.Raycast(p, Vector3.up, out RaycastHit h, 10f, ~0, QueryTriggerInteraction.Ignore) ? $"{h.point.y:F2} ({h.collider.name})" : "none";
                var above = renderers.Where(r => (!lamp || !r.transform.IsChildOf(lamp.transform)) && r.bounds.min.x <= p.x && r.bounds.max.x >= p.x && r.bounds.min.z <= p.z && r.bounds.max.z >= p.z && r.bounds.max.y > p.y && r.bounds.size.y < 1.5f)
                    .OrderBy(r => r.bounds.min.y).Take(3).Select(r => $"{r.name} y={r.bounds.min.y:F2}..{r.bounds.max.y:F2}");
                sb.AppendLine($"- {PathOf(l.transform)} screen=({vp.x:F2},{vp.y:F2}) dist={vp.z:F1} pos={p:F2}\n    {lampInfo}\n    colliderCeiling={col}\n    meshesAbove: {string.Join(" | ", above)}");
            }
            Object.DestroyImmediate(camGo);
            Write(ReportPath, sb.ToString());
        }

        // Deletes every light that isn't inside a lamp model (e.g. directional lights). Their GameObject goes too,
        // unless it holds other components or children, in which case only the Light component is removed.
        [MenuItem("Tools/Out of Scale/Lighting/Delete Lights Outside Lamps")]
        static void DeleteLooseMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty)
            {
                Write(ReportPath, $"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again.");
                return;
            }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Delete Lights Outside Lamps");
            foreach (var l in AllLights(scene).Where(l => LampOf(l.transform) == null && !SceneOrganizer.IsUnder(l.transform, "Sky World") && !SceneOrganizer.IsUnder(l.transform, MoonWindowLight.GroupName))) // moonlight stays
            {
                GameObject go = l.gameObject;
                string path = PathOf(go.transform);
                bool onlyLight = go.transform.childCount == 0 && go.GetComponents<Component>()
                    .All(c => c is Transform || c is Light || c is UniversalAdditionalLightData);
                if (RenderSettings.sun == l) RenderSettings.sun = null;
                if (onlyLight && !PrefabUtility.IsPartOfPrefabInstance(go))
                {
                    Undo.DestroyObjectImmediate(go);
                    sb.AppendLine($"deleted {path}");
                }
                else
                {
                    var data = go.GetComponent<UniversalAdditionalLightData>();
                    if (data) Undo.DestroyObjectImmediate(data);
                    Undo.DestroyObjectImmediate(l);
                    sb.AppendLine($"removed Light component from {path} (object kept: it has other components, children or is in a prefab)");
                }
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved");
            Write(ReportPath, sb.ToString());
        }

        static void MoveInto(Light l, GameObject lamp)
        {
            Undo.SetTransformParent(l.transform, lamp.transform, "Put Lights In Lamps");
            Undo.RecordObject(l.transform, "Put Lights In Lamps");
            l.transform.position = BulbPosition(lamp);
            l.transform.rotation = Quaternion.identity;
            l.transform.localScale = Vector3.one;
            if (!l.name.Contains(LampLightName) && l.name.StartsWith("Point Light"))
                l.name = $"{LampLightName} {l.name.Substring("Point Light".Length).Trim()}".Trim();
        }

        static bool SetShadowTier(Light l, int tier)
        {
            var data = l.GetComponent<UniversalAdditionalLightData>();
            if (data == null) data = Undo.AddComponent<UniversalAdditionalLightData>(l.gameObject);
            var so = new SerializedObject(data);
            var prop = so.FindProperty("m_AdditionalLightsShadowResolutionTier");
            if (prop == null || prop.intValue == tier) return false;
            prop.intValue = tier;
            so.ApplyModifiedProperties();
            return true;
        }

        // ---------------------------------------------------------------- capture

        // Fixed viewpoints, saved on first use so "before" and "after" shots match: eye height below each
        // loose light, looking along the longest open direction.
        [MenuItem("Tools/Out of Scale/Lighting/Capture Lamp Views")]
        static void CaptureMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            Physics.SyncTransforms();
            var views = LoadViews();
            if (views.Count == 0)
            {
                var spots = AllLights(scene).Where(l => l.type != LightType.Directional).Select(l => l.transform.position).ToList();
                var picked = new List<Vector3>();
                while (picked.Count < 12 && spots.Count > 0)
                {
                    Vector3 next = picked.Count == 0 ? spots[0] : spots.OrderByDescending(s => picked.Min(q => (q - s).sqrMagnitude)).First();
                    spots.Remove(next);
                    picked.Add(next);
                }
                foreach (var p in picked)
                {
                    Vector3 eye = p;
                    if (Physics.Raycast(p, Vector3.down, out RaycastHit floor, 15f, ~0, QueryTriggerInteraction.Ignore))
                        eye = floor.point + Vector3.up * 1.7f;
                    float bestYaw = 0, bestDist = -1;
                    for (int a = 0; a < 360; a += 30)
                    {
                        Vector3 dir = Quaternion.Euler(0, a, 0) * Vector3.forward;
                        float d = Physics.Raycast(eye, dir, out RaycastHit h, 40f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 40f;
                        if (d > bestDist) { bestDist = d; bestYaw = a; }
                    }
                    views.Add((eye, bestYaw));
                }
                File.WriteAllLines(ViewsPath, views.Select(v => string.Join(",", new[] { v.pos.x, v.pos.y, v.pos.z, v.yaw }.Select(f => f.ToString(CultureInfo.InvariantCulture)))));
            }

            Directory.CreateDirectory(CaptureFolder);
            var go = new GameObject("Lamp Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.fieldOfView = 75f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 500f;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            var sb = new StringBuilder();
            try
            {
                for (int i = 0; i < views.Count; i++)
                {
                    cam.transform.SetPositionAndRotation(views[i].pos, Quaternion.Euler(10f, views[i].yaw, 0f));
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    string file = $"{CaptureFolder}/lamps_{i:00}.png";
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    sb.AppendLine($"{file}: {views[i].pos:F1} yaw {views[i].yaw:0}");
                }
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(go);
            }
            Write("Temp/ClaudeCommands/LampLights.capture", sb.ToString());
        }

        static List<(Vector3 pos, float yaw)> LoadViews()
        {
            var list = new List<(Vector3, float)>();
            if (!File.Exists(ViewsPath)) return list;
            foreach (string line in File.ReadAllLines(ViewsPath))
            {
                var f = line.Split(',').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                if (f.Length == 4) list.Add((new Vector3(f[0], f[1], f[2]), f[3]));
            }
            return list;
        }

        static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            Debug.Log($"[LampLights]\n{text}");
        }
    }
}
