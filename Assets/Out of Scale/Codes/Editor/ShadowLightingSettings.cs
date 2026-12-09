using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Makes a new Lighting Settings asset for crisper baked shadows (copy of the current one, old asset untouched)
    // and assigns it to the active scene. No bake. Report: Temp/ClaudeCommands/ShadowLighting.report
    public static class ShadowLightingSettings
    {
        const string NewPath = "Assets/Out of Scale/Lighting/OutOfScale Final HQ Shadows.lighting";

        [MenuItem("Tools/Out of Scale/Lighting/Realtime GI Off (No Bake)")]
        static void RealtimeGIOff()
        {
            var ls = Lightmapping.lightingSettings;
            bool was = ls.realtimeGI;
            ls.realtimeGI = false;
            EditorUtility.SetDirty(ls);
            AssetDatabase.SaveAssetIfDirty(ls);
            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            File.WriteAllText("Temp/ClaudeCommands/ShadowLighting.report",
                $"{AssetDatabase.GetAssetPath(ls)}: realtimeGI {was} -> {Lightmapping.lightingSettings.realtimeGI}, bakedGI {ls.bakedGI}, lightmaps {LightmapSettings.lightmaps.Length}, scene saved {saved}" + System.Environment.NewLine);
        }

        const string FastPath = "Assets/Out of Scale/Lighting/OutOfScale Final Fast Bake.lighting";

        // Fast bake (~10-15 min target): copy of HQ Shadows with fewer texels and samples; the OptiX denoiser
        // cleans the lower sample counts. Shadowmask, Realtime GI off, directional and AO kept. Assigns it and saves. No bake.
        [MenuItem("Tools/Out of Scale/Lighting/Create Fast Bake Lighting Settings")]
        static void Fast()
        {
            var sb = new StringBuilder();
            var scene = EditorSceneManager.GetActiveScene();
            var hq = AssetDatabase.LoadAssetAtPath<LightingSettings>(NewPath);
            if (hq == null) { File.WriteAllText("Temp/ClaudeCommands/ShadowLighting.report", "failed: HQ Shadows settings missing\n"); return; }
            sb.AppendLine($"scene {scene.path} dirty={scene.isDirty}; was using {AssetDatabase.GetAssetPath(Lightmapping.lightingSettings)}");

            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(FastPath);
            if (ls == null)
            {
                ls = Object.Instantiate(hq);
                ls.name = Path.GetFileNameWithoutExtension(FastPath);
                AssetDatabase.CreateAsset(ls, FastPath);
                sb.AppendLine($"created {FastPath} (copy of HQ Shadows)");
            }
            else sb.AppendLine($"updating existing {FastPath}");

            ls.lightmapResolution = 32f;
            ls.lightmapMaxSize = 2048;
            ls.lightmapPadding = 2;
            ls.directSampleCount = 128;
            ls.indirectSampleCount = 512;
            ls.environmentSampleCount = 256;
            ls.maxBounces = 2;
            ls.lightProbeSampleCountMultiplier = 2f;
            ls.environmentImportanceSampling = true;
            ls.filteringMode = LightingSettings.FilterMode.Advanced;
            ls.denoiserTypeDirect = LightingSettings.DenoiserType.Optix;
            ls.filterTypeDirect = LightingSettings.FilterType.None;
            ls.denoiserTypeIndirect = LightingSettings.DenoiserType.Optix;
            ls.filterTypeIndirect = LightingSettings.FilterType.Gaussian;
            ls.denoiserTypeAO = LightingSettings.DenoiserType.Optix;
            ls.filterTypeAO = LightingSettings.FilterType.None;
            ls.realtimeGI = false;
            ls.mixedBakeMode = MixedLightingMode.Shadowmask;
            EditorUtility.SetDirty(ls);
            AssetDatabase.SaveAssetIfDirty(ls);

            Lightmapping.lightingSettings = ls;
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            var now = Lightmapping.lightingSettings;
            sb.AppendLine($"assigned: {AssetDatabase.GetAssetPath(now)}; scene saved: {saved}");
            sb.AppendLine($"res {now.lightmapResolution} max {now.lightmapMaxSize} pad {now.lightmapPadding} samples {now.directSampleCount}/{now.indirectSampleCount}/{now.environmentSampleCount} " +
                          $"bounces {now.maxBounces} probeMult {now.lightProbeSampleCountMultiplier} dirMode {now.directionalityMode} ao {now.ao} comp {now.lightmapCompression} " +
                          $"backend {now.lightmapper} mixed {now.mixedBakeMode} realtimeGI {now.realtimeGI} denoise {now.denoiserTypeDirect}/{now.denoiserTypeIndirect}/{now.denoiserTypeAO}");
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/ShadowLighting.report", sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Lighting/Create HQ Shadow Lighting Settings")]
        static void Run()
        {
            var sb = new StringBuilder();
            var scene = EditorSceneManager.GetActiveScene();
            LightingSettings old = Lightmapping.lightingSettings;
            sb.AppendLine($"scene {scene.path}; old settings {AssetDatabase.GetAssetPath(old)}");

            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(NewPath);
            if (ls == null)
            {
                ls = Object.Instantiate(old);
                ls.name = Path.GetFileNameWithoutExtension(NewPath);
                AssetDatabase.CreateAsset(ls, NewPath);
                sb.AppendLine($"created {NewPath}");
            }
            else sb.AppendLine($"updating existing {NewPath}");

            ls.lightmapResolution = 64f;
            ls.lightmapMaxSize = 2048;
            ls.lightmapPadding = 4;
            ls.filteringMode = LightingSettings.FilterMode.Advanced;
            ls.denoiserTypeDirect = LightingSettings.DenoiserType.Optix;
            ls.filterTypeDirect = LightingSettings.FilterType.None;
            ls.denoiserTypeIndirect = LightingSettings.DenoiserType.Optix;
            ls.filterTypeIndirect = LightingSettings.FilterType.Gaussian;
            ls.denoiserTypeAO = LightingSettings.DenoiserType.Optix;
            ls.filterTypeAO = LightingSettings.FilterType.None;
            ls.directSampleCount = 1024;
            ls.indirectSampleCount = 4096;
            ls.environmentSampleCount = 2048;
            ls.maxBounces = 4;
            ls.directionalityMode = LightmapsMode.CombinedDirectional;
            ls.lightProbeSampleCountMultiplier = 8f;
            ls.environmentImportanceSampling = true;
            ls.lightmapCompression = LightmapCompression.HighQuality;
            ls.ao = true;
            ls.aoMaxDistance = 1f;
            ls.aoExponentIndirect = 1f;
            ls.aoExponentDirect = 0.25f;
            EditorUtility.SetDirty(ls);
            AssetDatabase.SaveAssets();

            Lightmapping.lightingSettings = ls;
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);

            var now = Lightmapping.lightingSettings;
            sb.AppendLine($"assigned: {AssetDatabase.GetAssetPath(now)}; scene saved: {saved}");
            sb.AppendLine($"res {now.lightmapResolution} max {now.lightmapMaxSize} pad {now.lightmapPadding} filtering {now.filteringMode} " +
                          $"direct {now.denoiserTypeDirect}/{now.filterTypeDirect} indirect {now.denoiserTypeIndirect}/{now.filterTypeIndirect} " +
                          $"ao {now.ao} {now.denoiserTypeAO}/{now.filterTypeAO} dist {now.aoMaxDistance} ind {now.aoExponentIndirect} dir {now.aoExponentDirect} " +
                          $"samples {now.directSampleCount}/{now.indirectSampleCount}/{now.environmentSampleCount} bounces {now.maxBounces} dirMode {now.directionalityMode} probeMult {now.lightProbeSampleCountMultiplier} envMIS {now.environmentImportanceSampling} comp {now.lightmapCompression} backend {now.lightmapper} mixed {now.mixedBakeMode}");
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/ShadowLighting.report", sb.ToString());
        }
    }
}
