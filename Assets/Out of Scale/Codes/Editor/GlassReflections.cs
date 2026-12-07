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
    // Sharp, correctly placed reflections on the glass: room probes that touch a glass pane are rendered at 512
    // into their own textures (mode Custom), and a glass room without a probe gets one. Safe to run again;
    // run it after a lighting bake to refresh those textures.
    public static class GlassReflections
    {
        const string Folder = "Assets/Out of Scale/Lighting/GlassProbes";
        const string GlassMat = "Assets/Out of Scale/Level/Materials/Glass.mat";
        static readonly string[] GlassMats = { GlassMat, "Assets/PHmat/Glass.mat" };
        const int Resolution = 512;
        const float MinRoomSide = 2.5f;     // smaller measured spaces are gaps between panes, not rooms

        [MenuItem("Tools/Out of Scale/Lighting/Update Glass Reflections")]
        static void Run()
        {
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (Lightmapping.isRunning || scene.name != "OutOfScale Final") { Write("not run: wrong scene or a bake is running"); return; }

            var urp = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/URP/OutOfScale_URP.asset");
            var so = new SerializedObject(urp);
            so.FindProperty("m_ReflectionProbeBlending").boolValue = true;
            so.FindProperty("m_ReflectionProbeBoxProjection").boolValue = true;
            so.ApplyModifiedProperties();
            var glass = AssetDatabase.LoadAssetAtPath<Material>(GlassMat);
            glass.SetFloat("_Metallic", 0f);
            glass.SetFloat("_Smoothness", 0.85f);
            EditorUtility.SetDirty(glass);

            var mats = GlassMats.Select(AssetDatabase.LoadAssetAtPath<Material>).ToArray();
            foreach (var old in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(true))
                         .Where(p => p.name.StartsWith("Room Probe Glass")).ToList())
                Undo.DestroyObjectImmediate(old.gameObject);
            AssetDatabase.DeleteAsset(Folder);

            var panes = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>())
                .Where(r => r.enabled && r.sharedMaterials.Any(mats.Contains))
                .Where(r => !r.name.StartsWith("Pipe") && !r.name.StartsWith("Cylinder"))
                .Where(r => Mathf.Max(r.bounds.size.x, r.bounds.size.y, r.bounds.size.z) > 1f)
                .ToList();
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>()).ToList();
            var rooms = all.Where(p => p.name != "Reflection Probe").ToList();
            report.AppendLine($"glass panes: {panes.Count}; room probes: {rooms.Count}");

            // add a probe where a side of a pane is inside a room that no probe covers
            LightingSetup.CacheSlabs(scene);
            Transform parent = rooms.Count > 0 ? rooms[0].transform.parent : null;
            int added = 0;
            var candidates = new System.Collections.Generic.List<Bounds>();
            foreach (var pane in panes)
            {
                Vector3 s = pane.bounds.size;
                Vector3 axis = s.x < s.z ? Vector3.right : Vector3.forward;
                float off = Mathf.Min(s.x, s.z) * 0.5f + 0.8f;
                foreach (float side in new[] { -off, off })
                {
                    Vector3 p = pane.bounds.center + axis * side;
                    if (rooms.Any(r => r.bounds.Contains(p))) continue;
                    if (!LightingSetup.TryMeasureRoom(p, out Bounds room)) continue;
                    if (Mathf.Min(room.size.x, room.size.y, room.size.z) >= MinRoomSide) candidates.Add(room);
                }
            }
            foreach (Bounds room in candidates.OrderByDescending(c => c.size.x * c.size.y * c.size.z))
            {
                // skip a space that another probe already mostly covers
                if (rooms.Any(r => r.bounds.Contains(room.center) || Overlap(r.bounds, room) > 0.35f)) continue;
                var go = new GameObject($"Room Probe Glass {++added}");
                Undo.RegisterCreatedObjectUndo(go, "Glass probe");
                go.transform.SetParent(parent, false);
                go.transform.position = room.center;
                var probe = go.AddComponent<ReflectionProbe>();
                probe.size = room.size;
                probe.boxProjection = true;
                if (rooms.Count > 0)
                {
                    probe.clearFlags = rooms[0].clearFlags;
                    probe.backgroundColor = rooms[0].backgroundColor;
                    probe.importance = rooms[0].importance;
                    probe.blendDistance = rooms[0].blendDistance;
                }
                rooms.Add(probe);
                report.AppendLine($"added {go.name} at {room.center} size {room.size}");
            }

            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Out of Scale/Lighting", "GlassProbes");
            int i = 0;
            foreach (var probe in rooms)
            {
                Bounds b = probe.bounds;
                b.Expand(0.2f);
                if (!panes.Any(g => b.Intersects(g.bounds))) continue;
                string path = $"{Folder}/GlassProbe-{i++}.exr";
                Undo.RecordObject(probe, "Glass probe");
                probe.mode = ReflectionProbeMode.Baked;
                probe.resolution = Resolution;
                if (!Lightmapping.BakeReflectionProbe(probe, path)) { report.AppendLine($"FAILED to bake {probe.name}"); continue; }
                AssetDatabase.ImportAsset(path);
                if (AssetImporter.GetAtPath(path) is TextureImporter importer && importer.maxTextureSize < Resolution)
                {
                    importer.maxTextureSize = Resolution;
                    importer.SaveAndReimport();
                }
                probe.mode = ReflectionProbeMode.Custom;
                probe.customBakedTexture = AssetDatabase.LoadAssetAtPath<Texture>(path);
                EditorUtility.SetDirty(probe);
                var tex = probe.customBakedTexture;
                report.AppendLine($"rendered: {probe.name} -> {(tex != null ? $"{tex.GetType().Name} {tex.width}px" : "NO TEXTURE")}");
            }
            report.AppendLine($"glass probes: {i}; added: {added}");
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
            File.WriteAllText("Temp/ClaudeCommands/GlassReflections.report", text);
            Debug.Log("[GlassReflections]\n" + text);
        }
    }
}
