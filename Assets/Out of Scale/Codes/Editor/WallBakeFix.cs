using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.Rendering.Universal;

namespace OutOfScale
{
    // 1) Architecture (walls, skirting, floors, roofs, ceilings, brick/stone, dark rooms/platforms) that is not
    //    Contribute GI gets marked, with lightmap UVs added where missing:
    //      ProBuilder mesh -> ProBuilder lightmap unwrap; model file -> importer "Generate Lightmap UVs";
    //      built-in / other mesh -> a copy with generated UV2 saved under Assets/Out of Scale/Generated/LightmapUV.
    //    Never: moving objects, doors, lifts, glass, gameplay volumes.
    // 2) Lamp lights (Mixed / Realtime, non-area) get the Low default shadow resolution tier, so every lamp's
    //    shadow fits the atlas while editing (RoomLightManager raises the player's rooms in Play).
    // Report: Temp/ClaudeCommands/WallBakeFix.report
    public static class WallBakeFix
    {
        const string ReportPath = "Temp/ClaudeCommands/WallBakeFix.report";
        const string GenDir = "Assets/Out of Scale/Generated/LightmapUV";
        static readonly string[] ArchWords = { "wall", "skirting", "floor", "roof", "ceiling", "brick", "stone", "darkroom", "darkplatform", "concrete" };
        static readonly string[] NeverWords = { "glass", "door", "lift", "moonlight", "moonray", "checkpoint", "blocker", "glow", "filament", "scanner", "magnet", "dupe", "acid", "socket", "volume", "trigger" };

        [MenuItem("Tools/Out of Scale/Lighting/Lightmap Consistency/Wall Bake Fix (Dry Run)")]
        static void DryRun() => Run(false);

        [MenuItem("Tools/Out of Scale/Lighting/Lightmap Consistency/Wall Bake Fix (Apply)")]
        static void Apply() => Run(true);

        // Walls only: no lamp changes, and the scene is saved only if it had no unsaved edits before
        [MenuItem("Tools/Out of Scale/Lighting/Lightmap Consistency/Wall Bake Fix (Apply, Walls Only)")]
        static void ApplyWallsOnly() => Run(true, true);

        static void Run(bool apply, bool wallsOnly = false)
        {
            var scene = EditorSceneManager.GetActiveScene();
            bool wasDirty = scene.isDirty;
            var sb = new StringBuilder($"MODE: {(apply ? "APPLY" : "DRY RUN")}\nScene {scene.path} dirty={scene.isDirty}\n");
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write(sb.Append("failed: in Play mode\n")); return; }

