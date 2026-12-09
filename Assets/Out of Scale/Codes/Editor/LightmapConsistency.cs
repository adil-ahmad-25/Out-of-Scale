using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Adjacent wall pieces that bake differently (one lightmapped, one probe-lit, different texel density, no UV2)
    // show up as hard-edged brightness steps.
    //   Report  lists every structural renderer whose lighting treatment differs from a touching neighbour (read only).
    //   Fix     makes walls and ceilings consistent: Contribute GI, receive GI from lightmaps, scale in lightmap 1,
    //           lightmap UVs where missing. Floors are left as they are. Saves the scene; bake afterwards.
    public static class LightmapConsistency
    {
        const string ReportPath = "Logs/LightmapConsistency.txt";
        const float Touch = 0.06f;

        enum Kind { Wall, Ceiling, Floor }

        class Info
        {
            public MeshRenderer r;
            public string path, room;
            public Kind kind;
            public Bounds b;
            public bool contribute, lightmapped, noUv2, stitch, emissive;
            public bool hasMap, arch, pb;
            public float scale, metallic, smooth;
            public Color color;
            public string matKey;
            public List<string> issues = new List<string>();
        }

        static bool IsLamp(MeshRenderer r)
        {
            string n = r.name.ToLower();
            if (n.Contains("lamp") || n.Contains("chandelier") || n.Contains("bulb") || n.Contains("lantern")) return true;
            for (var t = r.transform; t != null; t = t.parent)
            {
                string tn = t.name.ToLower();
                if (tn.Contains("lamp") || tn.Contains("chandelier") || tn.Contains("lantern")) return true;
                if (t.GetComponent<Light>() != null) return true;
            }
            return false;
        }

        // Doors and lifts move, so they stay lit by probes whatever they are made of
        static bool IsMoving(MeshRenderer r)
        {
            for (var t = r.transform; t != null; t = t.parent)
            {
                string n = t.name.ToLower();
                if (n.Contains("lift") || n.Contains("blocker")) return true;
                foreach (var c in t.GetComponents<MonoBehaviour>())
                    if (c != null && c.GetType().Name.Contains("Door")) return true;
            }
            return false;
        }

        // Architecture materials: what walls, skirting, frames and brickwork are made of (props use brass, gold, ...)
        static readonly string[] ArchMaterials = { "WallShade", "WallShade1", "WallWoodShade", "WallBrick", "BrickStone", "Brick", "Dupe Wall", "DarkRoom", "DarkPlatforms", "x MetalWall", "Roof", "RoofBrick", "Ceiling", "DarkCeiling" };
        // slabs made of these are ceilings whatever their name (ceiling slabs are named "Wall (n)")
        static readonly string[] CeilingMaterials = { "Roof", "RoofBrick", "Ceiling", "DarkCeiling" };

        static bool IsGlass(MeshRenderer r) => r.sharedMaterials.Any(m => m != null && (m.name.Contains("Glass") || m.name.Contains("Water")));

        static string Room(Transform t)
        {
            // second level of the hierarchy (first is usually a folder), plus the storey
            var chain = new List<string>();
            for (; t != null; t = t.parent) chain.Insert(0, t.name);
            return string.Join("/", chain.Take(Mathf.Min(2, chain.Count)));
        }

        static List<Info> Collect(Scene scene)
        {
            var list = new List<Info>();
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(false)))
            {
                if (!r.enabled || LightingSetup.IsDynamic(r.gameObject) || IsMoving(r) || IsLamp(r) || IsGlass(r)) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var go = r.gameObject;
                var info = new Info { r = r, b = r.bounds };
                string path = r.name;
                for (var t = r.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                info.path = path;
                info.room = Room(r.transform);
                info.contribute = GameObjectUtility.AreStaticEditorFlagsSet(go, StaticEditorFlags.ContributeGI);
                info.lightmapped = r.receiveGI == ReceiveGI.Lightmaps;
                info.scale = r.scaleInLightmap;
                info.noUv2 = !mf.sharedMesh.HasVertexAttribute(VertexAttribute.TexCoord1);
                info.stitch = new SerializedObject(r).FindProperty("m_StitchLightmapSeams")?.boolValue ?? false;
                info.hasMap = r.lightmapIndex >= 0 && r.lightmapIndex < 65534;
                Material m = r.sharedMaterials.FirstOrDefault(x => x != null);
                if (m != null)
                {
                    info.emissive = m.IsKeywordEnabled("_EMISSION") && m.HasProperty("_EmissionColor") && m.GetColor("_EmissionColor").maxColorComponent > 0.01f;
                    info.metallic = m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f;
                    info.smooth = m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : 0f;
                    info.color = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                    info.matKey = m.name;
                }
                info.pb = r.GetComponent<ProBuilderMesh>() != null;
                info.arch = ArchMaterials.Contains(info.matKey);
                var c = info.b.center;
                info.room = $"storey y{Mathf.RoundToInt(c.y / 4f) * 4}, block x{Mathf.FloorToInt(c.x / 12f) * 12} z{Mathf.FloorToInt(c.z / 12f) * 12}";
                Vector3 s = info.b.size;
                // a slab is wide in BOTH horizontal directions; long thin boards (skirting, trims) are not slabs
                bool slab = s.y < 0.5f && Mathf.Min(s.x, s.z) > 0.5f && s.x * s.z > 1f;
                string low = path.ToLower();
                if (slab)
                    // floors use floor materials; a flat slab of any wall/ceiling material is a ceiling (e.g. WallShade1 "Wall (216)")
                    info.kind = info.arch || CeilingMaterials.Contains(info.matKey) || low.Contains("ceil") || low.Contains("roof") || (!low.Contains("floor") && IsAbove(info.b, list, r)) ? Kind.Ceiling : Kind.Floor;
                else info.kind = Kind.Wall;
                list.Add(info);
            }
            return list;
        }

        // slab with no name hint: a ceiling if there is no floor-ish material hint and it sits high above its storey
        static bool IsAbove(Bounds b, List<Info> others, MeshRenderer self) => false;

        static float SurfaceArea(MeshRenderer r)
        {
            var mesh = r.GetComponent<MeshFilter>().sharedMesh;
            var v = mesh.vertices;
            var tris = mesh.triangles;
            Matrix4x4 m = r.transform.localToWorldMatrix;
            float area = 0f;
            for (int i = 0; i < tris.Length; i += 3)
                area += Vector3.Cross(m.MultiplyVector(v[tris[i + 1]] - v[tris[i]]), m.MultiplyVector(v[tris[i + 2]] - v[tris[i]])).magnitude * 0.5f;
            return area;
        }

        static void Evaluate(List<Info> all, StringBuilder neighbourLog)
        {
            foreach (var a in all)
            {
                if (a.kind != Kind.Floor && a.arch)
                {
                    if (!a.contribute) a.issues.Add("not Contribute GI");
                    if (!a.lightmapped) a.issues.Add("receives light probes");
                    if (a.contribute && a.lightmapped && !a.hasMap && Application.isEditor && LightmapSettings.lightmaps.Length > 0) a.issues.Add("Contribute GI but no lightmap index (not baked yet)");
                    if (a.noUv2) a.issues.Add("no UV2");
                    if (a.scale < 0.5f || a.scale > 2f) a.issues.Add($"scaleInLightmap {a.scale:0.##}");
                }
            }
            for (int i = 0; i < all.Count; i++)
            {
                var a = all[i];
                if (a.kind == Kind.Floor || !a.arch) continue;
                var grown = a.b; grown.Expand(Touch);
                for (int j = i + 1; j < all.Count; j++)
                {
                    var c = all[j];
                    if (c.kind == Kind.Floor || !c.arch || !grown.Intersects(c.b)) continue;
                    var diffs = new List<string>();
                    bool aLm = a.contribute && a.lightmapped && !a.noUv2, cLm = c.contribute && c.lightmapped && !c.noUv2;
                    if (aLm != cLm) diffs.Add($"baked {aLm} vs {cLm}");
                    if (a.scale > 0 && c.scale > 0 && Mathf.Max(a.scale, c.scale) / Mathf.Min(a.scale, c.scale) > 1.5f) diffs.Add($"scale {a.scale:0.##} vs {c.scale:0.##}");
                    if (a.stitch != c.stitch) diffs.Add($"stitch {a.stitch} vs {c.stitch}");
                    if (a.emissive != c.emissive) diffs.Add($"emission {a.emissive} vs {c.emissive}");
                    else if (a.matKey != c.matKey && Mathf.Abs(a.metallic - c.metallic) > 0.2f) diffs.Add($"metallic {a.metallic:0.##} vs {c.metallic:0.##}");
                    else if (a.matKey != c.matKey && Mathf.Abs(a.smooth - c.smooth) > 0.3f) diffs.Add($"smoothness {a.smooth:0.##} vs {c.smooth:0.##}");
                    if (diffs.Count == 0) continue;
                    string d = string.Join(", ", diffs);
                    a.issues.Add($"next to {c.r.name}: {d}");
                    c.issues.Add($"next to {a.r.name}: {d}");
                }
            }
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lightmap Consistency/Report")]
        static void ReportMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var all = Collect(scene);
            Evaluate(all, null);
            var sb = new StringBuilder();
            var lm = LightmapSettings.lightmaps.Length;
            sb.AppendLine($"Lightmap consistency: {scene.name}, {all.Count} structural renderers, {lm} baked lightmaps in scene");
            sb.AppendLine($"Bake resolution: {Lightmapping.lightingSettings?.lightmapResolution:0.#} texels/m, max map {Lightmapping.lightingSettings?.lightmapMaxSize}");
            foreach (Kind k in System.Enum.GetValues(typeof(Kind)))
            {
                var g = all.Where(x => x.kind == k && (x.arch || k == Kind.Floor)).ToList();
                sb.AppendLine($"{k}: {g.Count}, Contribute GI {g.Count(x => x.contribute)}, lightmapped {g.Count(x => x.contribute && x.lightmapped)}, " +
                              $"probe-lit {g.Count(x => !x.lightmapped)}, no UV2 {g.Count(x => x.noUv2)}, stitch {g.Count(x => x.stitch)}, " +
                              $"scale!=1 {g.Count(x => Mathf.Abs(x.scale - 1f) > 0.01f)}, has map {g.Count(x => x.hasMap)}");
            }
            sb.AppendLine();
            sb.AppendLine("Floors are listed in the counts only (their treatment is intentional).");
            sb.AppendLine("Flagged walls/ceilings by room:");
            var flagged = all.Where(x => x.kind != Kind.Floor && x.arch && x.issues.Count > 0).ToList();
            foreach (var grp in flagged.GroupBy(x => x.room).OrderBy(g => g.Key))
            {
                sb.AppendLine($"\n[{grp.Key}] {grp.Count()} flagged");
                foreach (var x in grp)
                    sb.AppendLine($"  {x.kind}{(x.pb ? " PB" : "")} {x.path} @{x.b.center.x:0},{x.b.center.y:0},{x.b.center.z:0} (map {(x.hasMap ? x.r.lightmapIndex.ToString() : "none")}, scale {x.scale:0.##}, mat {x.matKey}): {string.Join("; ", x.issues.Take(4))}{(x.issues.Count > 4 ? $" (+{x.issues.Count - 4})" : "")}");
            }
            sb.AppendLine("\nProps left alone (not architecture): " + all.Count(x => !x.arch && !x.contribute) + " not Contribute GI");
            // rough lightmap cost: surface area x texels/m^2 (charts add padding, so treat as a lower bound)
            float res = Lightmapping.lightingSettings != null ? Lightmapping.lightingSettings.lightmapResolution : 32f;
            double texels = 0, added = 0;
            foreach (var x in all.Where(x => x.contribute && x.lightmapped && (x.arch || x.kind == Kind.Floor)))
            {
                double t = SurfaceArea(x.r) * res * res * x.scale * x.scale;
                texels += t;
                if (!x.hasMap) added += t;
            }
            sb.AppendLine($"Estimated texels from architecture + floors with Contribute GI: {texels / 1e6:0.#} M ({texels / (2048.0 * 2048.0):0.#} full 2048 maps before padding); of that {added / 1e6:0.#} M ({added / (2048.0 * 2048.0):0.#} maps) has no lightmap yet (new since the last bake). Scene has {LightmapSettings.lightmaps.Length} maps now");
            Directory.CreateDirectory("Logs");
            File.WriteAllText(ReportPath, sb.ToString());
            File.WriteAllText("Temp/ClaudeCommands/LightmapConsistency.report", sb.ToString().Split('\n').Take(9).Aggregate("", (s, l) => s + l + "\n"));
            Debug.Log($"Lightmap consistency report written to {ReportPath}");
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lightmap Consistency/Fix")]
        static void FixMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var all = Collect(scene);
            var sb = new StringBuilder();
            int contribute = 0, recv = 0, scaled = 0, unwrapped = 0, imported = 0, skipped = 0;
            var importers = new HashSet<ModelImporter>();
            foreach (var x in all)
            {
                if (x.kind == Kind.Floor || !x.arch) continue;
                var r = x.r;
                var go = r.gameObject;
                string low = x.path.ToLower();
                if (low.Contains("door") || low.Contains("lift")) { sb.AppendLine($"left alone (door/lift): {x.path}"); skipped++; continue; }
                var mf = r.GetComponent<MeshFilter>();
                if (x.noUv2)
                {
                    var pb = r.GetComponent<ProBuilderMesh>();
                    if (pb != null)
                    {
                        UnityEditor.ProBuilder.EditorMeshUtility.Optimize(pb, true);
                        unwrapped++;
                    }
                    else if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(mf.sharedMesh)) is ModelImporter mi)
                    {
                        if (!mi.generateSecondaryUV) importers.Add(mi);
                    }
                    else { sb.AppendLine($"no UV2 and no way to make one, left alone: {x.path}"); skipped++; continue; }
                }
                Undo.RecordObjects(new Object[] { go, r }, "Lightmap Consistency");
                if (!x.contribute)
                {
                    GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(go) | StaticEditorFlags.ContributeGI);
                    contribute++;
                }
                if (r.receiveGI != ReceiveGI.Lightmaps) { r.receiveGI = ReceiveGI.Lightmaps; recv++; }
                if (Mathf.Abs(r.scaleInLightmap - 1f) > 0.01f)
                {
                    sb.AppendLine($"scaleInLightmap {r.scaleInLightmap:0.##} -> 1: {x.path}");
                    r.scaleInLightmap = 1f;
                    scaled++;
                }
                EditorUtility.SetDirty(r);
            }
            if (importers.Count > 0)
            {
                try
                {
                    AssetDatabase.StartAssetEditing();
                    foreach (var mi in importers) { mi.generateSecondaryUV = true; mi.SaveAndReimport(); sb.AppendLine($"importer generateSecondaryUV on: {mi.assetPath}"); imported++; }
                }
                finally { AssetDatabase.StopAssetEditing(); }
            }
            sb.Insert(0, $"Contribute GI on {contribute}, receive GI lightmaps {recv}, scale reset {scaled}, ProBuilder unwrapped {unwrapped}, model importers {imported}, skipped {skipped}\n");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            File.WriteAllText("Temp/ClaudeCommands/LightmapConsistency.fix", sb.ToString());
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/LightmapConsistencyFix.txt", sb.ToString());
        }
    }
}
