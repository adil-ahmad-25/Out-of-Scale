#if HDRP_PRESENT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering.Universal.ShaderGUI;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using HD = UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace OutOfScale.EditorTools
{
    // Converts this project from HDRP to URP in one pass. Safe to re-run: it only touches content that is still HDRP.
    //   Editor: Tools > Out of Scale > Convert HDRP to URP
    //   Batch:  Unity.exe -batchmode -quit -projectPath <project> -executeMethod OutOfScale.EditorTools.HdrpToUrpConverter.RunBatch
    // After it finishes, remove com.unity.render-pipelines.high-definition from Packages/manifest.json.
    // This file compiles only while HDRP is installed (HDRP_PRESENT comes from the asmdef's versionDefines).
    //
    // Unit conversion: HDRP stores lights in physical units (lux / candela / nits) and relies on camera exposure;
    // URP has no exposure. A pixel lit by E lux in HDRP shows albedo/pi * E * exposure, and in URP albedo * intensity,
    // so URP intensity = E / (pi * 1.2 * 2^EV100). EV comes from the scene's fixed exposure, else the team's 13.5 daylight.
    public static class HdrpToUrpConverter
    {
        const string SettingsFolder = "Assets/Settings/URP";
        const string PipelineAssetPath = SettingsFolder + "/OutOfScale_URP.asset";
        const string RendererPath = SettingsFolder + "/OutOfScale_URP_Renderer.asset";
        const string GeneratedFolder = SettingsFolder + "/Converted";
        const string HdrpDefaultProfilePath = "Assets/Settings/HDRPDefaultResources/DefaultSettingsVolumeProfile.asset";
        const string ReportPath = "Logs/HdrpToUrpReport.txt";
        const string TriplanarShaderName = "OutOfScale/URP Triplanar Lit";
        const string WaterShaderName = "OutOfScale/URP Simple Water";
        const string HdrpNamespace = "UnityEngine.Rendering.HighDefinition";
        const float DefaultEv100 = 13.5f;
        const float DimLightWarning = 0.02f;

        static readonly StringBuilder report = new StringBuilder();
        static readonly Dictionary<VolumeProfile, EnvSettings> envByProfile = new Dictionary<VolumeProfile, EnvSettings>();
        static EnvSettings hdrpDefaults = new EnvSettings();

        // Sky, fog and exposure settings captured from HDRP volume profiles before they are converted
        class EnvSettings
        {
            public int? exposureMode;
            public float? fixedEv;
            public int? skyType;
            public Cubemap hdri;
            public float? skyRotation;
            public Color? gradientMiddle, gradientBottom, groundTint;
            public bool? fogEnabled;
            public float? fogMeanFreePath;
            public int? fogColorMode;
            public Color? fogColor, fogTint;

            public void OverlayWith(EnvSettings o)
            {
                if (o == null)
                    return;
                exposureMode = o.exposureMode ?? exposureMode;
                fixedEv = o.fixedEv ?? fixedEv;
                skyType = o.skyType ?? skyType;
                hdri = o.hdri != null ? o.hdri : hdri;
                skyRotation = o.skyRotation ?? skyRotation;
                gradientMiddle = o.gradientMiddle ?? gradientMiddle;
                gradientBottom = o.gradientBottom ?? gradientBottom;
                groundTint = o.groundTint ?? groundTint;
                fogEnabled = o.fogEnabled ?? fogEnabled;
                fogMeanFreePath = o.fogMeanFreePath ?? fogMeanFreePath;
                fogColorMode = o.fogColorMode ?? fogColorMode;
                fogColor = o.fogColor ?? fogColor;
                fogTint = o.fogTint ?? fogTint;
            }
        }

        [MenuItem("Tools/Out of Scale/Convert HDRP to URP")]
        public static void RunFromMenu()
        {
            if (Application.isBatchMode || EditorUtility.DisplayDialog("Convert HDRP to URP",
                    "Converts the render pipeline, every HDRP material, light, camera, volume profile and the water in all " +
                    "scenes under Assets. Commit or back up first. Continue?", "Convert", "Cancel"))
                Run();
        }

        // Entry point for -executeMethod; exits non-zero on failure so scripts can detect it
        public static void RunBatch()
        {
            try
            {
                Run();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        public static void Run()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("Save or discard changes in the open scenes before converting.");
            }

            report.Clear();
            envByProfile.Clear();
            var sceneSetup = EditorSceneManager.GetSceneManagerSetup();

            try
            {
                CaptureVolumeProfiles();
                var pipeline = CreatePipelineAsset();
                AssignPipeline(pipeline);
                ConvertMaterials();
                ConvertPrefabs();
                ConvertScenes();
                ConvertVolumeProfiles();
                MigrateDefaultPostProcessing();
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (sceneSetup.Length > 0 && !Application.isBatchMode && sceneSetup.All(s => !string.IsNullOrEmpty(s.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);

                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath, report.ToString());
                Debug.Log($"[HDRP->URP] Finished. Report: {ReportPath}\n{report}");
            }
        }

        static void Log(string line) => report.AppendLine(line);

        // ---------------------------------------------------------------- pipeline asset

        static UniversalRenderPipelineAsset CreatePipelineAsset()
        {
            var existing = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelineAssetPath);
            if (existing != null)
            {
                Log($"Pipeline: reusing {PipelineAssetPath}");
                return existing;
            }

            EnsureFolder(SettingsFolder);
            var rendererData = CreateRendererData();
            AddSsaoFeature(rendererData);

            var asset = UniversalRenderPipelineAsset.Create(rendererData);
            asset.supportsCameraDepthTexture = true; // water depth tint
            asset.supportsHDR = true;
            asset.msaaSampleCount = 4;
            asset.shadowDistance = 120f;
            asset.shadowCascadeCount = 4;
            AssetDatabase.CreateAsset(asset, PipelineAssetPath);

            var so = new SerializedObject(asset);
            SetSerialized(so, "m_AdditionalLightsRenderingMode", p => p.intValue = (int)LightRenderingMode.PerPixel);
            SetSerialized(so, "m_AdditionalLightShadowsSupported", p => p.boolValue = true);
            SetSerialized(so, "m_SoftShadowsSupported", p => p.boolValue = true);
            SetSerialized(so, "m_MainLightShadowmapResolution", p => p.intValue = 4096);
            so.ApplyModifiedPropertiesWithoutUndo();

            Log($"Pipeline: created {PipelineAssetPath} + renderer with SSAO");
            return asset;
        }

        static ScriptableRendererData CreateRendererData()
        {
            // Same path as Assets > Create > Rendering > URP Asset, so default resources get filled in
            var create = typeof(UniversalRenderPipelineAsset).GetMethod("CreateRendererAsset", BindingFlags.NonPublic | BindingFlags.Static);
            if (create != null)
                return (ScriptableRendererData)create.Invoke(null, new object[] { RendererPath, RendererType.UniversalRenderer, false, "Renderer" });

            var data = ScriptableObject.CreateInstance<UniversalRendererData>();
            data.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(
                "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
            AssetDatabase.CreateAsset(data, RendererPath);
            return data;
        }

        static void AddSsaoFeature(ScriptableRendererData data)
        {
            var feature = ScriptableObject.CreateInstance<UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion>();
            feature.name = "ScreenSpaceAmbientOcclusion";
            AssetDatabase.AddObjectToAsset(feature, data);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

            var so = new SerializedObject(data);
            var features = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(data);
        }

        static void AssignPipeline(RenderPipelineAsset pipeline)
        {
            GraphicsSettings.defaultRenderPipeline = pipeline;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = pipeline;
            }
            QualitySettings.SetQualityLevel(current, false);
            Log($"Pipeline: set as default and on {QualitySettings.names.Length} quality levels");
        }

        // ---------------------------------------------------------------- materials

        static void ConvertMaterials()
        {
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            var urpUnlit = Shader.Find("Universal Render Pipeline/Unlit");
            var triplanar = Shader.Find(TriplanarShaderName);
            int converted = 0;

            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null || mat.shader == null || !mat.shader.name.StartsWith("HDRP/"))
                    continue;

                string shaderName = mat.shader.name;
                if (shaderName.Contains("Decal"))
                {
                    Log($"Material: SKIPPED decal {path} (URP decals need a Decal renderer feature; redo by hand)");
                    continue;
                }

                var src = HdrpMaterial.Read(mat);
                if (shaderName == "HDRP/Unlit")
                    ToUrpUnlit(mat, src, urpUnlit);
                else if (src.uvBase >= 4 && triplanar != null)
                    ToTriplanar(mat, src, triplanar);
                else
                    ToUrpLit(mat, src, urpLit);

                if (shaderName != "HDRP/Lit" && shaderName != "HDRP/Unlit" && shaderName != "HDRP/LitTessellation")
                    Log($"Material: {path} was {shaderName}; approximated with {mat.shader.name}");

                // HDRP stores an AssetVersion sub-object in each material; it becomes a missing script without HDRP
                foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (sub != null && sub != mat && (sub.GetType().Namespace ?? "").Contains("HighDefinition"))
                    {
                        AssetDatabase.RemoveObjectFromAsset(sub);
                        Object.DestroyImmediate(sub, true);
                    }
                }

                EditorUtility.SetDirty(mat);
                converted++;
            }
            Log($"Materials: converted {converted}");
        }

        struct HdrpMaterial
        {
            public Color baseColor, emissive;
            public Texture baseMap, normalMap, maskMap, emissiveMap;
            public Vector2 tiling, offset;
            public float normalScale, metallic, smoothness, smoothnessMax, aoMin;
            public float surfaceType, blendMode, alphaCutoff, texWorldScale, uvBase;
            public bool alphaClip, doubleSided;

            public static HdrpMaterial Read(Material m)
            {
                bool unlit = m.shader.name == "HDRP/Unlit";
                string colorProp = unlit ? "_UnlitColor" : "_BaseColor";
                string mapProp = unlit ? "_UnlitColorMap" : "_BaseColorMap";
                return new HdrpMaterial
                {
                    baseColor = GetColor(m, colorProp, Color.white),
                    baseMap = GetTex(m, mapProp),
                    tiling = m.HasProperty(mapProp) ? m.GetTextureScale(mapProp) : Vector2.one,
                    offset = m.HasProperty(mapProp) ? m.GetTextureOffset(mapProp) : Vector2.zero,
                    normalMap = GetTex(m, "_NormalMap"),
                    normalScale = GetFloat(m, "_NormalScale", 1f),
                    maskMap = GetTex(m, "_MaskMap"),
                    metallic = GetFloat(m, "_Metallic", 0f),
                    smoothness = GetFloat(m, "_Smoothness", 0.5f),
                    smoothnessMax = GetFloat(m, "_SmoothnessRemapMax", 1f),
                    aoMin = GetFloat(m, "_AORemapMin", 0f),
                    emissive = GetColor(m, "_EmissiveColor", Color.black),
                    emissiveMap = GetTex(m, "_EmissiveColorMap"),
                    surfaceType = GetFloat(m, "_SurfaceType", 0f),
                    blendMode = GetFloat(m, "_BlendMode", 0f),
                    alphaClip = GetFloat(m, "_AlphaCutoffEnable", 0f) > 0.5f,
                    alphaCutoff = GetFloat(m, "_AlphaCutoff", 0.5f),
                    doubleSided = GetFloat(m, "_DoubleSidedEnable", 0f) > 0.5f,
                    uvBase = GetFloat(m, "_UVBase", 0f),
                    texWorldScale = GetFloat(m, "_TexWorldScale", 1f),
                };
            }
        }

        static void ToUrpLit(Material mat, HdrpMaterial s, Shader urpLit)
        {
            mat.shader = urpLit;
            mat.SetFloat("_WorkflowMode", 1f);
            mat.SetColor("_BaseColor", s.baseColor);
            mat.SetTexture("_BaseMap", s.baseMap);
            mat.SetTextureScale("_BaseMap", s.tiling);
            mat.SetTextureOffset("_BaseMap", s.offset);
            mat.SetTexture("_BumpMap", s.normalMap);
            mat.SetFloat("_BumpScale", s.normalScale);

            // HDRP mask map: R metallic, G occlusion, A smoothness - URP reads metallic/smoothness from R/A and occlusion from G
            if (s.maskMap != null)
            {
                mat.SetTexture("_MetallicGlossMap", s.maskMap);
                mat.SetTexture("_OcclusionMap", s.maskMap);
                mat.SetFloat("_OcclusionStrength", 1f - s.aoMin);
                mat.SetFloat("_Smoothness", s.smoothnessMax);
                mat.SetFloat("_SmoothnessTextureChannel", 0f);
            }
            else
            {
                mat.SetFloat("_Metallic", s.metallic);
                mat.SetFloat("_Smoothness", s.smoothness);
            }

            ApplyEmission(mat, s);
            ApplySurface(mat, s);
            BaseShaderGUI.SetMaterialKeywords(mat, LitGUI.SetMaterialKeywords);
        }

        static void ToUrpUnlit(Material mat, HdrpMaterial s, Shader urpUnlit)
        {
            mat.shader = urpUnlit;
            mat.SetColor("_BaseColor", s.baseColor);
            mat.SetTexture("_BaseMap", s.baseMap);
            mat.SetTextureScale("_BaseMap", s.tiling);
            mat.SetTextureOffset("_BaseMap", s.offset);
            ApplySurface(mat, s);
            BaseShaderGUI.SetMaterialKeywords(mat);
        }

        static void ToTriplanar(Material mat, HdrpMaterial s, Shader triplanar)
        {
            mat.shader = triplanar;
            mat.SetColor("_BaseColor", s.baseColor);
            mat.SetTexture("_BaseMap", s.baseMap);
            mat.SetTextureScale("_BaseMap", s.tiling);
            mat.SetTextureOffset("_BaseMap", s.offset);
            mat.SetTexture("_BumpMap", s.normalMap);
            mat.SetFloat("_BumpScale", s.normalScale);
            mat.SetFloat("_Metallic", s.metallic);
            mat.SetFloat("_Smoothness", s.maskMap != null ? s.smoothnessMax * 0.5f : s.smoothness);
            mat.SetColor("_EmissionColor", s.emissive);
            mat.SetFloat("_TexWorldScale", s.texWorldScale);
            SetKeyword(mat, "_NORMALMAP", s.normalMap != null);

            // HDRP UVBaseMapping: 4 = Planar (top-down), 5 = Triplanar
            bool planar = Mathf.Approximately(s.uvBase, 4f);
            mat.SetFloat("_PlanarXZ", planar ? 1f : 0f);
            SetKeyword(mat, "_PLANAR_XZ", planar);
            mat.renderQueue = -1;
        }

        static void ApplyEmission(Material mat, HdrpMaterial s)
        {
            bool emits = s.emissive.maxColorComponent > 0f || s.emissiveMap != null;
            mat.SetColor("_EmissionColor", emits ? s.emissive : Color.black);
            mat.SetTexture("_EmissionMap", s.emissiveMap);
            mat.globalIlluminationFlags = emits ? MaterialGlobalIlluminationFlags.RealtimeEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        }

        static void ApplySurface(Material mat, HdrpMaterial s)
        {
            mat.SetFloat("_Surface", s.surfaceType);
            // HDRP BlendMode: 0 Alpha, 1 Additive, 4 Premultiply -> URP: 0 Alpha, 1 Premultiply, 2 Additive
            float blend = s.blendMode switch { 1f => 2f, 4f => 1f, _ => 0f };
            mat.SetFloat("_Blend", blend);
            mat.SetFloat("_AlphaClip", s.alphaClip ? 1f : 0f);
            mat.SetFloat("_Cutoff", s.alphaCutoff);
            mat.SetFloat("_Cull", s.doubleSided ? 0f : 2f);
        }

        // ---------------------------------------------------------------- prefabs and scenes

        static void ConvertPrefabs()
        {
            float scale = ExposureScale(hdrpDefaults, "prefabs");
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    if (!HasHdrpComponents(root))
                        continue;

                    ConvertHierarchy(new[] { root }, scale, path);
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    Log($"Prefab: converted {path}");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

        static void ConvertScenes()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var roots = scene.GetRootGameObjects();
                if (!roots.Any(HasHdrpComponents))
                    continue;

                Log($"Scene: {path}");
                var env = ResolveSceneEnv(roots);
                float scale = ExposureScale(env, path);

                foreach (var water in roots.SelectMany(r => r.GetComponentsInChildren<HD.WaterSurface>(true)))
                    ConvertWater(water, scene.name);

                ConvertHierarchy(roots, scale, path);
                ApplySkyAndFog(scene, env, FindSun(roots));

                // Also clears references to HDRP package lighting data that no longer exists
                if (Lightmapping.lightingDataAsset != null)
                    Log("  Cleared HDRP-baked lighting data (physical units would over-brighten URP). Rebake if the scene uses baked GI.");
                Lightmapping.lightingDataAsset = null;

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }

        static bool HasHdrpComponents(GameObject root) =>
            root.GetComponentsInChildren<Component>(true).Any(c => c != null && c.GetType().Namespace == HdrpNamespace);

        static void ConvertHierarchy(GameObject[] roots, float scale, string context)
        {
            foreach (var light in roots.SelectMany(r => r.GetComponentsInChildren<Light>(true)))
                ConvertLight(light, scale);
            foreach (var cam in roots.SelectMany(r => r.GetComponentsInChildren<Camera>(true)))
                ConvertCamera(cam);
            foreach (var renderer in roots.SelectMany(r => r.GetComponentsInChildren<Renderer>(true)))
                ReplacePackageMaterials(renderer);
            foreach (var root in roots)
                StripHdrpComponents(root, context);
        }

        static void ConvertLight(Light light, float scale)
        {
            var hd = light.GetComponent<HD.HDAdditionalLightData>();
            if (hd == null)
                return;

            // HDRP keeps Light.intensity in lux (directional), candela (punctual) or nits (area)
            float native = light.intensity;
            light.intensity = native * scale;

            if (light.type == LightType.Rectangle || light.type == LightType.Disc)
            {
                light.lightmapBakeType = LightmapBakeType.Baked;
                Log($"  Light '{light.name}': area lights are baked-only in URP; set to Baked");
            }
            else if (light.type == LightType.Box || light.type == LightType.Pyramid || light.type == LightType.Tube)
            {
                Log($"  Light '{light.name}': {light.type} isn't supported by URP; changed to Spot/Point");
                light.type = light.type == LightType.Tube ? LightType.Point : LightType.Spot;
            }

            // Scripts that drive this light in HDRP lumens (see ResizableLightIntensity) get the same rescale
            foreach (var behaviour in light.GetComponents<MonoBehaviour>())
                RescaleLumenFields(behaviour, scale);

            Object.DestroyImmediate(hd);
            light.GetUniversalAdditionalLightData();

            string note = light.intensity < DimLightWarning && light.enabled ? "  <- very dim in URP, raise if it should be visible" : "";
            Log($"  Light '{light.name}' ({light.type}): {native:0.###} HDRP -> {light.intensity:0.####} URP{note}");
        }

        static void RescaleLumenFields(MonoBehaviour behaviour, float scale)
        {
            if (behaviour == null || behaviour.GetType().Name != "ResizableLightIntensity")
                return;

            // Lumens -> candela for a point light, then the same exposure scale as the light itself
            float factor = scale / (4f * Mathf.PI);
            var so = new SerializedObject(behaviour);
            foreach (string field in new[] { "minIntensity", "maxIntensity" })
                SetSerialized(so, field, p => p.floatValue *= factor);
            so.ApplyModifiedPropertiesWithoutUndo();
            Log($"  {behaviour.name}/ResizableLightIntensity: lumen range rescaled to URP intensity");
        }

        // HDRP's built-in default material lives in the HDRP package and disappears with it
        static void ReplacePackageMaterials(Renderer renderer)
        {
            var mats = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null && AssetDatabase.GetAssetPath(mats[i]).StartsWith("Packages/com.unity.render-pipelines.high-definition"))
                {
                    mats[i] = GraphicsSettings.defaultRenderPipeline.defaultMaterial;
                    changed = true;
                }
            }
            if (!changed)
                return;
            renderer.sharedMaterials = mats;
            Log($"  Renderer '{renderer.name}': HDRP default material -> URP default Lit");
        }

        static void ConvertCamera(Camera cam)
        {
            var hd = cam.GetComponent<HD.HDAdditionalCameraData>();
            if (hd == null)
                return;

            switch (hd.clearColorMode)
            {
                case HD.HDAdditionalCameraData.ClearColorMode.Color:
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = hd.backgroundColorHDR;
                    break;
                case HD.HDAdditionalCameraData.ClearColorMode.None:
                    cam.clearFlags = CameraClearFlags.Nothing;
                    break;
                default:
                    cam.clearFlags = CameraClearFlags.Skybox;
                    break;
            }

            Object.DestroyImmediate(hd);
            var urp = cam.GetUniversalAdditionalCameraData();
            // Cameras rendering into textures (portals) feed a camera that already post-processes
            urp.renderPostProcessing = cam.targetTexture == null;
            urp.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            Log($"  Camera '{cam.name}': URP camera data, post-processing {(urp.renderPostProcessing ? "on" : "off")}");
        }

        // Removes whatever HDRP components are left (sky, water, etc.). Loops because some require others.
        static void StripHdrpComponents(GameObject root, string context)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                var leftovers = root.GetComponentsInChildren<Component>(true)
                    .Where(c => c != null && c.GetType().Namespace == HdrpNamespace).ToList();
                if (leftovers.Count == 0)
                    return;

                foreach (var c in leftovers)
                {
                    string label = $"{c.gameObject.name}/{c.GetType().Name}";
                    Object.DestroyImmediate(c);
                    if (c == null)
                        Log($"  Removed {label}");
                }
            }
            Debug.LogWarning($"[HDRP->URP] Some HDRP components in {context} couldn't be removed; check the console.");
        }

        static Light FindSun(GameObject[] roots) =>
            roots.SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Directional && l.isActiveAndEnabled)
                .OrderByDescending(l => l.intensity)
                .FirstOrDefault();

        // ---------------------------------------------------------------- water

        static void ConvertWater(HD.WaterSurface water, string sceneName)
        {
            var go = water.gameObject;
            var mat = new Material(Shader.Find(WaterShaderName)) { name = $"{sceneName}_{go.name}_Water" };
            mat.SetColor("_ShallowColor", water.scatteringColor);
            mat.SetColor("_DeepColor", water.refractionColor);
            mat.SetFloat("_AbsorptionDistance", water.absorptionDistance);
            mat.SetFloat("_Smoothness", Mathf.Min(water.startSmoothness, 0.95f));
            mat.SetFloat("_WaveSpeed", water.timeMultiplier);
            mat.SetFloat("_WaveScale", water.surfaceType switch
            {
                HD.WaterSurfaceType.Pool => 1.5f,
                HD.WaterSurfaceType.River => 3f,
                _ => 8f,
            });
            EnsureFolder(GeneratedFolder);
            AssetDatabase.CreateAsset(mat, AssetDatabase.GenerateUniqueAssetPath($"{GeneratedFolder}/{mat.name}.mat"));

            switch (water.geometryType)
            {
                case HD.WaterGeometryType.Custom:
                    foreach (var r in water.meshRenderers.Where(r => r != null))
                        r.sharedMaterial = mat;
                    break;
                case HD.WaterGeometryType.Infinite:
                    var plane = new GameObject("Water Plane (URP)");
                    plane.transform.SetParent(go.transform, false);
                    plane.transform.localScale = new Vector3(2000f, 1f, 2000f);
                    AddWaterQuad(plane, mat);
                    break;
                default:
                    // Quad water is sized by the transform scale, same as a 1x1 quad mesh
                    AddWaterQuad(go, mat);
                    break;
            }
            Log($"  Water '{go.name}' ({water.geometryType}) -> URP Simple Water ({AssetDatabase.GetAssetPath(mat)})");
        }

        static void AddWaterQuad(GameObject go, Material mat)
        {
            if (!go.TryGetComponent(out MeshFilter filter))
                filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = WaterQuadMesh();
            if (!go.TryGetComponent(out MeshRenderer renderer))
                renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static Mesh WaterQuadMesh()
        {
            string path = $"{GeneratedFolder}/WaterQuad.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh != null)
                return mesh;

            mesh = new Mesh
            {
                name = "WaterQuad",
                vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(-0.5f, 0, 0.5f), new Vector3(0.5f, 0, 0.5f), new Vector3(0.5f, 0, -0.5f) },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
                normals = Enumerable.Repeat(Vector3.up, 4).ToArray(),
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            mesh.RecalculateBounds();
            EnsureFolder(GeneratedFolder);
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        // ---------------------------------------------------------------- sky, fog, exposure

        static void CaptureVolumeProfiles()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:VolumeProfile", new[] { "Assets" }))
            {
                var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(AssetDatabase.GUIDToAssetPath(guid));
                if (profile != null)
                    envByProfile[profile] = Capture(profile);
            }

            var defaults = AssetDatabase.LoadAssetAtPath<VolumeProfile>(HdrpDefaultProfilePath);
            hdrpDefaults = defaults != null && envByProfile.TryGetValue(defaults, out var e) ? e : new EnvSettings();
        }

        static EnvSettings Capture(VolumeProfile p)
        {
            var e = new EnvSettings();
            if (p.TryGet(out HD.Exposure exposure) && exposure.active)
            {
                if (exposure.mode.overrideState) e.exposureMode = (int)exposure.mode.value;
                if (exposure.fixedExposure.overrideState) e.fixedEv = exposure.fixedExposure.value;
            }
            if (p.TryGet(out HD.VisualEnvironment env) && env.active && env.skyType.overrideState)
                e.skyType = env.skyType.value;
            if (p.TryGet(out HD.HDRISky hdri) && hdri.active)
            {
                if (hdri.hdriSky.overrideState) e.hdri = hdri.hdriSky.value as Cubemap;
                if (hdri.rotation.overrideState) e.skyRotation = hdri.rotation.value;
            }
            if (p.TryGet(out HD.GradientSky gradient) && gradient.active)
            {
                if (gradient.middle.overrideState) e.gradientMiddle = gradient.middle.value;
                if (gradient.bottom.overrideState) e.gradientBottom = gradient.bottom.value;
            }
            if (p.TryGet(out HD.PhysicallyBasedSky pbs) && pbs.active && pbs.groundTint.overrideState)
                e.groundTint = pbs.groundTint.value;
            if (p.TryGet(out HD.Fog fog) && fog.active)
            {
                if (fog.enabled.overrideState) e.fogEnabled = fog.enabled.value;
                if (fog.meanFreePath.overrideState) e.fogMeanFreePath = fog.meanFreePath.value;
                if (fog.colorMode.overrideState) e.fogColorMode = (int)fog.colorMode.value;
                if (fog.color.overrideState) e.fogColor = fog.color.value;
                if (fog.tint.overrideState) e.fogTint = fog.tint.value;
            }
            return e;
        }

        static EnvSettings ResolveSceneEnv(GameObject[] roots)
        {
            var env = new EnvSettings();
            env.OverlayWith(hdrpDefaults);
            var globals = roots.SelectMany(r => r.GetComponentsInChildren<Volume>(true))
                .Where(v => v.isGlobal && v.sharedProfile != null)
                .OrderBy(v => v.priority);
            foreach (var v in globals)
                env.OverlayWith(envByProfile.TryGetValue(v.sharedProfile, out var e) ? e : null);
            return env;
        }

        static float ExposureScale(EnvSettings env, string context)
        {
            bool fixedMode = env.exposureMode == 0 && env.fixedEv.HasValue;
            float ev = fixedMode ? env.fixedEv.Value : DefaultEv100;
            Log(fixedMode
                ? $"  Exposure: fixed EV {ev} ({context})"
                : $"  Exposure: HDRP auto exposure; assuming EV {ev} daylight ({context})");
            return 1f / (Mathf.PI * 1.2f * Mathf.Pow(2f, ev));
        }

        static void ApplySkyAndFog(Scene scene, EnvSettings env, Light sun)
        {
            Material sky;
            if (env.skyType == 1 && env.hdri != null)
            {
                sky = new Material(Shader.Find("Skybox/Cubemap"));
                sky.SetTexture("_Tex", env.hdri);
                sky.SetFloat("_Rotation", env.skyRotation ?? 0f);
                sky.SetFloat("_Exposure", 1f);
            }
            else
            {
                // Physically based / gradient sky -> Unity's procedural sky
                sky = new Material(Shader.Find("Skybox/Procedural"));
                sky.SetFloat("_SunDisk", 2f);
                sky.SetFloat("_SunSize", 0.04f);
                sky.SetFloat("_AtmosphereThickness", 1f);
                sky.SetFloat("_Exposure", 1.3f);
                sky.SetColor("_SkyTint", env.skyType == 3 && env.gradientMiddle.HasValue ? env.gradientMiddle.Value : new Color(0.5f, 0.5f, 0.5f));
                sky.SetColor("_GroundColor", env.gradientBottom ?? env.groundTint ?? new Color(0.37f, 0.35f, 0.34f));
            }
            sky.name = $"{scene.name}_Sky";
            EnsureFolder(GeneratedFolder);
            string skyPath = $"{GeneratedFolder}/{sky.name}.mat";
            AssetDatabase.DeleteAsset(skyPath);
            AssetDatabase.CreateAsset(sky, skyPath);

            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;

            bool fogOn = env.fogEnabled ?? false;
            RenderSettings.fog = fogOn;
            if (fogOn)
            {
                // HDRP mean free path = distance at which fog reaches ~63%; exponential fog density is its inverse
                RenderSettings.fogMode = FogMode.Exponential;
                RenderSettings.fogDensity = 1f / Mathf.Max(env.fogMeanFreePath ?? 400f, 1f);
                Color baseColor = env.fogColorMode == 0 && env.fogColor.HasValue ? env.fogColor.Value : new Color(0.68f, 0.78f, 0.88f);
                Color c = baseColor * (env.fogTint ?? Color.white);
                RenderSettings.fogColor = new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
            }
            DynamicGI.UpdateEnvironment();
            Log($"  Sky: {sky.shader.name}; fog {(fogOn ? $"on, density {RenderSettings.fogDensity:0.####}" : "off")}; sun '{(sun != null ? sun.name : "none")}'");
        }

        // ---------------------------------------------------------------- volume profiles

        // Swaps HDRP overrides for URP overrides of the same name (Bloom, Tonemapping, Vignette, ...) in place,
        // so scenes keep their profile references. Sky/fog/exposure have no URP override and were applied to scenes.
        static void ConvertVolumeProfiles()
        {
            var urpAssembly = typeof(UniversalRenderPipeline).Assembly;
            foreach (var profile in envByProfile.Keys)
            {
                string path = AssetDatabase.GetAssetPath(profile);
                if (path.StartsWith("Assets/Settings/HDRPDefaultResources"))
                    continue;

                var hdrpComponents = profile.components.Where(c => c != null && c.GetType().Namespace == HdrpNamespace).ToList();
                if (hdrpComponents.Count == 0)
                    continue;

                var kept = new List<string>();
                var dropped = new List<string>();
                foreach (var src in hdrpComponents)
                {
                    var dstType = urpAssembly.GetType("UnityEngine.Rendering.Universal." + src.GetType().Name);
                    if (dstType != null && dstType.IsSubclassOf(typeof(VolumeComponent)) && !profile.Has(dstType))
                    {
                        var dst = profile.Add(dstType);
                        dst.name = dstType.Name;
                        dst.active = src.active;
                        dst.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                        CopyParameters(src, dst);
                        AssetDatabase.AddObjectToAsset(dst, profile);
                        kept.Add(dstType.Name);
                    }
                    else
                    {
                        dropped.Add(src.GetType().Name);
                    }

                    profile.components.Remove(src);
                    Object.DestroyImmediate(src, true);
                }

                profile.isDirty = true;
                EditorUtility.SetDirty(profile);
                Log($"Volume profile {path}: URP overrides [{string.Join(", ", kept)}]; dropped [{string.Join(", ", dropped)}]");
            }
        }

        // HDRP applies ACES tonemapping and bloom from its default profile to every scene; URP's default profile
        // gets the same two so the overall look carries over. Other HDRP defaults (motion blur etc.) are left out.
        static readonly string[] DefaultOverridesToKeep = { "Tonemapping", "Bloom" };

        static void MigrateDefaultPostProcessing()
        {
            var hdrpDefault = AssetDatabase.LoadAssetAtPath<VolumeProfile>(HdrpDefaultProfilePath);
            if (hdrpDefault == null
                || !GraphicsSettings.TryGetRenderPipelineSettings<URPDefaultVolumeProfileSettings>(out var settings)
                || settings.volumeProfile == null)
            {
                Log("Default post-processing: skipped (no HDRP or URP default volume profile)");
                return;
            }

            var urpDefault = settings.volumeProfile;
            if (!AssetDatabase.GetAssetPath(urpDefault).StartsWith("Assets/"))
            {
                Log($"Default post-processing: skipped (URP default profile {AssetDatabase.GetAssetPath(urpDefault)} is read-only)");
                return;
            }
            var urpAssembly = typeof(UniversalRenderPipeline).Assembly;
            foreach (var src in hdrpDefault.components.Where(c => c != null && c.active && DefaultOverridesToKeep.Contains(c.GetType().Name)))
            {
                var dstType = urpAssembly.GetType("UnityEngine.Rendering.Universal." + src.GetType().Name);
                var dst = urpDefault.components.FirstOrDefault(c => c != null && c.GetType() == dstType);
                if (dst == null)
                {
                    dst = urpDefault.Add(dstType);
                    dst.name = dstType.Name;
                    dst.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                    AssetDatabase.AddObjectToAsset(dst, urpDefault);
                }
                CopyParameters(src, dst);
                dst.active = true;

                // HDRP bloom is energy-conserving with threshold 0; in URP that would bloom the whole image
                if (dst is Bloom bloom && bloom.threshold.value < 0.5f)
                {
                    bloom.threshold.value = 0.9f;
                    bloom.threshold.overrideState = true;
                }
            }
            EditorUtility.SetDirty(urpDefault);
            Log($"Default post-processing: {string.Join(", ", DefaultOverridesToKeep)} copied into {AssetDatabase.GetAssetPath(urpDefault)}");
        }

        static void CopyParameters(VolumeComponent src, VolumeComponent dst)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            foreach (var srcField in src.GetType().GetFields(flags).Where(f => typeof(VolumeParameter).IsAssignableFrom(f.FieldType)))
            {
                var dstField = dst.GetType().GetField(srcField.Name, flags);
                if (dstField == null || !typeof(VolumeParameter).IsAssignableFrom(dstField.FieldType))
                    continue;

                var srcParam = (VolumeParameter)srcField.GetValue(src);
                var dstParam = (VolumeParameter)dstField.GetValue(dst);
                if (srcParam == null || dstParam == null || !srcParam.overrideState)
                    continue;

                var srcValue = srcParam.GetType().GetProperty("value")?.GetValue(srcParam);
                var dstProp = dstParam.GetType().GetProperty("value");
                if (dstProp == null || !TryConvert(srcValue, dstProp.PropertyType, out object converted))
                {
                    Log($"  {src.GetType().Name}.{srcField.Name}: no URP equivalent value, left at default");
                    continue;
                }

                dstProp.SetValue(dstParam, converted);
                dstParam.overrideState = true;
            }
        }

        static bool TryConvert(object value, Type target, out object result)
        {
            result = null;
            if (value == null)
                return !target.IsValueType;
            if (target.IsInstanceOfType(value))
            {
                result = value;
                return true;
            }
            if (target.IsEnum && value is Enum)
            {
                int raw = Convert.ToInt32(value);
                if (!Enum.IsDefined(target, raw))
                    return false;
                result = Enum.ToObject(target, raw);
                return true;
            }
            if (target.IsPrimitive && value is IConvertible)
            {
                result = Convert.ChangeType(value, target);
                return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- helpers

        static Color GetColor(Material m, string prop, Color fallback) => m.HasProperty(prop) ? m.GetColor(prop) : fallback;
        static float GetFloat(Material m, string prop, float fallback) => m.HasProperty(prop) ? m.GetFloat(prop) : fallback;
        static Texture GetTex(Material m, string prop) => m.HasProperty(prop) ? m.GetTexture(prop) : null;

        static void SetKeyword(Material m, string keyword, bool on)
        {
            if (on) m.EnableKeyword(keyword);
            else m.DisableKeyword(keyword);
        }

        static void SetSerialized(SerializedObject so, string name, Action<SerializedProperty> set)
        {
            var p = so.FindProperty(name);
            if (p != null)
                set(p);
            else
                Log($"  (serialized field {name} not found on {so.targetObject.GetType().Name})");
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}
#endif
