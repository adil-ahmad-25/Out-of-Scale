using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Read-only. For every light inside a WallLight lamp (not WallLightHang) in the active scene, finds the wall
    // behind it and reports how the light is aimed relative to that wall, its cone and its shadow setup.
    // Report: Temp/ClaudeCommands/WallLightAim.report
    public static class WallLightAim
    {
        const string ReportPath = "Temp/ClaudeCommands/WallLightAim.report";

        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Aim Report")]
        static void Run()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder($"Scene {scene.path}\n");
            var rows = new List<(string lamp, string aim, float spot, string mode, bool shadows, float outDeg, float downDeg)>();
            foreach (var l in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)))
            {
                if (l.type == LightType.Rectangle || l.type == LightType.Disc) continue;
                Transform lamp = null;
                for (var p = l.transform; p != null && lamp == null; p = p.parent)
                {
                    var src = PrefabUtility.IsAnyPrefabInstanceRoot(p.gameObject) ? PrefabUtility.GetCorrespondingObjectFromOriginalSource(p.gameObject) : null;
                    string s = src ? src.name : "";
                    if ((p.name.StartsWith("WallLight") && !p.name.StartsWith("WallLightHang")) || (s.StartsWith("WallLight") && !s.StartsWith("WallLightHang"))) lamp = p;
                    if (p.name.StartsWith("WallLightHang") || s.StartsWith("WallLightHang")) break;
                }
                if (lamp == null) continue;

                // wall: nearest hit among horizontal directions within 1.2 m, ignoring the lamp's own colliders
                Vector3 o = l.transform.position;
                RaycastHit best = default; bool found = false;
                for (int a = 0; a < 16; a++)
                {
                    Vector3 d = Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward;
                    foreach (var h in Physics.RaycastAll(o, d, 1.2f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                    {
                        if (h.transform.IsChildOf(lamp)) continue;
                        if (!found || h.distance < best.distance) { best = h; found = true; }
                        break;
                    }
                }
                string aim; float outDeg = float.NaN, downDeg = Vector3.Angle(l.transform.forward, Vector3.down);
                if (l.type != LightType.Spot) aim = l.type.ToString();
                else if (!found) aim = "no wall within 1.2 m";
                else
                {
                    Vector3 n = best.normal; n.y = 0; n.Normalize();
                    outDeg = Vector3.Angle(l.transform.forward, n);   // 0 = straight out of the wall, 90 = along it, 180 = into it
                    Vector3 f = l.transform.forward;
                    float along = Mathf.Abs(Vector3.Dot(f, Vector3.Cross(Vector3.up, n)));
                    aim = downDeg < 30 ? "down the wall" : outDeg < 45 ? "out of the wall" : along > 0.7f ? "SIDEWAYS along the wall" : outDeg > 135 ? "INTO the wall" : "up / mixed";
                }
                rows.Add((lamp.name, aim, l.type == LightType.Spot ? l.spotAngle : 0, l.lightmapBakeType.ToString(), l.shadows != LightShadows.None, outDeg, downDeg));
            }

            sb.AppendLine($"wall-lamp lights: {rows.Count}");
            foreach (var g in rows.GroupBy(r => r.aim).OrderByDescending(g => g.Count()))
            {
                sb.AppendLine($"\n{g.Key}: {g.Count()}  (cone {string.Join("/", g.Select(r => r.spot.ToString("0")).Distinct())}, shadows on {g.Count(r => r.shadows)})");
                foreach (var r in g.Take(40))
                    sb.AppendLine($"   {r.lamp}  angle from wall normal {r.outDeg:0}°, from straight down {r.downDeg:0}°, {r.mode}");
            }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
