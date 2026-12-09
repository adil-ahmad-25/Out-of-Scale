using System.Collections.Generic;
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
    // Gets the lamps ready to bake, so they cost nothing at runtime.
    //   Prepare Lamps For Baking   every lamp light (in a lamp model or Level Lamps) becomes Baked with soft baked
    //                              shadows; interactive lamps (see LightModes) are left as they are. ProBuilder level
    //                              geometry without lightmap UVs gets them, so walls take baked light instead of
    //                              probe light. Saves the scene; refuses to run on a scene with unsaved edits.
    //                              Then run Lighting > Set Up And Bake Lighting.
    public static class LampBake
    {
        const string ReportPath = "Temp/ClaudeCommands/LampBake.report";

        [MenuItem("Tools/Out of Scale/Lighting/Prepare Lamps For Baking")]
        static void PrepareMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty) { Write($"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again."); return; }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Prepare Lamps For Baking");

            // 1. lamp lights -> baked
            int baked = 0, live = 0, other = 0;
            var interactive = LightModes.Interactive(scene);
            var lampRoots = new HashSet<GameObject>(LampLights.FindLampsPublic(scene));
            foreach (var l in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)))
            {
                bool isLamp = l.type != LightType.Directional &&
                              (SceneOrganizer.IsUnder(l.transform, "Level Lamps") || lampRoots.Any(r => l.transform.IsChildOf(r.transform)));
                if (!isLamp) { other++; continue; }
                if (LightingSetup.IsDynamic(l.gameObject) || interactive.ContainsKey(l)) { live++; continue; }   // interactive lamps keep their mode
                if (l.lightmapBakeType == LightmapBakeType.Baked && l.shadows != LightShadows.None) { baked++; continue; }
                Undo.RecordObject(l, "Prepare Lamps For Baking");
                l.lightmapBakeType = LightmapBakeType.Baked;
                l.shadows = LightShadows.Soft;      // baked soft shadows: free at runtime, and no light through walls
                l.shapeRadius = 0.08f;
                EditorUtility.SetDirty(l);
                baked++;
            }
            sb.AppendLine($"lamp lights baked: {baked}; interactive lamps left as they are: {live}; other lights untouched: {other}");

            // 2. lightmap UVs for ProBuilder level geometry
            var meshes = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ProBuilderMesh>(true))
                .Where(pb => !LightingSetup.IsDynamic(pb.gameObject))
                .Where(pb => { var mf = pb.GetComponent<MeshFilter>(); return mf != null && mf.sharedMesh != null && !mf.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1); })
                .ToList();
            int unwrapped = 0;
            foreach (var pb in meshes)
            {
                UnityEditor.ProBuilder.EditorMeshUtility.Optimize(pb, true);   // rebuilds the mesh with lightmap UVs
                unwrapped++;
            }
            sb.AppendLine($"lightmap UVs generated for {unwrapped} of {meshes.Count} ProBuilder meshes that lacked them");

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved. Next: Tools > Out of Scale > Lighting > Set Up And Bake Lighting");
            Write(sb.ToString());
        }

        // The look: shared floor and wall materials keep their shine (glossy floors pick up the lamps from the
        // room reflection probes), bounce light is weaker so lamps keep their pools of light, and the lightmap is
        // finer so the bright spot near each lamp stays crisp.
        static readonly string[] LookMaterials =
        {
            "Assets/Out of Scale/3D Assets/Wall/MableFloor.mat",
            "Assets/Out of Scale/Level/Materials/FloorWood.mat",
            "Assets/Out of Scale/3D Assets/MatalicZone/Wall/Wall_Mat/MetalWall_Entrance.mat",
            "Assets/Out of Scale/3D Assets/MatalicZone/Wall/Wall_Mat/1x1 MetalWall.mat",
            "Assets/Out of Scale/Level/Materials/Materials/WallBrick.mat",
            "Assets/Out of Scale/3D Assets/MatalicZone/Floor/floor_mat.mat",
            "Assets/Out of Scale/Level/Materials/Materials/Dupe Wall.mat",
        };
        const float BounceStrength = 0.6f;
        const int Bounces = 2;
        const float TexelsPerMetre = 14f;

        [MenuItem("Tools/Out of Scale/Lighting/Rebake Lamps (Keep Materials)")]
        static void RebakeMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty) { Write($"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again."); return; }
            // materials restored on disk: make sure Unity has the restored versions
            foreach (string p in LookMaterials) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
            foreach (string p in LookMaterials)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (m != null) sb.AppendLine($"  {m.name}: metallic {m.GetFloat("_Metallic"):0.##}, smoothness {m.GetFloat("_Smoothness"):0.##}");
            }
            LightingSetup.KeepLook = true;
            try
            {
                var setup = new StringBuilder();
                LightingSetup.SetUp(scene, setup);
                sb.Append(setup);
                var settings = Lightmapping.lightingSettings;
                settings.indirectScale = BounceStrength;
                settings.maxBounces = Bounces;
                settings.lightmapResolution = TexelsPerMetre;
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
                sb.AppendLine($"bounce x{BounceStrength}, {Bounces} bounces, {TexelsPerMetre} texels/m");
                EditorSceneManager.SaveScene(scene);
                LightingSetup.StartBake(scene, sb);
            }
            finally { LightingSetup.KeepLook = false; }
            Write(sb.ToString());
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
            Debug.Log("[LampBake]\n" + text);
        }
    }
}
