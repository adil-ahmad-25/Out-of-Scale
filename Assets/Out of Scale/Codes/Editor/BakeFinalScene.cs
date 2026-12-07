using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Bakes the Final level with its own Lighting Settings. Saves the scene first; changes no lights or materials.
    public static class BakeFinalScene
    {
        const string SettingsPath = "Assets/Out of Scale/Lighting/OutOfScale Final.lighting";

        [MenuItem("Tools/Out of Scale/Lighting/Bake Final Scene (Saves First)")]
        static void Bake()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(SettingsPath);
            if (scene.name != "OutOfScale Final" || settings == null || Lightmapping.isRunning)
            {
                Debug.LogWarning($"[BakeFinalScene] not started: scene '{scene.name}', settings found {settings != null}, already baking {Lightmapping.isRunning}");
                return;
            }
            Lightmapping.lightingSettings = settings;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            LightingSetup.StartBake(scene, report);
            Debug.Log("[BakeFinalScene]\n" + report);
        }
    }
}
