using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Sorts the loose root objects of the open scene into folders so the hierarchy reads at a glance:
    //   Player, managers and UI stay at the root on top (DontDestroyOnLoad only works on root objects),
    //   then [Lighting] [Level] [Pipes & Machinery] [Props] [Interactables] [Puzzles & Triggers] [Audio] [Misc].
    // Inside a folder, three or more copies of one thing ("Wall", "Wall (1)"...) get their own subfolder,
    // and everything is sorted by name with numbers in order. Folders sit at the origin, so nothing moves.
    // Objects already inside a folder or group are left alone, so it's safe to run again after adding things.
    // One Undo step; the scene is saved unless it already had unsaved edits.
    public static class SceneTidy
    {
        const string ReportPath = "Temp/ClaudeCommands/SceneTidy.report";
        const int SubfolderMin = 3;

        static readonly string[] Folders =
        {
            "[Lighting]", "[Level]", "[Pipes & Machinery]", "[Props]", "[Interactables]",
            "[Puzzles & Triggers]", "[Audio]", "[Misc]",
        };

        // Root objects that stay at the root, in this order, above the folders
        static readonly string[] SystemOrder = { "Player", "GameManager", "AudioManager", "GameUI", "HUD", "EventSystem" };

        static readonly System.Type[] InteractableTypes =
            { typeof(ResizableObject), typeof(MoveableObject), typeof(Rigidbody) };

        static readonly System.Type[] PuzzleTypes =
        {
            // global:: because UnityEngine has its own WindZone
            typeof(Checkpoint), typeof(SpikeTrap), typeof(GoalPad), typeof(BouncePad), typeof(global::WindZone),
            typeof(Magnet), typeof(WeightPlate), typeof(MazeGoal), typeof(PortalTeleporter), typeof(PortalCamera),
            typeof(ReleaseHeldObjectZone), typeof(FanBladeSpinner),
        };

        static readonly Regex Pipes = new Regex(@"pipe|valve|gauge|tank|vent|fan|distiller|boiler", RegexOptions.IgnoreCase);
        static readonly Regex Structure = new Regex(
            @"wall|floor|ceiling|skirting|stair|door|window|post|beam|roof|pillar|column|blocker|^cube\b|perim|area|lvl|standard",
            RegexOptions.IgnoreCase);
        static readonly Regex Numbered = new Regex(@"^(.*?)(?:\s*\((\d+)\))?$");

        [MenuItem("Tools/Out of Scale/Scene/Tidy Hierarchy")]
        public static void TidyActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            var report = new StringBuilder();
            bool wasDirty = scene.isDirty;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Tidy Hierarchy");
            int undoGroup = Undo.GetCurrentGroup();

            var roots = scene.GetRootGameObjects();
            var folders = new Dictionary<string, Transform>();
            foreach (var go in roots.Where(r => Folders.Contains(r.name)))
                folders[go.name] = go.transform;

            var moved = new Dictionary<string, List<Transform>>();
            foreach (GameObject go in roots)
            {
                if (Folders.Contains(go.name) || IsSystem(go) || IsUserGroup(go))
                    continue;
                string folder = Classify(go);
                if (!moved.TryGetValue(folder, out var list)) moved[folder] = list = new List<Transform>();
                list.Add(go.transform);
            }

            foreach (string name in Folders)
            {
                if (!moved.TryGetValue(name, out var items)) continue;
                Transform folder = GetFolder(scene, folders, name);
                foreach (Transform t in items)
                    Undo.SetTransformParent(t, folder, true, "Tidy Hierarchy");
                report.AppendLine($"{name}: +{items.Count}");
            }

            // Group copies inside each folder, then sort
            foreach (Transform folder in folders.Values)
            {
                GroupCopies(folder);
                SortChildren(folder);
            }

            OrderRoots(scene, folders);
            Undo.CollapseUndoOperations(undoGroup);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!wasDirty)
            {
                EditorSceneManager.SaveScene(scene);
                report.AppendLine($"{scene.name}: saved");
            }
            else
                report.AppendLine($"{scene.name}: had unsaved edits, so it was left for you to save");

            int rootCount = scene.GetRootGameObjects().Length;
            report.Insert(0, $"{scene.name}: {roots.Length} root objects -> {rootCount}\n");
            Finish(report);
        }

        // Same as Ctrl+S on the active scene, for tools outside Unity
        [MenuItem("Tools/Out of Scale/Scene/Save Active Scene")]
        public static void SaveActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            bool saved = EditorSceneManager.SaveScene(scene);
            Finish(new StringBuilder($"{scene.name}: {(saved ? "saved" : "save failed")}\n"));
        }

        // Turns the GameUI root (HUD, hints, pause menu) back on in the active scene. Leaves saving to you.
        [MenuItem("Tools/Out of Scale/Scene/Enable GameUI")]
        public static void EnableGameUI()
        {
            Scene scene = SceneManager.GetActiveScene();
            var report = new StringBuilder();
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name != "GameUI") continue;
                if (go.activeSelf) { report.AppendLine($"{scene.name}: GameUI was already on"); continue; }
                Undo.RecordObject(go, "Enable GameUI");
                go.SetActive(true);
                EditorSceneManager.MarkSceneDirty(scene);
                report.AppendLine($"{scene.name}: GameUI switched on (not saved)");
            }
            if (report.Length == 0) report.AppendLine($"{scene.name}: no root GameUI found");
            Finish(report);
        }

        static bool IsSystem(GameObject go) =>
            SystemOrder.Contains(go.name) ||
            go.GetComponentInChildren<FPSController>(true) != null ||
            go.GetComponent<AudioManager>() != null ||
            go.GetComponent<CheckpointManager>() != null ||
            go.GetComponent<Canvas>() != null ||
            go.GetComponent<UnityEngine.EventSystems.EventSystem>() != null;

        // An empty object someone made to hold part of the level by hand (Area1, Unused...): theirs to keep.
        // A holder of nothing but lights is the exception and goes to [Lighting].
        static bool IsUserGroup(GameObject go) =>
            go.transform.childCount > 0 &&
            go.GetComponents<Component>().Length == 1 &&
            !PrefabUtility.IsAnyPrefabInstanceRoot(go) &&
            !OnlyLights(go);

        static bool OnlyLights(GameObject go)
        {
            var children = go.GetComponentsInChildren<Transform>(true).Where(t => t != go.transform).ToArray();
            return children.Length > 0 && children.All(t => t.GetComponent<Light>() != null || t.childCount > 0);
        }

        static string Classify(GameObject go)
        {
            if (go.GetComponent<Light>() != null || go.GetComponent<LightProbeGroup>() != null ||
                go.GetComponent<ReflectionProbe>() != null || OnlyLights(go))
                return "[Lighting]";
            if (InteractableTypes.Any(t => go.GetComponentInChildren(t, true) != null))
                return "[Interactables]";
            if (PuzzleTypes.Any(t => go.GetComponentInChildren(t, true) != null))
                return "[Puzzles & Triggers]";
            if (go.GetComponent<SoundEmitter>() != null || (go.GetComponent<AudioSource>() != null && go.GetComponent<Renderer>() == null))
                return "[Audio]";

            string name = BaseName(go.name);
            if (Pipes.IsMatch(name)) return "[Pipes & Machinery]";
            if (Structure.IsMatch(name)) return "[Level]";
            if (go.GetComponentInChildren<Renderer>(true) != null) return "[Props]";
            return "[Misc]";
        }

        static Transform GetFolder(Scene scene, Dictionary<string, Transform> folders, string name)
        {
            if (folders.TryGetValue(name, out var t)) return t;
            var go = new GameObject(name);
            SceneManager.MoveGameObjectToScene(go, scene);
            Undo.RegisterCreatedObjectUndo(go, "Tidy Hierarchy");
            folders[name] = go.transform;
            return go.transform;
        }

        static void GroupCopies(Transform folder)
        {
            var loose = folder.Cast<Transform>()
                .Where(t => !IsSubfolder(t))
                .GroupBy(t => BaseName(t.name))
                .Where(g => g.Count() >= SubfolderMin)
                .ToList();
            foreach (var group in loose)
            {
                Transform sub = folder.Cast<Transform>().FirstOrDefault(t => IsSubfolder(t) && t.name == group.Key);
                if (sub == null)
                {
                    var go = new GameObject(group.Key);
                    Undo.RegisterCreatedObjectUndo(go, "Tidy Hierarchy");
                    Undo.SetTransformParent(go.transform, folder, false, "Tidy Hierarchy");
                    sub = go.transform;
                }
                foreach (Transform t in group)
                    Undo.SetTransformParent(t, sub, true, "Tidy Hierarchy");
                SortChildren(sub);
            }
        }

        static bool IsSubfolder(Transform t) =>
            t.childCount > 0 && t.GetComponents<Component>().Length == 1 && !PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject);

        // Subfolders first, then everything else; names A-Z with "(2)" before "(10)"
        static void SortChildren(Transform parent)
        {
            var sorted = parent.Cast<Transform>()
                .OrderBy(t => IsSubfolder(t) ? 0 : 1)
                .ThenBy(t => BaseName(t.name), System.StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => Number(t.name))
                .ToList();
            for (int i = 0; i < sorted.Count; i++)
            {
                if (sorted[i].GetSiblingIndex() == i) continue;
                Undo.RegisterFullObjectHierarchyUndo(parent.gameObject, "Tidy Hierarchy");
                sorted[i].SetSiblingIndex(i);
            }
        }

        // Systems on top in a fixed order, then the folders, then the hand-made groups
        static void OrderRoots(Scene scene, Dictionary<string, Transform> folders)
        {
            var roots = scene.GetRootGameObjects().Select(g => g.transform).ToList();
            int Rank(Transform t)
            {
                int s = System.Array.IndexOf(SystemOrder, t.name);
                if (s >= 0) return s;
                if (IsSystem(t.gameObject)) return SystemOrder.Length;
                int f = System.Array.IndexOf(Folders, t.name);
                if (f >= 0) return 100 + f;
                return t.name == "Unused" ? 300 : 200;
            }
            var ordered = roots.OrderBy(Rank).ThenBy(t => t.name, System.StringComparer.OrdinalIgnoreCase).ToList();
            for (int i = 0; i < ordered.Count; i++)
                if (ordered[i].GetSiblingIndex() != i)
                    ordered[i].SetSiblingIndex(i);
        }

        static string BaseName(string name) => Numbered.Match(name).Groups[1].Value.Trim();

        static int Number(string name)
        {
            var g = Numbered.Match(name).Groups[2];
            return g.Success ? int.Parse(g.Value) : -1;
        }

        static void Finish(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[SceneTidy]\n" + report);
        }
    }
}
