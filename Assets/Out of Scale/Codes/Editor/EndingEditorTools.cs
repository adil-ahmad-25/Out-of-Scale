using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Small helpers shared by the ending builders (EndingBuilder, MenuCreditsBuilder).
    static class EndingEditorTools
    {
        public const string ReportFolder = "Temp/ClaudeCommands";

        public static IEnumerable<T> Components<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true));

        public static T GetOrAdd<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            return c != null ? c : go.AddComponent<T>();
        }

        public static string PathOf(Transform t) => t.parent != null ? PathOf(t.parent) + "/" + t.name : t.name;

        public static GameObject FindRoot(Scene scene, string name) =>
            scene.GetRootGameObjects().FirstOrDefault(r => r.name == name);

        public static GameObject NewRoot(Scene scene, string name, params System.Type[] components)
        {
            var go = new GameObject(name, components);
            SceneManager.MoveGameObjectToScene(go, scene);
            return go;
        }

        public static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        // Returns the scene at path, opening it first if needed. Refuses (returns an invalid scene) when that would
        // close a scene with unsaved changes, so nothing else is ever saved or lost.
        public static Scene OpenScene(string path, StringBuilder log)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                log.AppendLine("Stop Play mode first.");
                return default;
            }

            var scene = SceneManager.GetSceneByPath(path);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var open = SceneManager.GetSceneAt(i);
                    if (open.isDirty)
                    {
                        log.AppendLine($"Scene '{open.name}' has unsaved changes; save it or open {path} yourself, then run this again.");
                        return default;
                    }
                }
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                log.AppendLine("Opened " + path);
            }
            SceneManager.SetActiveScene(scene);
            return scene;
        }

        public static void Report(string tag, StringBuilder log)
        {
            Directory.CreateDirectory(ReportFolder);
            File.WriteAllText($"{ReportFolder}/{tag}.report", log.ToString());
            Debug.Log($"[{tag}]\n{log}");
        }
    }
}
