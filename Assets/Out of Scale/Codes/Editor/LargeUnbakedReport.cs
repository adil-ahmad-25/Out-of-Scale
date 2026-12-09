using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Read-only. Lists every enabled, non-moving MeshRenderer at least MinSize metres across that is NOT Contribute GI,
    // grouped by material, so architecture missed by name/material filters shows up. Output: Temp/ClaudeCommands/LargeUnbaked.report
    public static class LargeUnbakedReport
    {
        const float MinSize = 1.5f;
        const string ReportPath = "Temp/ClaudeCommands/LargeUnbaked.report";

        [MenuItem("Tools/Out of Scale/Lighting/Lightmap Consistency/Large Unbaked Report")]
        static void Run()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            var rows = scene.GetRootGameObjects()
                .SelectMany(g => g.GetComponentsInChildren<MeshRenderer>())
                .Where(r => r.enabled && r.gameObject.activeInHierarchy)
                .Where(r => !GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI))
                .Where(r => r.bounds.size.magnitude >= MinSize && Mathf.Max(r.bounds.size.x, r.bounds.size.y, r.bounds.size.z) >= MinSize)
                .Select(r =>
                {
                    var mf = r.GetComponent<MeshFilter>();
                    bool uv2 = mf && mf.sharedMesh && mf.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1);
                    string mats = string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null"));
                    return new { r, path = PathOf(r.transform), mats, uv2, dyn = LightingSetup.IsDynamic(r.gameObject) };
                })
                .ToList();

            sb.AppendLine($"Scene {scene.path}: {rows.Count} renderers >= {MinSize} m not Contribute GI");
            foreach (var g in rows.GroupBy(x => x.mats).OrderByDescending(g => g.Count()))
            {
                sb.AppendLine($"\n[{g.Key}] {g.Count()} (dynamic {g.Count(x => x.dyn)}, no uv2 {g.Count(x => !x.uv2)})");
                foreach (var x in g.Take(12))
                    sb.AppendLine($"  {x.path} size {x.r.bounds.size:F1} at {x.r.bounds.center:F1}{(x.dyn ? " DYNAMIC" : "")}{(x.uv2 ? "" : " NO-UV2")}");
                if (g.Count() > 12) sb.AppendLine($"  ... {g.Count() - 12} more");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static string PathOf(Transform t)
        {
            string p = t.name;
            for (t = t.parent; t != null; t = t.parent) p = t.name + "/" + p;
            return p;
        }
    }
}
