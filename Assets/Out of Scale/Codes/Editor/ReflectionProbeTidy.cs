using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Reflection probes for an enclosed level.
    //   Survey   lists every probe: size, mode, background, resolution, baked or not, overlaps; and the scene's
    //            environment reflection source. Changes nothing.
    //   Tidy     - removes probes that aren't rooms: the whole-level ones and those mostly inside a bigger probe
    //            - every kept probe: Baked, background solid black (never the skybox), box projection, 128 px,
    //              short blend distance, importance by size (small rooms win where they meet big ones)
    //            - the scene's environment reflection: no skybox (custom, none = black), so surfaces outside every
    //              probe reflect nothing instead of the sky
    //            One Undo step for the probes; does NOT save. Needs a bake to take effect.
    public static class ReflectionProbeTidy
    {
        const string ReportPath = "Temp/ClaudeCommands/ReflectionProbeTidy.report";
        const float MaxRoom = 40f, Inside = 0.7f;

        [MenuItem("Tools/Out of Scale/Lighting/Reflection Probes/Survey")]
        static void Survey()
        {
            var probes = Probes(SceneManager.GetActiveScene());
            var sb = new StringBuilder();
            sb.AppendLine($"environment reflections: {RenderSettings.defaultReflectionMode}, custom {(RenderSettings.customReflectionTexture ? RenderSettings.customReflectionTexture.name : "none")}, intensity {RenderSettings.reflectionIntensity}, bounces {RenderSettings.reflectionBounces}, skybox {(RenderSettings.skybox ? RenderSettings.skybox.name : "none")}");
            sb.AppendLine($"probes: {probes.Count}");
            foreach (var g in probes.GroupBy(p => $"{p.mode} clear {p.clearFlags} res {p.resolution} box {p.boxProjection} baked {(p.bakedTexture != null)}"))
                sb.AppendLine($"  {g.Count()} x {g.Key}");
            foreach (var p in probes.OrderByDescending(p => Vol(p.bounds)))
            {
                var outer = Container(p, probes);
                sb.AppendLine($"  {p.name}: {p.bounds.size:F1}, importance {p.importance}, blend {p.blendDistance}{(outer ? $", {Overlap(p.bounds, outer.bounds):P0} inside {outer.name}" : "")}");
            }
            Write(sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Lighting/Reflection Probes/Tidy")]
        static void Tidy()
        {
            Scene scene = SceneManager.GetActiveScene();
            var probes = Probes(scene);
            var sb = new StringBuilder();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Tidy Reflection Probes");

            var remove = new List<ReflectionProbe>();
            foreach (var p in probes.Where(p => p.bounds.size.x > MaxRoom || p.bounds.size.z > MaxRoom))
            { remove.Add(p); sb.AppendLine($"  removed {p.name}: covers the whole level ({p.bounds.size:F0}), sees the sky"); }
            // smallest first: a probe mostly inside a bigger kept one is redundant
            foreach (var p in probes.Except(remove).OrderBy(p => Vol(p.bounds)))
            {
                var outer = probes.Except(remove).Where(o => o != p && Vol(o.bounds) > Vol(p.bounds)).OrderBy(o => Vol(o.bounds))
                                  .FirstOrDefault(o => Overlap(p.bounds, o.bounds) >= Inside);
                if (outer != null) { remove.Add(p); sb.AppendLine($"  removed {p.name}: {Overlap(p.bounds, outer.bounds):P0} inside {outer.name}"); }
            }
            foreach (var p in remove) Undo.DestroyObjectImmediate(p.gameObject);

            var kept = probes.Except(remove).ToList();
            var bySize = kept.OrderByDescending(p => Vol(p.bounds)).ToList();
            foreach (var p in kept)
            {
                Undo.RecordObject(p, "Tidy Reflection Probes");
                p.mode = ReflectionProbeMode.Baked;
                p.clearFlags = ReflectionProbeClearFlags.SolidColor;
                p.backgroundColor = Color.black;
                p.boxProjection = true;
                p.resolution = 128;
                p.blendDistance = 0.5f;
                p.importance = 1 + bySize.IndexOf(p) * 100 / Mathf.Max(bySize.Count, 1);   // smaller room = higher
                EditorUtility.SetDirty(p);
            }
            Undo.CollapseUndoOperations(group);

            string was = $"{RenderSettings.defaultReflectionMode} (intensity {RenderSettings.reflectionIntensity})";
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = null;
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);

            Write($"reflection probes: {probes.Count} -> {kept.Count} (removed {remove.Count})\n{sb}" +
                  $"kept probes: Baked, black background (no skybox), box projection, 128 px, blend 0.5 m, smaller rooms more important\n" +
                  $"environment reflection: {was} -> Custom, none (black): nothing reflects the sky\nNeeds a bake. Not saved.");
        }

        static List<ReflectionProbe> Probes(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(true))
                 .Where(p => !SceneOrganizer.IsUnder(p.transform, "Sky World")).ToList();

        static ReflectionProbe Container(ReflectionProbe p, List<ReflectionProbe> all) =>
            all.Where(o => o != p && Vol(o.bounds) > Vol(p.bounds)).OrderByDescending(o => Overlap(p.bounds, o.bounds)).FirstOrDefault(o => Overlap(p.bounds, o.bounds) > 0.05f);

        static float Vol(Bounds b) => b.size.x * b.size.y * b.size.z;

        // fraction of a's volume inside b
        static float Overlap(Bounds a, Bounds b)
        {
            Vector3 min = Vector3.Max(a.min, b.min), max = Vector3.Min(a.max, b.max), s = max - min;
            if (s.x <= 0 || s.y <= 0 || s.z <= 0) return 0f;
            return s.x * s.y * s.z / Mathf.Max(Vol(a), 0.001f);
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
