using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Reflection probes for the top floor of OutOfScale Final, leaving out two rooms that must stay as dark as possible.
    // "Room Probe 1" already covers everything below the top floor and is left alone; three probes cover the rest.
    // Static pieces of the dark rooms that still touch a probe box (slabs shared with other rooms) ignore probes.
    // Apply is safe to re-run. Saves only if the scene had no unsaved edits. No lightmap bake, no lamp changes.
    // Report: Temp/ClaudeCommands/TopFloorProbes.report
    public static class TopFloorProbes
    {
        const string Folder = "Assets/Out of Scale/Lighting/TopFloorProbes";

        // the two dark rooms, measured wall to wall
        static readonly Bounds[] Dark =
        {
            MinMax(new Vector3(-47.49f, 40.69f, 8.43f), new Vector3(-36.65f, 48.61f, 30.24f)),   // arched windows + crates
            MinMax(new Vector3(-57.32f, 43.19f, 30.66f), new Vector3(-42.55f, 48.61f, 50.93f)),  // brick corner + wall lantern
        };

        // name, where it looks from, box min, box max. No box reaches into a dark room.
        static readonly (string name, Vector3 eye, Vector3 min, Vector3 max)[] Probes =
        {
            ("Top Probe South", new Vector3(-22f, 40.5f, -14.5f), new Vector3(-58f, 39.4f, -25f), new Vector3(33f, 58f, 8.1f)),
            ("Top Probe East", new Vector3(-21f, 46.5f, 61f), new Vector3(-42.25f, 42.95f, 30.5f), new Vector3(33f, 70f, 89f)),
            ("Top Probe West", new Vector3(-47f, 46.5f, 53.7f), new Vector3(-58f, 42.95f, 51.1f), new Vector3(-42.25f, 58f, 89f)),
        };

        static Bounds MinMax(Vector3 a, Vector3 b) { var x = new Bounds(); x.SetMinMax(a, b); return x; }

        [MenuItem("Tools/Out of Scale/Lighting/Reflection Probes/Top Floor Probes")]
        static void Apply()
        {
            var sb = new StringBuilder();
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                if (scene.path != "Assets/Out of Scale/OutOfScale Final.unity" || SceneManager.sceneCount != 1 ||
                    EditorApplication.isPlayingOrWillChangePlaymode || Lightmapping.isRunning)
                { sb.AppendLine("SKIPPED: OutOfScale Final must be the only open scene, not playing or baking; now " + scene.path); Write(sb); return; }
                bool wasDirty = scene.isDirty;

                const string temp = "Assets/__probes_temp.unity";
                EditorSceneManager.SaveScene(scene, temp, true);
                Directory.CreateDirectory("Backups");
                string backup = $"Backups/{scene.name} before top floor probes {System.DateTime.Now:yyyyMMdd-HHmmss}.unity";
                File.Copy(temp, backup, true);
                AssetDatabase.DeleteAsset(temp);
                sb.AppendLine("backup " + backup);

                var existing = Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None).ToList();
                foreach (var old in existing.Where(p => Probes.Any(x => x.name == p.name)).ToList())
                { existing.Remove(old); Undo.DestroyObjectImmediate(old.gameObject); }
                var main = existing.First(p => p.name == "Room Probe 1");

                if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Out of Scale/Lighting", "TopFloorProbes");
                foreach (var (name, eye, min, max) in Probes)
                {
                    var go = new GameObject(name);
                    Undo.RegisterCreatedObjectUndo(go, "Top floor probes");
                    go.transform.SetParent(main.transform.parent, false);
                    go.transform.position = eye;
                    var p = go.AddComponent<ReflectionProbe>();
                    p.size = max - min;
                    p.center = (min + max) * 0.5f - eye;
                    p.resolution = 128;
                    p.hdr = true;
                    p.nearClipPlane = main.nearClipPlane; p.farClipPlane = main.farClipPlane; p.shadowDistance = main.shadowDistance;
                    p.clearFlags = main.clearFlags; p.backgroundColor = main.backgroundColor; p.cullingMask = main.cullingMask;
                    p.intensity = main.intensity; p.importance = main.importance; p.blendDistance = main.blendDistance; p.boxProjection = main.boxProjection;
                    string path = $"{Folder}/{name}.exr";
                    if (!Lightmapping.BakeReflectionProbe(p, path)) { sb.AppendLine("FAILED to render " + name); continue; }
                    AssetDatabase.ImportAsset(path);
                    p.mode = ReflectionProbeMode.Custom;
                    p.customBakedTexture = AssetDatabase.LoadAssetAtPath<Texture>(path);
                    EditorUtility.SetDirty(p);
                    existing.Add(p);
                    sb.AppendLine($"added {name}: box {p.bounds.min} .. {p.bounds.max}, texture {(p.customBakedTexture ? p.customBakedTexture.name : "NONE")}, overlaps a dark room: {Dark.Any(d => d.Intersects(p.bounds))}");
                }
                sb.AppendLine($"Room Probe 1 overlaps a dark room: {Dark.Any(d => d.Intersects(main.bounds))}");

                // static pieces of the dark rooms that touch a probe box: no probe reflections
                var rs = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.enabled).ToList();
                bool InDark(MeshRenderer r) => Dark.Any(d => { var e = d; e.Expand(0.2f); return e.Intersects(r.bounds); });
                var off = rs.Where(r => InDark(r) && !LightingSetup.IsDynamic(r.gameObject) && !IsMoving(r) && existing.Any(p => p.bounds.Intersects(r.bounds))).ToList();
                foreach (var r in off.Where(r => r.reflectionProbeUsage != ReflectionProbeUsage.Off))
                {
                    Undo.RecordObject(r, "Top floor probes");
                    r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    EditorUtility.SetDirty(r);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                }
                sb.AppendLine($"dark-room pieces set to ignore probes: {off.Count}: {string.Join(", ", off.Select(r => r.name).Distinct().Take(40))}");

                // check 1: what still reflects a probe inside the dark rooms
                var lit = rs.Where(r => InDark(r) && r.reflectionProbeUsage != ReflectionProbeUsage.Off && existing.Any(p => p.bounds.Intersects(r.bounds))).ToList();
                sb.AppendLine($"CHECK dark rooms: {rs.Count(InDark)} pieces, {lit.Count} still touch a probe: {string.Join(", ", lit.Select(r => r.name).Take(20))}");
                // check 2: level pieces no probe reaches
                var bare = rs.Where(r => !InDark(r) && r.transform.root.name != "== SKY PROPS ==" && !existing.Any(p => p.bounds.Intersects(r.bounds))).ToList();
                sb.AppendLine($"CHECK coverage: {bare.Count} pieces outside the dark rooms have no probe");
                foreach (var g in bare.GroupBy(r => r.transform.root.name).OrderByDescending(g => g.Count()).Take(30))
                    sb.AppendLine($"  {g.Count()} x {g.Key} e.g. {g.First().name} {g.First().bounds.min:F1} {g.First().bounds.max:F1}");

                EditorSceneManager.MarkSceneDirty(scene);
                if (wasDirty) sb.AppendLine("NOT saved: the scene had unsaved edits");
                else sb.AppendLine("saved: " + EditorSceneManager.SaveScene(scene));
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Write(sb);
        }

        // Read-only: where Room Probe 1 is now and how far the level reaches below the top floor
        [MenuItem("Tools/Out of Scale/Lighting/Reflection Probes/Room Probe 1 Survey")]
        static void SurveyMain()
        {
            var sb = new StringBuilder("scene " + SceneManager.GetActiveScene().path + " dirty " + SceneManager.GetActiveScene().isDirty + "\n");
            try
            {
                foreach (var p in Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None))
                    sb.AppendLine($"{p.name} pos {p.transform.position} scale {p.transform.lossyScale} box {p.bounds.min} .. {p.bounds.max} {p.mode} tex {(p.texture ? AssetDatabase.GetAssetPath(p.texture) : "none")}");
                var rs = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.bounds.min.y < 42f &&
                    !SceneOrganizer.IsUnder(r.transform, "Sky World") && !SceneOrganizer.IsUnder(r.transform, "== SKY PROPS ==")).ToList();
                foreach (var (n, key) in new (string, System.Func<Bounds, float>)[] { ("min x", b => b.min.x), ("max x", b => -b.max.x), ("min y", b => b.min.y), ("min z", b => b.min.z), ("max z", b => -b.max.z) })
                    foreach (var r in rs.OrderBy(r => key(r.bounds)).Where((r, k) => k < 6 || k % 60 == 0).Take(10))
                        sb.AppendLine($"{n}: {r.transform.root.name}/{r.name} mat {(r.sharedMaterial ? r.sharedMaterial.name : "-")} {r.bounds.min:F1} {r.bounds.max:F1}");
                foreach (var r in rs.Where(r => r.bounds.center.x > -47.5f && r.bounds.center.x < -36.6f && r.bounds.center.z > 8.4f && r.bounds.center.z < 30.3f && r.bounds.max.y > 39f && r.bounds.max.y < 43.5f))
                    sb.AppendLine($"under window room: {r.name} {r.bounds.min:F2} {r.bounds.max:F2}");
                var reg = Object.FindObjectsByType<RoomRegistry>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                if (reg != null) { var b = reg.rooms[0].bounds; foreach (var r in reg.rooms.Where(r => r.bounds.min.y < 39f)) b.Encapsulate(r.bounds); sb.AppendLine($"registry rooms below top floor {b.min} .. {b.max}"); }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Write(sb);
        }

        // Fits Room Probe 1 to the level below the top floor, moves its capture point into open space near the middle,
        // and re-renders it to a new file (the old texture is kept). Leaves the scene unsaved if it had unsaved edits.
        [MenuItem("Tools/Out of Scale/Lighting/Reflection Probes/Fit Room Probe 1")]
        static void FitMain()
        {
            var sb = new StringBuilder();
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                if (scene.path != "Assets/Out of Scale/OutOfScale Final.unity" || SceneManager.sceneCount != 1 ||
                    EditorApplication.isPlayingOrWillChangePlaymode || Lightmapping.isRunning)
                { sb.AppendLine("SKIPPED: scene " + scene.path); Write(sb); return; }
                bool wasDirty = scene.isDirty;
                const string temp = "Assets/__probes_temp.unity";
                EditorSceneManager.SaveScene(scene, temp, true);
                Directory.CreateDirectory("Backups");
                string backup = $"Backups/{scene.name} before room probe 1 fit {System.DateTime.Now:yyyyMMdd-HHmmss}.unity";
                File.Copy(temp, backup, true);
                AssetDatabase.DeleteAsset(temp);
                sb.AppendLine("backup " + backup);

                var all = Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None).ToList();
                var p = all.Single(x => x.name == "Room Probe 1");
                sb.AppendLine($"old: pos {p.transform.position} box {p.bounds.min} .. {p.bounds.max} tex {(p.texture ? AssetDatabase.GetAssetPath(p.texture) : "none")}");

                var rs = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.enabled).ToList();
                var level = rs.Where(r => r.bounds.min.y < 39.4f && !r.name.StartsWith("Moon") &&
                    !SceneOrganizer.IsUnder(r.transform, "Sky World") && !SceneOrganizer.IsUnder(r.transform, "== SKY PROPS ==")).ToList();
                var b = level[0].bounds;
                foreach (var r in level) b.Encapsulate(r.bounds);
                string Edge(System.Func<Bounds, float> k) => string.Join("; ", level.OrderBy(r => k(r.bounds)).Take(3).Select(r => $"{r.transform.root.name}/{r.name} {k(r.bounds):F1}"));
                sb.AppendLine($"level {b.min} .. {b.max}\n  x- {Edge(q => q.min.x)}\n  x+ {Edge(q => -q.max.x)}\n  y- {Edge(q => q.min.y)}\n  z- {Edge(q => q.min.z)}\n  z+ {Edge(q => -q.max.z)}");
                if (b.size.x > 130f || b.size.z > 130f) { sb.AppendLine("SKIPPED: level bounds look wrong"); Write(sb); return; }
                Vector3 min = b.min - Vector3.one * 0.5f, max = b.max + Vector3.one * 0.5f;
                max.y = 40.35f;   // just under the window room's floor (40.42)

                // capture point: open space in a registry room, preferring near the middle
                var reg = Object.FindObjectsByType<RoomRegistry>(FindObjectsInactive.Include, FindObjectsSortMode.None).First();
                var box = new Bounds(); box.SetMinMax(min, max);
                float Clear(Vector3 at) => new[] { Vector3.left, Vector3.right, Vector3.forward, Vector3.back, Vector3.up, Vector3.down }
                    .Min(d => Physics.Raycast(at, d, out RaycastHit h, 15f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 0f);
                var eye = reg.rooms.Where(r => r.bounds.max.y < 40f).Select(r => (r.index, at: r.bounds.center))
                    .Where(c => box.Contains(c.at)).Select(c => (c.index, c.at, clear: Clear(c.at)))
                    .OrderByDescending(c => Mathf.Min(c.clear, 4f) - 0.06f * Vector3.Distance(c.at, box.center)).ToList();
                foreach (var c in eye.Take(5)) sb.AppendLine($"  capture candidate room #{c.index} {c.at} clearance {c.clear:F1}");

                Undo.RecordObject(p.transform, "Fit Room Probe 1"); Undo.RecordObject(p, "Fit Room Probe 1");
                p.transform.position = eye[0].at;
                p.size = max - min;
                p.center = (min + max) * 0.5f - eye[0].at;
                string path = $"{Folder}/Room Probe 1.exr";
                if (!Lightmapping.BakeReflectionProbe(p, path)) sb.AppendLine("FAILED to render, old texture kept");
                else
                {
                    AssetDatabase.ImportAsset(path);
                    p.mode = ReflectionProbeMode.Custom;
                    p.customBakedTexture = AssetDatabase.LoadAssetAtPath<Texture>(path);
                }
                EditorUtility.SetDirty(p); EditorUtility.SetDirty(p.transform);
                PrefabUtility.RecordPrefabInstancePropertyModifications(p);
                PrefabUtility.RecordPrefabInstancePropertyModifications(p.transform);
                sb.AppendLine($"new: pos {p.transform.position} box {p.bounds.min} .. {p.bounds.max} tex {(p.texture ? AssetDatabase.GetAssetPath(p.texture) : "none")}");
                sb.AppendLine($"CHECK overlaps a dark room: {Dark.Any(d => d.Intersects(p.bounds))}");
                bool InDark(MeshRenderer r) => Dark.Any(d => { var e = d; e.Expand(0.2f); return e.Intersects(r.bounds); });
                var lit = rs.Where(r => InDark(r) && r.reflectionProbeUsage != ReflectionProbeUsage.Off && all.Any(x => x.bounds.Intersects(r.bounds))).ToList();
                sb.AppendLine($"CHECK dark-room pieces touching a probe: {lit.Count}: {string.Join(", ", lit.Select(r => r.name).Take(20))}");
                var bare = rs.Where(r => !InDark(r) && !SceneOrganizer.IsUnder(r.transform, "Sky World") && !SceneOrganizer.IsUnder(r.transform, "== SKY PROPS ==") && !all.Any(x => x.bounds.Intersects(r.bounds))).ToList();
                sb.AppendLine($"CHECK pieces with no probe: {bare.Count}: {string.Join(", ", bare.Select(r => r.transform.root.name + "/" + r.name).Take(20))}");
                EditorSceneManager.MarkSceneDirty(scene);
                if (wasDirty) sb.AppendLine("NOT saved: the scene had unsaved edits");
                else sb.AppendLine("saved: " + EditorSceneManager.SaveScene(scene));
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Write(sb);
        }

        static bool IsMoving(MeshRenderer r)
        {
            for (var t = r.transform; t != null; t = t.parent)
                if (t.GetComponent<Rigidbody>() != null || t.name.StartsWith("Container")) return true;
            return false;
        }

        static void Write(StringBuilder sb) => File.WriteAllText("Temp/ClaudeCommands/TopFloorProbes.report", sb.ToString());
    }
}
