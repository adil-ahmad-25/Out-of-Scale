using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale.SceneMerge
{
    /// <summary>Tools > Out of Scale > Merge Scenes. Choose two scenes and merge. Every decision and fix is automatic.</summary>
    public sealed class SceneMergeWindow : EditorWindow
    {
        SceneAsset baseAsset;
        SceneAsset otherAsset;
        bool otherLighting;

        string message;
        MessageType messageType;
        MergeResult result;
        string outputPath;
        Vector2 scroll;

        [MenuItem("Tools/Out of Scale/Merge Scenes")]
        static void Open()
        {
            GetWindow<SceneMergeWindow>("Scene Merge").minSize = new Vector2(560, 420);
        }

        void OnGUI()
        {
            EditorGUILayout.Space(4);
            baseAsset = (SceneAsset)EditorGUILayout.ObjectField(new GUIContent("Base scene", "Decides the layout. Kept whole."), baseAsset, typeof(SceneAsset), false);
            otherAsset = (SceneAsset)EditorGUILayout.ObjectField(new GUIContent("Other scene", "Its dressing and look are added to the base scene."), otherAsset, typeof(SceneAsset), false);
            EditorGUILayout.LabelField("The base scene decides the layout. The other scene's dressing and look are added on top, moved along with any room the base scene moved. Overlaps and blocked routes are fixed automatically.", EditorStyles.wordWrappedMiniLabel);

            otherLighting = EditorGUILayout.ToggleLeft("Use the other scene's lighting, skybox and fog", otherLighting);

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Swap", GUILayout.Height(28), GUILayout.Width(70)))
                {
                    SceneAsset held = baseAsset;
                    baseAsset = otherAsset;
                    otherAsset = held;
                }
                using (new EditorGUI.DisabledScope(baseAsset == null || otherAsset == null || baseAsset == otherAsset))
                    if (GUILayout.Button("Merge", GUILayout.Height(28))) Merge();
            }
            if (baseAsset != null && baseAsset == otherAsset)
                EditorGUILayout.HelpBox("Choose two different scenes.", MessageType.Warning);

            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, messageType);
            if (result != null) DrawResult();
        }

        void Merge()
        {
            string basePath = AssetDatabase.GetAssetPath(baseAsset);
            string otherPath = AssetDatabase.GetAssetPath(otherAsset);

            // The merge reads the files on disk, so unsaved edits in an open scene would be missed.
            foreach (string path in new[] { basePath, otherPath })
            {
                Scene open = SceneManager.GetSceneByPath(path);
                if (open.IsValid() && open.isDirty)
                {
                    message = "Save " + Path.GetFileName(path) + " first. It has unsaved changes.";
                    messageType = MessageType.Warning;
                    result = null;
                    return;
                }
            }

            string folder = Path.GetDirectoryName(basePath).Replace('\\', '/');
            string output = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + Path.GetFileNameWithoutExtension(basePath) + "_Merged.unity");

            message = null;
            result = null;
            try
            {
                result = SceneMergeRunner.Run(basePath, otherPath, output, otherLighting);
                outputPath = output;
                scroll = Vector2.zero;
            }
            catch (Exception e) when (e is SceneParseException || e is MergeValidationException || e is InvalidOperationException || e is IOException)
            {
                message = e.Message;
                messageType = MessageType.Error;
                if (e is MergeValidationException v)
                    foreach (string issue in v.Issues.Take(20)) Debug.LogError("[Scene Merge] " + issue);
            }
            GUIUtility.ExitGUI();
        }

        void DrawResult()
        {
            EditorGUILayout.Space(6);
            bool clean = result.MissingReferences == 0 && result.StillBuried == 0 && result.StillOverlapping == 0;
            string saved = "Saved " + outputPath + ".";
            if (result.NeedsRebake) saved += " This scene has baked data, so rebake lighting and NavMesh.";
            EditorGUILayout.HelpBox(saved + (clean ? " All checks passed." : " Some checks found problems, listed below."), clean ? MessageType.Info : MessageType.Warning);

            scroll = EditorGUILayout.BeginScrollView(scroll);
            Heading("Merged");
            Row("Objects matched", (result.MatchedById + result.MatchedByPlace).ToString());
            Row("Objects added", result.ObjectsAdded.ToString());
            Row("Moved along with their room", result.ObjectsMovedWithRoom.ToString());
            Row("Settings taken from the other scene", result.SettingsFromOther.ToString());
            Row("Rooms fitted", result.RoomsFitted.ToString());
            Row("Walls replaced", result.WallsReplaced.ToString());
            if (result.WallsKept.Count > 0) Row("Walls kept because something refers to them", result.WallsKept.Count.ToString());
            if (result.WallsRefused.Count > 0) Row("Walls refused (would lose something)", result.WallsRefused.Count.ToString());
            if (result.SkippedNotes.Count > 0) Row("Room changes skipped", result.SkippedNotes.Count.ToString());

            Heading("Fixed automatically, over " + result.Rounds + " rounds of checking");
            Row("Moved clear of walls and solid objects", result.MovedClear.ToString());
            Row("Settled back onto a floor or ceiling", result.Settled.ToString());
            Row("Flickering surfaces separated", result.FlickerFixed.ToString());
            Row("Removed to reopen a blocked route", result.RoutesRepaired.ToString());
            Row("Left out", result.LeftOut.Count.ToString());
            foreach (IGrouping<LeftOutReason, LeftOutObject> g in result.LeftOut.GroupBy(o => o.Reason).OrderByDescending(g => g.Count()))
                EditorGUILayout.LabelField("     " + g.Count() + ": " + LeftOutText.For(g.Key), EditorStyles.miniLabel);

            Heading("Final checks");
            EditorGUILayout.LabelField(result.RouteSummary, EditorStyles.wordWrappedMiniLabel);
            Row("Missing scripts or prefabs", result.MissingReferences.ToString());
            Row("Still mostly inside something solid", result.StillBuried.ToString());
            Row("Still overlapping more than in the other scene", result.StillOverlapping.ToString());

            if (result.RoomMoves.Count > 0)
            {
                Heading("Room moves found");
                foreach (RoomMove m in result.RoomMoves)
                    EditorGUILayout.LabelField("Shift " + m.Shift + ": " + m.ObjectsLinedUp + " objects lined up, " + m.DressingMoved + " added objects moved", EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Open report", GUILayout.Height(28)))
                    EditorUtility.OpenWithDefaultApp(Path.GetFullPath(Path.ChangeExtension(outputPath, null) + ".merge-report.txt"));
                if (GUILayout.Button("Open new scene", GUILayout.Height(28)) && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    EditorSceneManager.OpenScene(outputPath);
            }
        }

        static void Heading(string text)
        {
            EditorGUILayout.Space(4);
            GUILayout.Label(text, EditorStyles.boldLabel);
        }

        static void Row(string label, string value)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(label, GUILayout.Width(300));
                GUILayout.Label(value);
            }
        }
    }

    /// <summary>
    /// Opens scenes in a headless editor and counts what Unity could not load, to confirm a merged scene really works.
    /// Unity -batchmode -quit -projectPath . -executeMethod OutOfScale.SceneMerge.SceneMergeVerify.Run -verifyScenes "Assets/A.unity;Assets/B.unity"
    /// </summary>
    public static class SceneMergeVerify
    {
        public static void Run()
        {
            string[] args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-verifyScenes");
            if (at < 0 || at + 1 >= args.Length)
            {
                Debug.LogError("[SceneMergeVerify] Pass -verifyScenes \"Assets/A.unity;Assets/B.unity\".");
                EditorApplication.Exit(1);
                return;
            }

            foreach (string path in args[at + 1].Split(';')) OpenAndReport(path.Trim());
            EditorApplication.Exit(0);
        }

        /// <summary>Counts what Unity could not load in the scene that is open now.</summary>
        [MenuItem("Tools/Out of Scale/Check Open Scene For Missing References")]
        static void CheckOpenScene()
        {
            Debug.Log(Report(SceneManager.GetActiveScene()));
        }

        static void OpenAndReport(string path)
        {
            int errors = 0;
            string firstError = "";
            Application.LogCallback watch = (text, stack, type) =>
            {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                if (errors == 0) firstError = text;
                errors++;
            };

            Application.logMessageReceived += watch;
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            Application.logMessageReceived -= watch;

            Debug.Log(Report(scene) + " loadErrors=" + errors + (errors > 0 ? " first=\"" + firstError + "\"" : ""));
        }

        static string Report(Scene scene)
        {
            int objects = 0, missingScripts = 0, missingPrefabs = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    objects++;
                    missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                    if (PrefabUtility.IsPrefabAssetMissing(t.gameObject)) missingPrefabs++;
                }

            return "[Scene Merge] " + scene.path + ": roots=" + scene.rootCount + " objects=" + objects
                + " missingScripts=" + missingScripts + " missingPrefabs=" + missingPrefabs;
        }
    }
}
