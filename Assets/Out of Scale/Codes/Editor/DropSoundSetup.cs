using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Puts ContainerDropSound (container_drop thud on impact) on every MoveableObject:
    // prefabs under Assets/Out of Scale first, then loose objects in every scene there.
    public static class DropSoundSetup
    {
        const string Root = "Assets/Out of Scale";
        const string ReportPath = "Temp/drop_sound_report.txt";

        [MenuItem("Tools/Out of Scale/Audio/Add Drop Sound To Moveable Objects")]
        static void Run()
        {
            var report = new StringBuilder();
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            string startScene = EditorSceneManager.GetActiveScene().path;

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                int added = AddTo(root, report, path);
                if (added > 0)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    report.AppendLine($"{path}: added {added}");
                }
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.SaveAssets();

            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { Root }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int added = 0;
                foreach (GameObject go in scene.GetRootGameObjects())
                    added += AddTo(go, report, path);
                if (added > 0)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                    report.AppendLine($"{path}: added {added}");
                }
            }

            if (!string.IsNullOrEmpty(startScene))
                EditorSceneManager.OpenScene(startScene, OpenSceneMode.Single);
            System.IO.File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[DropSoundSetup]\n" + report);
        }

        static int AddTo(GameObject root, StringBuilder report, string where)
        {
            int added = 0;
            foreach (var m in root.GetComponentsInChildren<MoveableObject>(true))
            {
                if (m.GetComponent<ContainerDropSound>() != null)
                    continue;
                // ContainerDropSound requires a Rigidbody; don't silently add one
                if (m.GetComponent<Rigidbody>() == null)
                {
                    report.AppendLine($"{where}: skipped {m.name} (no Rigidbody)");
                    continue;
                }
                m.gameObject.AddComponent<ContainerDropSound>(); // defaults to the container_drop sound
                added++;
            }
            return added;
        }
    }
}
