using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale.SceneMerge
{
    /// <summary>Tools > Out of Scale > Merge Scenes. Unity's front end for the shared merge engine in Core/.</summary>
    public sealed class SceneMergeWindow : EditorWindow
    {
        enum Step { Choose, Unsure, Review }

        const int PageSize = 40;

        static readonly string[] ActionLabels =
        {
            "Choose...",
            "Same object: keep the base copy",
            "Same object: merge changes",
            "Different objects: add as new",
        };
        static readonly string[] DefaultLabels =
        {
            "Look from the other scene, the rest from the base",
            "Keep the base scene's value",
            "Use the other scene's value",
        };
        static readonly string[] ChoiceLabels = { "Keep base", "Use other" };
        static readonly string[] BaseLabels = { "Scene A is the base", "Scene B is the base" };

        SceneAsset sceneA;
        SceneAsset sceneB;
        int baseIndex;
        DifferenceDefault differenceDefault = DifferenceDefault.LookFromOtherRestFromBase;
        bool otherLighting;

        Step step = Step.Choose;
        SceneMerger merger;
        string basePath;
        string otherPath;
        Task running;
        Action onFinished;
        string runningMessage;
        string message;
        MessageType messageType;

        Vector2 scroll;
        int page;
        int bulkAction = (int)UnsureAction.SameObjectKeepBase;
        string filter = "";
        List<DifferenceItem> shown = new List<DifferenceItem>();

        [MenuItem("Tools/Out of Scale/Merge Scenes")]
        static void Open()
        {
            GetWindow<SceneMergeWindow>("Scene Merge").minSize = new Vector2(760, 420);
        }

        void Update()
        {
            if (running == null || !running.IsCompleted) return;

            Task finished = running;
            Action next = onFinished;
            running = null;
            onFinished = null;
            runningMessage = null;

            if (finished.IsFaulted)
            {
                Exception e = finished.Exception.GetBaseException();
                SetMessage(e.Message, MessageType.Error);
                if (e is MergeValidationException v)
                    foreach (string issue in v.Issues.Take(20)) Debug.LogError("[Scene Merge] " + issue);
            }
            else
            {
                next?.Invoke();
            }
            Repaint();
        }

        void Run(string description, Action work, Action finished)
        {
            runningMessage = description;
            message = null;
            onFinished = finished;
            running = Task.Run(work);
        }

        void SetMessage(string text, MessageType type)
        {
            message = text;
            messageType = type;
        }

        void OnGUI()
        {
            if (running != null)
            {
                EditorGUILayout.Space(20);
                EditorGUILayout.HelpBox(runningMessage, MessageType.Info);
                Repaint();
                return;
            }

            // A script recompile keeps this window open but loses the merge in progress.
            if (step != Step.Choose && merger == null) step = Step.Choose;

            GUILayout.Label(StepTitle(), EditorStyles.boldLabel);
            if (message != null) EditorGUILayout.HelpBox(message, messageType);

            switch (step)
            {
                case Step.Choose: DrawChoose(); break;
                case Step.Unsure: DrawUnsure(); break;
                case Step.Review: DrawReview(); break;
            }
        }

        string StepTitle()
        {
            switch (step)
            {
                case Step.Choose: return "1 of 3: Choose scenes";
                case Step.Unsure: return "2 of 3: Decide unsure objects";
                default: return "3 of 3: Review and save";
            }
        }

        // ---------------------------------------------------------------- step 1

        void DrawChoose()
        {
            sceneA = (SceneAsset)EditorGUILayout.ObjectField("Scene A", sceneA, typeof(SceneAsset), false);
            sceneB = (SceneAsset)EditorGUILayout.ObjectField("Scene B", sceneB, typeof(SceneAsset), false);

            EditorGUILayout.Space();
            GUILayout.Label("Base scene", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("The base scene is kept whole. Whatever the other scene has extra is added on top.", EditorStyles.wordWrappedMiniLabel);
            baseIndex = GUILayout.Toolbar(baseIndex, BaseLabels);

            EditorGUILayout.Space();
            GUILayout.Label("Options", EditorStyles.boldLabel);
            differenceDefault = (DifferenceDefault)EditorGUILayout.Popup("When a setting differs", (int)differenceDefault, DefaultLabels);
            otherLighting = EditorGUILayout.ToggleLeft("Use the other scene's lighting, skybox and fog", otherLighting);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(sceneA == null || sceneB == null || sceneA == sceneB))
                if (GUILayout.Button("Analyze", GUILayout.Height(28))) Analyze();
            if (sceneA != null && sceneA == sceneB)
                EditorGUILayout.HelpBox("Choose two different scenes.", MessageType.Warning);
        }

        void Analyze()
        {
            string a = AssetDatabase.GetAssetPath(sceneA);
            string b = AssetDatabase.GetAssetPath(sceneB);
            basePath = baseIndex == 0 ? a : b;
            otherPath = baseIndex == 0 ? b : a;

            // The merge reads the files on disk, so unsaved edits in an open scene would be missed.
            foreach (string path in new[] { basePath, otherPath })
            {
                Scene open = SceneManager.GetSceneByPath(path);
                if (open.IsValid() && open.isDirty)
                {
                    SetMessage("Save " + Path.GetFileName(path) + " first. It has unsaved changes.", MessageType.Warning);
                    return;
                }
            }

            string baseFull = Path.GetFullPath(basePath);
            string otherFull = Path.GetFullPath(otherPath);
            var options = new MergeOptions { DifferenceDefault = differenceDefault, UseOtherLighting = otherLighting };
            SceneMerger result = null;
            Run("Reading and comparing the scenes...",
                () => result = SceneMerger.Analyze(SceneFile.Load(baseFull), SceneFile.Load(otherFull), options),
                () =>
                {
                    merger = result;
                    page = 0;
                    scroll = Vector2.zero;
                    if (merger.Unsure.Count > 0) step = Step.Unsure;
                    else GoToReview();
                });
        }

        // ---------------------------------------------------------------- step 2

        void DrawUnsure()
        {
            EditorGUILayout.LabelField("These objects in the other scene look like objects in the base scene, but the tool cannot be sure. Choose what to do with each one.", EditorStyles.wordWrappedMiniLabel);

            int undecided = merger.Unsure.Count(u => u.Action == UnsureAction.Undecided);
            EditorGUILayout.LabelField(merger.Unsure.Count + " unsure, " + undecided + " still to decide");

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Set all undecided to:", GUILayout.Width(130));
                bulkAction = EditorGUILayout.Popup(bulkAction - 1, ActionLabels.Skip(1).ToArray(), GUILayout.Width(240)) + 1;
                if (GUILayout.Button("Apply", GUILayout.Width(70))) merger.SetRemainingUnsure((UnsureAction)bulkAction);
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (UnsureItem item in merger.Unsure.Skip(page * PageSize).Take(PageSize))
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(item.Other.ToString(), EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(item.Reason + ".  Components: " + item.Other.Components, EditorStyles.wordWrappedMiniLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        string[] names = item.Candidates.Select(c => c.ToString().Replace("/", "\\")).ToArray();
                        GUILayout.Label("Might be:", GUILayout.Width(60));
                        item.CandidateIndex = EditorGUILayout.Popup(item.CandidateIndex, names);
                        item.Action = (UnsureAction)EditorGUILayout.Popup((int)item.Action, ActionLabels, GUILayout.Width(240));
                    }
                }
            }
            EditorGUILayout.EndScrollView();
            DrawPager(merger.Unsure.Count);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Back", GUILayout.Height(28), GUILayout.Width(100))) Restart();
                if (GUILayout.Button("Next", GUILayout.Height(28))) GoToReview();
            }
        }

        void Restart()
        {
            step = Step.Choose;
            merger = null;
            message = null;
            scroll = Vector2.zero;
        }

        void GoToReview()
        {
            List<string> problems = merger.DecisionProblems();
            if (problems.Count > 0)
            {
                SetMessage(problems[0], MessageType.Warning);
                return;
            }

            Run("Comparing shared objects...", () => merger.ComputeDifferences(), () =>
            {
                step = Step.Review;
                page = 0;
                scroll = Vector2.zero;
                filter = "";
                RefreshShown();
            });
        }

        // ---------------------------------------------------------------- step 3

        void RefreshShown()
        {
            shown = string.IsNullOrEmpty(filter)
                ? merger.Differences
                : merger.Differences.Where(d => Has(d.ObjectPath) || Has(d.Component) || Has(d.Setting)).ToList();
            page = 0;
        }

        bool Has(string value)
        {
            return value != null && value.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void DrawReview()
        {
            EditorGUILayout.LabelField(merger.Matches.Count + " objects matched automatically.  " + merger.Unsure.Count + " decided by you.  "
                + merger.OnlyInOther.Count + " objects to add from the other scene.  " + merger.Differences.Count + " settings differ on shared objects.", EditorStyles.wordWrappedLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Filter:", GUILayout.Width(40));
                string changed = EditorGUILayout.TextField(filter, GUILayout.Width(220));
                if (changed != filter)
                {
                    filter = changed;
                    RefreshShown();
                }
                GUILayout.Label("Set all shown to:", GUILayout.Width(105));
                if (GUILayout.Button("Keep base", GUILayout.Width(80))) foreach (DifferenceItem d in shown) d.Choice = DifferenceChoice.KeepBase;
                if (GUILayout.Button("Use other", GUILayout.Width(80))) foreach (DifferenceItem d in shown) d.Choice = DifferenceChoice.UseOther;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (DifferenceItem d in shown.Skip(page * PageSize).Take(PageSize))
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.VerticalScope())
                    {
                        EditorGUILayout.LabelField(d.ObjectPath + "   " + d.Component + " . " + d.Setting, EditorStyles.boldLabel);
                        EditorGUILayout.LabelField("Base: " + SceneMerger.Short(d.BaseValue) + "     Other: " + SceneMerger.Short(d.OtherValue), EditorStyles.miniLabel);
                    }
                    d.Choice = (DifferenceChoice)EditorGUILayout.Popup((int)d.Choice, ChoiceLabels, GUILayout.Width(100));
                }
            }
            EditorGUILayout.EndScrollView();
            DrawPager(shown.Count);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Back", GUILayout.Height(28), GUILayout.Width(100)))
                {
                    if (merger.Unsure.Count > 0)
                    {
                        step = Step.Unsure;
                        page = 0;
                    }
                    else
                    {
                        Restart();
                    }
                }
                if (GUILayout.Button("Save merged scene", GUILayout.Height(28))) Save();
            }
        }

        void DrawPager(int total)
        {
            int pages = Mathf.Max(1, (total + PageSize - 1) / PageSize);
            if (pages <= 1) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(page == 0))
                    if (GUILayout.Button("Previous", GUILayout.Width(80))) { page--; scroll = Vector2.zero; }
                GUILayout.Label("Page " + (page + 1) + " of " + pages, GUILayout.Width(100));
                using (new EditorGUI.DisabledScope(page >= pages - 1))
                    if (GUILayout.Button("Next page", GUILayout.Width(80))) { page++; scroll = Vector2.zero; }
            }
        }

        void Save()
        {
            string suggested = Path.GetFileNameWithoutExtension(basePath) + "_Merged";
            string output = EditorUtility.SaveFilePanelInProject("Save the merged scene", suggested, "unity", "Choose where to save the new scene.", Path.GetDirectoryName(basePath));
            if (string.IsNullOrEmpty(output)) return;

            MergeResult result = null;
            string full = Path.GetFullPath(output);
            string baseFull = Path.GetFullPath(basePath);
            string otherFull = Path.GetFullPath(otherPath);
            Run("Merging and checking...",
                () =>
                {
                    result = merger.Merge();
                    result.Save(full, baseFull, otherFull);
                },
                () =>
                {
                    AssetDatabase.ImportAsset(output);
                    AssetDatabase.ImportAsset(Path.ChangeExtension(output, null) + ".merge-report.txt");
                    SetMessage("Saved " + output + ". " + result.ObjectsAdded + " objects and " + result.ComponentsAdded + " components added. Report saved beside it. Rebake lighting after opening it.", MessageType.Info);
                    if (EditorUtility.DisplayDialog("Scene Merge", "Saved " + output + ".\n\nOpen it now?", "Open", "Not now")
                        && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                        EditorSceneManager.OpenScene(output);
                });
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
