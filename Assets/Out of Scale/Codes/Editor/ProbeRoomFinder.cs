using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Read-only. Lists, per RoomRegistry room above y 34, the lamps, windows, crates inside it, plus every reflection
    // probe's world box and the level's renderer bounds. Output: Temp/ClaudeCommands/ProbeRooms.report
    public static class ProbeRoomFinder
    {
        [MenuItem("Tools/Out of Scale/Lighting/Reflection Probes/Room Contents Report")]
        static void Run()
        {
            var sb = new StringBuilder();
            try
            {
                var reg = Object.FindObjectsByType<RoomRegistry>(FindObjectsInactive.Include, FindObjectsSortMode.None).First();
                var sv = SceneView.lastActiveSceneView;
                sb.AppendLine($"view {sv.camera.transform.position} fwd {sv.camera.transform.forward} fov {sv.camera.fieldOfView} dirty {UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty}");
                foreach (var p in Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    sb.AppendLine($"probe {p.name} pos {p.transform.position} active {p.isActiveAndEnabled} box {p.bounds.min} .. {p.bounds.max} {p.mode} res {p.resolution} tex {(p.texture ? p.texture.name : "none")} parent {p.transform.parent?.name}");
                var rs = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.enabled).ToList();
                var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
                foreach (var room in reg.rooms.Where(r => r.bounds.max.y > 34f))
                {
                    var vols = room.volumes.Count > 0 ? room.volumes : new System.Collections.Generic.List<Bounds> { room.bounds };
                    bool In(Vector3 p) => vols.Any(v => { var e = v; e.Expand(1f); return e.Contains(p); });
                    sb.AppendLine($"\n#{room.index} {room.bounds.min} .. {room.bounds.max} vols {vols.Count}");
                    foreach (var l in lights.Where(l => l.type != LightType.Rectangle && In(l.transform.position)))
                        sb.AppendLine($"   light {l.transform.parent?.name}/{l.name} {l.type} {l.lightmapBakeType} i{l.intensity:0.#} {l.transform.position}");
                    foreach (var l in lights.Where(l => l.type == LightType.Rectangle && In(l.transform.position)))
                        sb.AppendLine($"   FILL {l.name} i{l.intensity:0.##}");
                    foreach (var g in rs.Where(r => In(r.bounds.center) && (r.name.ToLower().Contains("window") || r.transform.root.name.ToLower().Contains("window") || r.name.ToLower().Contains("moon") || r.transform.parent && (r.transform.parent.name.StartsWith("Container") || r.transform.parent.name.StartsWith("Lmap")))).GroupBy(r => r.name.ToLower().Contains("moon") ? r.name : r.transform.parent ? r.transform.parent.name : r.name))
                        sb.AppendLine($"   obj {g.Key} {g.First().bounds.center}");
                }
                foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t => t.position.y > 33f && (t.name.StartsWith("Container") || t.name.Contains("Sizable") || t.name.Contains("Lmap") || t.name.StartsWith("MainWindow") || t.name.StartsWith("WindowsBrick") || t.name.StartsWith("WindowBrick"))))
                    sb.AppendLine($"T {t.name} {t.position}");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/ProbeRooms.report", sb.ToString());
        }

        // Renders every "name px py pz yaw pitch" line of Temp/ClaudeCommands/shots.txt to Temp/ClaudeCommands/shot_<name>.png
        [MenuItem("Tools/Out of Scale/Lighting/Reflection Probes/Render Shots")]
        static void Shots()
        {
            var sb = new StringBuilder("scene " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path + "\n");
            var go = new GameObject("tmp shot") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 500f;
            var main = Camera.main;
            if (main != null) { cam.CopyFrom(main); cam.fieldOfView = 60f; }
            var rt = new RenderTexture(800, 470, 24); cam.targetTexture = rt;
            var tex = new Texture2D(800, 470, TextureFormat.RGB24, false);
            foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/shots.txt").Where(l => l.Trim().Length > 0))
            {
                var a = line.Split(' '); var v = a.Skip(1).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                cam.transform.SetPositionAndRotation(new Vector3(v[0], v[1], v[2]), Quaternion.Euler(v[4], v[3], 0));
                cam.Render(); cam.Render();
                RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 800, 470), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes($"Temp/ClaudeCommands/shot_{a[0]}.png", tex.EncodeToPNG());
            }
            cam.targetTexture = null;
            Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
            File.WriteAllText("Temp/ClaudeCommands/Shots.report", sb.ToString());
        }

        // Read-only: wall distances inside the two dark rooms, and everything above y 42 with its box, to plan probe boxes
        [MenuItem("Tools/Out of Scale/Lighting/Reflection Probes/Top Floor Survey")]
        static void Survey()
        {
            var sb = new StringBuilder("scene " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path + "\n");
            foreach (var at in new[] { new Vector3(-42f, 46.5f, 20f), new Vector3(-50f, 46.5f, 36f), new Vector3(-50f, 46.5f, 46f), new Vector3(-39f, 46.5f, 1f) })
                foreach (var d in new[] { Vector3.left, Vector3.right, Vector3.forward, Vector3.back, Vector3.up, Vector3.down })
                    foreach (var h in Physics.RaycastAll(at, d, 40f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).Take(2))
                        sb.AppendLine($"{at} {d}: {h.collider.name} at {h.point}");
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                         .Where(r => r.enabled && r.bounds.max.y > 43f && r.bounds.size.magnitude > 3f && r.transform.root.name != "== SKY PROPS ==")
                         .OrderBy(r => r.bounds.center.x))
                sb.AppendLine($"R {r.name} | {(r.sharedMaterial ? r.sharedMaterial.name : "-")} | {r.bounds.min:F1} {r.bounds.max:F1} | root {r.transform.root.name}");
            File.WriteAllText("Temp/ClaudeCommands/TopFloor.report", sb.ToString());
        }
    }
}
