using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Read-only. Compares the Light settings inside WallLight and WallLightHang lamps between
    // OutOfScale Final (active) and OutOfScale Final Lit (opened additively, closed without saving).
    // Report: Temp/ClaudeCommands/LampLightCompare.report
    public static class LampLightCompare
    {
        const string FinalPath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string LitPath = "Assets/Out of Scale/OutOfScale Final Lit.unity";
        const string ReportPath = "Temp/ClaudeCommands/LampLightCompare.report";

        class Rec
        {
            public string lamp, type, path, light;
            public Vector3 lampPos;
            public Dictionary<string, string> v = new Dictionary<string, string>();
        }

        [MenuItem("Tools/Out of Scale/Lighting/Compare Wall Lamp Lights (Final vs Final Lit)")]
        static void Run()
        {
            var sb = new StringBuilder();
            var final = SceneManager.GetSceneByPath(FinalPath);
            if (!final.IsValid() || !final.isLoaded) { Write("failed: OutOfScale Final is not open\n"); return; }

            var info = new FileInfo(LitPath);
            long size = info.Length; var mtime = info.LastWriteTimeUtc;
            var lit = SceneManager.GetSceneByPath(LitPath);
            bool opened = false;
            if (!lit.IsValid() || !lit.isLoaded) { lit = EditorSceneManager.OpenScene(LitPath, OpenSceneMode.Additive); opened = true; }

            List<Rec> a, b;
            try { a = Collect(final); b = Collect(lit); }
            finally { if (opened) EditorSceneManager.CloseScene(lit, true); }
            info.Refresh();
            sb.AppendLine($"Final Lit file unchanged: {(info.Length == size && info.LastWriteTimeUtc == mtime ? "yes" : "NO")}");

            foreach (string type in new[] { "WallLight", "WallLightHang" })
            {
                var fa = a.Where(r => r.type == type).ToList();
                var fb = b.Where(r => r.type == type).ToList();
                sb.AppendLine($"\n================ {type} ================");
                sb.AppendLine($"lamps with lights: Final {fa.Select(r => r.path).Distinct().Count()} ({fa.Count} lights) | Final Lit {fb.Select(r => r.path).Distinct().Count()} ({fb.Count} lights)");
                var keys = fa.Concat(fb).SelectMany(r => r.v.Keys).Distinct().ToList();
                sb.AppendLine("setting: Final values (count)  ||  Final Lit values (count)");
                foreach (var k in keys)
                {
                    string va = Dist(fa, k), vb = Dist(fb, k);
                    sb.AppendLine($"  {(va == vb ? "  " : "* ")}{k,-22} {va}  ||  {vb}");
                }

                // pair lamps by position (within 0.5 m), then list per-lamp differences
                var pairs = new List<(Rec x, Rec y)>();
                var freeB = new List<Rec>(fb);
                foreach (var x in fa)
                {
                    var y = freeB.Where(r => r.light == x.light && (r.lampPos - x.lampPos).sqrMagnitude < 0.25f)
                                 .OrderBy(r => (r.lampPos - x.lampPos).sqrMagnitude).FirstOrDefault();
                    if (y == null) continue;
                    freeB.Remove(y);
                    pairs.Add((x, y));
                }
                var diffs = pairs.Select(p => (p, d: keys.Where(k => Get(p.x, k) != Get(p.y, k)).ToList())).Where(t => t.d.Count > 0).ToList();
                sb.AppendLine($"paired lights (same place): {pairs.Count}; identical: {pairs.Count - diffs.Count}; different: {diffs.Count}; Final only: {fa.Count - pairs.Count}; Final Lit only: {freeB.Count}");
                foreach (var g in diffs.GroupBy(t => string.Join(", ", t.d.Select(k => $"{k} {Get(t.p.x, k)} vs {Get(t.p.y, k)}"))).OrderByDescending(g => g.Count()).Take(25))
                    sb.AppendLine($"  {g.Count(),3} x  {g.Key}   e.g. {g.First().p.x.lamp}");
            }
            sb.AppendLine("\n(* = differs. Values per light; local pos/rot are relative to the lamp root.)");
            Write(sb.ToString());
        }

        static string Dist(List<Rec> rs, string k) =>
            rs.Count == 0 ? "-" : string.Join(" | ", rs.GroupBy(r => Get(r, k)).OrderByDescending(g => g.Count()).Take(5).Select(g => $"{g.Key} ({g.Count()})"))
                                  + (rs.Select(r => Get(r, k)).Distinct().Count() > 5 ? " | ..." : "");

        static string Get(Rec r, string k) => r.v.TryGetValue(k, out var s) ? s : "-";

        static List<Rec> Collect(Scene scene)
        {
            var list = new List<Rec>();
            foreach (var l in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)))
            {
                if (l.type == LightType.Rectangle || l.type == LightType.Disc) continue;
                // lamp = nearest ancestor whose name (or nearest prefab source) says WallLight / WallLightHang
                Transform root = null; string type = null;
                for (var p = l.transform; p != null && type == null; p = p.parent)
                {
                    string n = p.name;
                    var inst = PrefabUtility.IsAnyPrefabInstanceRoot(p.gameObject) ? PrefabUtility.GetCorrespondingObjectFromOriginalSource(p.gameObject) : null;
                    string src = inst ? inst.name : "";
                    if (n.StartsWith("WallLightHang") || src.StartsWith("WallLightHang")) type = "WallLightHang";
                    else if (n.StartsWith("WallLight") || src.StartsWith("WallLight")) type = "WallLight";
                    if (type != null) root = p;
                }
                if (type == null) continue;
                var r = new Rec { lamp = root.name, type = type, path = PathOf(root), light = l.name, lampPos = root.position };
                var lp = root.InverseTransformPoint(l.transform.position);
                var lr = (Quaternion.Inverse(root.rotation) * l.transform.rotation).eulerAngles;
                r.v["light type"] = l.type.ToString();
                r.v["mode"] = l.lightmapBakeType.ToString();
                r.v["intensity"] = l.intensity.ToString("0.###");
                r.v["range"] = l.range.ToString("0.##");
                r.v["spot angle"] = l.type == LightType.Spot ? l.spotAngle.ToString("0.#") : "-";
                r.v["inner spot angle"] = l.type == LightType.Spot ? l.innerSpotAngle.ToString("0.#") : "-";
                r.v["colour"] = "#" + ColorUtility.ToHtmlStringRGB(l.color);
                r.v["colour temperature"] = l.useColorTemperature ? l.colorTemperature.ToString("0") + " K" : "off";
                r.v["indirect multiplier"] = l.bounceIntensity.ToString("0.##");
                r.v["shadows"] = l.shadows.ToString();
                r.v["shape radius (baked)"] = l.shapeRadius.ToString("0.###");
                r.v["shadow strength"] = l.shadowStrength.ToString("0.##");
                r.v["near plane"] = l.shadowNearPlane.ToString("0.##");
                r.v["cookie"] = l.cookie ? l.cookie.name : "none";
                r.v["render mode"] = l.renderMode.ToString();
                r.v["enabled"] = (l.enabled && l.gameObject.activeInHierarchy).ToString();
                r.v["local pos"] = $"({lp.x:0.##},{lp.y:0.##},{lp.z:0.##})";
                r.v["local rot"] = $"({lr.x:0},{lr.y:0},{lr.z:0})";
                if (l.TryGetComponent(out UniversalAdditionalLightData d))
                {
                    r.v["bias source"] = d.usePipelineSettings ? "pipeline" : $"custom {l.shadowBias:0.##}|{l.shadowNormalBias:0.##}";
                    r.v["soft shadow quality"] = d.softShadowQuality.ToString();
                }
                list.Add(r);
            }
            return list;
        }

        static string PathOf(Transform t)
        {
            string p = t.name;
            for (t = t.parent; t != null; t = t.parent) p = t.name + "/" + p;
            return p;
        }

        static void Write(string s)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, s);
        }
    }
}
