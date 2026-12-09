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
    // Tools/Out of Scale/Lighting/Copy Final Lit Settings To Final (and Bake)
    // Makes "OutOfScale Final" light like "OutOfScale Final Lit":
    //   1. copies the scene-wide lighting from Final Lit: skybox, sun, ambient (source, colours, intensity), fog,
    //      reflections (source, resolution, bounces, intensity, cubemap) and the Lighting Settings asset (bake settings);
    //   2. saves Final, opens it on its own (open scenes are saved first) and starts a lightmap bake.
    // The bake runs in the background (Unity's progress bar); Temp/ClaudeCommands/LightingCopy.report says when it's done.
    public static class LightingCopy
    {
        const string LitScene = "Assets/Out of Scale/OutOfScale Final Lit.unity";
        const string FinalScene = "Assets/Out of Scale/OutOfScale Final.unity";
        const string ReportPath = "Temp/ClaudeCommands/LightingCopy.report";

        [MenuItem("Tools/Out of Scale/Lighting/Copy Final Lit Settings To Final (and Bake)")]
        static void Run() => Copy(true);

        [MenuItem("Tools/Out of Scale/Lighting/Copy Final Lit Settings To Final (no Bake)")]
        static void RunNoBake() => Copy(false);

        static void Copy(bool bake)
        {
            var sb = new StringBuilder();
            EditorSceneManager.SaveOpenScenes();

            var lit = Open(LitScene);
            var fin = Open(FinalScene);

            // read Final Lit's settings (RenderSettings belong to the active scene)
            SceneManager.SetActiveScene(lit);
            var skybox = RenderSettings.skybox;
            string sunName = RenderSettings.sun != null ? RenderSettings.sun.name : null;
            var ambientMode = RenderSettings.ambientMode;
            Color sky = RenderSettings.ambientSkyColor, eq = RenderSettings.ambientEquatorColor, gr = RenderSettings.ambientGroundColor;
            Color amb = RenderSettings.ambientLight;
            float ambInt = RenderSettings.ambientIntensity;
            var ambProbe = RenderSettings.ambientProbe;
            bool fog = RenderSettings.fog; var fogMode = RenderSettings.fogMode; Color fogColor = RenderSettings.fogColor;
            float fogDensity = RenderSettings.fogDensity, fogStart = RenderSettings.fogStartDistance, fogEnd = RenderSettings.fogEndDistance;
            var reflMode = RenderSettings.defaultReflectionMode; int reflRes = RenderSettings.defaultReflectionResolution;
            int bounces = RenderSettings.reflectionBounces; float reflInt = RenderSettings.reflectionIntensity;
            var cubemap = RenderSettings.customReflectionTexture;
            Color shadowColor = RenderSettings.subtractiveShadowColor;
            Lightmapping.TryGetLightingSettings(out var lightingSettings);

            // write them into Final
            SceneManager.SetActiveScene(fin);
            RenderSettings.skybox = skybox;
            RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientSkyColor = sky; RenderSettings.ambientEquatorColor = eq; RenderSettings.ambientGroundColor = gr;
            RenderSettings.ambientLight = amb;
            RenderSettings.ambientIntensity = ambInt;
            RenderSettings.ambientProbe = ambProbe;
            RenderSettings.fog = fog; RenderSettings.fogMode = fogMode; RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = fogDensity; RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd;
            RenderSettings.defaultReflectionMode = reflMode; RenderSettings.defaultReflectionResolution = reflRes;
            RenderSettings.reflectionBounces = bounces; RenderSettings.reflectionIntensity = reflInt;
            RenderSettings.customReflectionTexture = cubemap;
            RenderSettings.subtractiveShadowColor = shadowColor;
            if (lightingSettings != null) Lightmapping.lightingSettings = lightingSettings;

            // the sun: the light with the same name in Final (it came across inside == LIGHTING ==)
            Light sun = null;
            if (sunName != null)
                sun = fin.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true))
                         .Where(l => l.name == sunName && l.type == LightType.Directional).FirstOrDefault()
                      ?? fin.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).FirstOrDefault(l => l.name == sunName);
            RenderSettings.sun = sun;

            sb.AppendLine($"skybox {(skybox ? skybox.name : "none")}, ambient {ambientMode} x{ambInt}, fog {(fog ? fogMode + " " + fogDensity : "off")}, " +
                          $"reflections {reflMode} {reflRes} x{reflInt}, lighting settings {(lightingSettings ? lightingSettings.name : "none")}, " +
                          $"sun {(sun ? sun.name : sunName == null ? "none" : sunName + " NOT FOUND in Final")}");
            int lights = fin.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).Count();
            sb.AppendLine($"Final has {lights} lights");

            EditorSceneManager.MarkSceneDirty(fin);
            EditorSceneManager.SaveScene(fin);
            sb.AppendLine("Final saved");

            if (bake)
            {
                // bake Final on its own: other open scenes would be baked together with it
                EditorSceneManager.OpenScene(FinalScene, OpenSceneMode.Single);
                Lightmapping.bakeCompleted -= Done;
                Lightmapping.bakeCompleted += Done;
                bool started = Lightmapping.BakeAsync();
                sb.AppendLine(started ? $"bake started {System.DateTime.Now:HH:mm:ss}" : "bake did NOT start");
            }
            Write(sb.ToString());
        }

        static void Done()
        {
            Lightmapping.bakeCompleted -= Done;
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            File.AppendAllText(ReportPath, $"bake finished {System.DateTime.Now:HH:mm:ss}, {LightmapSettings.lightmaps.Length} lightmaps, scene saved\n");
        }

        static Scene Open(string path)
        {
            var s = SceneManager.GetSceneByPath(path);
            return s.IsValid() && s.isLoaded ? s : EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        static void Write(string text)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, text);
        }
    }
}
