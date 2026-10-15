using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale.EditorTools
{
    // Lists renderers in the open scenes whose materials will draw magenta under URP:
    // missing materials, unsupported/errored shaders, and Built-in pipeline shaders (Standard, Legacy, Particles, ...).
    static class UrpMaterialAudit
    {
        static readonly string[] BuiltInOnlyPrefixes = { "Standard", "Legacy Shaders/", "Particles/", "Mobile/", "Nature/", "Autodesk Interactive" };

        [MenuItem("Tools/Out of Scale/Audit Materials For URP")]
        static void Run()
        {
            var report = new StringBuilder();
            int problems = 0;
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                foreach (var root in SceneManager.GetSceneAt(s).GetRootGameObjects())
                {
                    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        foreach (var m in r.sharedMaterials)
                        {
                            string issue = Diagnose(m);
                            if (issue == null)
                                continue;
                            problems++;
                            report.AppendLine($"{GetPath(r.transform)} | {(m != null ? AssetDatabase.GetAssetPath(m) + " / " + m.name : "none")} | {issue}");
                        }
                    }
                }
            }

            string text = problems == 0 ? "No URP material problems found." : $"{problems} material problem(s):\n{report}";
            System.IO.File.WriteAllText("Logs/UrpMaterialAudit.txt", text);
            Debug.Log($"[URP Audit] {text}");
        }

        // Renderers whose material asset no longer exists (e.g. HDRP's package default material) get URP's default Lit,
        // which is what URP itself assigns to new meshes. Also drops a lighting data reference to a deleted asset.
        [MenuItem("Tools/Out of Scale/Fix Missing Materials (URP Default)")]
        static void FixMissing()
        {
            var fallback = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline?.defaultMaterial;
            if (fallback == null)
            {
                Debug.LogWarning("[URP Audit] No default material on the active pipeline asset.");
                return;
            }

            int fixedCount = 0;
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)))
                {
                    var mats = r.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null)
                        {
                            mats[i] = fallback;
                            changed = true;
                            fixedCount++;
                        }
                    }
                    if (changed)
                    {
                        Undo.RecordObject(r, "Fix missing materials");
                        r.sharedMaterials = mats;
                    }
                }

                if (Lightmapping.lightingDataAsset == null)
                    Lightmapping.lightingDataAsset = null; // clears a dangling reference to a deleted asset

                if (fixedCount > 0)
                {
                    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
                    UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                }
            }
            Debug.Log($"[URP Audit] Assigned {fallback.name} to {fixedCount} missing material slot(s).");
        }

        static string Diagnose(Material m)
        {
            if (m == null)
                return "missing material";
            var shader = m.shader;
            if (shader == null || shader.name == "Hidden/InternalErrorShader")
                return "missing or broken shader";
            if (!shader.isSupported || ShaderUtil.ShaderHasError(shader))
                return $"shader '{shader.name}' fails to compile or is unsupported";
            if (BuiltInOnlyPrefixes.Any(p => shader.name.StartsWith(p)))
                return $"Built-in pipeline shader '{shader.name}'";
            return null;
        }

        static string GetPath(Transform t) => t.parent == null ? t.name : GetPath(t.parent) + "/" + t.name;
    }
}
