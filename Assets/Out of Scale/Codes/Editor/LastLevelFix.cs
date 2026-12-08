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
    // Lightmap and texture fixes for the LastLevel hall (lamps and lights are not touched).
    //   - Arch doors' normal map imported as a normal map.
    //   - Birdcages (SquareCage) and Lift models get lightmap UVs.
    //   - FinalHeroShot model: lightmap pack margin 4 -> 12 (stops chart edges bleeding).
    //   - The 8 pillars: Scale In Lightmap 3; the wall around the big round window: 2.
    // Report lists what it would change; Apply changes it (the scene is not saved; a bake is needed to see it).
    // Output: Temp/ClaudeCommands/LastLevelFix.report
    public static class LastLevelFix
    {
        const string ReportPath = "Temp/ClaudeCommands/LastLevelFix.report";
        const string DoorNormal = "Assets/Out of Scale/3D Assets/FinalHeroShot/DoubleArchDoor_NormalMap.jpg";
        const string HeroModel = "Assets/Out of Scale/3D Assets/FinalHeroShot/FinalHeroShot.fbx";
        const string LiftModel = "Assets/Out of Scale/3D Assets/FinalHeroShot/Lift.fbx";

        [MenuItem("Tools/Out of Scale/Lighting/Last Level Fix/Report")]
        static void Report() => Do(false);

        [MenuItem("Tools/Out of Scale/Lighting/Last Level Fix/Apply")]
        static void Apply() => Do(true);

        static void Do(bool apply)
        {
            var sb = new StringBuilder();
            try { Run(apply, sb); }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static void Run(bool apply, StringBuilder sb)
        {
            var scene = SceneManager.GetActiveScene();
            var last = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == "LastLevel");
            if (!last) { sb.AppendLine("LastLevel not found"); return; }

            // ---- model / texture import settings
            var cageModels = last.GetComponentsInChildren<Transform>(true)
                .Select(t => PrefabUtility.GetCorrespondingObjectFromOriginalSource(t.gameObject))
                .Where(o => o).Select(AssetDatabase.GetAssetPath).Where(p => p.EndsWith("SquareCage.fbx")).Distinct().ToList();
            sb.AppendLine("cage model(s) used: " + string.Join(", ", cageModels));

            var ti = AssetImporter.GetAtPath(DoorNormal) as TextureImporter;
            sb.AppendLine($"door normal map: type {ti?.textureType} -> NormalMap");
            if (apply && ti && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.sRGBTexture = false; ti.SaveAndReimport(); }

            foreach (var p in cageModels.Append(LiftModel))
            {
                var mi = AssetImporter.GetAtPath(p) as ModelImporter;
                sb.AppendLine($"{p}: generate lightmap UVs {mi?.generateSecondaryUV} -> True");
                if (apply && mi && !mi.generateSecondaryUV) { mi.generateSecondaryUV = true; mi.secondaryUVPackMargin = 12f; mi.SaveAndReimport(); }
            }

            var hero = AssetImporter.GetAtPath(HeroModel) as ModelImporter;
            sb.AppendLine($"{HeroModel}: pack margin {hero?.secondaryUVPackMargin} -> 12");
            if (apply && hero && hero.secondaryUVPackMargin < 12f) { hero.secondaryUVPackMargin = 12f; hero.SaveAndReimport(); }

            // ---- renderer lightmap scale (re-find after reimports)
            last = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).First(t => t.name == "LastLevel");
            var rends = last.GetComponentsInChildren<MeshRenderer>(true);
            var pillars = rends.Where(r => r.transform.parent && r.transform.parent.name == "SidePillars" || Path(r.transform).Contains("/SidePillars/")).ToList();

            var window = last.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "MainWindow");
            MeshRenderer wall = null;
            if (window)
            {
                var wb = window.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
                wall = rends.Where(r => !r.transform.IsChildOf(window) && !pillars.Contains(r) && r.bounds.Contains(wb.center) && GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI))
                            .OrderBy(r => r.bounds.size.x * r.bounds.size.y * r.bounds.size.z).FirstOrDefault();
                sb.AppendLine($"round window centre {wb.center}");
                foreach (var r in rends.Where(r => !r.transform.IsChildOf(window) && r.bounds.Contains(wb.center)))
                    sb.AppendLine($"   contains window centre: {Path(r.transform)}  size {r.bounds.size}  mat {r.sharedMaterial?.name}  static {GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)}  scale {r.scaleInLightmap}");
            }
            sb.AppendLine($"window wall: {(wall ? Path(wall.transform) : "not found")}");

            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Last Level Fix");
            foreach (var r in pillars) SetScale(r, 3f, apply, sb);
            if (wall) SetScale(wall, 2f, apply, sb);
            Undo.CollapseUndoOperations(group);
            if (apply) EditorSceneManager.MarkSceneDirty(scene);
            sb.AppendLine(apply ? "APPLIED (scene not saved; bake to see it)" : "report only");
        }

        static void SetScale(MeshRenderer r, float s, bool apply, StringBuilder sb)
        {
            sb.AppendLine($"  {Path(r.transform)}: scale in lightmap {r.scaleInLightmap} -> {s}  static {GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)}");
            if (!apply) return;
            var so = new SerializedObject(r);
            Undo.RecordObject(r, "Last Level Fix");
            so.FindProperty("m_ScaleInLightmap").floatValue = s;
            so.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(r);
        }

        static string Path(Transform t) => t.parent ? Path(t.parent) + "/" + t.name : t.name;
    }
}
