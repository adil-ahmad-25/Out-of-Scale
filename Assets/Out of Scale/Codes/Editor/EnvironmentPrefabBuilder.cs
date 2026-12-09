using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Packs the art of TongVisualWeek10 (walls, floors, pipes, props, room groups) under one parent and saves it as
    // Assets/Out of Scale/Prefabs/TongVisualWeek10_Art.prefab, so it can be dropped into OutOfScale Final at (0,0,0).
    // Left out: gameplay (anything carrying the game's own scripts, e.g. checkpoints, doors, scanners, fans, magnets,
    // statues), standalone lights, and systems (player, cameras, UI, managers). Nested art prefabs stay linked.
    // The scene is reloaded from disk afterwards, so TongVisualWeek10 itself is not changed.
    public static class EnvironmentPrefabBuilder
    {
        const string ScenePath = "Assets/Out of Scale/TongVisualWeek10.unity";
        const string PrefabPath = "Assets/Out of Scale/Prefabs/TongVisualWeek10_Art.prefab";
        const string ReportPath = "Temp/ClaudeCommands/EnvironmentPrefab.report";

        // Game scripts that only animate decor; objects carrying just these still count as art
        static readonly HashSet<string> CosmeticScripts = new HashSet<string>
        {
            nameof(AutoRotate), nameof(FanBladeSpinner), nameof(PendulumOscillation),
        };

        static readonly string[] SystemRootNames =
        {
            "Player", "Main Camera", "Canvas", "HUD", "GameUI", "EventSystem", "GameManager", "AudioManager",
            "FinalHeroShot", "Unused", "OBS Lights",
        };

        [MenuItem("Tools/Out of Scale/Scene/Build TongVisualWeek10 Art Prefab")]
        static void Build()
        {
            var report = new StringBuilder();
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    if (SceneManager.GetSceneAt(i).isDirty)
                    {
                        Finish($"failed: '{SceneManager.GetSceneAt(i).path}' has unsaved changes. Save it first.");
                        return;
                    }
                }
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            else if (scene.isDirty)
            {
                Finish("failed: TongVisualWeek10 has unsaved changes. Save it first (the tool reloads the scene from disk).");
                return;
            }

            var skippedRoots = new List<string>();
            var removed = new List<string>();
            var keptInsidePrefabs = new List<string>();

            var parent = new GameObject("TongVisualWeek10_Art");
            SceneManager.MoveGameObjectToScene(parent, scene);
            try
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root == parent) continue;
                    if (IsSystem(root) || IsGameplay(root) || IsStandaloneLight(root))
                    {
                        skippedRoots.Add(root.name);
                        continue;
                    }
                    root.transform.SetParent(parent.transform, true);
                }

                // Strip gameplay and standalone lights nested inside the room groups
                foreach (Transform t in parent.GetComponentsInChildren<Transform>(true).Skip(1).ToArray())
                {
                    if (t == null) continue; // destroyed with an ancestor
                    GameObject go = t.gameObject;
                    if (!IsGameplay(go) && !IsStandaloneLight(go) && !IsSystem(go)) continue;

                    bool insidePrefab = PrefabUtility.IsPartOfPrefabInstance(go) && !PrefabUtility.IsOutermostPrefabInstanceRoot(go);
                    if (insidePrefab)
                    {
                        keptInsidePrefabs.Add(PathOf(go, parent.transform));
                        continue;
                    }
                    removed.Add(PathOf(go, parent.transform));
                    Object.DestroyImmediate(go);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
                PrefabUtility.SaveAsPrefabAsset(parent, PrefabPath, out bool ok);
                if (!ok)
                {
                    Finish("failed: could not save " + PrefabPath);
                    return;
                }

                int children = parent.transform.childCount;
                int renderers = parent.GetComponentsInChildren<Renderer>(true).Length;
                report.AppendLine($"ok: saved {PrefabPath}");
                report.AppendLine($"top-level groups/objects in prefab: {children}, renderers: {renderers}");
                report.AppendLine($"\nscene roots left out ({skippedRoots.Count}):");
                foreach (var g in skippedRoots.GroupBy(BaseName).OrderByDescending(g => g.Count()))
                    report.AppendLine($"  {g.Key} x{g.Count()}");
                report.AppendLine($"\nnested gameplay/lights removed ({removed.Count}):");
                foreach (string r in removed) report.AppendLine("  " + r);
                report.AppendLine($"\ngameplay scripts inside art prefabs, kept ({keptInsidePrefabs.Count}):");
                foreach (string k in keptInsidePrefabs) report.AppendLine("  " + k);
            }
            finally
            {
                // Throw away the regrouping: reload the scene exactly as saved
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            AssetDatabase.Refresh();
            Finish(report.ToString());
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
        }

        static void Finish(string text)
        {
            File.WriteAllText(ReportPath, text);
            Debug.Log("[EnvironmentPrefabBuilder]\n" + text);
        }

        static bool IsSystem(GameObject go)
        {
            if (SystemRootNames.Contains(go.name)) return true;
            return go.GetComponent<Camera>() != null
                || go.GetComponent<Canvas>() != null
                || go.GetComponent<EventSystem>() != null;
        }

        // Carries one of the game's own scripts (not just a decor animator)
        static bool IsGameplay(GameObject go)
        {
            foreach (var mb in go.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue; // missing script
                var type = mb.GetType();
                if (type.Assembly.GetName().Name == "Assembly-CSharp" && !CosmeticScripts.Contains(type.Name))
                    return true;
            }
            return false;
        }

        // A light on its own, not a lamp model with a light inside it
        static bool IsStandaloneLight(GameObject go)
        {
            return go.GetComponent<Light>() != null && go.GetComponentInChildren<Renderer>(true) == null;
        }

        static string BaseName(string name)
        {
            int i = name.IndexOf(" (");
            return i > 0 ? name.Substring(0, i) : name;
        }

        static string PathOf(GameObject go, Transform stop)
        {
            var parts = new List<string>();
            for (Transform t = go.transform; t != null && t != stop; t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }
    }
}
