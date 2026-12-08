using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Compares rooms' lighting so one room can be matched to others of the same wall type.
    //   Report   for every room fill light (rectangle/disc): floor, ceiling and wall materials around it (rays), the
    //            fill's values, and the lamps inside the room (count, summed intensity, values per lamp kind).
    //            Also lists what the Scene view camera sees (renderer + material on a 7x5 grid). Changes nothing.
    public static class RoomCompare
    {
        const string ReportPath = "Temp/ClaudeCommands/RoomCompare.report";

        [MenuItem("Tools/Out of Scale/Lighting/Room Compare/Report")]
        static void ReportMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            var allLights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToList();
            var fills = allLights.Where(l => l.type == LightType.Rectangle || l.type == LightType.Disc).ToList();
            var lamps = allLights.Where(l => l.type == LightType.Point || l.type == LightType.Spot).ToList();

            var sv = SceneView.lastActiveSceneView;
            if (sv != null)
            {
                Vector3 camPos = sv.pivot - sv.rotation * Vector3.forward * sv.cameraDistance;
                sb.AppendLine($"== Scene view from {camPos:F2}");
                var go = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
                var cam = go.AddComponent<Camera>();
                cam.fieldOfView = 60f; cam.aspect = 1.6f;
                cam.transform.SetPositionAndRotation(camPos, sv.rotation);
                var seen = new Dictionary<string, int>();
                for (int i = 0; i < 7; i++)
                    for (int j = 0; j < 5; j++)
                    {
                        Ray ray = cam.ViewportPointToRay(new Vector3((i + 0.5f) / 7f, (j + 0.5f) / 5f, 0f));
                        foreach (var h in Physics.RaycastAll(ray, 40f, ~0, QueryTriggerInteraction.Collide).OrderBy(h => h.distance).Take(2))
                        {
                            var r = h.collider.GetComponent<Renderer>();
                            string key = $"{h.collider.name} [{(r ? string.Join(",", r.sharedMaterials.Where(m => m).Select(m => m.name)) : "no renderer")}]{(h.collider.isTrigger ? " TRIGGER" : "")}";
                            seen[key] = seen.TryGetValue(key, out int n) ? n + 1 : 1;
                        }
                    }
                foreach (var kv in seen.OrderByDescending(k => k.Value)) sb.AppendLine($"  {kv.Value}x {kv.Key}");
                Object.DestroyImmediate(go);
            }

            sb.AppendLine("\n== Rooms (one per fill light)");
            foreach (var f in fills.OrderBy(f => f.transform.position.y))
            {
                Vector3 p = f.transform.position;
                float floorY = Physics.Raycast(p + Vector3.down * 0.1f, Vector3.down, out RaycastHit fh, 12f, ~0, QueryTriggerInteraction.Ignore) ? fh.point.y : p.y - 3f;
                string floorMat = fh.collider ? Mat(fh.collider) : "?";
                string ceilMat = Physics.Raycast(p, Vector3.up, out RaycastHit ch, 3f, ~0, QueryTriggerInteraction.Ignore) ? Mat(ch.collider) : "none";
                var walls = new Dictionary<string, int>();
                Vector3 wp = new Vector3(p.x, floorY + 1.5f, p.z);
                for (int a = 0; a < 16; a++)
                {
                    Vector3 d = Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward;
                    if (Physics.Raycast(wp, d, out RaycastHit wh, 20f, ~0, QueryTriggerInteraction.Ignore))
                    { string m = Mat(wh.collider); walls[m] = walls.TryGetValue(m, out int n) ? n + 1 : 1; }
                }
                Vector2 half = f.type == LightType.Rectangle ? f.areaSize * 0.5f : new Vector2(f.areaSize.x, f.areaSize.x);
                Vector3 right = f.transform.right, up = f.transform.up;
                var inRoom = lamps.Where(l =>
                {
                    Vector3 q = l.transform.position - p;
                    return l.transform.position.y > floorY && l.transform.position.y < p.y + 0.3f
                        && Mathf.Abs(Vector3.Dot(q, right)) < half.x + 0.6f && Mathf.Abs(Vector3.Dot(q, up)) < half.y + 0.6f;
                }).ToList();
                float area = 4f * half.x * half.y;
                float lampSum = inRoom.Where(l => l.enabled && l.gameObject.activeInHierarchy).Sum(l => l.intensity);
                sb.AppendLine($"- {f.name} at {p:F2} floorY {floorY:F2} | {f.type} {f.areaSize.x:0.0}x{f.areaSize.y:0.0} ({area:0.#} m2) int {f.intensity:0.##} indirect {f.bounceIntensity:0.##} col {ColorUtility.ToHtmlStringRGB(f.color)} {f.lightmapBakeType} on {f.enabled && f.gameObject.activeInHierarchy}");
                sb.AppendLine($"    floor [{floorMat}] ceiling [{ceilMat}] walls {string.Join("; ", walls.OrderByDescending(k => k.Value).Select(k => $"{k.Value}x {k.Key}"))}");
                sb.AppendLine($"    lamps {inRoom.Count}, summed intensity {lampSum:0.#}, per m2 {lampSum / Mathf.Max(area, 1f):0.##}");
                foreach (var g in inRoom.GroupBy(l => Kind(l)))
                    sb.AppendLine($"      {g.Key}: {g.Count()} int {string.Join("/", g.Select(l => l.intensity.ToString("0.##")).Distinct())} range {string.Join("/", g.Select(l => l.range.ToString("0.#")).Distinct())} indirect {string.Join("/", g.Select(l => l.bounceIntensity.ToString("0.##")).Distinct())} col {string.Join("/", g.Select(l => ColorUtility.ToHtmlStringRGB(l.color)).Distinct())} {string.Join("/", g.Select(l => l.lightmapBakeType.ToString()).Distinct())}");
            }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        // Surfaces + pictures for the fills named (one name fragment per line) in Temp/ClaudeCommands/roomcompare.rooms.
        // Pictures (rendered from the room's middle, 1.6 m up, looking along the long side) go to Temp/ClaudeCommands/rc_<n>.png.
        [MenuItem("Tools/Out of Scale/Lighting/Room Compare/Surfaces And Pictures")]
        static void SurfacesMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            var names = File.ReadAllLines("Temp/ClaudeCommands/roomcompare.rooms").Where(s => s.Trim().Length > 0).ToList();
            var fills = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Rectangle || l.type == LightType.Disc).ToList();
            sb.AppendLine($"lightmaps {LightmapSettings.lightmaps.Length}, lightingData {(Lightmapping.lightingDataAsset ? AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset) : "none")}");
            int n = 0;
            foreach (string name in names)
            {
                var f = fills.FirstOrDefault(l => l.name.Contains(name.Trim()));
                if (!f) { sb.AppendLine($"no fill matching {name}"); continue; }
                Vector3 p = f.transform.position;
                sb.AppendLine($"\n== {f.name}");
                Physics.Raycast(p + Vector3.down * 0.1f, Vector3.down, out RaycastHit fh, 12f, ~0, QueryTriggerInteraction.Ignore);
                float floorY = fh.collider ? fh.point.y : p.y - 4f;
                var hits = new List<(string, Collider)>();
                if (fh.collider) hits.Add(("floor", fh.collider));
                if (Physics.Raycast(p, Vector3.up, out RaycastHit ch, 3f, ~0, QueryTriggerInteraction.Ignore)) hits.Add(("ceiling", ch.collider));
                Vector3 wp = new Vector3(p.x, floorY + 1.5f, p.z);
                foreach (var d in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
                    if (Physics.Raycast(wp, d, out RaycastHit wh, 20f, ~0, QueryTriggerInteraction.Ignore)) hits.Add(("wall", wh.collider));
                foreach (var (what, c) in hits)
                {
                    var r = c.GetComponent<Renderer>() ?? c.GetComponentInParent<Renderer>();
                    if (!r) { sb.AppendLine($"  {what}: {c.name} no renderer"); continue; }
                    var m = r.sharedMaterial;
                    var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                    string mi = m ? $"{m.name} shader {m.shader.name} base {(m.HasProperty("_BaseColor") ? ColorUtility.ToHtmlStringRGB(m.GetColor("_BaseColor")) : "-")} metal {(m.HasProperty("_Metallic") ? m.GetFloat("_Metallic").ToString("0.##") : "-")} smooth {(m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness").ToString("0.##") : "-")} emis {(m.IsKeywordEnabled("_EMISSION") && m.HasProperty("_EmissionColor") ? ColorUtility.ToHtmlStringRGB(m.GetColor("_EmissionColor")) : "off")}" : "no mat";
                    sb.AppendLine($"  {what}: {r.name} [{mi}] lmIndex {r.lightmapIndex} scale {(r is MeshRenderer mr ? mr.scaleInLightmap.ToString("0.##") : "-")} GI {((flags & StaticEditorFlags.ContributeGI) != 0)} receiveGI {(r is MeshRenderer mr2 ? mr2.receiveGI.ToString() : "-")}");
                }
                if (fh.collider && fh.collider.GetComponent<Renderer>() is Renderer fr)
                {
                    Vector3 anchor = fr.probeAnchor ? fr.probeAnchor.position : fr.bounds.center;
                    sb.AppendLine($"  floor bounds {fr.bounds.center:F2} size {fr.bounds.size:F2} probeUsage {fr.lightProbeUsage} anchor {(fr.probeAnchor ? fr.probeAnchor.name : "none")} -> {Probe(anchor)}");
                    sb.AppendLine($"  probe at floor+0.3 under fill: {Probe(new Vector3(p.x, floorY + 0.3f, p.z))}, at floor+1.6: {Probe(new Vector3(p.x, floorY + 1.6f, p.z))}");
                    var lp = LightmapSettings.lightProbes;
                    if (lp != null)
                    {
                        var pos = lp.positions; var sh = lp.bakedProbes;
                        var near = Enumerable.Range(0, pos.Length).Where(i => Vector3.Distance(pos[i], anchor) < 6f).OrderBy(i => Vector3.Distance(pos[i], anchor)).Take(8);
                        foreach (int i in near) sb.AppendLine($"    probe {i} at {pos[i]:F2} d {Vector3.Distance(pos[i], anchor):F1} ambient {Amb(sh[i])}");
                    }
                }
                // picture
                var go = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
                var cam = go.AddComponent<Camera>();
                cam.fieldOfView = 70f;
                Vector3 along = f.areaSize.y > f.areaSize.x ? f.transform.up : f.transform.right;
                along.y = 0; along.Normalize();
                float len = Mathf.Max(f.areaSize.x, f.areaSize.y);
                cam.transform.position = new Vector3(p.x, floorY + 1.6f, p.z) - along * (len * 0.4f);
                cam.transform.rotation = Quaternion.LookRotation(along + Vector3.down * 0.1f);
                var rt = new RenderTexture(960, 540, 24);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply();
                float lum = 0; foreach (var px in tex.GetPixels()) lum += px.grayscale; lum /= 960 * 540;
                File.WriteAllBytes($"Temp/ClaudeCommands/rc_{n}.png", tex.EncodeToPNG());
                sb.AppendLine($"  picture rc_{n}.png, mean brightness {lum:0.###}");
                RenderTexture.active = null; cam.targetTexture = null;
                Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
                n++;
            }
            File.WriteAllText(ReportPath, sb.ToString());
        }

        // What is near the point in Temp/ClaudeCommands/roomcompare.point ("x y z"): every light within 4 m and every
        // renderer whose bounds come within 1 m (with emission). Changes nothing.
        [MenuItem("Tools/Out of Scale/Lighting/Room Compare/Near Point")]
        static void NearPointMenu()
        {
            var v = File.ReadAllText("Temp/ClaudeCommands/roomcompare.point").Split(' ').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Vector3 at = new Vector3(v[0], v[1], v[2]);
            var sb = new StringBuilder($"near {at:F2}\n");
            Scene scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            foreach (var l in roots.SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => Vector3.Distance(l.transform.position, at) < 4f))
                sb.AppendLine($"  LIGHT {Path(l.transform)} at {l.transform.position:F2} d {Vector3.Distance(l.transform.position, at):F2} {l.type} {l.lightmapBakeType} int {l.intensity:0.##} range {l.range:0.#} on {l.enabled && l.gameObject.activeInHierarchy}");
            foreach (var r in roots.SelectMany(r => r.GetComponentsInChildren<Renderer>(true)).Where(r => r.bounds.SqrDistance(at) < 1f))
            {
                var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                string em = string.Join(",", r.sharedMaterials.Where(m => m).Select(m => $"{m.name}{(m.IsKeywordEnabled("_EMISSION") && m.HasProperty("_EmissionColor") ? " EMIS " + m.GetColor("_EmissionColor") : "")} gi {m.globalIlluminationFlags}"));
                sb.AppendLine($"  RENDERER {Path(r.transform)} bounds {r.bounds.center:F2}/{r.bounds.size:F2} GI {((flags & StaticEditorFlags.ContributeGI) != 0)} active {r.enabled && r.gameObject.activeInHierarchy} [{em}]");
            }
            // realtime / mixed lights that reach the point, reflection probes around it, selection, materials of nearby walls
            foreach (var l in roots.SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => l.lightmapBakeType != LightmapBakeType.Baked && l.enabled && l.gameObject.activeInHierarchy && (l.type == LightType.Directional || Vector3.Distance(l.transform.position, at) < l.range + 2f)))
                sb.AppendLine($"  REALTIME {Path(l.transform)} {l.type} {l.lightmapBakeType} int {l.intensity:0.##} range {l.range:0.#} col {ColorUtility.ToHtmlStringRGB(l.color)} pos {l.transform.position:F1} fwd {l.transform.forward:F2} culling {l.cullingMask}");
            foreach (var rp in roots.SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(true)).Where(p => p.bounds.SqrDistance(at) < 1f || Vector3.Distance(p.transform.position, at) < 12f))
            {
                var tex = rp.mode == UnityEngine.Rendering.ReflectionProbeMode.Custom ? rp.customBakedTexture : rp.bakedTexture;
                sb.AppendLine($"  REFLPROBE {Path(rp.transform)} mode {rp.mode} contains {rp.bounds.Contains(at)} bounds {rp.bounds.center:F1}/{rp.bounds.size:F1} importance {rp.importance} intensity {rp.intensity:0.##} box {rp.boxProjection} clear {rp.clearFlags} bg {rp.backgroundColor} tex {(tex ? AssetDatabase.GetAssetPath(tex) : "none")} enabled {rp.enabled && rp.gameObject.activeInHierarchy}");
            }
            if (Selection.activeGameObject)
            {
                var s = Selection.activeGameObject;
                sb.AppendLine($"  SELECTED {Path(s.transform)} at {s.transform.position:F2} components {string.Join(", ", s.GetComponents<Component>().Select(c => c ? c.GetType().Name : "missing"))}");
            }
            foreach (string mn in new[] { "1x1 MetalWall", "DarkPlatforms", "WallShade1" })
            {
                var m = roots.SelectMany(r => r.GetComponentsInChildren<Renderer>(true)).SelectMany(r => r.sharedMaterials).FirstOrDefault(x => x && x.name == mn);
                if (!m) continue;
                sb.AppendLine($"  MAT {mn}: {AssetDatabase.GetAssetPath(m)} shader {m.shader.name} " + string.Join(" ", new[] { "_Metallic", "_Smoothness", "_SpecularHighlights", "_EnvironmentReflections", "_WorkflowMode" }.Where(m.HasProperty).Select(p => $"{p} {m.GetFloat(p):0.##}")) + $" base {(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").ToString() : "-")} spec {(m.HasProperty("_SpecColor") ? m.GetColor("_SpecColor").ToString() : "-")} metalMap {(m.HasProperty("_MetallicGlossMap") && m.GetTexture("_MetallicGlossMap") ? m.GetTexture("_MetallicGlossMap").name : "none")}");
            }
            File.WriteAllText(ReportPath, sb.ToString());
        }

        // Hot light probes: a probe whose ambient is over 5x the median of its neighbours (within 2.7 m). Report lists all.
        // Fix replaces only the probes whose indices are in Temp/ClaudeCommands/roomcompare.fix (space separated) with the
        // average of their neighbours, and saves the lighting data asset (scene is not saved). Old values go in the report.
        [MenuItem("Tools/Out of Scale/Lighting/Room Compare/Hot Probes Report")]
        static void HotReport() => HotProbes(false);
        [MenuItem("Tools/Out of Scale/Lighting/Room Compare/Hot Probes Fix Listed")]
        static void HotFix() => HotProbes(true);

        static void HotProbes(bool fix)
        {
            var lp = LightmapSettings.lightProbes;
            var sb = new StringBuilder();
            if (lp == null) { File.WriteAllText(ReportPath, "no light probes"); return; }
            var pos = lp.positions; var sh = lp.bakedProbes;
            System.Func<int, float> L = i => sh[i][0, 0] * 0.3f + sh[i][1, 0] * 0.59f + sh[i][2, 0] * 0.11f;
            var neigh = new Dictionary<int, List<int>>();
            var grid = new Dictionary<Vector3Int, List<int>>();
            for (int i = 0; i < pos.Length; i++)
            {
                var k = Vector3Int.FloorToInt(pos[i] / 3f);
                if (!grid.TryGetValue(k, out var lst)) grid[k] = lst = new List<int>();
                lst.Add(i);
            }
            var hot = new List<int>();
            for (int i = 0; i < pos.Length; i++)
            {
                var k = Vector3Int.FloorToInt(pos[i] / 3f);
                var ns = new List<int>();
                for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                    if (grid.TryGetValue(k + new Vector3Int(x, y, z), out var lst))
                        ns.AddRange(lst.Where(j => j != i && Vector3.Distance(pos[j], pos[i]) < 2.7f));
                neigh[i] = ns;
                if (ns.Count < 3) continue;
                var vals = ns.Select(L).OrderBy(f => f).ToList();
                float med = vals[vals.Count / 2];
                if (L(i) > 5f * Mathf.Max(med, 0.05f) && L(i) > 1f) hot.Add(i);
            }
            sb.AppendLine($"probes {pos.Length}, hot {hot.Count}");
            foreach (int i in hot) sb.AppendLine($"  {i} at {pos[i]:F2} lum {L(i):0.##} neighbour median {neigh[i].Select(L).OrderBy(f => f).ElementAt(neigh[i].Count / 2):0.##} ({neigh[i].Count} neighbours)");
            if (fix)
            {
                var list = File.ReadAllText("Temp/ClaudeCommands/roomcompare.fix").Split(new[] { ' ', '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
                foreach (int i in list)
                {
                    var ns = neigh[i].Where(j => !hot.Contains(j)).ToList();
                    var avg = new UnityEngine.Rendering.SphericalHarmonicsL2();
                    foreach (int j in ns) avg += sh[j];
                    avg *= 1f / ns.Count;
                    sb.AppendLine($"  FIX {i}: was {Amb(sh[i])} now {Amb(avg)} (average of {ns.Count})");
                    sh[i] = avg;
                }
                lp.bakedProbes = sh;
                EditorUtility.SetDirty(lp);
                if (Lightmapping.lightingDataAsset) EditorUtility.SetDirty(Lightmapping.lightingDataAsset);
                AssetDatabase.SaveAssets();
                sb.AppendLine($"  saved; check now: {string.Join(", ", list.Select(i => $"{i} {Amb(LightmapSettings.lightProbes.bakedProbes[i])}"))}");
            }
            File.WriteAllText(ReportPath, sb.ToString());
        }

        // For every hot probe: which probe-lit renderers (not in a lightmap, blending probes) get noticeably brighter
        // because of it (compares interpolated probe light with and without the hot probes, by temporarily swapping the
        // probe data in memory; restored at the end, nothing saved). Pictures from 1.2 m above each hot probe that
        // affects something: rcp_<index>_now.png and rcp_<index>_fixed.png.
        [MenuItem("Tools/Out of Scale/Lighting/Room Compare/Hot Probes Impact")]
        static void HotImpact()
        {
            var lp = LightmapSettings.lightProbes;
            var pos = lp.positions; var orig = lp.bakedProbes;
            System.Func<UnityEngine.Rendering.SphericalHarmonicsL2, float> L = s => s[0, 0] * 0.3f + s[1, 0] * 0.59f + s[2, 0] * 0.11f;
            var hot = new List<int>(); var patched = (UnityEngine.Rendering.SphericalHarmonicsL2[])orig.Clone();
            for (int i = 0; i < pos.Length; i++)
            {
                var ns = Enumerable.Range(0, pos.Length).Where(j => j != i && (pos[j] - pos[i]).sqrMagnitude < 2.7f * 2.7f).ToList();
                if (ns.Count < 3) continue;
                float med = ns.Select(j => L(orig[j])).OrderBy(f => f).ElementAt(ns.Count / 2);
                if (L(orig[i]) > 5f * Mathf.Max(med, 0.05f) && L(orig[i]) > 1f)
                {
                    hot.Add(i);
                    var avg = new UnityEngine.Rendering.SphericalHarmonicsL2();
                    var good = ns.Where(j => L(orig[j]) <= 5f * Mathf.Max(med, 0.05f)).ToList();
                    foreach (int j in good) avg += orig[j];
                    patched[i] = avg * (1f / Mathf.Max(good.Count, 1));
                }
            }
            Scene scene = SceneManager.GetActiveScene();
            var rends = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Renderer>(false))
                .Where(r => r.enabled && r.lightmapIndex < 0 && r.lightProbeUsage == UnityEngine.Rendering.LightProbeUsage.BlendProbes && !(r is ParticleSystemRenderer)).ToList();
            var anchors = rends.Select(r => r.probeAnchor ? r.probeAnchor.position : r.bounds.center).ToList();
            var now = anchors.Select(a => { LightProbes.GetInterpolatedProbe(a, null, out var s); return L(s); }).ToList();
            var sb = new StringBuilder($"hot {hot.Count}, probe-lit renderers {rends.Count}\n");
            try
            {
                lp.bakedProbes = patched;
                var fixd = anchors.Select(a => { LightProbes.GetInterpolatedProbe(a, null, out var s); return L(s); }).ToList();
                var hit = Enumerable.Range(0, rends.Count).Where(k => now[k] > 1.3f * fixd[k] && now[k] - fixd[k] > 0.3f).ToList();
                foreach (int h in hot)
                {
                    var mine = hit.Where(k => Vector3.Distance(anchors[k], pos[h]) < 6f).OrderByDescending(k => now[k] / fixd[k]).ToList();
                    sb.AppendLine($"\n{h} at {pos[h]:F2} lum {L(orig[h]):0.##} -> {L(patched[h]):0.##}; brightens {mine.Count} objects");
                    foreach (int k in mine.Take(8))
                        sb.AppendLine($"    {Path(rends[k].transform)} [{(rends[k].sharedMaterial ? rends[k].sharedMaterial.name : "-")}] size {rends[k].bounds.size:F1} x{now[k] / fixd[k]:0.0} ({now[k]:0.##} vs {fixd[k]:0.##})");
                }
                // pictures
                foreach (int h in hot)
                {
                    if (!hit.Any(k => Vector3.Distance(anchors[k], pos[h]) < 6f)) continue;
                    foreach (var (tag, data) in new[] { ("now", orig), ("fixed", patched) })
                    {
                        lp.bakedProbes = data;
                        Shoot(pos[h] + Vector3.up * 1.2f, h, $"Temp/ClaudeCommands/rcp_{h}_{tag}.png");
                    }
                }
            }
            finally { lp.bakedProbes = orig; }
            File.WriteAllText(ReportPath, sb.ToString());
        }

        // Scene view picture three ways: as is, without the realtime moon directional(s), without moonlight volume meshes.
        // Everything is put back; nothing saved.
        [MenuItem("Tools/Out of Scale/Lighting/Room Compare/Moon Test")]
        static void MoonTest()
        {
            var sv = SceneView.lastActiveSceneView;
            Vector3 camPos = sv.pivot - sv.rotation * Vector3.forward * sv.cameraDistance;
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            var suns = roots.SelectMany(r => r.GetComponentsInChildren<Light>(false)).Where(l => l.type == LightType.Directional && l.enabled).ToList();
            var vols = roots.SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(false)).Where(r => r.enabled && r.name.StartsWith("Moonlight Volume")).ToList();
            var sb = new StringBuilder();
            foreach (var l in suns) sb.AppendLine($"{l.name}: shadows {l.shadows} strength {l.shadowStrength} ");
            sb.AppendLine($"shadow distance {QualitySettings.shadowDistance} urp {(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset u ? u.shadowDistance.ToString() : "-")}");
            System.Action<string> shot = name =>
            {
                var go = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
                var cam = go.AddComponent<Camera>(); cam.fieldOfView = 60f;
                cam.transform.SetPositionAndRotation(camPos, sv.rotation);
                var rt = new RenderTexture(688, 300, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                var tex = new Texture2D(688, 300, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 688, 300), 0, 0); tex.Apply();
                File.WriteAllBytes($"Temp/ClaudeCommands/moon_{name}.png", tex.EncodeToPNG());
                RenderTexture.active = null; cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
            };
            try
            {
                shot("asis");
                for (int i = 0; i < suns.Count; i++) { suns[i].enabled = false; shot("nosun" + i); suns[i].enabled = true; }
                var probes = roots.SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(false)).Where(p => p.enabled && p.bounds.Contains(camPos + sv.rotation * Vector3.forward * 6f)).ToList();
                foreach (var p in probes) p.enabled = false; shot("noprobe"); foreach (var p in probes) p.enabled = true;
                sb.AppendLine("probes off: " + string.Join(", ", probes.Select(p => p.name)));
                shot("asis2");
            }
            finally { foreach (var l in suns) l.enabled = true; foreach (var r in vols) r.enabled = true; }
            File.WriteAllText(ReportPath, sb.ToString());
        }

        // Renders from "px py pz fx fy fz" in Temp/ClaudeCommands/roomcompare.view to Temp/ClaudeCommands/view.png.
        [MenuItem("Tools/Out of Scale/Lighting/Room Compare/Shot From View File")]
        static void ShotFromFile()
        {
            var v = File.ReadAllText("Temp/ClaudeCommands/roomcompare.view").Split(' ').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var go = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>(); cam.fieldOfView = 60f;
            cam.transform.SetPositionAndRotation(new Vector3(v[0], v[1], v[2]), Quaternion.LookRotation(new Vector3(v[3], v[4], v[5])));
            var rt = new RenderTexture(688, 300, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            var tex = new Texture2D(688, 300, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 688, 300), 0, 0); tex.Apply();
            File.WriteAllBytes("Temp/ClaudeCommands/view.png", tex.EncodeToPNG());
            RenderTexture.active = null; cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
        }

        static void Shoot(Vector3 at, int seed, string file)
        {
            // look toward the most open horizontal direction, tilted down
            Vector3 best = Vector3.forward; float far = -1;
            for (int a = 0; a < 8; a++)
            {
                Vector3 d = Quaternion.Euler(0, a * 45f, 0) * Vector3.forward;
                float dist = Physics.Raycast(at, d, out RaycastHit h, 30f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 30f;
                if (dist > far) { far = dist; best = d; }
            }
            Vector3 camPos = at - best * Mathf.Min(1.5f, Physics.Raycast(at, -best, out RaycastHit b, 3f, ~0, QueryTriggerInteraction.Ignore) ? b.distance - 0.3f : 1.5f);
            var go = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 75f; cam.nearClipPlane = 0.05f;
            cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(best + Vector3.down * 0.45f));
            var rt = new RenderTexture(640, 360, 24); cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(640, 360, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0); tex.Apply();
            File.WriteAllBytes(file, tex.EncodeToPNG());
            RenderTexture.active = null; cam.targetTexture = null;
            Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
        }

        static string Path(Transform t) => t.parent ? Path(t.parent) + "/" + t.name : t.name;

        static string Probe(Vector3 at)
        {
            LightProbes.GetInterpolatedProbe(at, null, out UnityEngine.Rendering.SphericalHarmonicsL2 sh);
            return Amb(sh);
        }

        static string Amb(UnityEngine.Rendering.SphericalHarmonicsL2 sh)
        {
            var c = new Color(sh[0, 0], sh[1, 0], sh[2, 0]);
            return $"{c.r:0.00}/{c.g:0.00}/{c.b:0.00}";
        }

        static string Mat(Collider c)
        {
            var r = c.GetComponent<Renderer>() ?? c.GetComponentInParent<Renderer>();
            return r && r.sharedMaterial ? r.sharedMaterial.name : $"{c.name}(no mat)";
        }

        static string Kind(Light l)
        {
            Transform t = l.transform;
            while (t.parent && t.parent.parent && !t.parent.name.Contains("Lamps") && !t.parent.name.Contains("Pendants")) t = t.parent;
            string n = t.name;
            int cut = n.IndexOfAny(new[] { '(', ' ' });
            return (t.parent ? t.parent.name + "/" : "") + (cut > 0 ? n.Substring(0, cut) : n);
        }
    }
}
