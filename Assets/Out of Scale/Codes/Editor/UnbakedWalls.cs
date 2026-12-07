using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Walls that were never marked Contribute GI get no lightmap and look flat and bright next to baked ones.
    // This marks them (never anything that moves, doors or lifts) and saves the scene; bake afterwards.
    public static class UnbakedWalls
    {
        [MenuItem("Tools/Out of Scale/Lighting/Mark Unbaked Walls")]
        static void Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            var report = new StringBuilder();
            int marked = 0, unwrapped = 0;
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>()))
            {
                var go = r.gameObject;
                bool wall = r.name.StartsWith("Wall") || r.sharedMaterials.Any(m => m != null && m.name.StartsWith("Wall"));
                if (!wall || !r.enabled || GameObjectUtility.AreStaticEditorFlagsSet(go, StaticEditorFlags.ContributeGI)) continue;
                if (r.sharedMaterials.Any(m => m != null && m.name.Contains("Glass")) || LightingSetup.IsDynamic(go)) continue;
                string path = r.name;
                for (var t = r.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                if (path.ToLower().Contains("door") || path.ToLower().Contains("lift")) { report.AppendLine($"left alone (door/lift): {path}"); continue; }
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var pb = r.GetComponent<ProBuilderMesh>();
                if (!mf.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1))
                {
                    if (pb == null) { report.AppendLine($"no lightmap UVs, left alone: {path}"); continue; }
                    UnityEditor.ProBuilder.EditorMeshUtility.Optimize(pb, true);
                    unwrapped++;
                }
                Undo.RecordObjects(new Object[] { go, r }, "Mark Unbaked Walls");
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(go) | StaticEditorFlags.ContributeGI);
                r.receiveGI = ReceiveGI.Lightmaps;
                report.AppendLine($"marked: {path}");
                marked++;
            }
            report.Insert(0, $"marked {marked} walls, unwrapped {unwrapped}\n");
            if (marked > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
            File.WriteAllText("Temp/ClaudeCommands/UnbakedWalls.report", report.ToString());
        }
    }
}
