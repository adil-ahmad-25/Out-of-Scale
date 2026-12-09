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
    // Final polish for the open level's lighting. None of these touch a lamp.
    //   Raise Resolution          sharper realtime shadows (bigger shadow atlas, high soft-shadow filtering) and finer
    //                             baked light (more lightmap texels per metre, bigger lightmaps, more samples). Changes the
    //                             URP asset and the scene's Lighting Settings asset; the scene itself is not touched.
    //   Add Dust Motes            fine dust drifting in every indoor room, under --- Lighting ---/Dust Motes. The motes are
    //                             lit by the lamps (Lamp Dust shader), so they glow in lamplight and vanish in the dark.
    //                             Rebuilds the group each run. Does not save.
    //   Capture With Dust         runs the dust forward so it is in the air, then renders the level and room views.
    public static class LightingPolish
    {
        const string ReportPath = "Temp/ClaudeCommands/LightingPolish.report";
        const string DustGroup = "Dust Motes";
        const string DustMatPath = "Assets/Out of Scale/Lighting/LampDust.mat";
        const string DustShaderPath = "Assets/Out of Scale/Lighting/LampDust.shader";

        // baked light
        const float TexelsPerMetre = 24f;
        const int LightmapMaxSize = 2048;   // 4096 ran the 8 GB laptop GPU out of memory; finer texels just use more 2048 maps
        const int DirectSamples = 64, IndirectSamples = 512, EnvironmentSamples = 512;
        // realtime shadows
        const int AdditionalShadowAtlas = 8192;
        const int SoftShadowHigh = 3;

        // dust
        const float DustPerCubicMetre = 0.35f;
        const int MinDust = 40, MaxDust = 700;
        const float DustMaxHeight = 7f;   // tall halls: dust in the lower part, where the player looks

        [MenuItem("Tools/Out of Scale/Lighting/Polish/Raise Resolution")]
        static void RaiseResolutionMenu()
        {
            var sb = new StringBuilder();
            var pipeline = QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline : GraphicsSettings.defaultRenderPipeline;
            var so = new SerializedObject(pipeline);
            void Set(string name, int value)
            {
                var p = so.FindProperty(name);
                if (p == null) { sb.AppendLine($"URP {pipeline.name}: no {name}"); return; }
                sb.AppendLine($"URP {pipeline.name}: {name} {p.intValue} -> {value}");
                p.intValue = value;
            }
            Set("m_AdditionalLightsShadowmapResolution", AdditionalShadowAtlas);
            Set("m_SoftShadowQuality", SoftShadowHigh);
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(pipeline);

            var s = Lightmapping.lightingSettings;
            sb.AppendLine($"Lighting Settings {AssetDatabase.GetAssetPath(s)}: texels/m {s.lightmapResolution} -> {TexelsPerMetre}, max size {s.lightmapMaxSize} -> {LightmapMaxSize}, " +
                          $"samples direct {s.directSampleCount} -> {DirectSamples}, indirect {s.indirectSampleCount} -> {IndirectSamples}, environment {s.environmentSampleCount} -> {EnvironmentSamples}; " +
                          $"bounce x{s.indirectScale}, {s.maxBounces} bounces (unchanged)");
            s.lightmapResolution = TexelsPerMetre;
            s.lightmapMaxSize = LightmapMaxSize;
            s.directSampleCount = DirectSamples;
            s.indirectSampleCount = IndirectSamples;
            s.environmentSampleCount = EnvironmentSamples;
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssetIfDirty(s);
            Write(sb.ToString());
        }

        static Material DustMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(DustMatPath);
            if (mat != null) return mat;
            mat = new Material(AssetDatabase.LoadAssetAtPath<Shader>(DustShaderPath)) { name = "LampDust" };
            AssetDatabase.CreateAsset(mat, DustMatPath);
            return mat;
        }

        [MenuItem("Tools/Out of Scale/Lighting/Polish/Add Dust Motes (Does Not Save)")]
        static void AddDustMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write("Leave Play mode first."); return; }
            var mat = DustMaterial();
            if (mat.shader == null || !mat.shader.isSupported) { Write($"Lamp Dust shader missing or not supported: {mat.shader?.name}"); return; }

            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add Dust Motes");
            foreach (var old in SceneOrganizer.FindAllAnywhere(scene, DustGroup)) Undo.DestroyObjectImmediate(old);
            var group = new GameObject(DustGroup);
            Undo.RegisterCreatedObjectUndo(group, "Add Dust Motes");
            SceneManager.MoveGameObjectToScene(group, scene);
            SceneOrganizer.PlaceInSection(group, SceneOrganizer.Lighting);

            var g = LevelLampLayout.BuildGrid(scene);
            var rooms = LevelLampLayout.FindRooms(g).Where(r => r.Cells.Count >= LevelLampLayout.MinLitRoomCells).ToList();
            int made = 0, outdoor = 0, total = 0;
            foreach (var room in rooms.OrderBy(r => r.Floor).ThenBy(r => r.Id))
            {
                if (LevelLampLayout.RoomIsOutdoor(g, room)) { outdoor++; continue; }
                var pts = room.Cells.Select(c => g.World(c.x, c.y, room.Floor)).ToList();
                float top = Mathf.Min(room.Ceiling - 0.3f, room.Floor + DustMaxHeight);
                Vector3 min = new Vector3(pts.Min(p => p.x) - 0.4f, room.Floor + 0.3f, pts.Min(p => p.z) - 0.4f);
                Vector3 max = new Vector3(pts.Max(p => p.x) + 0.4f, top, pts.Max(p => p.z) + 0.4f);
                if (max.y - min.y < 1f) continue;
                // the air the room really holds: its floor cells times the height, not its bounding box
                float volume = room.Cells.Count * (max.y - min.y);
                int count = Mathf.Clamp(Mathf.RoundToInt(volume * DustPerCubicMetre), MinDust, MaxDust);
                Dust(group, $"Dust R{room.Id}", (min + max) * 0.5f, max - min, count, mat);
                made++;
                total += count;
                sb.AppendLine($"Dust R{room.Id}: floor {room.Floor:0.0}, {room.Cells.Count} m² x {max.y - min.y:0.0} m, {count} motes");
            }
            Undo.CollapseUndoOperations(undo);
            EditorSceneManager.MarkSceneDirty(scene);
            sb.Insert(0, $"dust in {made} indoor rooms ({outdoor} outdoor areas skipped), {total} motes at most, under {LampLights.PathOfPublic(group.transform)}. NOT saved.\n");
            Write(sb.ToString());
        }

        static void Dust(GameObject parent, string name, Vector3 centre, Vector3 box, int count, Material mat)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Add Dust Motes");
            go.transform.SetParent(parent.transform, false);
            go.transform.SetPositionAndRotation(centre, Quaternion.identity);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.duration = 10f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(10f, 18f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.015f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.04f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.95f, 0.85f, 0.35f), new Color(1f, 1f, 1f, 1f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = count;
            main.gravityModifier = -0.001f;
            main.cullingMode = ParticleSystemCullingMode.Pause;   // rooms out of view cost nothing

            var emission = ps.emission;
            emission.rateOverTime = count / 14f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = box;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.06f;
            noise.frequency = 0.2f;
            noise.scrollSpeed = 0.03f;
            noise.damping = true;
            noise.quality = ParticleSystemNoiseQuality.Low;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            col.color = fade;

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(0.55f, 0.7f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0.6f)));

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.renderMode = ParticleSystemRenderMode.Billboard;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            pr.lightProbeUsage = LightProbeUsage.Off;
            pr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            ps.Play();
        }

        [MenuItem("Tools/Out of Scale/Lighting/Polish/Capture With Dust")]
        static void CaptureMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var systems = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ParticleSystem>(false)).ToList();
            foreach (var ps in systems) ps.Simulate(12f, true, true);   // edit mode doesn't run particles on its own
            LevelCapture.CaptureViews();
            EditorApplication.ExecuteMenuItem("Tools/Out of Scale/Lighting/Capture Room Views");
            Write($"simulated {systems.Count} particle systems, captured level and room views to Temp/Captures");
        }

        // Rendering settings for frame rate. No lamp is touched.
        //   Shadowmask lighting: Mixed lamps' shadows from the level itself are baked, so the live shadow maps only draw
        //   moving objects (the big cost with ~200 shadowed lamps). Unity bakes a lamp fully if more than 4 Mixed lamps
        //   overlap at one spot.
        //   Smaller shadow maps and fewer moon cascades, cheaper soft-shadow filtering, 2x MSAA, half-resolution SSAO
        //   from depth only (no extra depth-normals pass), and vSync every frame instead of every second frame.
        [MenuItem("Tools/Out of Scale/Lighting/Polish/Optimize For Performance")]
        static void OptimizeMenu()
        {
            var sb = new StringBuilder();
            var pipeline = QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline : GraphicsSettings.defaultRenderPipeline;
            var so = new SerializedObject(pipeline);
            void SetInt(SerializedObject o, string name, int value)
            {
                var p = o.FindProperty(name);
                if (p == null) { sb.AppendLine($"  {o.targetObject.name}: no {name}"); return; }
                sb.AppendLine($"  {o.targetObject.name}: {name} {p.intValue} -> {value}");
                p.intValue = value;
            }
            void SetFloat(SerializedObject o, string name, float value)
            {
                var p = o.FindProperty(name);
                if (p == null) { sb.AppendLine($"  {o.targetObject.name}: no {name}"); return; }
                sb.AppendLine($"  {o.targetObject.name}: {name} {p.floatValue} -> {value}");
                p.floatValue = value;
            }
            SetInt(so, "m_MSAA", 2);
            SetInt(so, "m_MainLightShadowmapResolution", 2048);
            SetFloat(so, "m_ShadowDistance", 50f);
            SetInt(so, "m_ShadowCascadeCount", 2);
            SetInt(so, "m_AdditionalLightsShadowmapResolution", 4096);
            SetInt(so, "m_SoftShadowQuality", 2);
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(pipeline);

            // SSAO on the renderer
            var rendererPath = "Assets/Settings/URP/OutOfScale_URP_Renderer.asset";
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(rendererPath).Where(a => a != null && a.GetType().Name == "ScreenSpaceAmbientOcclusion"))
            {
                var fo = new SerializedObject(sub);
                var downsample = fo.FindProperty("m_Settings.Downsample");
                sb.AppendLine($"  SSAO: Downsample {downsample.boolValue} -> True");
                downsample.boolValue = true;
                SetInt(fo, "m_Settings.BlurQuality", 1);   // Medium
                SetInt(fo, "m_Settings.Source", 0);        // Depth: reconstruct normals, no depth-normals prepass
                fo.ApplyModifiedProperties();
                EditorUtility.SetDirty(sub);
            }
            AssetDatabase.SaveAssets();

            // every quality level: vSync each frame, shadowmask (static objects stop drawing into live shadow maps)
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                sb.AppendLine($"  quality '{QualitySettings.names[i]}': vSync {QualitySettings.vSyncCount} -> 1, shadowmask {QualitySettings.shadowmaskMode} -> Shadowmask");
                QualitySettings.vSyncCount = 1;
                QualitySettings.shadowmaskMode = ShadowmaskMode.Shadowmask;
            }
            QualitySettings.SetQualityLevel(current, false);
            AssetDatabase.SaveAssets();

            var s = Lightmapping.lightingSettings;
            sb.AppendLine($"  Lighting Settings: lighting mode {s.mixedBakeMode} -> Shadowmask");
            s.mixedBakeMode = MixedLightingMode.Shadowmask;
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssetIfDirty(s);
            Write("optimized for performance:\n" + sb);
        }

        // Quick bake: Realtime GI (Enlighten) off, which also removes its long precompute, and 2048 lightmaps,
        // which pack in seconds instead of minutes
        [MenuItem("Tools/Out of Scale/Lighting/Polish/Fast Bake Settings")]
        static void FastBakeMenu()
        {
            var s = Lightmapping.lightingSettings;
            string was = $"realtime GI {s.realtimeGI}, max lightmap size {s.lightmapMaxSize}";
            s.realtimeGI = false;
            s.lightmapMaxSize = LightmapMaxSize;
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssetIfDirty(s);
            Write($"{was} -> realtime GI {s.realtimeGI}, max lightmap size {s.lightmapMaxSize} " +
                  $"(texels/m {s.lightmapResolution}, mode {s.mixedBakeMode}, bounce x{s.indirectScale}, AO distance {s.aoMaxDistance}, unchanged)");
        }

        // Better bake: more texels per metre (lightmaps stay 2048, there are just more of them), twice the direct and
        // indirect samples, one more bounce. Sharper lamp pools, less blotchy fill; the bake takes several times longer.
        [MenuItem("Tools/Out of Scale/Lighting/Polish/Quality Bake Settings")]
        static void QualityBakeMenu()
        {
            var s = Lightmapping.lightingSettings;
            string was = $"texels/m {s.lightmapResolution}, direct samples {s.directSampleCount}, indirect {s.indirectSampleCount}, bounces {s.maxBounces}, max size {s.lightmapMaxSize}";
            s.lightmapResolution = Mathf.Max(s.lightmapResolution, 32f);
            s.directSampleCount = Mathf.Max(s.directSampleCount, 128);
            s.indirectSampleCount = Mathf.Max(s.indirectSampleCount, 1024);
            s.maxBounces = Mathf.Max(s.maxBounces, 3);
            s.lightmapMaxSize = LightmapMaxSize;
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssetIfDirty(s);
            Write($"{s.name}: {was}\n -> texels/m {s.lightmapResolution}, direct samples {s.directSampleCount}, indirect {s.indirectSampleCount}, bounces {s.maxBounces}, max size {s.lightmapMaxSize}");
        }

        // What the last bake did with each light: Mixed lamps that got a shadowmask channel, and Mixed lamps Unity had to
        // bake fully because more than 4 overlapped (they then light moving objects only through light probes)
        [MenuItem("Tools/Out of Scale/Lighting/Polish/Bake Result Report")]
        static void BakeResultMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToList();
            var sb = new StringBuilder();
            foreach (var g in lights.GroupBy(l => $"set {l.lightmapBakeType} -> baked as {(l.bakingOutput.isBaked ? l.bakingOutput.lightmapBakeType.ToString() : "not baked")}" +
                                                  (l.bakingOutput.isBaked && l.bakingOutput.lightmapBakeType == LightmapBakeType.Mixed ? $" ({l.bakingOutput.mixedLightingMode})" : "")).OrderBy(g => g.Key))
                sb.AppendLine($"{g.Key}: {g.Count()}");
            var full = lights.Where(l => l.lightmapBakeType == LightmapBakeType.Mixed && l.bakingOutput.isBaked && l.bakingOutput.lightmapBakeType == LightmapBakeType.Baked).ToList();
            foreach (var g in full.GroupBy(l => LampLights.PathOfPublic(l.transform).Split('/').Take(4).Aggregate((a, b) => a + "/" + b)).OrderByDescending(g => g.Count()))
                sb.AppendLine($"  fully baked under {g.Key}: {g.Count()}");
            Write(sb.ToString());
        }

        // With every fixed lamp Baked there is nothing for a shadowmask to hold: back to Baked Indirect
        [MenuItem("Tools/Out of Scale/Lighting/Polish/Baked Indirect Mode")]
        static void BakedIndirectMenu()
        {
            var s = Lightmapping.lightingSettings;
            string was = $"{s.mixedBakeMode}";
            s.mixedBakeMode = MixedLightingMode.IndirectOnly;
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssetIfDirty(s);
            Write($"lighting mode {was} -> {s.mixedBakeMode} (Baked Indirect); realtime GI {s.realtimeGI}, max lightmap {s.lightmapMaxSize}, {s.lightmapResolution} texels/m");
        }

        // Brighter overall without touching a lamp: bounce light at full strength (was 0.6)
        [MenuItem("Tools/Out of Scale/Lighting/Polish/Full Bounce Light")]
        static void FullBounceMenu()
        {
            var s = Lightmapping.lightingSettings;
            string was = $"{s.indirectScale}";
            s.indirectScale = 1f;
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssetIfDirty(s);
            Write($"bounce light x{was} -> x{s.indirectScale} in {AssetDatabase.GetAssetPath(s)}");
        }

        // Every lamp 20% brighter (intensity only; range, colour, shadows and position stay). Sky and moonlight are
        // left alone. One Undo step. Does not save.
        [MenuItem("Tools/Out of Scale/Lighting/Polish/Lamps 20 Percent Brighter (Does Not Save)")]
        static void BrighterLampsMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write("Leave Play mode first."); return; }
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => !SceneOrganizer.IsUnder(l.transform, "Sky World") && !SceneOrganizer.IsUnder(l.transform, MoonWindowLight.GroupName)
                            && l.type != LightType.Directional).ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Lamps 20% Brighter");
            var changes = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var l in lights)
            {
                Undo.RecordObject(l, "Lamps 20% Brighter");
                float was = l.intensity;
                l.intensity = Mathf.Round(was * 1.2f * 100f) / 100f;
                EditorUtility.SetDirty(l);
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                string key = $"{was:0.##} -> {l.intensity:0.##}";
                changes[key] = changes.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            sb.AppendLine($"{lights.Count} lamp lights x1.2 intensity (sky and moon untouched):");
            foreach (var kv in changes.OrderBy(k => k.Key)) sb.AppendLine($"  {kv.Key}: {kv.Value}");
            sb.AppendLine("NOT saved.");
            Write(sb.ToString());
        }

        // Saves the open scene (with the dust) and bakes with the current Lighting Settings; no other setup step
        [MenuItem("Tools/Out of Scale/Lighting/Polish/Save And Bake")]
        static void SaveAndBakeMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved");
            LightingSetup.StartBake(scene, sb);
            Write(sb.ToString());
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
            Debug.Log("[LightingPolish]\n" + text);
        }
    }
}
