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
    // One reflection probe per room or hallway, with the same footprint as that room's ceiling fill light
    // ("Room Fill Lights"). Rooms with glass render at 512, the rest at 128, into their own textures, so run
    // this again after a lighting bake. The level-wide "Reflection Probe" is left alone. Saves the scene.
    public static class RoomReflections
    {
        const string Folder = "Assets/Out of Scale/Lighting/RoomProbes";
        const float FillCover = 0.7f;   // the fill light covers this much of its room (see RoomFillLights)
        static readonly string[] GlassMats = { "Assets/Out of Scale/Level/Materials/Glass.mat", "Assets/PHmat/Glass.mat" };

        [MenuItem("Tools/Out of Scale/Lighting/Rebuild Room Reflections")]
        static void Run()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (Lightmapping.isRunning || scene.name != "OutOfScale Final") { Write("not run: wrong scene or a bake is running"); return; }

            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
            var fills = all.Select(t => t.GetComponent<Light>())
                .Where(l => l != null && l.type == LightType.Rectangle && l.transform.parent != null && l.transform.parent.name == "Room Fill Lights")
                .ToList();
            if (fills.Count == 0) { Write("not run: no Room Fill Lights found"); return; }

            var rooms = new List<(string name, Bounds box)>();
            foreach (var l in fills.OrderByDescending(f => f.areaSize.x * f.areaSize.y))
            {
                Vector3 top = l.transform.position;
                float floor = Physics.Raycast(top + Vector3.down * 0.1f, Vector3.down, out RaycastHit hit, 40f, ~0, QueryTriggerInteraction.Ignore)
                    ? hit.point.y : top.y - 4f;
                var size = new Vector3(l.areaSize.x / FillCover, Mathf.Max(top.y + 0.05f - floor, 2f), l.areaSize.y / FillCover);
                var box = new Bounds(new Vector3(top.x, top.y + 0.05f - size.y * 0.5f, top.z), size);
                if (rooms.Any(r => r.box.Contains(box.center) && Overlap(r.box, box) > 0.5f))
                {
                    report.AppendLine($"skipped {l.name}: same room as an earlier one");
                    continue;
                }
                rooms.Add((l.name.Replace("Fill · ", "").Replace("Room Probe", "Room"), box));
            }

            var old = all.Select(t => t.GetComponent<ReflectionProbe>())
                .Where(p => p != null && p.name != "Reflection Probe" && !SceneOrganizer.IsUnder(p.transform, "Sky World")).ToList();
            if (old.Count == 0) { Write("not run: no existing room probes to copy settings from"); return; }
            var template = old.FirstOrDefault(p => !p.name.StartsWith("Room Probe Glass")) ?? old[0];
            Transform parent = template.transform.parent;
            var clearFlags = template.clearFlags;
            var background = template.backgroundColor;
            int importance = template.importance;
            float blend = template.blendDistance;
            foreach (var p in old) Undo.DestroyObjectImmediate(p.gameObject);

            var mats = GlassMats.Select(AssetDatabase.LoadAssetAtPath<Material>).ToArray();
            var panes = all.Where(t => t != null).Select(t => t.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy && r.sharedMaterials.Any(mats.Contains))
                .ToList();

            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.DeleteAsset("Assets/Out of Scale/Lighting/GlassProbes");
            AssetDatabase.CreateFolder("Assets/Out of Scale/Lighting", "RoomProbes");
            int n = 0, glassRooms = 0;
            foreach (var (name, box) in rooms)
            {
                var go = new GameObject($"Room Probe {++n}");
                Undo.RegisterCreatedObjectUndo(go, "Room probe");
                go.transform.SetParent(parent, false);
                go.transform.position = box.center;
                var probe = go.AddComponent<ReflectionProbe>();
                probe.size = box.size;
                probe.boxProjection = true;
                probe.clearFlags = clearFlags;
                probe.backgroundColor = background;
                probe.importance = importance;
                probe.blendDistance = blend;
                bool glass = panes.Any(g => box.Intersects(g.bounds));
                if (glass) glassRooms++;
                probe.resolution = glass ? 512 : 128;
                string path = $"{Folder}/RoomProbe-{n}.exr";
                if (!Lightmapping.BakeReflectionProbe(probe, path)) { report.AppendLine($"FAILED to render {go.name}"); continue; }
                AssetDatabase.ImportAsset(path);
                probe.mode = ReflectionProbeMode.Custom;
                probe.customBakedTexture = AssetDatabase.LoadAssetAtPath<Texture>(path);
                EditorUtility.SetDirty(probe);
                report.AppendLine($"{go.name} ({name}): centre {box.center:F1} size {box.size:F1}, {probe.resolution}px{(glass ? " glass" : "")}");
            }
            report.AppendLine($"removed {old.Count} old room probes; made {n} ({glassRooms} with glass) from {fills.Count} fill lights");
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Write(report.ToString());
        }

        // share of b's volume that lies inside a
        static float Overlap(Bounds a, Bounds b)
        {
            Vector3 d = Vector3.Max(Vector3.zero, Vector3.Min(a.max, b.max) - Vector3.Max(a.min, b.min));
            return d.x * d.y * d.z / (b.size.x * b.size.y * b.size.z);
        }

        static void Write(string text)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/RoomReflections.report", text);
            Debug.Log("[RoomReflections]\n" + text);
        }
    }
}
