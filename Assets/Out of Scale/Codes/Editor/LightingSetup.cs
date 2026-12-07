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
    // Gets the open level ready for baked lighting and bakes it.
    //   Set Up Lighting   marks the level geometry Contribute GI (anything that moves, scales, or is held
    //                     stays dynamic and is lit by light probes instead), turns on lightmap UVs for models
    //                     that lack them, makes shadowless lights Baked with soft baked shadows (so light no
    //                     longer bleeds through walls) and shadowed lights Mixed, adds a light probe grid and a
    //                     reflection probe, and gives the scene its own Lighting Settings asset.
    //   Bake Lighting     bakes lightmaps, probes and reflections, then saves the scene.
    // Both refuse to run on a scene with unsaved edits, so nothing of yours gets saved by accident.
    // Safe to run again: probes are rebuilt, settings are reused, lights that are already set up are skipped.
    public static class LightingSetup
    {
        const string SettingsFolder = "Assets/Out of Scale/Lighting";
        const string ReportPath = "Temp/ClaudeCommands/LightingSetup.report";
        const string LightingFolder = "[Lighting]";
        const string ProbesName = "Light Probes";
        const string ReflectionName = "Reflection Probe";

        // Light probe grid: spacing (m), heights above each floor (m), and a cap so huge levels stay quick to bake
        const float ProbeSpacing = 2.5f;
        static readonly float[] ProbeHeights = { 0.4f, 2.2f };
        const int MaxProbeColumns = 3000;

        // Anything with one of these (on itself or a parent) moves at runtime, so it must not be baked
        static readonly System.Type[] DynamicTypes =
        {
            typeof(Rigidbody), typeof(Animator), typeof(Animation), typeof(ResizableObject), typeof(MoveableObject),
            typeof(FPSController), typeof(SizeGun), typeof(UltraGlove), typeof(FanBladeSpinner), typeof(WeightPlate),
            typeof(PortalCamera), typeof(Canvas),
        };

        static Scene bakingScene;
        static double bakeStarted;

        [MenuItem("Tools/Out of Scale/Lighting/Set Up Lighting")]
        static void SetUpMenu()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (RefuseDirty(scene, report)) { Finish(report); return; }
            SetUp(scene, report);
            EditorSceneManager.SaveScene(scene);
            report.AppendLine($"{scene.name}: saved");
            Finish(report);
        }

        [MenuItem("Tools/Out of Scale/Lighting/Bake Lighting")]
        static void BakeMenu()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (RefuseDirty(scene, report)) { Finish(report); return; }
            StartBake(scene, report);
            Finish(report);
        }

        [MenuItem("Tools/Out of Scale/Lighting/Set Up And Bake Lighting")]
        static void SetUpAndBakeMenu()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (RefuseDirty(scene, report)) { Finish(report); return; }
            SetUp(scene, report);
            EditorSceneManager.SaveScene(scene);
            StartBake(scene, report);
            Finish(report);
        }

        // Moodier, not murky: each run takes the level one step darker, then re-bakes.
        // Lamps keep their pools of light; what goes is the flat, even brightness from the sky ambient and
        // the shadowless fill sun shining through the ceilings. Bounce light is left alone: the walls are
        // dark, so without it the rooms go black away from the lamps.
        const float DarkenLights = 0.6f;
        const float DarkenAmbient = 0.4f;
        const float DarkenReflections = 0.6f;
        const float DarkenFillSun = 0.3f;

        [MenuItem("Tools/Out of Scale/Lighting/Darken One Step And Bake")]
        static void DarkenMenu()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (RefuseDirty(scene, report)) { Finish(report); return; }

            int lamps = 0;
            foreach (Light light in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)))
            {
                if (IsDynamic(light.gameObject)) continue;
                Undo.RecordObject(light, "Darken Lighting");
                if (light.type == LightType.Directional)
                {
                    // Only the shadowless fill sun; the real sun only reaches through windows anyway
                    if (light.shadows != LightShadows.None) continue;
                    light.intensity *= DarkenFillSun;
                    report.AppendLine($"Fill sun '{light.name}': x{DarkenFillSun} -> {light.intensity:0.##}");
                }
                else
                {
                    light.intensity *= DarkenLights;
                    lamps++;
                }
                EditorUtility.SetDirty(light);
            }
            report.AppendLine($"Lamps: {lamps} x{DarkenLights}");

            RenderSettings.ambientIntensity *= DarkenAmbient;
            RenderSettings.reflectionIntensity *= DarkenReflections;
            report.AppendLine($"Ambient intensity -> {RenderSettings.ambientIntensity:0.##}, reflections -> {RenderSettings.reflectionIntensity:0.##}");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            RaiseUrpLightLimit(report);
            StartBake(scene, report);
            Finish(report);
        }

        // The opposite of Darken for the lamps only: undoes one Darken step on them, leaving ambient alone
        [MenuItem("Tools/Out of Scale/Lighting/Brighten Lamps One Step And Bake")]
        static void BrightenLampsMenu()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (RefuseDirty(scene, report)) { Finish(report); return; }

            int lamps = 0;
            foreach (Light light in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)))
            {
                if (IsDynamic(light.gameObject) || light.type == LightType.Directional) continue;
                Undo.RecordObject(light, "Brighten Lamps");
                light.intensity /= DarkenLights;
                EditorUtility.SetDirty(light);
                lamps++;
            }
            report.AppendLine($"Lamps: {lamps} x{1f / DarkenLights:0.##}");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            StartBake(scene, report);
            Finish(report);
        }

        // Every material the open level renders with and the values that decide how it takes light:
        // metallic / smoothness (mirror floors), emission (glows that bake into lightmaps), base colour.
        [MenuItem("Tools/Out of Scale/Lighting/Audit Level Materials")]
        static void AuditMaterialsMenu()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            var uses = new Dictionary<Material, int>();
            foreach (Renderer r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)))
                foreach (Material m in r.sharedMaterials)
                    if (m != null) uses[m] = uses.TryGetValue(m, out int n) ? n + 1 : 1;

            report.AppendLine("uses | material | asset | shader | metallic | smooth | metalMap | baseColor | baseMap | emission");
            foreach (var pair in uses.OrderByDescending(p => p.Value))
            {
                Material m = pair.Key;
                string F(string p) => m.HasProperty(p) ? m.GetFloat(p).ToString("0.##") : "-";
                string C(string p) => m.HasProperty(p) ? FormatColor(m.GetColor(p)) : "-";
                string T(string p) => m.HasProperty(p) && m.GetTexture(p) != null ? m.GetTexture(p).name : "-";
                string emission = m.IsKeywordEnabled("_EMISSION") ? $"{C("_EmissionColor")} gi={m.globalIlluminationFlags}" : "off";
                report.AppendLine($"{pair.Value} | {m.name} | {AssetDatabase.GetAssetPath(m)} | {m.shader.name} | {F("_Metallic")} | " +
                                  $"{F("_Smoothness")} | {T("_MetallicGlossMap")} | {C("_BaseColor")} | {T("_BaseMap")} | {emission}");
            }
            // Shader Graph materials (Arnold imports) name their inputs differently: list every float and colour
            foreach (Material m in uses.Keys.Where(m => m.shader.name.StartsWith("Shader Graphs/")).GroupBy(m => m.name).Select(g => g.First()))
            {
                var values = new List<string>();
                for (int i = 0; i < m.shader.GetPropertyCount(); i++)
                {
                    string p = m.shader.GetPropertyName(i);
                    switch (m.shader.GetPropertyType(i))
                    {
                        case ShaderPropertyType.Float:
                        case ShaderPropertyType.Range: values.Add($"{p}={m.GetFloat(p):0.##}"); break;
                        case ShaderPropertyType.Color: values.Add($"{p}={FormatColor(m.GetColor(p))}"); break;
                        case ShaderPropertyType.Texture: if (m.GetTexture(p) != null) values.Add($"{p}=[{m.GetTexture(p).name}]"); break;
                    }
                }
                report.AppendLine($"# {m.name} ({m.shader.name}): {string.Join(" ", values)}");
            }
            File.WriteAllText("Temp/ClaudeCommands/MaterialAudit.report", report.ToString());
            Finish(new StringBuilder($"{uses.Count} materials written to Temp/ClaudeCommands/MaterialAudit.report\n"));
        }

        static string FormatColor(Color c) => $"({c.r:0.##},{c.g:0.##},{c.b:0.##})";

        // ---------------------------------------------------------------- dark areas

        // Fill lights are baked: soft, warm, no runtime cost. They go where the baked light probes
        // (indoors, at head height) read darker than DarkFraction of the level's typical brightness.
        const string FillName = "Fill Lights";
        const float DarkFraction = 0.35f;
        const float FillClusterRadius = 6f;
        static readonly Color FillColour = new Color(1f, 0.85f, 0.66f);

        // Indoor head-height probes with their baked brightness (average of the SH ambient term)
        static List<(Vector3 pos, float lum)> MeasureProbes()
        {
            var result = new List<(Vector3, float)>();
            var probes = LightmapSettings.lightProbes;
            if (probes == null) return result;
            Physics.SyncTransforms();
            Vector3[] positions = probes.positions;
            var sh = probes.bakedProbes;
            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 p = positions[i];
                if (CeilingAbove(p, 8f) < 0f) continue;                                                   // outdoors
                if (p.y - Floor(p) < 1.5f) continue;                                                     // knee height
                float r = sh[i][0, 0], g = sh[i][1, 0], b = sh[i][2, 0];
                result.Add((p, 0.2126f * r + 0.7152f * g + 0.0722f * b));
            }
            return result;
        }

        static string Percentiles(List<float> values)
        {
            if (values.Count == 0) return "no probes";
            var s = values.OrderBy(v => v).ToList();
            float P(float q) => s[Mathf.Clamp((int)(q * (s.Count - 1)), 0, s.Count - 1)];
            return $"min {s[0]:0.###}  p10 {P(0.1f):0.###}  p25 {P(0.25f):0.###}  median {P(0.5f):0.###}  p75 {P(0.75f):0.###}  max {s[s.Count - 1]:0.###}";
        }

        [MenuItem("Tools/Out of Scale/Lighting/Report Dark Areas")]
        static void ReportDarkMenu()
        {
            slabs = null;
            var report = new StringBuilder();
            var probes = MeasureProbes();
            var lums = probes.Select(p => p.lum).ToList();
            report.AppendLine($"Indoor head-height probes: {probes.Count}");
            report.AppendLine("Brightness: " + Percentiles(lums));
            if (lums.Count > 0)
            {
                float median = lums.OrderBy(v => v).ElementAt(lums.Count / 2);
                var dark = probes.Where(p => p.lum < median * DarkFraction).ToList();
                report.AppendLine($"Darker than {DarkFraction:P0} of median: {dark.Count}");
                foreach (var c in Cluster(dark.Select(d => d.pos).ToList()).OrderByDescending(c => c.Count).Take(20))
                    report.AppendLine($"  {c.Count} probes around {Centroid(c)}");
            }
            Finish(report);
        }

        // Lifts the whole level one step without touching the lamps: the soft area panels, bounce light
        // and sky ambient come up, so rooms read clearly while the lamps still make the highlights.
        const float BrightenPanels = 2f;
        const float BrightenBounce = 1.3f;
        const float BrightenAmbient = 1.5f;

        [MenuItem("Tools/Out of Scale/Lighting/Brighten Overall One Step And Bake")]
        static void BrightenOverallMenu()
        {
            slabs = null;
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (RefuseDirty(scene, report)) { Finish(report); return; }
            report.AppendLine("Before: " + Percentiles(MeasureProbes().Select(p => p.lum).ToList()));

            Transform lighting = GetLightingFolder(scene);
            int panels = 0;
            foreach (string folder in new[] { RoomLightsName, FillName })
            {
                Transform t = lighting.Find(folder);
                if (t == null) continue;
                foreach (Light light in t.GetComponentsInChildren<Light>(true))
                {
                    Undo.RecordObject(light, "Brighten Overall");
                    light.intensity *= BrightenPanels;
                    EditorUtility.SetDirty(light);
                    panels++;
                }
            }
            report.AppendLine($"Area panels: {panels} x{BrightenPanels}");

            var settings = Lightmapping.lightingSettings;
            if (settings != null)
            {
                settings.indirectScale *= BrightenBounce;
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
                report.AppendLine($"Bounce light -> x{settings.indirectScale:0.##}");
            }
            RenderSettings.ambientIntensity = Mathf.Min(1f, RenderSettings.ambientIntensity * BrightenAmbient);
            report.AppendLine($"Ambient intensity -> {RenderSettings.ambientIntensity:0.##}");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            StartBake(scene, report);
            Finish(report);
        }

        const string RoomLightsName = "Room Area Lights";
        const float FillAreaIntensity = 2f;
        const float RoomAreaIntensity = 0.6f;

        // A baked rectangle light just under the ceiling above point p, shining down.
        // URP only bakes area lights, so they cost nothing at runtime.
        static void AddCeilingPanel(Transform parent, string name, Vector3 p, Vector2 size, float intensity, float range)
        {
            float ceiling = CeilingAbove(p, 8f);
            if (ceiling < 0f) ceiling = 2f;
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Area Lights");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(p + Vector3.up * Mathf.Max(0f, ceiling - 0.05f), Quaternion.Euler(90f, 0f, 0f));
            var light = go.AddComponent<Light>();
            light.type = LightType.Rectangle;
            light.lightmapBakeType = LightmapBakeType.Baked;
            light.areaSize = size;
            light.color = FillColour;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.Soft;
        }

        static List<List<Vector3>> Cluster(List<Vector3> points)
        {
            var clusters = new List<List<Vector3>>();
            foreach (Vector3 p in points)
            {
                var near = clusters.FirstOrDefault(c => (Centroid(c) - p).sqrMagnitude < FillClusterRadius * FillClusterRadius);
                if (near != null) near.Add(p);
                else clusters.Add(new List<Vector3> { p });
            }
            return clusters;
        }

        static Vector3 Centroid(List<Vector3> c) => c.Aggregate(Vector3.zero, (a, b) => a + b) / c.Count;

        // Adds a baked fill light over each dark patch, then bakes. Rebuilds the set each run,
        // so run it again after a bake to catch what is still dark.
        [MenuItem("Tools/Out of Scale/Lighting/Fill Dark Areas And Bake")]
        static void FillDarkMenu()
        {
            slabs = null;
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (RefuseDirty(scene, report)) { Finish(report); return; }

            var probes = MeasureProbes();
            if (probes.Count == 0) { report.AppendLine("No baked light probes; run Set Up And Bake Lighting first."); Finish(report); return; }
            var lums = probes.Select(p => p.lum).OrderBy(v => v).ToList();
            float median = lums[lums.Count / 2];
            report.AppendLine("Before: " + Percentiles(lums));

            // Keep earlier fill lights and add more where it's still dark
            Transform lighting = GetLightingFolder(scene);
            Transform fills = lighting.Find(FillName);
            if (fills == null)
            {
                var go = new GameObject(FillName);
                Undo.RegisterCreatedObjectUndo(go, "Fill Dark Areas");
                go.transform.SetParent(lighting, false);
                fills = go.transform;
            }

            // A soft ceiling panel over each dark patch, sized to the patch
            var dark = probes.Where(p => p.lum < median * DarkFraction).Select(p => p.pos).ToList();
            int added = 0;
            foreach (var cluster in Cluster(dark))
            {
                Vector3 c = Centroid(cluster);
                float spread = Mathf.Sqrt(cluster.Max(p => (p - c).sqrMagnitude));
                float side = Mathf.Clamp(spread * 1.2f, 1.5f, 4f);
                AddCeilingPanel(fills, $"Fill Light {fills.childCount + 1}", c, new Vector2(side, side), FillAreaIntensity, Mathf.Max(8f, spread + 6f));
                added++;
            }
            report.AppendLine($"Fill area lights: +{added} (now {fills.childCount}) over {dark.Count} dark probes");

            // A dim panel across every measured room for even background light; rebuilt each run
            Transform rooms = lighting.Find(RoomProbesName);
            var roomLights = Replace(lighting, RoomLightsName).transform;
            if (rooms != null)
                foreach (ReflectionProbe rp in rooms.GetComponentsInChildren<ReflectionProbe>())
                {
                    Vector3 centre = rp.transform.position + rp.center;
                    Vector2 size = new Vector2(Mathf.Clamp(rp.size.x * 0.4f, 1f, 6f), Mathf.Clamp(rp.size.z * 0.4f, 1f, 6f));
                    AddCeilingPanel(roomLights, $"Room Light {roomLights.childCount + 1}", centre, size, RoomAreaIntensity,
                        Mathf.Max(rp.size.x, rp.size.z));
                }
            report.AppendLine($"Room area lights: {roomLights.childCount}");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            StartBake(scene, report);
            Finish(report);
        }

        static bool RefuseDirty(Scene scene, StringBuilder report)
        {
            if (!scene.isDirty) return false;
            report.AppendLine($"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again.");
            return true;
        }

        // ---------------------------------------------------------------- set up

        internal static void SetUp(Scene scene, StringBuilder report)
        {
            slabs = null;
            var renderers = scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true))
                .ToList();

            var staticRenderers = new List<MeshRenderer>();
            int dynamicCount = 0;
            foreach (MeshRenderer mr in renderers)
            {
                if (IsDynamic(mr.gameObject)) { dynamicCount++; continue; }
                staticRenderers.Add(mr);
                var flags = GameObjectUtility.GetStaticEditorFlags(mr.gameObject);
                var wanted = flags | StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic;
                if (wanted != flags) GameObjectUtility.SetStaticEditorFlags(mr.gameObject, wanted);
                mr.receiveGI = ReceiveGI.Lightmaps;
            }
            report.AppendLine($"Static (baked): {staticRenderers.Count} renderers; dynamic (light probes): {dynamicCount}");

            FixLightmapUVs(staticRenderers, report);
            FixSurfaceMaterials(scene, report);
            SetUpLights(scene, report);

            Transform lighting = GetLightingFolder(scene);
            Bounds bounds = StaticBounds(staticRenderers);
            BuildLightProbes(lighting, bounds, staticRenderers, report);
            BuildReflectionProbe(lighting, bounds, report);
            ApplySettings(scene, report);
            RaiseUrpLightLimit(report);

            EditorSceneManager.MarkSceneDirty(scene);
        }

        internal static bool IsDynamic(GameObject go)
        {
            for (Transform t = go.transform; t != null; t = t.parent)
            {
                // the sky world moves and is far away; the moonlight volumes and dust are air, not surfaces
                if (t.name == "Sky World" || t.name == "Moonlight Through Windows") return true;
                foreach (var type in DynamicTypes)
                    if (t.GetComponent(type) != null)
                        return true;
            }
            return false;
        }

        // A lightmap needs a second, non-overlapping UV set. Models without one get it generated on import;
        // meshes that can't (built in the scene, e.g. ProBuilder) fall back to light probes so they don't bake blotchy.
        static void FixLightmapUVs(List<MeshRenderer> staticRenderers, StringBuilder report)
        {
            var importers = new HashSet<ModelImporter>();
            int probeFallback = 0;
            foreach (MeshRenderer mr in staticRenderers)
            {
                var filter = mr.GetComponent<MeshFilter>();
                var mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null || mesh.HasVertexAttribute(VertexAttribute.TexCoord1)) continue;
                if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(mesh)) is ModelImporter importer)
                {
                    if (!importer.generateSecondaryUV) importers.Add(importer);
                }
                else
                {
                    mr.receiveGI = ReceiveGI.LightProbes;
                    probeFallback++;
                }
            }

            if (importers.Count > 0)
            {
                try
                {
                    AssetDatabase.StartAssetEditing();
                    foreach (var importer in importers)
                    {
                        importer.generateSecondaryUV = true;
                        importer.SaveAndReimport();
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
            }
            report.AppendLine($"Lightmap UVs: turned on for {importers.Count} models" +
                              (importers.Count > 0 ? " (" + string.Join(", ", importers.Select(i => Path.GetFileNameWithoutExtension(i.assetPath))) + ")" : "") +
                              $"; {probeFallback} renderers without UVs use light probes");
        }

        // Shadowless point / spot lights were fill lights that bled through walls: bake them with soft shadows,
        // which costs nothing at runtime and frees the 4-lights-per-object limit for the lights that matter.
        // Shadowed lights and the sun stay live as Mixed so moving objects keep realtime light and shadows.
        static void SetUpLights(Scene scene, StringBuilder report)
        {
            int baked = 0, mixed = 0, kept = 0;
            var interactive = LightModes.Interactive(scene); // puzzle lights keep the mode they were given
            foreach (Light light in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)))
            {
                // A sun without shadows lights every room through the roof; left as is because it may be deliberate
                if (light.type == LightType.Directional && light.shadows == LightShadows.None)
                    report.AppendLine($"  Note: directional light '{light.name}' ({(light.transform.parent != null ? light.transform.parent.name : "root")}) has no shadows, so it lights indoors through walls and ceilings");
                if (IsDynamic(light.gameObject) || interactive.ContainsKey(light) || light.type == LightType.Rectangle || light.type == LightType.Disc)
                {
                    kept++;
                    continue;
                }
                // Already set up on an earlier run (its baked shadows would otherwise read as "shadowed")
                if (light.lightmapBakeType == LightmapBakeType.Baked)
                {
                    kept++;
                    continue;
                }
                Undo.RecordObject(light, "Set Up Lighting");
                if (light.type == LightType.Directional || light.shadows != LightShadows.None)
                {
                    if (light.lightmapBakeType != LightmapBakeType.Mixed) { light.lightmapBakeType = LightmapBakeType.Mixed; mixed++; }
                    else kept++;
                }
                else
                {
                    light.lightmapBakeType = LightmapBakeType.Baked;
                    light.shadows = LightShadows.Soft;
                    light.shapeRadius = 0.1f;
                    baked++;
                }
                EditorUtility.SetDirty(light);
            }
            report.AppendLine($"Lights: {baked} -> Baked (soft baked shadows), {mixed} -> Mixed, {kept} unchanged");
        }

        static Transform GetLightingFolder(Scene scene)
        {
            var folder = SceneOrganizer.FindAnywhere(scene, LightingFolder);   // may be filed inside a section
            if (folder != null) return folder.transform;
            var go = new GameObject(LightingFolder);
            SceneManager.MoveGameObjectToScene(go, scene);
            Undo.RegisterCreatedObjectUndo(go, "Set Up Lighting");
            return go.transform;
        }

        static Bounds StaticBounds(List<MeshRenderer> renderers)
        {
            var active = renderers.Where(r => r.gameObject.activeInHierarchy && r.enabled).ToList();
            if (active.Count == 0) return new Bounds(Vector3.zero, Vector3.one * 10f);
            Bounds b = active[0].bounds;
            foreach (var r in active) b.Encapsulate(r.bounds);
            return b;
        }

        static GameObject Replace(Transform parent, string name)
        {
            var old = parent.Find(name);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Set Up Lighting");
            go.transform.SetParent(parent, false);
            go.transform.position = Vector3.zero;
            return go;
        }

        // Probes on a grid, at knee and head height above every floor found by casting down through the level
        static void BuildLightProbes(Transform lighting, Bounds bounds, List<MeshRenderer> staticRenderers, StringBuilder report)
        {
            Physics.SyncTransforms();
            float area = bounds.size.x * bounds.size.z;
            float step = Mathf.Max(ProbeSpacing, Mathf.Sqrt(area / MaxProbeColumns));
            float top = bounds.max.y + 1f, depth = bounds.size.y + 2f;

            var points = new List<Vector3>();
            var seen = new HashSet<Vector3Int>();
            for (float x = bounds.min.x + step * 0.5f; x < bounds.max.x; x += step)
            for (float z = bounds.min.z + step * 0.5f; z < bounds.max.z; z += step)
            {
                var hits = Physics.RaycastAll(new Vector3(x, top, z), Vector3.down, depth, ~0, QueryTriggerInteraction.Ignore);
                foreach (RaycastHit hit in hits)
                {
                    if (hit.normal.y < 0.7f || IsDynamic(hit.collider.gameObject)) continue;
                    Vector3 floor = hit.point;
                    float headroom = Physics.Raycast(floor + Vector3.up * 0.05f, Vector3.up, out RaycastHit ceiling, 50f, ~0, QueryTriggerInteraction.Ignore)
                        ? ceiling.distance : 50f;
                    foreach (float h in ProbeHeights)
                    {
                        if (h > headroom - 0.2f) continue;
                        Vector3 p = floor + Vector3.up * h;
                        if (Physics.CheckSphere(p, 0.1f, ~0, QueryTriggerInteraction.Ignore)) continue;
                        if (seen.Add(Vector3Int.RoundToInt(p * 2f))) points.Add(p);
                    }
                }
            }

            var go = Replace(lighting, ProbesName);
            go.AddComponent<LightProbeGroup>().probePositions = points.Select(go.transform.InverseTransformPoint).ToArray();
            report.AppendLine($"Light probes: {points.Count} ({step:0.#} m grid)");
        }

        // A box-projected probe per room, sized to the room by casting out to its walls, floor and ceiling,
        // so each room reflects itself. Plus a low-priority fallback over the whole level, captured from
        // inside the start room rather than from the middle of the bounds (which can be inside a wall or outdoors).
        const string RoomProbesName = "Reflection Probes";
        const float RoomProbeSpacing = 8f;
        const int MaxRoomProbes = 48;

        static void BuildReflectionProbe(Transform lighting, Bounds bounds, StringBuilder report)
        {
            var fallback = Replace(lighting, ReflectionName);
            Camera player = Camera.main;
            Vector3 capture = player != null ? player.transform.position : bounds.center;
            fallback.transform.position = capture;
            var probe = fallback.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Baked;
            probe.center = bounds.center - capture;
            probe.size = bounds.size + Vector3.one * 2f;
            probe.resolution = 128;
            probe.importance = 0;

            var parent = Replace(lighting, RoomProbesName).transform;
            Physics.SyncTransforms();
            var rooms = new List<Bounds>();
            Transform probesObject = lighting.Find(ProbesName);
            var probesGroup = probesObject != null ? probesObject.GetComponent<LightProbeGroup>() : null;
            var seeds = probesGroup != null
                ? probesGroup.probePositions.Select(probesGroup.transform.TransformPoint).Where(p => p.y - Floor(p) > 1.5f).ToList()
                : new List<Vector3>();

            foreach (Vector3 seed in seeds)
            {
                if (rooms.Count >= MaxRoomProbes) break;
                if (rooms.Any(r => r.Contains(seed) && (r.center - seed).sqrMagnitude < RoomProbeSpacing * RoomProbeSpacing)) continue;
                if (!TryMeasureRoom(seed, out Bounds room)) continue;
                if (rooms.Any(r => Similar(r, room))) continue;
                rooms.Add(room);

                var go = new GameObject($"Room Probe {rooms.Count}");
                Undo.RegisterCreatedObjectUndo(go, "Set Up Lighting");
                go.transform.SetParent(parent, false);
                go.transform.position = seed;
                var rp = go.AddComponent<ReflectionProbe>();
                rp.mode = ReflectionProbeMode.Baked;
                rp.boxProjection = true;
                rp.center = room.center - seed;
                rp.size = room.size;
                rp.blendDistance = 1f;
                rp.resolution = 128;
                rp.importance = 1;
            }
            report.AppendLine($"Reflection probes: {rooms.Count} room probes (box-projected) + 1 fallback captured at {capture}");
        }

        // The ceilings have no colliders, so raycasts go straight through them. Instead, a ceiling is any flat,
        // wide static mesh above the point: the distance up to the lowest one, or -1 if open sky.
        static List<Bounds> slabs;

        internal static void CacheSlabs(Scene scene)
        {
            slabs = scene.GetRootGameObjects()
                .SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true))
                .Where(r => r.gameObject.activeInHierarchy && r.enabled && !IsDynamic(r.gameObject))
                .Select(r => r.bounds)
                .Where(b => b.size.y < 1f && b.size.x * b.size.z > 4f)
                .ToList();
        }

        static float CeilingAbove(Vector3 p, float reach = 10f)
        {
            if (slabs == null) CacheSlabs(SceneManager.GetActiveScene());
            float best = -1f;
            foreach (Bounds b in slabs)
            {
                if (p.x < b.min.x || p.x > b.max.x || p.z < b.min.z || p.z > b.max.z) continue;
                float d = b.min.y - p.y;
                if (d > 0.05f && d < reach && (best < 0f || d < best)) best = d;
            }
            float physics = Physics.Raycast(p, Vector3.up, out RaycastHit hit, reach, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : -1f;
            if (physics > 0f && (best < 0f || physics < best)) best = physics;
            return best;
        }

        static float Floor(Vector3 p) =>
            Physics.Raycast(p, Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y - 10f;

        // Casts to the walls in the four directions and to the floor and ceiling; open sky or a huge space isn't a room
        internal static bool TryMeasureRoom(Vector3 p, out Bounds room)
        {
            room = default;
            const float reach = 40f;
            float Cast(Vector3 dir) =>
                Physics.Raycast(p, dir, out RaycastHit hit, reach, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : -1f;
            float up = CeilingAbove(p, reach), down = Cast(Vector3.down);
            float px = Cast(Vector3.right), nx = Cast(Vector3.left), pz = Cast(Vector3.forward), nz = Cast(Vector3.back);
            if (up < 0f || down < 0f) return false;
            int walls = new[] { px, nx, pz, nz }.Count(d => d > 0f);
            if (walls < 3) return false;
            float W(float d) => d > 0f ? d : reach * 0.5f;
            Vector3 min = new Vector3(p.x - W(nx), p.y - down, p.z - W(nz));
            Vector3 max = new Vector3(p.x + W(px), p.y + up, p.z + W(pz));
            room = new Bounds((min + max) * 0.5f, max - min + Vector3.one * 0.2f);
            return true;
        }

        static bool Similar(Bounds a, Bounds b) =>
            (a.center - b.center).sqrMagnitude < 4f && (a.size - b.size).sqrMagnitude < 9f;

        // Floors, walls and wood are not metal; a metallic floor is a mirror that shows the reflection
        // probe instead of its own colour (the "white floor"). Only plain .mat assets are touched.
        static readonly System.Text.RegularExpressions.Regex NonMetal =
            new System.Text.RegularExpressions.Regex(@"floor|marble|mable|wood|wall|ceiling|plank|tile",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // Set by Rebake Lamps: leave the artist's materials and the bounce/resolution settings as they are
        internal static bool KeepLook;

        static void FixSurfaceMaterials(Scene scene, StringBuilder report)
        {
            if (KeepLook) { report.AppendLine("Surface materials: left as they are"); return; }
            var fixedNames = new List<string>();
            var materials = scene.GetRootGameObjects()
                .SelectMany(g => g.GetComponentsInChildren<Renderer>(true))
                .SelectMany(r => r.sharedMaterials)
                .Where(m => m != null && m.HasProperty("_Metallic") && m.HasProperty("_Smoothness"))
                .Distinct();
            foreach (Material m in materials)
            {
                string path = AssetDatabase.GetAssetPath(m);
                if (!path.EndsWith(".mat") || !NonMetal.IsMatch(m.name)) continue;
                float metallic = m.GetFloat("_Metallic"), smooth = m.GetFloat("_Smoothness");
                if (metallic <= 0.05f && smooth <= 0.7f) continue;
                Undo.RecordObject(m, "Fix Surface Materials");
                m.SetFloat("_Metallic", 0f);
                if (smooth > 0.7f) m.SetFloat("_Smoothness", 0.55f);
                EditorUtility.SetDirty(m);
                fixedNames.Add($"{m.name} (metallic {metallic:0.##}->0, smooth {smooth:0.##}->{m.GetFloat("_Smoothness"):0.##})");
            }
            AssetDatabase.SaveAssets();
            report.AppendLine("Surface materials: " + (fixedNames.Count > 0 ? string.Join(", ", fixedNames) : "nothing to fix"));
        }

        static void ApplySettings(Scene scene, StringBuilder report)
        {
            string path = $"{SettingsFolder}/{scene.name}.lighting";
            var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(path);
            bool created = settings == null;
            if (created)
            {
                if (!AssetDatabase.IsValidFolder(SettingsFolder))
                    AssetDatabase.CreateFolder(Path.GetDirectoryName(SettingsFolder).Replace('\\', '/'), Path.GetFileName(SettingsFolder));
                settings = new LightingSettings { name = scene.name };
                settings.bakedGI = true;
                settings.realtimeGI = false;
                settings.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
                // Mixed lights keep realtime direct light and shadows; only their bounce light is baked
                settings.mixedBakeMode = MixedLightingMode.IndirectOnly;
                settings.lightmapResolution = 8f;
                settings.lightmapMaxSize = 2048;
                settings.lightmapPadding = 2;
                settings.directionalityMode = LightmapsMode.CombinedDirectional;
                settings.lightmapCompression = LightmapCompression.HighQuality;
                settings.ao = true;
                settings.aoMaxDistance = 1f;
                settings.maxBounces = 2;
                settings.directSampleCount = 32;
                settings.indirectSampleCount = 256;
                settings.environmentSampleCount = 256;
                settings.filteringMode = LightingSettings.FilterMode.Auto;
                AssetDatabase.CreateAsset(settings, path);
            }
            // Full bounce light: the walls are dark, so without it rooms go black away from the lamps
            if (!KeepLook && (settings.indirectScale < 1f || settings.maxBounces < 3))
            {
                settings.indirectScale = 1f;
                settings.maxBounces = 3;
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
            }
            Lightmapping.lightingSettings = settings;
            report.AppendLine($"Lighting Settings: {(created ? "created" : "using")} {path} (bounce x1, 3 bounces)");
        }

        // URP Forward lights each object with at most N extra lights; 4 made surfaces flicker between lights
        static void RaiseUrpLightLimit(StringBuilder report)
        {
            var pipeline = QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline : GraphicsSettings.defaultRenderPipeline;
            if (pipeline == null) return;
            var so = new SerializedObject(pipeline);
            var limit = so.FindProperty("m_AdditionalLightsPerObjectLimit");
            if (limit != null && limit.intValue < 8)
            {
                report.AppendLine($"URP {pipeline.name}: lights per object {limit.intValue} -> 8");
                limit.intValue = 8;
            }
            // The shadowed point lights need ~60 shadow maps; at 2048 URP cut each to a quarter resolution
            var atlas = so.FindProperty("m_AdditionalLightsShadowmapResolution");
            if (atlas != null && atlas.intValue < 4096)
            {
                report.AppendLine($"URP {pipeline.name}: additional light shadow atlas {atlas.intValue} -> 4096");
                atlas.intValue = 4096;
            }
            if (so.ApplyModifiedProperties())
                AssetDatabase.SaveAssetIfDirty(pipeline);
        }

        // ---------------------------------------------------------------- bake

        internal static void StartBake(Scene scene, StringBuilder report)
        {
            if (Lightmapping.isRunning)
            {
                report.AppendLine("A bake is already running.");
                return;
            }
            bakingScene = scene;
            bakeStarted = EditorApplication.timeSinceStartup;
            SessionState.SetFloat(BakeStartedKey, (float)bakeStarted);
            Lightmapping.bakeCompleted -= OnBakeCompleted;
            Lightmapping.bakeCompleted += OnBakeCompleted;
            if (Lightmapping.BakeAsync())
                report.AppendLine($"{scene.name}: bake started; the result goes to {ReportPath} when it finishes");
            else
            {
                Lightmapping.bakeCompleted -= OnBakeCompleted;
                report.AppendLine($"{scene.name}: the bake couldn't start (see the Console)");
            }
        }

        // A script reload during a bake drops the completion hook and the start time; put them back, so the
        // report is still written when the bake ends
        const string BakeStartedKey = "OutOfScale.LightingSetup.BakeStarted";

        [InitializeOnLoadMethod]
        static void RehookBake()
        {
            if (!Lightmapping.isRunning)
                return;
            bakingScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bakeStarted = SessionState.GetFloat(BakeStartedKey, (float)EditorApplication.timeSinceStartup);
            Lightmapping.bakeCompleted -= OnBakeCompleted;
            Lightmapping.bakeCompleted += OnBakeCompleted;
        }

        static void OnBakeCompleted()
        {
            Lightmapping.bakeCompleted -= OnBakeCompleted;
            var report = new StringBuilder();
            double minutes = (EditorApplication.timeSinceStartup - bakeStarted) / 60.0;
            if (bakingScene.IsValid() && bakingScene.isLoaded)
            {
                EditorSceneManager.SaveScene(bakingScene);
                report.AppendLine($"{bakingScene.name}: baked in {minutes:0.0} min, {LightmapSettings.lightmaps.Length} lightmaps, saved");
                var lums = MeasureProbes().Select(p => p.lum).ToList();
                report.AppendLine("Brightness: " + Percentiles(lums));
            }
            else
                report.AppendLine($"Bake finished in {minutes:0.0} min, but the scene was closed, so nothing was saved");
            Finish(report);
        }

        static void Finish(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[LightingSetup]\n" + report);
        }
    }
}
