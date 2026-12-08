using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Multiplies the intensity of named room fill lights (Rectangle lights only; lamps are never touched).
    // Temp/ClaudeCommands/fillscale.txt:  first line "factor=1.5", then one exact fill name per line.
    // One Undo step, scene not saved. Output: Temp/ClaudeCommands/FillScale.report
    public static class FillScale
    {
        [MenuItem("Tools/Out of Scale/Lighting/Fill Scale/Apply")]
        static void Apply()
        {
            var sb = new StringBuilder();
            try
            {
                var lines = File.ReadAllLines("Temp/ClaudeCommands/fillscale.txt").Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                float factor = float.Parse(lines[0].Substring("factor=".Length), System.Globalization.CultureInfo.InvariantCulture);
                var names = lines.Skip(1).ToList();
                var fills = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).Where(l => l.type == LightType.Rectangle).ToList();
                Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Fill Scale");
                foreach (var n in names)
                {
                    var hits = fills.Where(l => l.name == n).ToList();
                    if (hits.Count == 0) { sb.AppendLine($"{n}: not found"); continue; }
                    foreach (var l in hits)   // a name used by several rooms: all of them
                    {
                        Undo.RecordObject(l, "Fill Scale");
                        float before = l.intensity;
                        l.intensity = before * factor;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                        EditorUtility.SetDirty(l);
                        sb.AppendLine($"{n}: {before:0.##} -> {l.intensity:0.##}");
                    }
                }
                Undo.CollapseUndoOperations(group);
                sb.AppendLine("done (scene not saved; baked lights show after a bake)");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/FillScale.report", sb.ToString());
        }
    }
}
