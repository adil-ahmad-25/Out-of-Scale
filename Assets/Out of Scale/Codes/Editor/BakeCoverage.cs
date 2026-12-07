using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Which renderers take part in the bake: Contribute GI (static) and lit from lightmaps vs. light probes, grouped by
    // the top two hierarchy levels under each floor; plus the light probe count and the wall right behind a few lamps.
    // Changes nothing.
    public static class BakeCoverage
    {
        [MenuItem("Tools/Out of Scale/Lighting/Bake Coverage Report")]
        static void Report()
        {
            Scene scene = SceneManager.GetActiveScene();
            var rs = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true)).Where(r => r.enabled && r.gameObject.activeInHierarchy).ToList();
            bool Gi(Renderer r) => GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI);
            var sb = new StringBuilder();
            sb.AppendLine($"mesh renderers: {rs.Count}; contribute GI: {rs.Count(Gi)}; of those lit by lightmaps: {rs.Count(r => Gi(r) && r.receiveGI == ReceiveGI.Lightmaps)}, by probes: {rs.Count(r => Gi(r) && r.receiveGI == ReceiveGI.LightProbes)}; with a lightmap after the bake: {rs.Count(r => r.lightmapIndex >= 0 && r.lightmapIndex < 65534)}");
            sb.AppendLine($"light probes baked: {(LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0)}; lightmaps: {LightmapSettings.lightmaps.Length}; lighting settings: {(Lightmapping.lightingSettings ? Lightmapping.lightingSettings.name : "none")}");
            foreach (var g in rs.GroupBy(r => Group(r.transform)).OrderByDescending(g => g.Count()).Take(30))
                sb.AppendLine($"  {g.Key}: {g.Count()} renderers, GI {g.Count(Gi)}, lightmapped {g.Count(r => r.lightmapIndex >= 0 && r.lightmapIndex < 65534)}, scale-in-lightmap {(g.Any() ? g.Average(r => r.scaleInLightmap) : 0):0.##}");
            sb.AppendLine("not in the bake, by mesh (top 25): count, average size, moving (rigidbody/animator above)");
            foreach (var g in rs.Where(r => !Gi(r)).GroupBy(r => r.GetComponent<MeshFilter>()?.sharedMesh ? r.GetComponent<MeshFilter>().sharedMesh.name : "(none)").OrderByDescending(g => g.Count()).Take(25))
                sb.AppendLine($"  {g.Key}: {g.Count()}, size {g.Average(r => r.bounds.size.magnitude):0.0} m, moving {g.Count(r => r.GetComponentInParent<Rigidbody>() || r.GetComponentInParent<Animator>())}, e.g. {Group(g.First().transform)}/{g.First().name}");
            var nonGi = rs.Where(r => !Gi(r)).ToList();
            sb.AppendLine($"not in the bake: {nonGi.Count}; bigger than 1 m and not moving: {nonGi.Count(r => r.bounds.size.magnitude > 1f && !r.GetComponentInParent<Rigidbody>() && !r.GetComponentInParent<Animator>())}");
            File.WriteAllText("Temp/ClaudeCommands/BakeCoverage.report", sb.ToString());
        }

        //   Add Structure To Bake   marks the level's fixed structure (renderers over 1 m that never move: walls, floors,
        //   ceilings, pillars, furniture, long pipes) as Contribute GI, lit from lightmaps, so baked lamps light them.
        //   Left out: anything with a Rigidbody, Animator or gameplay script on it or on a small parent (lifts, doors,
        //   puzzle pieces), the sky world / WORLD envelope, and small bits (they keep light probes). One Undo step;
        //   does NOT save. Needs a bake.
        [MenuItem("Tools/Out of Scale/Lighting/Add Structure To Bake")]
        static void AddStructure()
        {
            Scene scene = SceneManager.GetActiveScene();
            var rs = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true)).ToList();
            var skippedScripts = new System.Collections.Generic.Dictionary<string, int>();
            int small = 0, sky = 0, moving = 0, already = 0;
            var add = new System.Collections.Generic.List<MeshRenderer>();
            foreach (var r in rs)
            {
                if (GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)) { already++; continue; }
                if (SceneOrganizer.IsUnder(r.transform, "Sky World") || SceneOrganizer.IsUnder(r.transform, "WORLD")) { sky++; continue; }
                if (r.bounds.size.magnitude <= 1f) { small++; continue; }
                string why = MovingReason(r.transform);
                if (why != null) { moving++; skippedScripts[why] = skippedScripts.TryGetValue(why, out int c) ? c + 1 : 1; continue; }
                add.Add(r);
            }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add Structure To Bake");
            foreach (var r in add)
            {
                Undo.RecordObject(r.gameObject, "Add Structure To Bake");
                Undo.RecordObject(r, "Add Structure To Bake");
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, GameObjectUtility.GetStaticEditorFlags(r.gameObject) | StaticEditorFlags.ContributeGI);
                r.receiveGI = ReceiveGI.Lightmaps;
            }
            Undo.CollapseUndoOperations(group);
            var sb = new StringBuilder();
            sb.AppendLine($"added to the bake: {add.Count} renderers ({add.Sum(r => Area(r)):0} m² of surface, roughly)");
            sb.AppendLine($"left out: {already} already in, {small} small (light probes), {sky} sky/world, {moving} that move:");
            foreach (var kv in skippedScripts.OrderByDescending(k => k.Value)) sb.AppendLine($"  {kv.Key}: {kv.Value}");
            sb.AppendLine("by mesh (top 20):");
            foreach (var g in add.GroupBy(r => r.GetComponent<MeshFilter>()?.sharedMesh ? r.GetComponent<MeshFilter>().sharedMesh.name : "(none)").OrderByDescending(g => g.Count()).Take(20))
                sb.AppendLine($"  {g.Key}: {g.Count()}");
            File.WriteAllLines("Temp/ClaudeCommands/AddStructure.list", add.Select(r => Group(r.transform) + "/" + r.name));
            sb.AppendLine("full list: Temp/ClaudeCommands/AddStructure.list. Not saved.");
            File.WriteAllText("Temp/ClaudeCommands/BakeCoverage.report", sb.ToString());
        }

        // why a renderer might move: rigidbody / animator / non-Unity script on it or on a parent holding < 60 renderers
        static string MovingReason(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                if (p.GetComponent<Rigidbody>()) return "Rigidbody";
                if (p.GetComponent<Animator>() || p.GetComponent<Animation>()) return "Animator";
                foreach (var mb in p.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) continue;
                    var ty = mb.GetType();
                    string ns = ty.Namespace ?? "";
                    if (ns.StartsWith("UnityEngine") || ns.StartsWith("Unity.") || ns.StartsWith("TMPro")) continue;
                    if (p.GetComponentsInChildren<Renderer>(true).Length >= 60) continue;   // a big group's manager, not a moving part
                    return "script " + ty.Name;
                }
            }
            return null;
        }

        //   Big Outsiders   big (> 2 m) renderers that are not in the bake, with the reason Add Structure skipped them.
        [MenuItem("Tools/Out of Scale/Lighting/Bake Big Outsiders")]
        static void BigOutsiders()
        {
            var rs = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true))
                .Where(r => r.enabled && r.gameObject.activeInHierarchy && r.bounds.size.magnitude > 2f
                         && !GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)).ToList();
            var sb = new StringBuilder($"big renderers not in the bake: {rs.Count}\n");
            foreach (var g in rs.GroupBy(r => (SceneOrganizer.IsUnder(r.transform, "Sky World") ? "sky " : SceneOrganizer.IsUnder(r.transform, "WORLD") ? "world " : "") + (MovingReason(r.transform) ?? "fixed")))
            {
                sb.AppendLine($"[{g.Key}] {g.Count()}");
                foreach (var r in g.Take(8)) sb.AppendLine($"   {Group(r.transform)}/{r.name} size {r.bounds.size:F1} at {r.bounds.center:F1} mat {(r.sharedMaterial ? r.sharedMaterial.name : "-")}");
            }
            File.WriteAllText("Temp/ClaudeCommands/BakeCoverage.report", sb.ToString());
        }

        //   Material Survey   materials on baked structure, by surface area, with metallic / smoothness / tint.
        [MenuItem("Tools/Out of Scale/Lighting/Bake Material Survey")]
        static void MaterialSurvey()
        {
            var rs = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true))
                .Where(r => r.enabled && r.gameObject.activeInHierarchy && GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)).ToList();
            var area = new System.Collections.Generic.Dictionary<Material, float>();
            foreach (var r in rs) foreach (var m in r.sharedMaterials) if (m) area[m] = (area.TryGetValue(m, out float a) ? a : 0) + Area(r) / r.sharedMaterials.Length;
            var sb = new StringBuilder("material | area m² | metallic | smoothness | metallic map | tint | path\n");
            foreach (var kv in area.OrderByDescending(k => k.Value).Take(40))
            {
                var m = kv.Key; float F(string p) => m.HasProperty(p) ? m.GetFloat(p) : -1;
                Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                string map = m.HasProperty("_MetallicGlossMap") && m.GetTexture("_MetallicGlossMap") ? m.GetTexture("_MetallicGlossMap").name : "-";
                sb.AppendLine($"{m.name} | {kv.Value:0} | {F("_Metallic"):0.00} | {F("_Smoothness"):0.00} | {map} | {c.r:0.00} {c.g:0.00} {c.b:0.00} | {m.shader.name} | {AssetDatabase.GetAssetPath(m)}");
            }
            var arnold = area.Keys.Where(m => m.shader.name.Contains("Arnold")).OrderByDescending(m => area[m]).Take(6).ToList();
            foreach (var m in arnold)
            {
                sb.Append($"\n{m.name} ({AssetDatabase.GetAssetPath(m)}):");
                var sh = m.shader;
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    string n = sh.GetPropertyName(i); var t = sh.GetPropertyType(i);
                    string v = t == UnityEngine.Rendering.ShaderPropertyType.Float || t == UnityEngine.Rendering.ShaderPropertyType.Range ? m.GetFloat(n).ToString("0.###")
                             : t == UnityEngine.Rendering.ShaderPropertyType.Color ? m.GetColor(n).ToString("F2")
                             : t == UnityEngine.Rendering.ShaderPropertyType.Texture ? (m.GetTexture(n) ? m.GetTexture(n).name : "-") : m.GetVector(n).ToString("F2");
                    sb.Append($" {n}={v};");
                }
            }
            File.WriteAllText("Temp/ClaudeCommands/BakeCoverage.report", sb.ToString());
        }

        //   Inspect Named   renderers whose object or a parent's name contains any word in Temp/ClaudeCommands/inspect.names
        //   (one per line): path, materials with their main values, bake flags, and the lights within 6 m.
        [MenuItem("Tools/Out of Scale/Lighting/Inspect Named")]
        static void InspectNamed()
        {
            var words = File.ReadAllLines("Temp/ClaudeCommands/inspect.names").Select(w => w.Trim()).Where(w => w.Length > 0).ToArray();
            var scene = SceneManager.GetActiveScene();
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => l.enabled && l.gameObject.activeInHierarchy).ToList();
            var sb = new StringBuilder();
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)))
            {
                bool hit = false; for (Transform p = r.transform; p != null && !hit; p = p.parent) hit = words.Any(w => p.name.IndexOf(w, System.StringComparison.OrdinalIgnoreCase) >= 0);
                if (!hit) continue;
                sb.AppendLine($"{Group(r.transform)}/{r.name} active {r.gameObject.activeInHierarchy} at {r.bounds.center:F1} size {r.bounds.size:F1} GI {GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)} receive {(r is MeshRenderer mr ? mr.receiveGI.ToString() : "-")} lightmap {r.lightmapIndex}");
                foreach (var m in r.sharedMaterials.Where(m => m))
                {
                    var vals = new System.Collections.Generic.List<string>();
                    foreach (var n in new[] { "_BaseColor", "_BASE_COLOR", "_EmissionColor", "_EMISSION_COLOR" }) if (m.HasProperty(n)) vals.Add($"{n} {m.GetColor(n):F2}");
                    foreach (var n in new[] { "_Metallic", "_METALNESS", "_Smoothness", "_SPECULAR_ROUGHNESS" }) if (m.HasProperty(n)) vals.Add($"{n} {m.GetFloat(n):0.##}");
                    if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap")) vals.Add("map " + m.GetTexture("_BaseMap").name);
                    sb.AppendLine($"    mat {m.name} [{m.shader.name}] {AssetDatabase.GetAssetPath(m)} :: {string.Join(", ", vals)} kw {string.Join(" ", m.shaderKeywords)}");
                }
                foreach (var l in lights.Where(l => Vector3.Distance(l.transform.position, r.bounds.center) < 6f))
                    sb.AppendLine($"    light {Group(l.transform)}/{l.name} {l.type} {l.lightmapBakeType} int {l.intensity:0.##} range {l.range:0.#} dist {Vector3.Distance(l.transform.position, r.bounds.center):0.0} color {l.color:F2}");
            }
            File.WriteAllText("Temp/ClaudeCommands/BakeCoverage.report", sb.ToString());
        }

        //   Podium Concrete   the gun / glove podiums get a plain opaque concrete material (a copy of Concrete.mat,
        //   mid grey, matte, not metallic) in place of the bright white transparent WhiteStone. One Undo step; not saved.
        [MenuItem("Tools/Out of Scale/Lighting/Podium Concrete")]
        static void PodiumConcrete()
        {
            const string src = "Assets/Out of Scale/Level/Materials/Concrete.mat", dst = "Assets/Out of Scale/Level/Materials/PodiumConcrete.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(dst);
            if (mat == null)
            {
                AssetDatabase.CopyAsset(src, dst);
                mat = AssetDatabase.LoadAssetAtPath<Material>(dst);
                mat.SetColor("_BaseColor", new Color(0.42f, 0.41f, 0.39f, 1f));
                mat.SetFloat("_Metallic", 0f); mat.SetFloat("_Smoothness", 0.05f);
                mat.SetTextureScale("_BaseMap", new Vector2(1f, 1f));
                EditorUtility.SetDirty(mat); AssetDatabase.SaveAssetIfDirty(mat);
            }
            var names = new[] { "Podium", "Podium (1)", "GlovePodium", "GunPodium" };
            var rs = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true)).Where(r => names.Contains(r.name)).ToList();
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Podium Concrete");
            var sb = new StringBuilder();
            foreach (var r in rs)
            {
                Undo.RecordObject(r, "Podium Concrete");
                var ms = r.sharedMaterials;
                string was = string.Join(",", ms.Select(m => m ? m.name : "-"));
                for (int i = 0; i < ms.Length; i++) if (ms[i] && ms[i].name == "WhiteStone") ms[i] = mat;
                r.sharedMaterials = ms; EditorUtility.SetDirty(r);
                sb.AppendLine($"  {Group(r.transform)}/{r.name}: {was} -> {string.Join(",", ms.Select(m => m ? m.name : "-"))}");
            }
            Undo.CollapseUndoOperations(group);
            File.WriteAllText("Temp/ClaudeCommands/BakeCoverage.report", $"podiums: {rs.Count}\n{sb}Not saved.");
        }

        static float Area(Renderer r) { var s = r.bounds.size; return 2f * (s.x * s.y + s.y * s.z + s.x * s.z); }

        //   Brighten Bake   more bounce everywhere: Lighting Settings indirect intensity and albedo boost from
        //   Temp/ClaudeCommands/brighten.settings ("<indirect> <albedo boost> <lamp bounce>", default "1.5 1.3 1.0"),
        //   and every lamp light's indirect multiplier raised to at least <lamp bounce>. Lamps don't move.
        //   Lighting settings asset is saved; lamp change is one Undo step, scene not saved.
        [MenuItem("Tools/Out of Scale/Lighting/Brighten Bake")]
        static void BrightenBake()
        {
            float indirect = 1.5f, albedo = 1.3f, lampBounce = 1.0f;
            const string f = "Temp/ClaudeCommands/brighten.settings";
            if (File.Exists(f))
            {
                var p = File.ReadAllText(f).Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
                var ci = System.Globalization.CultureInfo.InvariantCulture; var st = System.Globalization.NumberStyles.Float;
                if (p.Length > 0) float.TryParse(p[0], st, ci, out indirect);
                if (p.Length > 1) float.TryParse(p[1], st, ci, out albedo);
                if (p.Length > 2) float.TryParse(p[2], st, ci, out lampBounce);
            }
            var s = Lightmapping.lightingSettings;
            string was = $"indirect {s.indirectScale}, albedo boost {s.albedoBoost}";
            s.indirectScale = indirect; s.albedoBoost = albedo;
            EditorUtility.SetDirty(s); AssetDatabase.SaveAssetIfDirty(s);

            Scene scene = SceneManager.GetActiveScene();
            var lamps = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => (l.type == LightType.Spot || l.type == LightType.Point) && LampTuning.LampKind(l) != "(loose light)").ToList();
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Brighten Bake");
            int raised = 0;
            foreach (var l in lamps.Where(l => l.bounceIntensity < lampBounce)) { Undo.RecordObject(l, "Brighten Bake"); l.bounceIntensity = lampBounce; EditorUtility.SetDirty(l); raised++; }
            Undo.CollapseUndoOperations(group);
            File.WriteAllText("Temp/ClaudeCommands/BakeCoverage.report", $"{s.name}: {was} -> indirect {s.indirectScale}, albedo boost {s.albedoBoost}\nlamp indirect multiplier raised to {lampBounce} on {raised} of {lamps.Count} lamp lights. Scene not saved.");
        }

        static string Group(Transform t)
        {
            var chain = new System.Collections.Generic.List<string>();
            for (; t != null; t = t.parent) chain.Insert(0, t.name);
            return string.Join("/", chain.Skip(1).Take(3));
        }
    }
}
