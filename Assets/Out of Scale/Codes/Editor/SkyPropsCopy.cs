using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Tools > Out of Scale > Sky Props > Copy From Final Lit
    // Puts Final Lit's "== SKY PROPS ==" group into the open OutOfScale Final or Final 1 scene. Final Lit itself is never saved.
    // Saves the open scene only if it had no unsaved edits beforehand. Output: Temp/ClaudeCommands/SkyProps.copy.report
    public static class SkyPropsCopy
    {
        const string LitPath = "Assets/Out of Scale/OutOfScale Final Lit.unity";
        static readonly string[] TargetPaths = { "Assets/Out of Scale/OutOfScale Final.unity", "Assets/Out of Scale/OutOfScale Final 1.unity" };
        const string RootName = "== SKY PROPS ==";

        [MenuItem("Tools/Out of Scale/Sky Props/Copy From Final Lit")]
        static void Copy()
        {
            var sb = new StringBuilder();
            Scene lit = default;
            try
            {
                Scene final = SceneManager.GetActiveScene();
                if (!TargetPaths.Contains(final.path)) sb.AppendLine("SKIPPED: active scene is " + final.path);
                else if (SceneManager.sceneCount != 1) sb.AppendLine("SKIPPED: more than one scene is open");
                else if (final.GetRootGameObjects().Any(g => g.name == RootName)) sb.AppendLine("SKIPPED: this scene already has sky props");
                else
                {
                    bool wasDirty = final.isDirty;
                    sb.AppendLine("target " + final.path);
                    lit = EditorSceneManager.OpenScene(LitPath, OpenSceneMode.Additive);
                    GameObject root = lit.GetRootGameObjects().First(g => g.name == RootName);
                    SceneManager.MoveGameObjectToScene(root, final);
                    SceneManager.SetActiveScene(final);
                    EditorSceneManager.CloseScene(lit, true); // discards the move on Final Lit's side
                    EditorSceneManager.MarkSceneDirty(final);
                    foreach (Transform c in root.transform)
                        sb.AppendLine($"{c.name} {c.position} scale {c.localScale.x} prefab {PrefabUtility.IsPartOfPrefabInstance(c)} " +
                                      string.Join(",", c.GetComponents<MonoBehaviour>().Select(m => m ? m.GetType().Name : "MISSING")));
                    if (wasDirty) sb.AppendLine("NOT saved: " + final.name + " had unsaved edits");
                    else sb.AppendLine("saved: " + EditorSceneManager.SaveScene(final));
                }
            }
            catch (System.Exception e)
            {
                sb.AppendLine("FAILED: " + e);
                if (lit.IsValid() && lit.isLoaded) EditorSceneManager.CloseScene(lit, true);
            }
            File.WriteAllText("Temp/ClaudeCommands/SkyProps.copy.report", sb.ToString());
        }
    }
}
