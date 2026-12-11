using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Copies one chandelier "Bulb Light" (the one selected in the editor) onto every chandelier bulb light in the scene.
    //   Copied:  local rotation, spot angles (outer + inner), colour, intensity, indirect multiplier, range,
    //            shadow type, shadow (shape) radius.
    //   Kept:    Type, Mode (Baked/Mixed/Realtime), position, parent, name, everything else. Lights never move or get added/removed.
    // Select the reference "Bulb Light 2" first. One Undo step; does NOT save and does NOT bake.
    public static class ChandelierBulbSpec
    {
        const string ReportPath = "Temp/ClaudeCommands/ChandelierBulbSpec.report";

        [MenuItem("Tools/Out of Scale/Lighting/Chandelier Bulbs/Apply Selected Bulb Spec To All")]
        static void Apply()
        {
            var src = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<Light>() : null;
            if (src == null) { Write("failed: select the reference Bulb Light (the chandelier bulb light) in the Hierarchy first."); return; }
            if (!src.name.StartsWith("Bulb Light") || LampTuning.LampKind(src) != "Chandelier")
            { Write($"failed: selected light '{src.name}' is not a chandelier bulb light (kind {LampTuning.LampKind(src)})."); return; }

            Scene scene = SceneManager.GetActiveScene();
            var targets = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l != src && l.name.StartsWith("Bulb Light") && LampTuning.LampKind(l) == "Chandelier").ToList();

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply Chandelier Bulb Spec");
            Quaternion rot = src.transform.localRotation;
            foreach (var l in targets)
            {
                Undo.RecordObject(l, "Apply Chandelier Bulb Spec");
                Undo.RecordObject(l.transform, "Apply Chandelier Bulb Spec");
                l.transform.localRotation = rot;
                l.spotAngle = src.spotAngle;
                l.innerSpotAngle = src.innerSpotAngle;
                l.color = src.color;
                l.intensity = src.intensity;
                l.bounceIntensity = src.bounceIntensity;
                l.range = src.range;
                l.shadows = src.shadows;
                l.shapeRadius = src.shapeRadius;
                EditorUtility.SetDirty(l);
                EditorUtility.SetDirty(l.transform);
            }
            Undo.CollapseUndoOperations(group);

            var sb = new StringBuilder();
            sb.AppendLine($"scene: {scene.name}");
            sb.AppendLine($"reference: {src.name} on {src.transform.parent?.name} ({src.type}, {src.lightmapBakeType})");
            sb.AppendLine($"  local rot {rot.eulerAngles:F1}, spot {src.spotAngle:0.##} outer / {src.innerSpotAngle:0.##} inner, colour {ColorUtility.ToHtmlStringRGB(src.color)} (linear {src.color.r:0.###},{src.color.g:0.###},{src.color.b:0.###}),");
            sb.AppendLine($"  intensity {src.intensity:0.##}, indirect {src.bounceIntensity:0.##}, range {src.range:0.##}, shadows {src.shadows}, shape radius {src.shapeRadius:0.###}");
            sb.AppendLine($"chandelier bulb lights changed: {targets.Count} (on {targets.Select(l => l.transform.root == l.transform ? l.transform : LampSpotlights.Root(l.transform)).Distinct().Count()} chandeliers)");
            sb.AppendLine($"types left as they were: {string.Join(", ", targets.GroupBy(l => $"{l.type}/{l.lightmapBakeType}").Select(g => $"{g.Key} x{g.Count()}"))}");
            sb.AppendLine("Not saved. Not baked.");
            Write(sb.ToString());
        }

        // Select the 8 "Bulb Light 1".."Bulb Light 8" of ONE chandelier whose aim you set by hand. Each bulb's local rotation is
        // copied to the bulb with the same name on every other chandelier. Only rotation changes. One Undo step; not saved, not baked.
        [MenuItem("Tools/Out of Scale/Lighting/Chandelier Bulbs/Apply Selected Bulb Rotations To All")]
        static void ApplyRotations()
        {
            var picked = Selection.gameObjects.Select(g => g.GetComponent<Light>()).Where(l => l != null).ToList();
            var parents = picked.Select(l => l.transform.parent).Distinct().ToList();
            if (picked.Count != 8 || parents.Count != 1 || picked.Any(l => !l.name.StartsWith("Bulb Light") || LampTuning.LampKind(l) != "Chandelier") || picked.Select(l => l.name).Distinct().Count() != 8)
            { Write($"failed: select exactly the 8 Bulb Lights of one chandelier (got {picked.Count} lights, {parents.Count} parents)."); return; }

            var rot = picked.ToDictionary(l => l.name, l => l.transform.localRotation);
            Scene scene = SceneManager.GetActiveScene();
            var targets = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => !picked.Contains(l) && rot.ContainsKey(l.name) && LampTuning.LampKind(l) == "Chandelier").ToList();

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply Chandelier Bulb Rotations");
            foreach (var l in targets)
            {
                Undo.RecordObject(l.transform, "Apply Chandelier Bulb Rotations");
                l.transform.localRotation = rot[l.name];
                EditorUtility.SetDirty(l.transform);
            }
            Undo.CollapseUndoOperations(group);

            var sb = new StringBuilder();
            sb.AppendLine($"scene: {scene.name}; reference chandelier: {parents[0].name}");
            foreach (var kv in rot.OrderBy(k => k.Key)) sb.AppendLine($"  {kv.Key}: local rot {kv.Value.eulerAngles:F1}");
            sb.AppendLine($"bulb lights rotated: {targets.Count} (on {targets.Select(l => l.transform.parent).Distinct().Count()} other chandeliers); only rotation changed.");
            sb.AppendLine("Not saved. Not baked.");
            Write(sb.ToString());
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
