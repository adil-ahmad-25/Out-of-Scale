using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Tools > Out of Scale > Scene > Wire Final Scene
    // Runs the GameUI, tutorial and audio set-up tools on OutOfScale Final in order, saves the scene, and writes what
    // each step reported to Temp/ClaudeCommands/FinalWiring.report. Every step is safe to re-run.
    public static class FinalSceneWiring
    {
        const string ScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string ReportPath = "Temp/ClaudeCommands/FinalWiring.report";

        static readonly (string menu, string report)[] Steps =
        {
            ("Tools/Out of Scale/Add Context Prompt To GameUI", "Temp/ClaudeCommands/ContextPrompt.report"),
            ("Tools/Out of Scale/Scene/Enable GameUI", "Temp/ClaudeCommands/SceneTidy.report"),
            ("Tools/Out of Scale/Wire Tutorial Checkpoints", "Temp/ClaudeCommands/TutWire.report"),
            ("Tools/Out of Scale/Audio/Create Or Update Audio Manager", "Temp/ClaudeCommands/AudioSetup.report"),
            ("Tools/Out of Scale/Audio/Add Player Audio To Open Scenes", "Temp/ClaudeCommands/AudioSetup.report"),
            ("Tools/Out of Scale/Audio/Add Drop Sounds To Open Scenes", "Temp/ClaudeCommands/AudioSetup.report"),
            ("Tools/Out of Scale/Audio/Add Pipe Sounds To Open Scenes", "Temp/ClaudeCommands/AudioSetup.report"),
        };

        [MenuItem("Tools/Out of Scale/Scene/Wire Final Scene")]
        public static void Wire()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            var report = new StringBuilder();

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (s.isDirty && s.path != ScenePath)
                {
                    File.WriteAllText(ReportPath, $"failed: '{s.path}' has unsaved changes. Save or discard them first.");
                    return;
                }
            }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            foreach (var (menu, reportFile) in Steps)
            {
                if (File.Exists(reportFile)) File.Delete(reportFile);
                bool ran = EditorApplication.ExecuteMenuItem(menu);
                string said = File.Exists(reportFile) ? File.ReadAllText(reportFile).Trim() : "(no report)";
                report.AppendLine($"## {menu} -> {(ran ? "ran" : "MENU ITEM NOT FOUND")}");
                report.AppendLine(said);
                report.AppendLine();
            }

            scene = SceneManager.GetSceneByPath(ScenePath);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);

            // What the scene has now
            var roots = scene.GetRootGameObjects();
            var gameUI = roots.Where(r => r.name == "GameUI").ToArray();
            report.AppendLine($"saved: {saved}");
            report.AppendLine($"GameUI roots: {gameUI.Length}, active: {gameUI.Count(g => g.activeSelf)}");
            report.AppendLine($"PlayerAudio: {roots.Sum(r => r.GetComponentsInChildren<PlayerAudio>(true).Length)}");
            report.AppendLine($"TutCheckpoints: {roots.Sum(r => r.GetComponentsInChildren<TutCheckpoint>(true).Length)}");
            report.AppendLine($"SoundEmitters: {roots.Sum(r => r.GetComponentsInChildren<SoundEmitter>(true).Length)}");
            report.AppendLine($"ContainerDropSounds: {roots.Sum(r => r.GetComponentsInChildren<ContainerDropSound>(true).Length)}");
            report.AppendLine($"AudioManagers: {roots.Sum(r => r.GetComponentsInChildren<AudioManager>(true).Length)}");

            File.WriteAllText(ReportPath, "done\n" + report);
            Debug.Log("[FinalSceneWiring]\n" + report);
        }
    }
}
