using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // One-off fixes found by the brightness comparison (settings only, nothing moved; bake afterwards, saves the scene):
    //  - top floor ConcreteFLoor slabs (ProBuilder, thin, y > 40) were probe-lit with no UV2: they get Contribute GI, lightmap UVs and
    //    receive-GI lightmaps like the walls and roofs around them (their undersides are the ceilings of the rooms below)
    //  - the clock cabinet room (x -47.6..-36.5, z 8.3..30.4, y 43-48.7) has no Room Fill and no static lamp: one Baked fill is added
    //    under the roof, cloned from "Fill · Room Probe 29"
    //  - the metal plate on top of the Floor 4 crate (Sizable Cube (16)/Wall (257), Metallic 1, no reflection probe in that room, black
    //    default reflection) renders solid black: it gets a copy of MetalPlatforms with Metallic 0.35
    public static class BrightnessTopFloorFix
    {
        const string ScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string ReportPath = "Temp/ClaudeCommands/TopFloorFix.report", BackupPath = "Backups/TopFloorFix.txt";
        const string FillName = "Fill · Room at Clock Cabinets (-42,19) [added]";
        const string PlateMat = "Assets/Out of Scale/Level/Materials/MetalPlatforms_CrateTop.mat";

        [MenuItem("Tools/Out of Scale/Lighting/Brightness Compare/Apply Top Floor And Crate Fix")]
        static void Apply()
        {
            var sb = new StringBuilder();
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                if (scene.path != ScenePath) sb.AppendLine($"Active scene is '{scene.path}', not {ScenePath}. Nothing done.");
                else Do(scene, sb);
            }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory("Temp/ClaudeCommands"); Directory.CreateDirectory("Backups");
            File.WriteAllText(ReportPath, sb.ToString());
            File.WriteAllText(BackupPath, sb.ToString());
        }

        static string HPath(Transform t) { var s = t.name; while ((t = t.parent) != null) s = t.name + "/" + s; return s; }

        static void Do(Scene scene, StringBuilder sb)
        {
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject).ToList();
            Undo.IncrementCurrentGroup(); Undo.SetCurrentGroupName("Top floor and crate fix");
            int group = Undo.GetCurrentGroup();

            // 1. slabs
            sb.AppendLine("SLABS (ConcreteFLoor, thin ProBuilder, y > 40, were not Contribute GI): old flags -> Contribute GI + UV2 + receive GI lightmaps");
            int n = 0;
            foreach (var go in all)
            {
                var r = go.GetComponent<MeshRenderer>(); var pb = go.GetComponent<ProBuilderMesh>();
                if (!r || !pb || r.sharedMaterial == null || r.sharedMaterial.name != "ConcreteFLoor") continue;
                if (r.bounds.min.y < 40f || r.bounds.size.y > 0.5f) continue;
                var flags = GameObjectUtility.GetStaticEditorFlags(go);
                if (flags.HasFlag(StaticEditorFlags.ContributeGI)) continue;
                Undo.RecordObjects(new UnityEngine.Object[] { go, r }, "Slab fix");
                UnityEditor.ProBuilder.EditorMeshUtility.Optimize(pb, true);
                GameObjectUtility.SetStaticEditorFlags(go, flags | StaticEditorFlags.ContributeGI);
                r.receiveGI = ReceiveGI.Lightmaps; r.scaleInLightmap = 1f;
                EditorUtility.SetDirty(r);
                sb.AppendLine($"  {HPath(go.transform)} bounds {r.bounds.center:F1} {r.bounds.size:F1} flags {flags} -> {GameObjectUtility.GetStaticEditorFlags(go)}");
                n++;
            }
            sb.AppendLine($"  {n} slabs");

            // 2. fill for the clock cabinet room
            var src = all.Select(g => g.GetComponent<Light>()).FirstOrDefault(l => l && l.name == "Fill · Room Probe 29");
            var existing = all.Select(g => g.GetComponent<Light>()).FirstOrDefault(l => l && l.name == FillName);
            if (existing) sb.AppendLine("FILL: already added, skipped");
            else if (!src) sb.AppendLine("FILL: source 'Fill · Room Probe 29' not found, skipped");
            else
            {
                var clone = (GameObject)UnityEngine.Object.Instantiate(src.gameObject, src.transform.parent);
                Undo.RegisterCreatedObjectUndo(clone, "Add cabinet room fill");
                clone.name = FillName;
                clone.transform.SetPositionAndRotation(new Vector3(-42.05f, 48.6f, 19.35f), src.transform.rotation);
                var l = clone.GetComponent<Light>();
                l.areaSize = new Vector2(10.7f, 21.8f); l.intensity = 20f; l.range = 10.5f;
                EditorUtility.SetDirty(clone);
                sb.AppendLine($"FILL: added '{FillName}' under {HPath(clone.transform.parent)} at {clone.transform.position:F2}, area {l.areaSize}, intensity {l.intensity}, range {l.range}, {l.lightmapBakeType}, color {l.color}, components {string.Join(",", clone.GetComponents<Component>().Select(c => c.GetType().Name))} (cloned from Fill · Room Probe 29)");
            }

            // 3. crate plate
            var plate = all.FirstOrDefault(g => g.name == "Wall (257)" && g.transform.parent && g.transform.parent.name == "Sizable Cube (16)");
            if (!plate) sb.AppendLine("PLATE: Sizable Cube (16)/Wall (257) not found");
            else
            {
                var pr = plate.GetComponent<MeshRenderer>();
                var old = pr.sharedMaterial;
                var mat = AssetDatabase.LoadAssetAtPath<Material>(PlateMat);
                if (!mat)
                {
                    AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(old), PlateMat);
                    mat = AssetDatabase.LoadAssetAtPath<Material>(PlateMat);
                    mat.SetFloat("_Metallic", 0.35f);
                    EditorUtility.SetDirty(mat); AssetDatabase.SaveAssets();
                }
                Undo.RecordObject(pr, "Crate plate material");
                pr.sharedMaterial = mat;
                sb.AppendLine($"PLATE: {HPath(plate.transform)} {old.name} (Metallic {old.GetFloat("_Metallic")}) -> {mat.name} (Metallic {mat.GetFloat("_Metallic")})");
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            sb.AppendLine($"scene {(EditorSceneManager.SaveScene(scene) ? "SAVED" : "SAVE FAILED")}; bake to see the slabs and the fill.");

            // check shot of the plate
            var go2 = new GameObject("cam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go2.AddComponent<Camera>(); if (Camera.main) cam.CopyFrom(Camera.main);
            cam.fieldOfView = 75f; cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            cam.transform.SetPositionAndRotation(new Vector3(-3f, 26f, -7f), Quaternion.LookRotation(new Vector3(-9.5f, 24.3f, -9f) - new Vector3(-3f, 26f, -7f)));
            var rt = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32); cam.targetTexture = rt;
            for (int i = 0; i < 4; i++) cam.Render();
            RenderTexture.active = rt; var tex = new Texture2D(960, 540, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
            File.WriteAllBytes("Temp/ClaudeCommands/fix_plate.png", tex.EncodeToPNG());
            RenderTexture.active = null; cam.targetTexture = null; UnityEngine.Object.DestroyImmediate(tex); rt.Release(); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(go2);
        }
    }
}
