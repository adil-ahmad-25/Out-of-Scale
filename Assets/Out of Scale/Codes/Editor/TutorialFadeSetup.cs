using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Turns the tutorial pop-ups' fade-in back on in the open scene (any TutCheckpoint whose fade is 0 gets 0.35 s) and
    // saves it. Does nothing if the scene has unsaved edits. Writes Temp/ClaudeCommands/TutorialFade.report.
    public static class TutorialFadeSetup
    {
        [MenuItem("Tools/Out of Scale/Tutorial Pop-ups/Turn On Fade-in")]
        static void Run()
        {
            var sb = new StringBuilder();
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.isDirty) sb.AppendLine("STOPPED: the scene has unsaved edits");
            else
            {
                int changed = 0;
                foreach (var p in Object.FindObjectsByType<TutCheckpoint>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (p.gameObject.scene != scene || p.fadeSeconds > 0f) continue;
                    var so = new SerializedObject(p);
                    so.FindProperty("fadeSeconds").floatValue = 0.35f;
                    so.ApplyModifiedProperties();
                    sb.AppendLine($"{p.name}: fade 0.35 s");
                    changed++;
                }
                if (changed > 0) sb.AppendLine($"saved {scene.name}: {EditorSceneManager.SaveScene(scene)}");
                else sb.AppendLine("nothing to change");
            }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/TutorialFade.report", sb.ToString());
        }
    }
}
