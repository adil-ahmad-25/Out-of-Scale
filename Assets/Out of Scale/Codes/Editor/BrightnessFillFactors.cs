using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Scales the room fills ("Fill · Room Probe N") by Final Lit / working luminance from the Brightness Compare CSVs.
    // factor = linear-mean ratio of the room's view, clamped 0.5-3, left alone within 0.85-1.15. Rooms without a view,
    // non-comparable views and low-confidence views are skipped and reported.
    //   Apply Fill Factors (Dry Run)  report only
    //   Apply Fill Factors            applies in one Undo step, SAVES the scene, writes the before-json to Temp/ClaudeCommands and Backups/
    //   Restore Fill Factors          puts the before-json values back (Undo step, saves)
    public static class BrightnessFillFactors
    {
        const string ScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string Csv = "Docs/Renders/brightness/", Dir = "Temp/ClaudeCommands";
        const string BeforePath = Dir + "/FillFactors.before.json", BackupPath = "Backups/FillFactors.before.json", ReportPath = Dir + "/FillFactors.report";
        const float Min = 0.5f, Max = 3f, KeepLo = 0.85f, KeepHi = 1.15f;
        static readonly int[] NotComparable = { 14, 18, 19, 20, 21, 24, 25 }, LowConfidence = { 22, 23 };

        [Serializable] class Saved { public string name, path; public Vector3 position; public float intensity; }
        [Serializable] class SavedFile { public List<Saved> fills = new List<Saved>(); }

        [MenuItem("Tools/Out of Scale/Lighting/Brightness Compare/Apply Fill Factors (Dry Run)")]
        static void DryRun() => Run(false);
        [MenuItem("Tools/Out of Scale/Lighting/Brightness Compare/Apply Fill Factors")]
        static void Apply() => Run(true);

        static Dictionary<string, float> ReadLin(string scene)
        {
            var d = new Dictionary<string, float>();
            foreach (string line in File.ReadAllLines($"{Csv}{scene}.csv"))
            {
                if (line.StartsWith("#") || line.StartsWith("view")) continue;
                var t = line.Split(',');
                d[t[0]] = float.Parse(t[4], CultureInfo.InvariantCulture);
            }
            return d;
        }

        static void Run(bool apply)
        {
            var sb = new StringBuilder(apply ? "APPLY\n" : "DRY RUN (nothing changed)\n");
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                if (scene.path != ScenePath) { sb.AppendLine($"Active scene is '{scene.path}', not {ScenePath}. Nothing done."); }
                else if (apply && File.Exists(BeforePath)) sb.AppendLine("FillFactors.before.json exists: already applied. Run Restore Fill Factors first.");
                else Do(apply, scene, sb);
            }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory(Dir);
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static void Do(bool apply, Scene scene, StringBuilder sb)
        {
            var lit = ReadLin("OutOfScale Final Lit"); var work = ReadLin("OutOfScale Final");
            var factors = new Dictionary<string, float>(); // room name -> factor
            sb.AppendLine("view | room | lit lin | working lin | ratio | decision");
            foreach (var kv in work.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                int num = int.Parse(kv.Key.Substring(1, 2));
                string room = kv.Key.Substring(4).Replace('_', ' ');
                float ratio = kv.Value > 0f ? lit[kv.Key] / kv.Value : 0f;
                string d;
                if (NotComparable.Contains(num)) d = "SKIP not comparable";
                else if (LowConfidence.Contains(num)) d = "SKIP low confidence";
                else if (ratio >= KeepLo && ratio <= KeepHi) d = "keep (within 0.85-1.15)";
                else { float f = Mathf.Clamp(ratio, Min, Max); factors[room] = f; d = $"factor {f:0.##}" + (f != ratio ? " (clamped)" : ""); }
                sb.AppendLine($"{kv.Key} | {room} | {lit[kv.Key]:0.#####} | {kv.Value:0.#####} | {ratio:0.##} | {d}");
            }

            var fills = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Rectangle && l.name.StartsWith("Fill")).ToList();
            sb.AppendLine($"\nfills found: {fills.Count}\nfill | intensity old -> new");
            var probes = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(true))
                .Where(p => p.size.x < 40f && p.size.z < 40f && p.name.StartsWith("Room Probe")).ToList();
            var saved = new SavedFile();
            if (apply) { Undo.IncrementCurrentGroup(); Undo.SetCurrentGroupName("Apply Fill Factors"); }
            int group = Undo.GetCurrentGroup();
            foreach (var f in fills.OrderBy(f => f.name, StringComparer.Ordinal))
            {
                int dot = f.name.IndexOf('·');
                string key = dot >= 0 ? f.name.Substring(dot + 1).Trim() : f.name;
                if (!probes.Any(p => p.name == key)) // "Room at Chandelier": room = smallest probe box around the panel
                {
                    var box = probes.Where(p => { var b = p.bounds; b.Expand(0.6f); return b.Contains(f.transform.position); })
                        .OrderBy(p => p.size.x * p.size.y * p.size.z).FirstOrDefault();
                    if (box) key = box.name;
                }
                if (!factors.TryGetValue(key, out float fac)) { sb.AppendLine($"{f.name} | {f.intensity:0.##} [{key}] pos {f.transform.position:F1} (unchanged, no factor)"); continue; }
                float now = f.intensity, next = now * fac;
                sb.AppendLine($"{f.name} [{key}] | {now:0.##} -> {next:0.##} (x{fac:0.##})");
                saved.fills.Add(new Saved { name = f.name, path = HPath(f.transform), position = f.transform.position, intensity = now });
                if (!apply) continue;
                Undo.RecordObject(f, "Apply Fill Factors");
                f.intensity = next;
                PrefabUtility.RecordPrefabInstancePropertyModifications(f);
                EditorUtility.SetDirty(f);
            }
            if (!apply) return;
            Undo.CollapseUndoOperations(group);
            string json = JsonUtility.ToJson(saved, true);
            File.WriteAllText(BeforePath, json);
            Directory.CreateDirectory("Backups");
            File.WriteAllText(BackupPath, json);
            EditorSceneManager.MarkSceneDirty(scene);
            sb.AppendLine($"\nAPPLIED {saved.fills.Count} fills. Old values in {BeforePath} and {BackupPath}. Scene {(EditorSceneManager.SaveScene(scene) ? "SAVED" : "SAVE FAILED")}. Bake to see it.");
        }

        [MenuItem("Tools/Out of Scale/Lighting/Brightness Compare/Restore Fill Factors")]
        static void Restore()
        {
            var sb = new StringBuilder("RESTORE FILL FACTORS\n");
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                string src = File.Exists(BeforePath) ? BeforePath : File.Exists(BackupPath) ? BackupPath : null;
                if (scene.path != ScenePath) sb.AppendLine($"Active scene is '{scene.path}', not {ScenePath}. Nothing done.");
                else if (src == null) sb.AppendLine("no before-json found. Nothing done.");
                else
                {
                    var data = JsonUtility.FromJson<SavedFile>(File.ReadAllText(src));
                    var fills = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => l.type == LightType.Rectangle).ToList();
                    Undo.IncrementCurrentGroup(); Undo.SetCurrentGroupName("Restore Fill Factors");
                    int group = Undo.GetCurrentGroup(), n = 0;
                    foreach (var s in data.fills)
                    {
                        var l = fills.Where(x => x.name == s.name).OrderBy(x => (x.transform.position - s.position).sqrMagnitude).FirstOrDefault();
                        if (!l) { sb.AppendLine($"{s.name}: not found"); continue; }
                        Undo.RecordObject(l, "Restore Fill Factors");
                        sb.AppendLine($"{s.name}: {l.intensity:0.##} -> {s.intensity:0.##}");
                        l.intensity = s.intensity;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                        EditorUtility.SetDirty(l); n++;
                    }
                    Undo.CollapseUndoOperations(group);
                    EditorSceneManager.MarkSceneDirty(scene);
                    sb.AppendLine($"restored {n} of {data.fills.Count}; scene {(EditorSceneManager.SaveScene(scene) ? "SAVED" : "SAVE FAILED")}");
                    File.Delete(BeforePath);
                }
            }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory(Dir);
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static string HPath(Transform t) { var s = t.name; while ((t = t.parent) != null) s = t.name + "/" + s; return s; }
    }
}
