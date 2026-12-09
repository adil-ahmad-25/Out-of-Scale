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
    // Moonlight coming in through the open level's windows.
    //   Moonlight Through Windows   turns the moon (in the sky material) to the compass direction that sends the most
    //                               light in through the windows, adds a shadowed moonlight so window shapes land on
    //                               floors and walls, stops glass from blocking it, and adds a visible light shaft with
    //                               drifting dust in every window the moon shines through. Saves the scene; refuses
    //                               to run on a scene with unsaved edits. Run Build Sky World afterwards so the far
    //                               islands gather on the moon's side again.
    public static class MoonWindowLight
    {
        internal const string GroupName = "Moonlight Through Windows";
        const string MenuRayMatPath = "Assets/Out of Scale/Lighting/MoonRay.mat";
        const string MenuDustMatPath = "Assets/Out of Scale/Lighting/MoonDust.mat";
        const string DustMatPath = "Assets/Out of Scale/Lighting/WindowMoonDust.mat";
        const string ReportPath = "Temp/ClaudeCommands/MoonWindow.report";
        // The moon stays low: vertical windows let in the most light when the moon is near the horizon, and this is
        // where the sky photo's own moon sits, so its glow stays the halo of the big moon.
        internal const float MoonElevation = 13.8f;
        static readonly Color MoonColour = new Color(0.66f, 0.74f, 0.92f);   // silver-blue, not saturated

        internal class Window { public Vector3 centre, outward, across; public float width, height; public string name; }

        // Outside windows in the level (not the sky world), with their size and the side that faces open air
        internal static List<Window> Windows(Scene scene)
        {
            Physics.SyncTransforms();
            var list = new List<Window>();
            foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(false)).Where(t => !SceneOrganizer.IsUnder(t, "Sky World") && !SceneOrganizer.IsUnder(t, GroupName)))
            {
                if (SceneOrganizer.IsOrganizerGroup(t)) continue;                       // "Doors & Windows" is a folder, not a window
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("window") || n.Contains("under")) continue;
                if (t.parent != null && !SceneOrganizer.IsOrganizerGroup(t.parent) && t.parent.name.ToLowerInvariant().Contains("window")) continue;
                var rs = t.GetComponentsInChildren<Renderer>(false);
                if (rs.Length == 0) continue;
                Bounds b = rs[0].bounds;
                foreach (var r in rs) b.Encapsulate(r.bounds);
                Vector3 axis = b.size.x < b.size.z ? Vector3.right : Vector3.forward;
                float o1 = Open(b.center, axis), o2 = Open(b.center, -axis);
                if (Mathf.Max(o1, o2) < 25f) continue;
                Vector3 outward = o1 >= o2 ? axis : -axis;
                Vector3 across = Vector3.Cross(Vector3.up, outward);
                float width = Mathf.Abs(Vector3.Dot(b.size, new Vector3(Mathf.Abs(across.x), 0, Mathf.Abs(across.z))));
                list.Add(new Window { centre = b.center, outward = outward, across = across, width = Mathf.Max(width, 0.5f), height = Mathf.Max(b.size.y, 0.5f), name = t.name });
            }
            return list;
        }

        static float Open(Vector3 from, Vector3 dir) =>
            Physics.Raycast(from + dir * 0.6f, dir, out RaycastHit h, 60f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 60f;

        internal static Vector3 MoonDirection(float yawDeg) =>
            Quaternion.Euler(-MoonElevation, yawDeg, 0) * Vector3.forward;

        // Light a window lets in from a moon in direction md: area x how squarely it faces the moon, if the moon
        // isn't blocked outside and the light lands somewhere inside within reach. Returns 0 when no light gets in.
        internal static float WindowLight(Window w, Vector3 md, out Vector3 landing)
        {
            landing = default;
            float facing = Vector3.Dot(w.outward, md);
            if (facing <= 0.05f) return 0;
            // nothing outside between the window and the moon
            if (Physics.Raycast(w.centre + w.outward * 0.8f, md, 300f, ~0, QueryTriggerInteraction.Ignore)) return 0;
            // the light goes in and lands on a floor or wall inside
            Vector3 travel = -md;
            if (!Physics.Raycast(w.centre - w.outward * 0.4f, travel, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore)) return 0;
            landing = hit.point;
            return w.width * w.height * facing;
        }

        internal static float BestYaw(Scene scene, StringBuilder sb)
        {
            var ws = Windows(scene);
            float bestYaw = 0, bestScore = -1;
            var scores = new List<(float yaw, float score, int lit)>();
            for (int yaw = -180; yaw < 180; yaw += 5)
            {
                Vector3 md = MoonDirection(yaw);
                float score = 0; int lit = 0;
                foreach (var w in ws) { float s = WindowLight(w, md, out _); if (s > 0) { score += s; lit++; } }
                scores.Add((yaw, score, lit));
                if (score > bestScore) { bestScore = score; bestYaw = yaw; }
            }
            if (sb != null)
            {
                sb.AppendLine($"{ws.Count} outside windows; best moon direction {bestYaw}° lets in {bestScore:F0} m² of window light");
                foreach (var s in scores.OrderByDescending(s => s.score).Take(5)) sb.AppendLine($"  {s.yaw,5}°: {s.score,6:F0} m² through {s.lit} windows");
            }
            return bestYaw;
        }

        [MenuItem("Tools/Out of Scale/Lighting/Moonlight Through Windows")]
        static void BuildMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty) { Write($"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again."); return; }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Moonlight Through Windows");

            foreach (var old in SceneOrganizer.FindAllAnywhere(scene, GroupName)) Undo.DestroyObjectImmediate(old);
            sb.AppendLine(CleanMenuLeftovers(scene));

            // 1. moon direction
            float yaw = BestYaw(scene, sb);
            Vector3 md = MoonDirection(yaw);
            var sky = RenderSettings.skybox;
            if (sky != null && sky.HasProperty("_MoonDir"))
            {
                Undo.RecordObject(sky, "Moonlight Through Windows");
                sky.SetVector("_MoonDir", new Vector4(md.x, md.y, md.z, 0));
                sky.SetFloat("_SkyRotation", Mathf.Repeat(SkySetup.PhotoMoonAzimuthDeg - yaw, 360f));
                EditorUtility.SetDirty(sky);
                AssetDatabase.SaveAssetIfDirty(sky);
                DynamicGI.UpdateEnvironment();
            }

            // 2. moonlight with shadows (the sky world keeps its own)
            var root = new GameObject(GroupName);
            Undo.RegisterCreatedObjectUndo(root, "Moonlight Through Windows");
            SceneOrganizer.PlaceInSection(root, SceneOrganizer.Lighting);
            var lightGo = new GameObject("Moonlight");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.rotation = Quaternion.LookRotation(-md, Vector3.up);
            var moon = lightGo.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.color = MoonColour;
            moon.intensity = 0.4f;
            moon.shadows = LightShadows.Soft;
            moon.shadowStrength = 1f;
            moon.lightmapBakeType = LightmapBakeType.Realtime;
            int skyLayer = LayerMask.NameToLayer("SkyWorld");
            moon.cullingMask = skyLayer >= 0 ? ~(1 << skyLayer) : ~0;
            RenderSettings.sun = moon;

            // 3. glass lets the moonlight through
            int glass = 0;
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)).Where(r => !SceneOrganizer.IsUnder(r.transform, "Sky World")))
            {
                bool isGlass = r.sharedMaterials.Any(m => m != null && (m.name.ToLowerInvariant().Contains("glass") || (m.renderQueue >= 2900 && InWindow(r.transform))));
                if (!isGlass || r.shadowCastingMode == ShadowCastingMode.Off) continue;
                Undo.RecordObject(r, "Moonlight Through Windows");
                r.shadowCastingMode = ShadowCastingMode.Off;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                glass++;
            }
            sb.AppendLine($"glass set to let light through: {glass} renderers");

            // 4. a light shaft and dust in each window the moon shines through
            // the main menu's god rays: its own material, used as is (so the menu keeps its look)
            var rayMat = AssetDatabase.LoadAssetAtPath<Material>(MenuRayMatPath);
            var menuDust = AssetDatabase.LoadAssetAtPath<Material>(MenuDustMatPath);
            var dustMat = AssetDatabase.LoadAssetAtPath<Material>(DustMatPath);
            if (dustMat == null) { dustMat = new Material(menuDust); AssetDatabase.CreateAsset(dustMat, DustMatPath); }
            else dustMat.CopyPropertiesFromMaterial(menuDust);
            dustMat.SetVector("_MoonDir", md);              // same dust, lit from this level's moon
            EditorUtility.SetDirty(dustMat);
            var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var volMat = VolumeMaterial();
            Vector3 travel = -md;
            var shaftRot = Quaternion.LookRotation(Vector3.ProjectOnPlane(Vector3.up, travel).normalized, -travel); // local Y up the beam, Z upright across it
            int shafts = 0;
            var allWindows = Windows(scene);
            var template = ReadTemplate(scene, allWindows, md, sb);
            foreach (var w in allWindows)
            {
                float light = WindowLight(w, md, out Vector3 landing);
                if (light <= 0) continue;
                float facing = Vector3.Dot(w.outward, md);
                float length = Mathf.Clamp(Vector3.Distance(w.centre, landing) + 3f, 4f, 25f);
                Volume(root, w.name, w.centre - travel * 1.2f, travel, length, Mathf.Max(w.width, w.height) * 1.5f + 1.5f, volMat, cube, null);
                OutOfScale.EditorTools.MoonRays.Dust(root, $"Moon Dust ({w.name})", w.centre + travel * (length * 0.35f), shaftRot,
                    new Vector3(w.width * facing * 0.8f, length * 0.6f, w.height * 0.8f), Mathf.Clamp(Mathf.RoundToInt(60 * w.width * w.height * facing), 15, 220), 0.55f, dustMat);
                shafts++;
            }
            featureSkip = template?.window;
            sb.AppendLine($"moonlight shafts: {shafts}");

            // 5. feature beams: rooms that deserve a moonbeam even though their window doesn't face the moon
            foreach (string anchor in FeatureAnchors)
                sb.AppendLine(FeatureBeam(scene, root, anchor, volMat, dustMat, cube, template));

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved");
            Write(sb.ToString());
        }

        // ---------------------------------------------------------------- volumetric moonlight
        const string VolumeMatPath = "Assets/Out of Scale/Lighting/MoonlightVolume.mat";

        static Material VolumeMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(VolumeMatPath);
            if (m == null) { m = new Material(Shader.Find("Out of Scale/Moonlight Volume")); AssetDatabase.CreateAsset(m, VolumeMatPath); }
            m.SetColor("_Color", new Color(0.78f, 0.85f, 1f));
            m.SetFloat("_Intensity", 1f);
            m.SetFloat("_Density", 0.32f);
            m.SetFloat("_Anisotropy", 0.4f);
            m.SetFloat("_Steps", 28f);
            m.SetFloat("_EdgeFade", 0.18f);
            m.SetFloat("_Falloff", 9f);
            m.SetFloat("_NoiseScale", 0.6f);
            m.SetFloat("_NoiseAmount", 0.55f);
            m.SetFloat("_NoiseSpeed", 0.08f);
            EditorUtility.SetDirty(m);
            return m;
        }

        // A box of moonlit air from just outside the window into the room, along the light
        static void Volume(GameObject root, string name, Vector3 start, Vector3 travel, float length, float cross, Material mat, Mesh cube, Light spot)
        {
            var go = new GameObject($"Moonlight Volume ({name})");
            go.transform.SetParent(root.transform, false);
            Vector3 up = Mathf.Abs(Vector3.Dot(travel, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
            go.transform.SetPositionAndRotation(start + travel * (length * 0.5f), Quaternion.LookRotation(travel, up));
            go.transform.localScale = new Vector3(cross, cross, length);
            go.AddComponent<MeshFilter>().sharedMesh = cube;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var src = go.AddComponent<MoonlightVolumeSource>();
            src.spot = spot;
            src.spotBrightness = 0.08f;   // a spot has no window shadow to confine it: keep its haze faint
            src.enabled = false; src.enabled = true;
        }

        // The main menu's moonlight setup copied into this level: keep Moon Ray 1 (switched off; its angle aims the
        // reception moonbeam) and Moon Dust 1, remove the rest
        static string CleanMenuLeftovers(Scene scene)
        {
            var group = SceneOrganizer.FindAllAnywhere(scene, "Moonlight").FirstOrDefault(g => g.transform.Cast<Transform>().Any(c => c.name == TemplateName));
            if (group == null) return "menu leftovers: none";
            int removed = 0;
            foreach (Transform c in group.transform.Cast<Transform>().ToList())
            {
                if (c.name == TemplateName)
                {
                    if (c.gameObject.activeSelf) { Undo.RecordObject(c.gameObject, "Moonlight Through Windows"); c.gameObject.SetActive(false); }
                    continue;
                }
                if (c.name == "Moon Dust 1") continue;
                if (c.name.StartsWith("Moon Ray ") || c.name.StartsWith("Moon Dust ") || c.name == "Hall Dust" || c.name == "Arch Lamp" || c.name == "Menu Volume")
                {
                    Undo.DestroyObjectImmediate(c.gameObject);
                    removed++;
                }
            }
            return $"menu leftovers removed: {removed} (Moon Ray 1 switched off, kept for its angle; Moon Dust 1 kept)";
        }

        // ---------------------------------------------------------------- your method: Moon Ray 1 as the template
        const string TemplateName = "Moon Ray 1";
        static Window featureSkip;

        class Template
        {
            public Window window;
            public float elevation, sideTilt, length, acrossRatio, uprightRatio, offset, brightness;
        }

        // Measures the hand-placed ray against the window it sits in: how it tilts, how long, how big, how bright
        static Template ReadTemplate(Scene scene, List<Window> windows, Vector3 md, StringBuilder sb)
        {
            var go = SceneOrganizer.FindAllAnywhere(scene, TemplateName).FirstOrDefault(g => !SceneOrganizer.IsUnder(g.transform, GroupName));
            if (go == null) { sb.AppendLine($"no {TemplateName} in the scene: using the menu-style god rays"); return null; }
            var t = go.transform;
            var w = windows.OrderBy(x => (x.centre - t.position).sqrMagnitude).FirstOrDefault();
            if (w == null) return null;
            Vector3 axis = t.up;                                   // the beam runs along local Y, toward the sky end
            Vector3 flat = new Vector3(axis.x, 0, axis.z).normalized;
            var tp = new Template
            {
                window = w,
                elevation = Mathf.Asin(Mathf.Clamp(axis.y, -1, 1)) * Mathf.Rad2Deg,
                sideTilt = Mathf.Abs(Vector3.SignedAngle(w.outward, flat, Vector3.up)),
                length = t.lossyScale.y,
                acrossRatio = t.lossyScale.x / w.width,
                uprightRatio = t.lossyScale.z / w.height,
                offset = Vector3.Dot(t.position - w.centre, axis),
                brightness = go.GetComponent<MoonRayBrightness>() ? go.GetComponent<MoonRayBrightness>().brightness : 0.6f,
            };
            sb.AppendLine($"your method ({TemplateName} on {w.name}): tilt up {tp.elevation:F1}°, {tp.sideTilt:F1}° toward the moon's side, " +
                          $"{tp.length:F1} m long, {tp.acrossRatio:F2}x window width, {tp.uprightRatio:F2}x height, centred {tp.offset:F1} m along the beam, brightness {tp.brightness:F2}");
            return tp;
        }

        static void TemplateRay(GameObject root, Window w, Vector3 md, Template tp, Material rayMat, Material dustMat, Mesh cube)
        {
            // swing sideways toward the moon, then tilt up, exactly as much as the template does
            Vector3 moonFlat = new Vector3(md.x, 0, md.z).normalized;
            float side = Vector3.SignedAngle(w.outward, moonFlat, Vector3.up);
            Vector3 flat = Quaternion.AngleAxis(Mathf.Sign(side) * Mathf.Min(tp.sideTilt, Mathf.Abs(side)), Vector3.up) * w.outward;
            Vector3 axis = Quaternion.AngleAxis(-tp.elevation, Vector3.Cross(Vector3.up, flat)) * flat;
            var rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(Vector3.up, axis).normalized, axis);
            Vector3 centre = w.centre + axis * tp.offset;
            var scale = new Vector3(w.width * tp.acrossRatio, tp.length, w.height * tp.uprightRatio);
            Beam(root, $"Moon Ray ({w.name})", centre, rot, scale, tp.brightness, rayMat, cube);
            OutOfScale.EditorTools.MoonRays.Dust(root, $"Moon Dust ({w.name})", centre, rot,
                new Vector3(scale.x * 0.9f / 1.6f, scale.y * 0.7f, scale.z * 0.9f / 1.6f), Mathf.Clamp(Mathf.RoundToInt(260 * tp.brightness * w.width * w.height / 2.56f), 20, 400), 0.9f * tp.brightness + 0.3f, dustMat);
        }

        // The main menu's god ray, built the way the menu builds it: a bright core beam in a box 1.6x the opening
        // (the shader fades to nothing at the box sides), a wide dim haze beam around it, and dust motes in the core.
        static void GodRay(GameObject root, string name, Vector3 centre, Quaternion rot, float across, float upright, float length,
            float brightness, Vector3 travel, Material rayMat, Material dustMat, Mesh cube)
        {
            Beam(root, $"God Ray ({name})", centre, rot, new Vector3(across * 1.6f, length, upright * 1.6f), brightness, rayMat, cube);
            Beam(root, $"God Ray Haze ({name})", centre, rot, new Vector3(across * 3.5f, length, upright * 3.5f), 0.14f, rayMat, cube);
            if (brightness >= 0.3f)
                OutOfScale.EditorTools.MoonRays.Dust(root, $"Moon Dust ({name})", centre + travel * (length * 0.1f), rot,
                    new Vector3(across * 0.9f, length * 0.7f, upright * 0.9f), Mathf.Clamp(Mathf.RoundToInt(260 * brightness * across * upright), 20, 400), 0.9f * brightness + 0.3f, dustMat);
        }

        static void Beam(GameObject root, string name, Vector3 centre, Quaternion rot, Vector3 scale, float brightness, Material mat, Mesh cube)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.SetPositionAndRotation(centre, rot);
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = cube;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var glow = go.AddComponent<MoonRayBrightness>();
            glow.brightness = brightness;
            glow.enabled = false; glow.enabled = true; // re-enable so it applies the value set after AddComponent
        }

        // Objects whose room gets a dedicated moonbeam through its nearest outside window
        static readonly string[] FeatureAnchors = { "Half Circle desk" };
        const float FeatureDistance = 14f;   // how far outside the window the beam's source sits
        const float FeatureIntensity = 1700f; // spot light: ~3 at the floor, a clear cool pool among the warm lamps

        static string FeatureBeam(Scene scene, GameObject root, string anchorName, Material volMat, Material dustMat, Mesh cube, Template template)
        {
            var anchor = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == anchorName);
            if (anchor == null) return $"feature beam: no '{anchorName}' in the scene";
            var rs = anchor.GetComponentsInChildren<Renderer>();
            Bounds ab = rs[0].bounds; foreach (var r in rs) ab.Encapsulate(r.bounds);
            var w = Windows(scene).OrderBy(x => (x.centre - ab.center).sqrMagnitude).FirstOrDefault();
            if (w == null) return "feature beam: no outside window";
            // aim from outside, down through the window centre, onto the floor just past the desk
            // the open floor in front of the anchor (the side away from the window), where the player stands
            Vector3 away = ab.center - w.centre; away.y = 0; away.Normalize();
            float reach = Mathf.Abs(Vector3.Dot(ab.extents, new Vector3(Mathf.Abs(away.x), 0, Mathf.Abs(away.z))));
            Vector3 target = new Vector3(ab.center.x, ab.min.y, ab.center.z) + away * (reach + 2.5f);
            Vector3 travel = (target - w.centre).normalized;
            if (Vector3.Dot(travel, -w.outward) < 0.2f) travel = (-w.outward + Vector3.down * 0.35f).normalized;
            var hand = SceneOrganizer.FindAllAnywhere(scene, TemplateName).FirstOrDefault();
            if (hand != null && (hand.transform.position - w.centre).magnitude < 3f) travel = -hand.transform.up;   // your Moon Ray 1's angle
            Vector3 source = w.centre - travel * FeatureDistance;

            var go = new GameObject($"Moonbeam ({anchorName})");
            go.transform.SetParent(root.transform, false);
            go.transform.SetPositionAndRotation(source, Quaternion.LookRotation(travel, Vector3.up));
            var spot = go.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = MoonColour;
            spot.intensity = FeatureIntensity;
            spot.range = FeatureDistance + 25f;
            float half = Mathf.Atan2(Mathf.Max(w.width, w.height) * 0.75f, FeatureDistance) * Mathf.Rad2Deg;
            spot.spotAngle = half * 2f;
            spot.innerSpotAngle = half * 1.6f;
            spot.shadows = LightShadows.Soft;     // the window frame's spokes fall across the floor
            spot.shadowNearPlane = 0.5f;
            spot.lightmapBakeType = LightmapBakeType.Realtime;
            int skyLayer = LayerMask.NameToLayer("SkyWorld");
            spot.cullingMask = skyLayer >= 0 ? ~(1 << skyLayer) : ~0;

            // haze in the beam, lit by the moonbeam spotlight (follows it if it's moved)
            if (!Physics.Raycast(w.centre - w.outward * 0.4f, travel, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore)) return $"feature beam for {anchorName}: light added, but no floor found for the haze";
            float length = Mathf.Clamp(Vector3.Distance(w.centre, hit.point) + 3f, 4f, 25f);
            Volume(root, anchorName, w.centre - travel * 1.2f, travel, length, Mathf.Max(w.width, w.height) * 1.6f + 1.5f, volMat, cube, spot);
            var rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(Vector3.up, travel).normalized, -travel);
            OutOfScale.EditorTools.MoonRays.Dust(root, $"Moon Dust ({anchorName})", w.centre + travel * (length * 0.35f), rot,
                new Vector3(w.width * 0.7f, length * 0.6f, w.height * 0.7f), 160, 0.6f, dustMat);
            return $"feature beam: {anchorName} through {w.name}, landing {Vector3.Distance(w.centre, hit.point):F1} m in";
        }

        [MenuItem("Tools/Out of Scale/Lighting/Capture Moonbeam Rooms")]
        static void CaptureFeatureMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var sb = new StringBuilder();
            var camGo = new GameObject("Feature Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.fieldOfView = 70; cam.nearClipPlane = 0.05f; cam.farClipPlane = 2000;
            UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam).renderPostProcessing = true;
            var rt = new RenderTexture(1280, 720, 24);
            try
            {
                int i = 0;
                foreach (string anchorName in FeatureAnchors)
                {
                    var anchor = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == anchorName);
                    if (anchor == null) continue;
                    var rs = anchor.GetComponentsInChildren<Renderer>();
                    Bounds ab = rs[0].bounds; foreach (var r in rs) ab.Encapsulate(r.bounds);
                    var w = Windows(scene).OrderBy(x => (x.centre - ab.center).sqrMagnitude).First();
                    Vector3 away = ab.center - w.centre; away.y = 0; away.Normalize();
                    Vector3 side = Vector3.Cross(Vector3.up, away);
                    foreach (var (tag, eye) in new[] { ("a", ab.center + away * 5f + side * 2.5f), ("b", ab.center + away * 4f - side * 3.5f) })
                    {
                        Vector3 e = new Vector3(eye.x, ab.min.y + 2.2f, eye.z);
                        cam.transform.position = e;
                        cam.transform.LookAt(Vector3.Lerp(ab.center, w.centre, 0.35f));
                        cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                        var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                        tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                        File.WriteAllBytes($"Temp/Captures/moonbeam_{i}{tag}.png", tex.EncodeToPNG());
                        Object.DestroyImmediate(tex);
                    }
                    sb.AppendLine($"moonbeam_{i}a/b.png: {anchorName}");
                    i++;
                }
            }
            finally { RenderTexture.active = null; cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(camGo); }
            Write(sb.ToString());
        }

        static bool InWindow(Transform t)
        {
            for (; t != null && !SceneOrganizer.IsOrganizerGroup(t); t = t.parent) if (t.name.ToLowerInvariant().Contains("window")) return true;
            return false;
        }

        static Material LoadOrCreate(string path, string shader)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
            return m;
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
            Debug.Log("[MoonWindow]\n" + text);
        }
    }
}
