using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Lists every TriggerPressEEnabler / TriggerObjectEnabler in the open scene: where it is, its trigger size,
    // what it turns on and off. Changes nothing.
    public static class PressESurvey
    {
        [MenuItem("Tools/Out of Scale/Debug/Press E Survey")]
        static void Run() => Survey(new[] { "TriggerPressEEnabler", "TriggerObjectEnabler" }, "Temp/ClaudeCommands/PressESurvey.report");

        //   Component Survey   the same listing for the type names in Temp/ClaudeCommands/survey.types (one per line)
        [MenuItem("Tools/Out of Scale/Debug/Component Survey")]
        static void Components() => Survey(File.ReadAllLines("Temp/ClaudeCommands/survey.types").Select(l => l.Trim()).Where(l => l.Length > 0).ToArray(), "Temp/ClaudeCommands/ComponentSurvey.report");

        static void Survey(string[] types, string reportPath)
        {
            var sb = new StringBuilder();
            foreach (var mb in SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true))
                         .Where(m => m != null && types.Contains(m.GetType().Name)))
            {
                sb.AppendLine($"{mb.GetType().Name} on {Path(mb.transform)} at {mb.transform.position:F2} active {mb.gameObject.activeInHierarchy} enabled {mb.enabled}");
                foreach (var c in mb.GetComponents<Collider>()) sb.AppendLine($"   collider {c.GetType().Name} trigger {c.isTrigger} bounds {c.bounds.center:F2} size {c.bounds.size:F2}");
                var so = new SerializedObject(mb); var it = so.GetIterator(); it.NextVisible(true);
                while (it.NextVisible(false))
                {
                    if (it.name == "m_Script") continue;
                    string v = it.propertyType == SerializedPropertyType.ObjectReference ? (it.objectReferenceValue ? Path(it.objectReferenceValue) : "none") : it.propertyType == SerializedPropertyType.String ? it.stringValue : it.propertyType == SerializedPropertyType.Boolean ? it.boolValue.ToString() : it.propertyType == SerializedPropertyType.Float ? it.floatValue.ToString("0.###") : it.propertyType == SerializedPropertyType.Integer ? it.intValue.ToString() : it.isArray ? $"[{it.arraySize}]" : it.propertyType.ToString();
                    sb.AppendLine($"   {it.name} = {v}");
                }
            }
            File.WriteAllText(reportPath, sb.ToString());
        }

        //   Set Active   Temp/ClaudeCommands/setactive.txt: "<object name>|<parent name>|true/false" per line. One Undo step.
        [MenuItem("Tools/Out of Scale/Debug/Set Active")]
        static void SetActive()
        {
            var sb = new StringBuilder();
            var all = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/setactive.txt"))
            {
                var p = line.Split('|'); if (p.Length != 3) continue;
                var hits = all.Where(t => t.name == p[0] && t.parent != null && t.parent.name == p[1]).ToList();
                if (hits.Count != 1) { sb.AppendLine($"{line}: {hits.Count} matches, skipped"); continue; }
                bool on = bool.Parse(p[2]);
                Undo.RecordObject(hits[0].gameObject, "Set Active");
                hits[0].gameObject.SetActive(on);
                sb.AppendLine($"{Path(hits[0])}: active {on}");
            }
            Undo.CollapseUndoOperations(group);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            File.WriteAllText("Temp/ClaudeCommands/ComponentSurvey.report", sb.ToString());
        }

        //   Impact Sound Survey   every Rigidbody: does it make a sound when it hits something, and which.
        [MenuItem("Tools/Out of Scale/Debug/Impact Sound Survey")]
        static void ImpactSounds()
        {
            var sb = new StringBuilder();
            var bodies = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Rigidbody>(true)).ToList();
            sb.AppendLine($"rigidbodies: {bodies.Count}");
            foreach (var g in bodies.GroupBy(b =>
            {
                var d = b.GetComponent<OutOfScale.ContainerDropSound>();
                string kind = b.isKinematic ? "kinematic" : "physics";
                string tags = (b.GetComponent<MoveableObject>() ? " grabbable" : "") + (b.GetComponentInParent<ResizableObject>() ? " resizable" : "");
                string snd = d == null ? "NO impact sound" : $"sound {d.sound} / small {d.smallSound}";
                string mesh = b.GetComponentInChildren<MeshFilter>()?.sharedMesh?.name ?? "-";
                return $"{kind}{tags} | {snd} | {System.Text.RegularExpressions.Regex.Replace(b.name, @"\s*\(\d+\)$", "")} (mesh {mesh})";
            }).OrderBy(g => g.Key))
                sb.AppendLine($"  {g.Count()} x {g.Key}  e.g. {Path(g.First().transform)}");
            File.WriteAllText("Temp/ClaudeCommands/ComponentSurvey.report", sb.ToString());
        }

        static string Path(Object o)
        {
            var t = o is Component c ? c.transform : o is GameObject g ? g.transform : null;
            if (t == null) return o.name;
            string p = t.name; for (var q = t.parent; q != null; q = q.parent) p = q.name + "/" + p;
            return p + (o is GameObject go ? $" (active {go.activeSelf})" : "");
        }
    }
}
