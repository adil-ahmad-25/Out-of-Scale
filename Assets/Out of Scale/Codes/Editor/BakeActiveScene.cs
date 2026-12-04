using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Tools/Out of Scale/Lighting/Bake Status          what is open and whether a bake is running
    // Tools/Out of Scale/Lighting/Bake Final Again     opens OutOfScale Final on its own and bakes it (cancels a running bake first)
    // Both write Temp/ClaudeCommands/Bake.report; the bake appends a line when it finishes and saves the scene.
    public static class BakeActiveScene
    {
        const string FinalScene = "Assets/Out of Scale/OutOfScale Final.unity";
        const string ReportPath = "Temp/ClaudeCommands/Bake.report";

        [MenuItem("Tools/Out of Scale/Lighting/Bake Status")]
        static void Status() => Write(Describe());

        [MenuItem("Tools/Out of Scale/Lighting/Bake Final Again")]
        static void BakeFinal()
        {
            string before = Describe();
            if (Lightmapping.isRunning) Lightmapping.Cancel();
            EditorSceneManager.SaveOpenScenes();
            var s = SceneManager.GetActiveScene();
            if (s.path != FinalScene || SceneManager.sceneCount > 1)
                s = EditorSceneManager.OpenScene(FinalScene, OpenSceneMode.Single);
            Lightmapping.bakeCompleted -= Done;
            Lightmapping.bakeCompleted += Done;
            bool ok = Lightmapping.BakeAsync();
            Write(before + (ok ? $"bake of {s.name} started {System.DateTime.Now:HH:mm:ss}\n" : "bake did NOT start\n"));
        }

        static void Done()
        {
            Lightmapping.bakeCompleted -= Done;
            var s = SceneManager.GetActiveScene();
            EditorSceneManager.SaveScene(s);
            File.AppendAllText(ReportPath, $"bake finished {System.DateTime.Now:HH:mm:ss}, {LightmapSettings.lightmaps.Length} lightmaps, " +
                $"data {AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset)}, {s.name} saved\n");
        }

        static string Describe()
        {
            var open = Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i).name);
            return $"open: {string.Join(", ", open)} (active {SceneManager.GetActiveScene().name}); bake running: {Lightmapping.isRunning}; " +
                   $"lightmaps now {LightmapSettings.lightmaps.Length}; data {AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset)}\n";
        }

        static void Write(string text)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, text);
        }
    }
}
