using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Read-only: what the Scene view camera is looking at. Raycasts from the centre of the Scene view and lists every
    // renderer near the hit with its material, static/GI flags, lightmap index and scale, and probe usage.
    // Output: Temp/ClaudeCommands/ViewProbe.report
    public static class ViewProbe
    {
        [MenuItem("Tools/Out of Scale/Lighting/View Probe Report")]
        static void Report()
        {
            var sb = new StringBuilder();
            try
            {
                var sv = SceneView.lastActiveSceneView;
                Vector3 fwd = sv.rotation * Vector3.forward;
                Vector3 pos = sv.pivot - fwd * sv.cameraDistance;
                sb.AppendLine($"scene view camera {pos} looking {fwd} (pivot {sv.pivot})");
                var ray = new Ray(pos, fwd);
                var hits = Physics.RaycastAll(ray, 200f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).Take(5).ToList();
                foreach (var h in hits) sb.AppendLine($"ray hit {Path(h.collider.transform)} at {h.point} normal {h.normal} dist {h.distance:0.0}");
                Vector3 p = hits.Count > 0 ? hits[0].point : sv.pivot;
                sb.AppendLine("lights within 15 m of the view point:");
                foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(l => (l.transform.position - p).magnitude < 15f).OrderBy(l => (l.transform.position - p).magnitude))
                    sb.AppendLine($"  {Path(l.transform)} | {l.type} {l.lightmapBakeType} intensity {l.intensity:0.##} at {l.transform.position} dist {(l.transform.position - p).magnitude:0.0}");
                sb.AppendLine($"\nrenderers within 6 m of {p}:");
                foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                             .Where(r => r.enabled && r.gameObject.activeInHierarchy && (r.bounds.ClosestPoint(p) - p).magnitude < 6f)
                             .OrderBy(r => (r.bounds.ClosestPoint(p) - p).magnitude))
                {
                    var mf = r.GetComponent<MeshFilter>();
                    bool gi = GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI);
                    sb.AppendLine($"  {Path(r.transform)} | mats {string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null"))} | mesh {(mf && mf.sharedMesh ? mf.sharedMesh.name + (mf.sharedMesh.uv2 != null && mf.sharedMesh.uv2.Length > 0 ? " uv2" : " NO-uv2") : "-")}"
                        + $" | GI {gi} receive {r.receiveGI} lmIndex {r.lightmapIndex} scale {r.scaleInLightmap} | probes {r.lightProbeUsage} | dist {(r.bounds.ClosestPoint(p) - p).magnitude:0.0} | size {r.bounds.size}");
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/ViewProbe.report", sb.ToString());
        }

        // Read-only: objects whose name or mesh contains the text in viewprobe.find, with the lights within 4 m of each
        // (type, mode, shadows, radius) and the renderers within 1.5 m. Output: Temp/ClaudeCommands/ViewProbe.find.report
        [MenuItem("Tools/Out of Scale/Lighting/Find Named Report")]
        static void FindNamed()
        {
            var sb = new StringBuilder();
            try
            {
                string q = File.ReadAllText("Temp/ClaudeCommands/viewprobe.find").Trim().ToLowerInvariant();
                var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
                var rends = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
                foreach (var r in rends.Where(r => Path(r.transform).ToLowerInvariant().Contains(q) || (r.GetComponent<MeshFilter>()?.sharedMesh?.name ?? "").ToLowerInvariant().Contains(q)))
                {
                    var c = r.bounds.center;
                    sb.AppendLine($"== {Path(r.transform)} | mesh {r.GetComponent<MeshFilter>()?.sharedMesh?.name} | bounds {r.bounds.min}..{r.bounds.max} | GI {GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)} shadows {r.shadowCastingMode} | active {r.enabled && r.gameObject.activeInHierarchy}");
                    foreach (var l in lights.Where(l => (l.transform.position - c).magnitude < 4f).OrderBy(l => (l.transform.position - c).magnitude))
                        sb.AppendLine($"   light {Path(l.transform)} | {l.type} {l.lightmapBakeType} int {l.intensity:0.##} range {l.range:0.#} shadows {l.shadows} radius {l.shapeRadius:0.###} angle {l.spotAngle:0} enabled {l.enabled && l.gameObject.activeInHierarchy} at {l.transform.position} fwd {l.transform.forward} dist {(l.transform.position - c).magnitude:0.00}");
                    foreach (var o in rends.Where(o => o != r && (o.bounds.ClosestPoint(c) - c).magnitude < 1.5f).OrderBy(o => (o.bounds.ClosestPoint(c) - c).magnitude).Take(25))
                        sb.AppendLine($"   near {Path(o.transform)} | {o.sharedMaterial?.name} | bounds {o.bounds.min}..{o.bounds.max} | GI {GameObjectUtility.AreStaticEditorFlagsSet(o.gameObject, StaticEditorFlags.ContributeGI)} shadows {o.shadowCastingMode} active {o.enabled && o.gameObject.activeInHierarchy}");
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/ViewProbe.find.report", sb.ToString());
        }

        // Read-only test renders: viewprobe.cmp = line 1 camera position, line 2 look-at point, then one hierarchy-path
        // substring per line. Renders the view as is, then once with each listed object's renderers hidden (restored after).
        // Output: Temp/Captures/cmp_0.png (as is), cmp_1.png ... and ViewProbe.cmp.report
        [MenuItem("Tools/Out of Scale/Lighting/Compare Hidden Renders")]
        static void CompareHidden()
        {
            var sb = new StringBuilder();
            var go = new GameObject("cmpcam") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var lines = File.ReadAllLines("Temp/ClaudeCommands/viewprobe.cmp").Where(l => l.Trim().Length > 0).ToArray();
                Vector3 V3(string s) { var a = s.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); return new Vector3(a[0], a[1], a[2]); }
                Vector3 pos = V3(lines[0]), at = V3(lines[1]);
                var cam = go.AddComponent<Camera>(); cam.fieldOfView = 60f; cam.nearClipPlane = 0.03f;
                go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>().renderPostProcessing = true;
                cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(at - pos));
                var all = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
                Directory.CreateDirectory("Temp/Captures");
                for (int i = 1; i <= lines.Length - 1; i++)
                {
                    var hide = i == 1 ? new Renderer[0] : all.Where(r => r.enabled && Path(r.transform).Contains(lines[i].Trim())).ToArray();
                    foreach (var r in hide) r.enabled = false;
                    Render(cam, $"Temp/Captures/cmp_{i - 1}.png");
                    foreach (var r in hide) r.enabled = true;
                    sb.AppendLine($"cmp_{i - 1}: hid {hide.Length} renderers for '{(i == 1 ? "-" : lines[i].Trim())}'");
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Object.DestroyImmediate(go);
            File.WriteAllText("Temp/ClaudeCommands/ViewProbe.cmp.report", sb.ToString());
        }

        static void Render(Camera cam, string file)
        {
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var res = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            cam.targetTexture = rt; cam.Render(); Graphics.Blit(rt, res);
            var prev = RenderTexture.active; RenderTexture.active = res;
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply(); RenderTexture.active = prev; cam.targetTexture = null;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(rt); Object.DestroyImmediate(res); Object.DestroyImmediate(tex);
        }

        // Turns Contribute GI off (lit by light probes instead) on every renderer whose hierarchy path contains a line of
        // viewprobe.gioff; one Undo step; saves the scene. Takes effect in the lightmaps at the next bake.
        // Output: Temp/ClaudeCommands/ViewProbe.gioff.report
        [MenuItem("Tools/Out of Scale/Lighting/Contribute GI Off Listed")]
        static void GiOff()
        {
            var sb = new StringBuilder();
            try
            {
                var keys = File.ReadAllLines("Temp/ClaudeCommands/viewprobe.gioff").Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                Undo.IncrementCurrentGroup(); int grp = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Contribute GI Off");
                foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => keys.Any(k => Path(r.transform).Contains(k))))
                {
                    var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                    if ((flags & StaticEditorFlags.ContributeGI) == 0) { sb.AppendLine($"already off: {Path(r.transform)}"); continue; }
                    Undo.RecordObject(r.gameObject, "gi off"); Undo.RecordObject(r, "gi off");
                    GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags & ~StaticEditorFlags.ContributeGI);
                    r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r.gameObject);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                    sb.AppendLine($"off: {Path(r.transform)}");
                }
                Undo.CollapseUndoOperations(grp);
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                sb.AppendLine("scene saved");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/ViewProbe.gioff.report", sb.ToString());
        }

        // metal-wall pieces that are lit differently from the rest (not lightmapped, other scale, missing uv2, odd material)
        [MenuItem("Tools/Out of Scale/Lighting/Metal Wall Outliers Report")]
        static void Outliers()
        {
            var sb = new StringBuilder();
            try
            {
                var all = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.gameObject.activeInHierarchy && r.enabled).ToList();
                var metal = all.Where(r => r.sharedMaterials.Any(m => m && m.name.Contains("MetalWall"))).ToList();
                sb.AppendLine($"metal wall renderers: {metal.Count}");
                foreach (var r in metal)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    bool gi = GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI);
                    bool uv2 = mf && mf.sharedMesh && mf.sharedMesh.uv2 != null && mf.sharedMesh.uv2.Length > 0;
                    bool odd = !gi || r.lightmapIndex < 0 || r.scaleInLightmap != 1f || !uv2 || r.sharedMaterials.Length > 1 || (mf && mf.sharedMesh && !mf.sharedMesh.name.StartsWith("WallBrick"));
                    if (odd) sb.AppendLine($"  {Path(r.transform)} | mats {string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null"))} | mesh {(mf && mf.sharedMesh ? mf.sharedMesh.name : "-")} uv2 {uv2} | GI {gi} lm {r.lightmapIndex} scale {r.scaleInLightmap} | at {r.bounds.center} size {r.bounds.size}");
                }
                sb.AppendLine();
                sb.AppendLine("round-window objects:");
                foreach (var r in all.Where(r => r.name.ToLower().Contains("window") || (r.transform.parent && r.transform.parent.name.ToLower().Contains("window"))))
                    sb.AppendLine($"  {Path(r.transform)} | mats {string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null"))} | GI {GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)} lm {r.lightmapIndex} | at {r.bounds.center} size {r.bounds.size}");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/MetalOutliers.report", sb.ToString());
        }

        static string Path(Transform t) => t.parent ? Path(t.parent) + "/" + t.name : t.name;
    }
}
