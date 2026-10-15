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

        // Shader Graphs (ProBuilder's default, URP's FBX Arnold shader) and models imported while HDRP was the
        // active pipeline keep HDRP-only results until reimported; run once after removing the HDRP package.
        [MenuItem("Tools/Out of Scale/Reimport Shader Graphs And Models")]
        public static void ReimportPipelineDependentAssets()
        {
            var paths = AssetDatabase.GetAllAssetPaths()
                .Where(p => p.EndsWith(".shadergraph") || p.EndsWith(".shadersubgraph")
                         || (p.StartsWith("Assets/") && (p.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase) || p.EndsWith(".obj", System.StringComparison.OrdinalIgnoreCase))))
                .ToList();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string p in paths)
                    AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            Debug.Log($"[URP Audit] Reimported {paths.Count} shader graphs and models");
        }

        // Batch QA: opens every scene under Assets, audits its materials and saves a Main Camera screenshot to Logs/Captures.
        //   Unity.exe -batchmode -quit -projectPath <project> -executeMethod OutOfScale.EditorTools.UrpMaterialAudit.RunBatch
        public static void RunBatch()
        {
            ReimportPipelineDependentAssets();
            var report = new StringBuilder();
            int problems = 0;
            System.IO.Directory.CreateDirectory("Logs/Captures");
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Single);
                report.AppendLine($"Scene {path}");
                foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)))
                {
                    foreach (var m in r.sharedMaterials)
                    {
                        string issue = Diagnose(m);
                        if (issue == null)
                            continue;
                        problems++;
                        report.AppendLine($"  {GetPath(r.transform)} | {(m != null ? AssetDatabase.GetAssetPath(m) + " / " + m.name : "none")} | {issue}");
                    }
                }

                var cam = Camera.main != null ? Camera.main : Object.FindAnyObjectByType<Camera>();
                if (cam != null)
                {
                    var rt = new RenderTexture(1280, 720, 24);
                    var previous = cam.targetTexture;
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    System.IO.File.WriteAllBytes($"Logs/Captures/{scene.name}.png", tex.EncodeToPNG());
                    cam.targetTexture = previous;
                    RenderTexture.active = null;
                    Object.DestroyImmediate(rt);
                    Object.DestroyImmediate(tex);
                }
            }

            string text = $"{problems} material problem(s)\n{report}";
            System.IO.File.WriteAllText("Logs/UrpMaterialAudit.txt", text);
            Debug.Log($"[URP Audit] {text}");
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
