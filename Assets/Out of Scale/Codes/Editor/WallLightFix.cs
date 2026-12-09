using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Fix for wall-light (WallLight prefab, not WallLightHang) lights in the active scene:
    //   light moved 12 cm out from the wall (into the shade), aimed 40 deg down and out, 140 deg cone, 70 deg inner.
    //   Lamps themselves never move; intensity / range / colour unchanged.
    // Capture renders a few wall lamps to Docs/Renders/wall lights/<label> <lamp>.png (no scene change).
    // Reports: Temp/ClaudeCommands/WallLightFix.report
    public static class WallLightFix
    {
        const string ReportPath = "Temp/ClaudeCommands/WallLightFix.report";
        const string RenderDir = "Docs/Renders/wall lights";
        const float OutFromWall = 0.12f, DownDeg = 40f, Cone = 140f, Inner = 70f;
        static readonly string[] CaptureLamps = { "Door Cue R18", "WallLight R23", "WallLight R47", "Door Cue R33", "WallLight (fill)", "WallLight R13 (1)" };

        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Capture Before")]
        static void CaptureBefore() => Capture("before");

        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Capture After")]
        static void CaptureAfter() => Capture("after");

        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Apply")]
        static void Apply()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder($"Scene {scene.path} dirty={scene.isDirty}\n");
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write(sb.Append("failed: in Play mode\n")); return; }

            var items = Collect(scene);
            var lampPos = items.Select(i => i.lamp).Distinct().ToDictionary(t => t, t => (t.position, t.rotation));

            string stamp = System.DateTime.Now.ToString("yyyyMMdd-HHmmss");
            const string temp = "Assets/__wallfix_temp.unity";
            EditorSceneManager.SaveScene(scene, temp, true);
            Directory.CreateDirectory("Backups");
            string backup = $"Backups/{scene.name} before wall light fix {stamp}.unity";
            File.Copy(temp, backup, true);
            AssetDatabase.DeleteAsset(temp);
            sb.AppendLine($"Backup: {backup}");

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Wall Light Fix");
            int group = Undo.GetCurrentGroup();
            int noWall = 0;
            float maxMove = 0f;
            foreach (var it in items)
            {
                var l = it.light;
                Vector3 n; Vector3 pos = l.transform.position;
                if (it.hasWall)
                {
                    n = it.normal;
                    float signed = Vector3.Dot(pos - it.wallPoint, n);
                    pos += n * (OutFromWall - signed);
                }
                else
                {
                    noWall++;
                    n = l.transform.forward; n.y = 0; n = n.sqrMagnitude > 1e-4f ? n.normalized : it.lamp.forward;
                }
                Vector3 fwd = (n * Mathf.Cos(DownDeg * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(DownDeg * Mathf.Deg2Rad)).normalized;
                Undo.RecordObject(l.transform, "Wall Light Fix");
                Undo.RecordObject(l, "Wall Light Fix");
                maxMove = Mathf.Max(maxMove, (pos - l.transform.position).magnitude);
                l.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up));
                if (l.type == LightType.Spot)
                {
                    l.spotAngle = Cone;
                    l.innerSpotAngle = Inner;
                }
                EditorUtility.SetDirty(l); EditorUtility.SetDirty(l.transform);
            }
            Undo.CollapseUndoOperations(group);

            int lampsMoved = lampPos.Count(kv => (kv.Key.position - kv.Value.position).sqrMagnitude > 1e-8f || Quaternion.Angle(kv.Key.rotation, kv.Value.rotation) > 0.01f);
            sb.AppendLine($"wall-light lights fixed: {items.Count} (in {lampPos.Count} lamps); no wall found (aim kept, only tilted/cone): {noWall}; largest light move {maxMove:0.00} m; lamps moved: {lampsMoved}");
            var after = Collect(scene);
            int bad = after.Count(i => i.light.type == LightType.Spot && (Mathf.Abs(i.light.spotAngle - Cone) > 0.1f));
            if (lampsMoved != 0 || bad != 0)
            {
                Undo.RevertAllDownToGroup(group);
                Write(sb.Append($"failed: verification (lamps moved {lampsMoved}, wrong cone {bad}), reverted, not saved\n"));
                return;
            }
            foreach (var g in after.GroupBy(i => i.hasWall ? $"{Vector3.Angle(i.light.transform.forward, i.normal):0} deg from wall normal, {Vector3.Dot(i.light.transform.position - i.wallPoint, i.normal):0.00} m out" : "no wall").OrderByDescending(g => g.Count()))
                sb.AppendLine($"  {g.Count(),3} x {g.Key}");
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"scene {(saved ? "SAVED" : "NOT saved")}; NOT baked");
            Write(sb.Append("done\n"));
        }

        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Distance Report")]
        static void Distances()
        {
            var sb = new StringBuilder();
            sb.AppendLine("light distance from its lamp root (wall lamps), largest first");
            foreach (var it in Collect(EditorSceneManager.GetActiveScene()).OrderByDescending(i => (i.light.transform.position - i.lamp.position).magnitude).Take(15))
                sb.AppendLine($"  {(it.light.transform.position - it.lamp.position).magnitude:0.00} m  {it.lamp.name}/{it.light.name}  wall {(it.hasWall ? "yes" : "no")}  lamp at {it.lamp.position:F2} light at {it.light.transform.position:F2}");
            sb.AppendLine("done");
            Write(sb);
        }

        // Lights more than 0.2 m from their lamp root (lamp not against the detected wall): put them 12 cm in front
        // of the lamp along the lamp's own forward (horizontal), aimed 40 deg down. Also reports how well lamp
        // forward agrees with the wall normal on the other lamps.
        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Fix Far Lights")]
        static void FixFar()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder();
            var items = Collect(scene);
            var agree = items.Where(i => i.hasWall && (i.light.transform.position - i.lamp.position).magnitude <= 0.2f)
                             .Select(i => { var f = i.lamp.forward; f.y = 0; return Vector3.Angle(f.normalized, i.normal); }).ToList();
            sb.AppendLine($"lamp forward vs wall normal on near lamps: within 20 deg {agree.Count(a => a < 20)}, opposite (>160) {agree.Count(a => a > 160)}, other {agree.Count(a => a >= 20 && a <= 160)}");
            bool flip = agree.Count(a => a > 160) > agree.Count(a => a < 20);
            var far = items.Where(i => (i.light.transform.position - i.lamp.position).magnitude > 0.2f).ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            foreach (var it in far)
            {
                Vector3 n = it.lamp.forward; n.y = 0; n = n.normalized * (flip ? -1 : 1);
                float dy = 0f;
                Vector3 pos = it.lamp.position + n * OutFromWall + Vector3.up * dy;
                Vector3 fwd = (n * Mathf.Cos(DownDeg * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(DownDeg * Mathf.Deg2Rad)).normalized;
                Undo.RecordObject(it.light.transform, "Wall Light Fix Far");
                it.light.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up));
                EditorUtility.SetDirty(it.light.transform);
                sb.AppendLine($"  {it.lamp.name}/{it.light.name}: now {(it.light.transform.position - it.lamp.position).magnitude:0.00} m from lamp, facing {n:F2}");
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"fixed {far.Count}; scene {(saved ? "SAVED" : "NOT saved")}");
            sb.AppendLine("done");
            Write(sb);
        }

        // Wall-light lamps mounted on a ceiling (lamp forward points down): light 12 cm below the mount, aimed straight down.
        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Fix Ceiling-Mounted")]
        static void FixCeiling()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder();
            var items = Collect(scene).Where(i => Vector3.Dot(i.lamp.forward, Vector3.down) > 0.9f).ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            foreach (var it in items)
            {
                Undo.RecordObject(it.light.transform, "Wall Light Fix Ceiling");
                it.light.transform.SetPositionAndRotation(it.lamp.position + it.lamp.forward * OutFromWall, Quaternion.LookRotation(Vector3.down, it.lamp.up));
                EditorUtility.SetDirty(it.light.transform);
                sb.AppendLine($"  {it.lamp.name}: light {(it.light.transform.position - it.lamp.position).magnitude:0.00} m below mount, aimed down");
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"ceiling-mounted fixed {items.Count}; scene {(saved ? "SAVED" : "NOT saved")}");
            sb.AppendLine("done");
            Write(sb);
        }

        // Balanced: wall lights aimed 20 deg down (keeps their current outward direction), 150 deg cone, 90 deg inner.
        // Ceiling-mounted lamps keep pointing straight down, same cone. Positions unchanged.
        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Apply Balanced")]
        static void ApplyBalanced()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder();
            var items = Collect(scene);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            int wall = 0, ceiling = 0;
            foreach (var it in items)
            {
                var l = it.light;
                Undo.RecordObject(l.transform, "Wall Light Balanced");
                Undo.RecordObject(l, "Wall Light Balanced");
                bool ceil = Vector3.Dot(it.lamp.forward, Vector3.down) > 0.9f;
                if (!ceil)
                {
                    Vector3 n = l.transform.forward; n.y = 0;
                    if (n.sqrMagnitude < 1e-4f) { n = it.lamp.forward; n.y = 0; }
                    n.Normalize();
                    Vector3 fwd = (n * Mathf.Cos(20f * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(20f * Mathf.Deg2Rad)).normalized;
                    l.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
                    wall++;
                }
                else ceiling++;
                if (l.type == LightType.Spot) { l.spotAngle = 150f; l.innerSpotAngle = 90f; }
                EditorUtility.SetDirty(l); EditorUtility.SetDirty(l.transform);
            }
            Undo.CollapseUndoOperations(group);
            var down = items.Where(i => Vector3.Dot(i.lamp.forward, Vector3.down) <= 0.9f).Select(i => Vector3.Angle(i.light.transform.forward, Vector3.down)).ToList();
            sb.AppendLine($"wall lights re-aimed: {wall} (angle from straight down {down.Min():0}-{down.Max():0}, i.e. ~20 deg below horizontal); ceiling-mounted kept down: {ceiling}; cone 150 / inner 90 on all");
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"scene {(saved ? "SAVED" : "NOT saved")}; NOT baked");
            sb.AppendLine("done");
            Write(sb);
        }

        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Capture Balanced")]
        static void CaptureBalanced() => Capture("balanced");

        [MenuItem("Tools/Out of Scale/Lighting/Wall Light Fix/Capture R33 Lamps 4 Sides")]
        static void CaptureSides()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder();
            Directory.CreateDirectory(RenderDir);
            var go = new GameObject("__WallLightCapture") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60; cam.nearClipPlane = 0.05f; cam.scene = scene;
            const int W = 480, H = 320;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            var lamps = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true))
                             .Where(t => t.name == "Door Cue R33 (2)" || t.name == "Door Cue R33 (8)").ToList();
            foreach (var lamp in lamps)
            {
                sb.AppendLine($"{lamp.name}: pos {lamp.position:F2} fwd {lamp.forward:F2} up {lamp.up:F2} right {lamp.right:F2}");
                var dirs = new[] { ("+z", Vector3.forward), ("-z", Vector3.back), ("+x", Vector3.right), ("-x", Vector3.left) };
                foreach (var (label, d) in dirs)
                {
                    go.transform.position = lamp.position + d * 1.8f;
                    go.transform.rotation = Quaternion.LookRotation(lamp.position - go.transform.position, Vector3.up);
                    cam.targetTexture = rt; var prev = RenderTexture.active; cam.Render();
                    RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, W, H), 0, 0); tex.Apply();
                    RenderTexture.active = prev; cam.targetTexture = null;
                    string file = $"{RenderDir}/side {lamp.name} from {label}.png";
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    sb.AppendLine("  " + file);
                }
            }
            Object.DestroyImmediate(go); rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
            sb.AppendLine("done");
            Write(sb);
        }

        class Item { public Light light; public Transform lamp; public bool hasWall; public Vector3 normal, wallPoint; }

        static List<Item> Collect(UnityEngine.SceneManagement.Scene scene)
        {
            var list = new List<Item>();
            foreach (var l in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)))
            {
                if (l.type == LightType.Rectangle || l.type == LightType.Disc || l.lightmapBakeType == LightmapBakeType.Realtime) continue;
                Transform lamp = LampOf(l.transform);
                if (lamp == null) continue;
                var it = new Item { light = l, lamp = lamp };
                // wall = nearest non-lamp hit in 16 horizontal directions within 1.2 m, measured from the lamp root
                Vector3 o = lamp.position + Vector3.up * (l.transform.position.y - lamp.position.y);
                float bestD = float.MaxValue;
                for (int a = 0; a < 16; a++)
                {
                    Vector3 d = Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward;
                    foreach (var h in Physics.RaycastAll(o + Vector3.zero, d, 1.2f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                    {
                        if (h.transform.IsChildOf(lamp)) continue;
                        if (h.distance < bestD) { bestD = h.distance; it.hasWall = true; it.wallPoint = h.point; var n = h.normal; n.y = 0; it.normal = n.normalized; }
                        break;
                    }
                }
                if (it.hasWall && it.normal.sqrMagnitude < 0.5f) it.hasWall = false;
                list.Add(it);
            }
            return list;
        }

        static Transform LampOf(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                var src = PrefabUtility.IsAnyPrefabInstanceRoot(p.gameObject) ? PrefabUtility.GetCorrespondingObjectFromOriginalSource(p.gameObject) : null;
                string s = src ? src.name : "";
                if (p.name.StartsWith("WallLightHang") || s.StartsWith("WallLightHang")) return null;
                if (p.name.StartsWith("WallLight") || s.StartsWith("WallLight")) return p;
            }
            return null;
        }

        static void Capture(string label)
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder($"capture {label}\n");
            var items = Collect(scene);
            Directory.CreateDirectory(RenderDir);
            var go = new GameObject("__WallLightCapture") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 65; cam.nearClipPlane = 0.05f; cam.farClipPlane = 60f;
            cam.scene = scene;
            const int W = 900, H = 560;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            try
            {
                foreach (string name in CaptureLamps)
                {
                    var it = items.FirstOrDefault(i => i.lamp.name == name && i.hasWall);
                    if (it == null) { sb.AppendLine($"  {name}: not found"); continue; }
                    Vector3 lp = it.lamp.position;
                    go.transform.position = lp + it.normal * 2.6f + Vector3.down * 0.2f;
                    go.transform.rotation = Quaternion.LookRotation((lp + Vector3.down * 0.5f) - go.transform.position, Vector3.up);
                    cam.targetTexture = rt;
                    var prev = RenderTexture.active;
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev; cam.targetTexture = null;
                    string file = $"{RenderDir}/{label} {name}.png";
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    sb.AppendLine($"  {file}");
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
                rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
            }
            Write(sb.Append("done\n"));
        }

        static void Write(StringBuilder sb)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
