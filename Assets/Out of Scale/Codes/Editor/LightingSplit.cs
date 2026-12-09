using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Tools/Out of Scale/Lighting/Give Final Its Own Lighting (and Bake)
    // "OutOfScale Final Lit" was renamed from "OutOfScale Final", so both scenes pointed at the same baked lighting
    // (folder "OutOfScale Final"): baking one overwrote the other. This:
    //   1. moves Final Lit's baked lighting to its own folder "OutOfScale Final Lit" (references kept);
    //   2. gives Final no lighting data, so its bake writes a fresh "OutOfScale Final" folder of its own;
    //   3. copies Final Lit's per-object bake settings onto the same objects in Final (matched by name, mesh and
    //      position): static flags (Contribute GI ...), Receive GI, Scale In Lightmap, Cast Shadows;
    //   4. saves Final and starts its bake. Temp/ClaudeCommands/LightingSplit.report says when it's done.
    public static class LightingSplit
    {
        const string LitScene = "Assets/Out of Scale/OutOfScale Final Lit.unity";
        const string FinalScene = "Assets/Out of Scale/OutOfScale Final.unity";
        const string OldFolder = "Assets/Out of Scale/OutOfScale Final";
        const string LitFolder = "Assets/Out of Scale/OutOfScale Final Lit";
        const string ReportPath = "Temp/ClaudeCommands/LightingSplit.report";

        [MenuItem("Tools/Out of Scale/Lighting/Give Final Its Own Lighting (and Bake)")]
        static void Run()
        {
            var sb = new StringBuilder();
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.Refresh();

            // 1. Final Lit's data into its own folder
            if (AssetDatabase.IsValidFolder(OldFolder) && !AssetDatabase.IsValidFolder(LitFolder))
            {
                string err = AssetDatabase.MoveAsset(OldFolder, LitFolder);
                sb.AppendLine(string.IsNullOrEmpty(err) ? $"moved {OldFolder} -> {LitFolder}" : "move failed: " + err);
            }
            else sb.AppendLine($"folder move skipped (old exists {AssetDatabase.IsValidFolder(OldFolder)}, lit exists {AssetDatabase.IsValidFolder(LitFolder)})");

            var fin = EditorSceneManager.OpenScene(FinalScene, OpenSceneMode.Single);
            var lit = EditorSceneManager.OpenScene(LitScene, OpenSceneMode.Additive);

            // 3. per-object bake settings, Final Lit -> Final
            var index = new Dictionary<string, List<Renderer>>();
            foreach (var r in Renderers(lit))
            {
                string k = Key(r);
                if (k == null) continue;
                if (!index.TryGetValue(k, out var l)) index[k] = l = new List<Renderer>();
                l.Add(r);
            }
            int matched = 0, gi = 0, finalCount = 0;
            foreach (var r in Renderers(fin))
            {
                finalCount++;
                string k = Key(r);
                if (k == null || !index.TryGetValue(k, out var l)) continue;
                var src = l[0];
                matched++;
                var flags = GameObjectUtility.GetStaticEditorFlags(src.gameObject);
                if (GameObjectUtility.GetStaticEditorFlags(r.gameObject) != flags)
                    GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags);
                if ((flags & StaticEditorFlags.ContributeGI) != 0) gi++;
                r.shadowCastingMode = src.shadowCastingMode;
                if (r is MeshRenderer mr && src is MeshRenderer ms)
                {
                    mr.receiveGI = ms.receiveGI;
                    var a = new SerializedObject(ms).FindProperty("m_ScaleInLightmap");
                    var so = new SerializedObject(mr);
                    var b = so.FindProperty("m_ScaleInLightmap");
                    if (a != null && b != null) { b.floatValue = a.floatValue; so.ApplyModifiedPropertiesWithoutUndo(); }
                }
                EditorUtility.SetDirty(r);
            }
            int litGi = Renderers(lit).Count(r => (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0);
            sb.AppendLine($"Final renderers {finalCount}, matched to Final Lit {matched}, now Contribute GI {gi} (Final Lit has {litGi})");

            EditorSceneManager.CloseScene(lit, true);

            // 2. Final gets its own lighting data on the bake
            SceneManager.SetActiveScene(fin);
            Lightmapping.lightingDataAsset = null;
            EditorSceneManager.MarkSceneDirty(fin);
            EditorSceneManager.SaveScene(fin);

            // 4. bake
            Lightmapping.bakeCompleted -= Done;
            Lightmapping.bakeCompleted += Done;
            sb.AppendLine(Lightmapping.BakeAsync() ? $"bake started {System.DateTime.Now:HH:mm:ss}" : "bake did NOT start");
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static void Done()
        {
            Lightmapping.bakeCompleted -= Done;
            var s = SceneManager.GetActiveScene();
            EditorSceneManager.SaveScene(s);
            File.AppendAllText(ReportPath, $"bake finished {System.DateTime.Now:HH:mm:ss}, {LightmapSettings.lightmaps.Length} lightmaps, " +
                $"data {AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset)}, {s.name} saved\n");
        }

        static IEnumerable<Renderer> Renderers(Scene s) =>
            s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true))
             .Where(r => r is MeshRenderer);

        // same object in both scenes: same name, same mesh, same place (to 2 cm)
        static string Key(Renderer r)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;
            Vector3 p = r.transform.position;
            return $"{r.name}|{mf.sharedMesh.name}|{Mathf.RoundToInt(p.x * 50)},{Mathf.RoundToInt(p.y * 50)},{Mathf.RoundToInt(p.z * 50)}";
        }
    }
}
