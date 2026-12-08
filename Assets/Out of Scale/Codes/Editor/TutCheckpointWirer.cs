using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Tools > Out of Scale > Wire Tutorial Checkpoints
    // In OutOfScale Final.unity: puts a TutCheckpoint on the Jump / Resize / Grab / Rotate Checkpoint objects and
    // gives each one its ControlPrompt prefab (disabled canvas) as controlCanvas. Safe to re-run.
    public static class TutCheckpointWirer
    {
        const string ScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string PromptFolder = "Assets/Out of Scale/UI/ControlPrompts";
        const string BlurProfilePath = "Assets/Out of Scale/UI/ControlPrompts/PromptBlur.asset";
        const string ReportPath = "Temp/ClaudeCommands/TutWire.report";
        static readonly string[] Names = { "Jump", "Resize", "Grab", "Rotate" };

        [MenuItem("Tools/Out of Scale/Wire Tutorial Checkpoints")]
        public static void Wire()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            bool openedHere = !scene.IsValid() || !scene.isLoaded;
            if (openedHere)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            bool hadUnsavedEdits = !openedHere && scene.isDirty;

            Volume blur = EnsureBlurVolume(scene);
            report.AppendLine("Blur volume: " + blur.name);

            foreach (string n in Names)
            {
                Transform checkpoint = Find(scene, n + " Checkpoint");
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PromptFolder}/ControlPrompt_{n}.prefab");
                if (checkpoint == null || prefab == null)
                {
                    report.AppendLine($"{n}: skipped (checkpoint {(checkpoint == null ? "not found" : "ok")}, prefab {(prefab == null ? "missing" : "ok")})");
                    continue;
                }

                Transform prompt = Find(scene, "ControlPrompt_" + n);
                if (prompt == null)
                    prompt = ((GameObject)PrefabUtility.InstantiatePrefab(prefab, scene)).transform;
                var canvas = prompt.GetComponent<Canvas>();
                canvas.enabled = false; // TutCheckpoint also does this at Start

                var tut = checkpoint.GetComponent<TutCheckpoint>();
                if (tut == null) tut = checkpoint.gameObject.AddComponent<TutCheckpoint>();
                tut.controlCanvas = new[] { canvas };
                tut.blurVolume = blur;
                EditorUtility.SetDirty(tut);
                EditorUtility.SetDirty(canvas);
                report.AppendLine($"{n}: wired {checkpoint.name} -> {prompt.name}");
            }

            EditorSceneManager.MarkSceneDirty(scene);
            if (hadUnsavedEdits)
                report.AppendLine("Scene had unsaved edits, so it is wired but NOT saved; save it yourself");
            else
            {
                EditorSceneManager.SaveScene(scene);
                report.AppendLine("Scene saved");
            }
            if (openedHere)
                EditorSceneManager.CloseScene(scene, true);

            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[TutCheckpointWirer]\n" + report);
        }

        // One global Volume whose profile blurs the whole frame (Gaussian depth of field with the focus range at zero).
        // TutCheckpoint raises its weight from 0 to 1 as the prompt fades in.
        internal static Volume EnsureBlurVolume(Scene scene)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(BlurProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, BlurProfilePath);
            }
            if (!profile.TryGet(out DepthOfField dof))
            {
                dof = profile.Add<DepthOfField>(true);
                AssetDatabase.AddObjectToAsset(dof, profile);
            }
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(0f);
            dof.gaussianEnd.Override(0.1f);
            dof.gaussianMaxRadius.Override(1.5f);
            dof.highQualitySampling.Override(true);
            // Slightly darker behind the prompt (about 38% less light, like the artboard's overlay)
            if (!profile.TryGet(out ColorAdjustments color))
            {
                color = profile.Add<ColorAdjustments>(true);
                AssetDatabase.AddObjectToAsset(color, profile);
            }
            color.postExposure.Override(-0.7f);
            EditorUtility.SetDirty(dof);
            EditorUtility.SetDirty(color);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            Transform t = Find(scene, "Prompt Blur");
            if (t == null)
            {
                var go = new GameObject("Prompt Blur");
                SceneManager.MoveGameObjectToScene(go, scene);
                t = go.transform;
            }
            var volume = t.GetComponent<Volume>();
            if (volume == null) volume = t.gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.weight = 0f;
            volume.sharedProfile = profile;
            EditorUtility.SetDirty(volume);
            return volume;
        }

        // Gathers the four prompt canvases under one "[Tutorial Prompts]" object, then runs Tidy Hierarchy on the scene.
        // Does not save; the scene is left for you to save.
        [MenuItem("Tools/Out of Scale/Arrange Tutorial Hierarchy")]
        public static void Arrange()
        {
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                File.WriteAllText(ReportPath, "Scene is not open; open OutOfScale Final.unity first\n");
                return;
            }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Transform holder = Find(scene, "[Tutorial Prompts]");
            if (holder == null)
            {
                var go = new GameObject("[Tutorial Prompts]");
                SceneManager.MoveGameObjectToScene(go, scene);
                Undo.RegisterCreatedObjectUndo(go, "Arrange Tutorial Hierarchy");
                holder = go.transform;
            }
            foreach (string n in Names)
            {
                Transform prompt = Find(scene, "ControlPrompt_" + n);
                if (prompt != null && prompt.parent != holder)
                    Undo.SetTransformParent(prompt, holder, false, "Arrange Tutorial Hierarchy");
            }
            Undo.CollapseUndoOperations(undoGroup);

            Scene previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene);
            SceneTidy.TidyActiveScene();
            SceneManager.SetActiveScene(previous);
        }

        static Transform Find(Scene scene, string name)
        {
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t;
            return null;
        }
    }
}