            var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)).ToList();
            var picks = new List<MeshRenderer>();
            var skipped = new Dictionary<string, int>();
            foreach (var r in all)
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)) continue;
                string mats = string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "")).ToLowerInvariant();
                string path = PathOf(r.transform).ToLowerInvariant();
                string name = r.name.ToLowerInvariant();
                bool arch = ArchWords.Any(w => mats.Contains(w)) || name.StartsWith("wall") || path.Contains("skirting") || path.Contains("== architecture ==");
                if (!arch) continue;
                string never = NeverWords.FirstOrDefault(w => mats.Contains(w) || path.Contains(w));
                if (never != null) { Count(skipped, "skipped: " + never); continue; }
                if (LightingSetup.IsDynamic(r.gameObject)) { Count(skipped, "skipped: moves (dynamic)"); continue; }
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) { Count(skipped, "skipped: no mesh"); continue; }
                picks.Add(r);
            }

            // UV2 plan
            var needPb = new List<ProBuilderMesh>();
            var needImporter = new HashSet<string>();
            var needCopy = new List<MeshFilter>();
            foreach (var r in picks)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1)) continue;
                var pb = r.GetComponent<ProBuilderMesh>();
                string ap = AssetDatabase.GetAssetPath(mf.sharedMesh);
                if (pb != null) needPb.Add(pb);
                else if (!string.IsNullOrEmpty(ap) && AssetImporter.GetAtPath(ap) is ModelImporter) needImporter.Add(ap);
                else needCopy.Add(mf);
            }

            sb.AppendLine($"architecture renderers not in the bake: {picks.Count}");
            foreach (var g in picks.GroupBy(r => r.sharedMaterial ? r.sharedMaterial.name : "none").OrderByDescending(g => g.Count()))
                sb.AppendLine($"  {g.Count(),4} x {g.Key}  e.g. {PathOf(g.First().transform)}");
            foreach (var kv in skipped.OrderByDescending(k => k.Value)) sb.AppendLine($"  ({kv.Value} {kv.Key})");
            sb.AppendLine($"lightmap UVs to add: ProBuilder unwrap {needPb.Count}; model importer 'Generate Lightmap UVs' {needImporter.Count} files ({string.Join(", ", needImporter.Select(Path.GetFileName).Take(8))}); generated mesh copies {needCopy.Count} renderers ({needCopy.Select(m => m.sharedMesh.name).Distinct().Count()} meshes: {string.Join(", ", needCopy.Select(m => m.sharedMesh.name).Distinct().Take(8))})");

            var lampLights = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true))
                .Where(l => l.type != LightType.Rectangle && l.type != LightType.Disc && l.type != LightType.Directional && l.lightmapBakeType != LightmapBakeType.Baked && l.shadows != LightShadows.None)
                .Select(l => l.GetComponent<UniversalAdditionalLightData>()).Where(d => d != null).ToList();
            int slices = lampLights.Sum(d => d.GetComponent<Light>().type == LightType.Point ? 6 : 1);
            sb.AppendLine($"shadow-casting non-baked lights: {lampLights.Count} ({slices} shadow maps when all on); tiers now: {string.Join(", ", lampLights.GroupBy(d => d.additionalLightsShadowResolutionTier).Select(g => $"{TierName(g.Key)} {g.Count()}"))} -> all Low (256 px: {slices} fit in a 4096 atlas = {(slices <= 256 ? "yes" : "NO")})");

            if (!apply) sb.AppendLine("pieces: " + string.Join("; ", picks.Select(r => PathOf(r.transform))));
            if (!apply) { Write(sb.Append("done\n")); return; }

            string stamp = System.DateTime.Now.ToString("yyyyMMdd-HHmmss");
            const string temp = "Assets/__wallbake_temp.unity";
            EditorSceneManager.SaveScene(scene, temp, true);
            Directory.CreateDirectory("Backups");
            string backup = $"Backups/{scene.name} before wall bake fix {stamp}.unity";
            File.Copy(temp, backup, true);
            AssetDatabase.DeleteAsset(temp);
            sb.AppendLine($"\nBackup: {backup}");

            foreach (var ap in needImporter)
            {
                var mi = (ModelImporter)AssetImporter.GetAtPath(ap);
                if (!mi.generateSecondaryUV) { mi.generateSecondaryUV = true; mi.SaveAndReimport(); }
            }
            foreach (var pb in needPb)
            {
                Undo.RecordObject(pb, "Wall Bake Fix");
                UnityEditor.ProBuilder.EditorMeshUtility.Optimize(pb, true);
            }
            if (needCopy.Count > 0) Directory.CreateDirectory(GenDir);
            var copies = new Dictionary<Mesh, Mesh>();
            foreach (var mf in needCopy)
            {
                var src = mf.sharedMesh;
                if (!copies.TryGetValue(src, out var dst))
                {
                    string ap = AssetDatabase.GetAssetPath(src);
                    string key = (string.IsNullOrEmpty(ap) ? "scene" : Path.GetFileNameWithoutExtension(ap)) + "_" + src.name + "_" + src.vertexCount;
                    string outPath = $"{GenDir}/{San(key)} UV2.asset";
                    dst = AssetDatabase.LoadAssetAtPath<Mesh>(outPath);
                    if (dst == null)
                    {
                        dst = Object.Instantiate(src);
                        dst.name = src.name + " UV2";
                        Unwrapping.GenerateSecondaryUVSet(dst);
                        AssetDatabase.CreateAsset(dst, outPath);
                    }
                    copies[src] = dst;
                }
                Undo.RecordObject(mf, "Wall Bake Fix");
                mf.sharedMesh = dst;
                EditorUtility.SetDirty(mf);
            }
            AssetDatabase.SaveAssets();

            int marked = 0, stillNoUv = 0;
            foreach (var r in picks)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (!mf.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1)) { stillNoUv++; continue; }
                Undo.RecordObjects(new Object[] { r.gameObject, r }, "Wall Bake Fix");
                var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject) | StaticEditorFlags.ContributeGI;
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags);
                r.receiveGI = ReceiveGI.Lightmaps;
                EditorUtility.SetDirty(r); EditorUtility.SetDirty(r.gameObject);
                marked++;
            }
            sb.AppendLine($"marked Contribute GI + lightmaps: {marked}; left out (still no lightmap UVs): {stillNoUv}");

            int tierSet = 0;
            if (!wallsOnly) foreach (var d in lampLights)
            {
                var so = new SerializedObject(d);
                var p = so.FindProperty("m_AdditionalLightsShadowResolutionTier");
                if (p == null) continue;
                p.intValue = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;
                so.ApplyModifiedProperties();
                tierSet++;
            }
            sb.AppendLine($"lights set to Low shadow tier: {tierSet} of {lampLights.Count}");

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = !(wallsOnly && wasDirty) && EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"scene {(saved ? "SAVED" : "NOT saved")}; NOT baked");
            Write(sb.Append("done\n"));
        }

        static string TierName(int t) => t == UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow ? "Low" :
            t == UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierMedium ? "Medium" :
            t == UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierHigh ? "High" : "Custom";

        static void Count(Dictionary<string, int> d, string k) { d.TryGetValue(k, out int n); d[k] = n + 1; }
        static string San(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

        static string PathOf(Transform t)
        {
            string p = t.name;
            for (t = t.parent; t != null; t = t.parent) p = t.name + "/" + p;
            return p;
        }

        static void Write(StringBuilder sb)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
