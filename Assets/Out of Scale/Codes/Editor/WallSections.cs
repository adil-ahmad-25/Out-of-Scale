using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Read-only: which wall materials the open level uses and where. Walls are the renderers in the organizer's
    // "Walls" groups (and anything named like a wall); each counts by its surface size, under its main material.
    // Reports each material's share of the wall area, its height range per floor, and the rooms it covers.
    public static class WallSections
    {
        const string ReportPath = "Temp/ClaudeCommands/WallSections.report";

        static bool IsWall(Renderer r)
        {
            for (Transform t = r.transform; t != null; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                if (t.name == "Walls" || n.StartsWith("wall") || n.Contains(" wall") || n.Contains("brick")) return true;
                if (t.name == "--- Lighting ---" || t.name == "--- Gameplay ---" || t.name == "--- Sky ---" || t.name == "--- Systems ---") return false;
            }
            return false;
        }

        static float Area(Bounds b)
        {
            var s = b.size;
            var sides = new[] { s.x * s.y, s.z * s.y, s.x * s.z }.OrderByDescending(v => v).ToArray();
            return sides[0];
        }

        [MenuItem("Tools/Out of Scale/Scene/Report Wall Sections")]
        static void ReportMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var sb = new StringBuilder();
            var walls = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(false))
                .Where(r => r.enabled && IsWall(r)).ToList();
            var byMat = new Dictionary<string, List<(Renderer r, float area)>>();
            foreach (var r in walls)
            {
                var mats = r.sharedMaterials;
                var mf = r.GetComponent<MeshFilter>();
                // main material: the sub-mesh with the most triangles
                int main = 0;
                if (mf != null && mf.sharedMesh != null && mats.Length > 1)
                {
                    int best = -1;
                    for (int i = 0; i < Mathf.Min(mats.Length, mf.sharedMesh.subMeshCount); i++)
                    {
                        int tris = (int)mf.sharedMesh.GetIndexCount(i);
                        if (tris > best) { best = tris; main = i; }
                    }
                }
                var m = main < mats.Length ? mats[main] : null;
                string key = m == null ? "(no material)" : $"{m.name}  [{AssetDatabase.GetAssetPath(m)}]  main texture {(m.mainTexture ? m.mainTexture.name : "-")}";
                if (!byMat.TryGetValue(key, out var list)) byMat[key] = list = new List<(Renderer, float)>();
                list.Add((r, Area(r.bounds)));
            }
            float total = byMat.Values.Sum(l => l.Sum(x => x.area));
            sb.AppendLine($"{walls.Count} wall renderers, about {total:0} m² of wall");

            var g = LevelLampLayout.BuildGrid(scene);
            var rooms = LevelLampLayout.FindRooms(g).Where(r => r.Cells.Count >= LevelLampLayout.MinLitRoomCells).ToList();
            foreach (var kv in byMat.OrderByDescending(k => k.Value.Sum(x => x.area)))
            {
                float area = kv.Value.Sum(x => x.area);
                if (area < total * 0.01f && kv.Value.Count < 5) continue;
                var b = kv.Value[0].r.bounds;
                foreach (var x in kv.Value) b.Encapsulate(x.r.bounds);
                var floors = kv.Value.GroupBy(x => FloorGroup(x.r.transform)).OrderBy(f => f.Key)
                    .Select(f => $"{f.Key}: {f.Count()} ({f.Sum(x => x.area) * 100f / area:0}%)");
                // rooms whose cells lie within 1.5 m of this material's walls, by area of wall near them
                var near = new Dictionary<int, float>();
                foreach (var room in rooms)
                {
                    var rb = new Bounds(room.Centre, Vector3.zero);
                    foreach (var c in room.Cells) rb.Encapsulate(g.World(c.x, c.y, room.Floor + 1.5f));
                    rb.Expand(new Vector3(3f, 0f, 3f));
                    rb.SetMinMax(new Vector3(rb.min.x, room.Floor, rb.min.z), new Vector3(rb.max.x, room.Ceiling, rb.max.z));
                    float a = kv.Value.Where(x => rb.Intersects(x.r.bounds)).Sum(x => x.area);
                    if (a > 0f) near[room.Id] = a;
                }
                sb.AppendLine($"== {kv.Key}");
                sb.AppendLine($"   {kv.Value.Count} pieces, {area:0} m² ({area * 100f / total:0}% of walls); spans x {b.min.x:0}..{b.max.x:0}, y {b.min.y:0}..{b.max.y:0}, z {b.min.z:0}..{b.max.z:0}");
                sb.AppendLine("   by floor: " + string.Join(", ", floors));
                sb.AppendLine("   main rooms (id floor area): " + string.Join("  ", near.OrderByDescending(n => n.Value).Take(14)
                    .Select(n => { var r = rooms.First(q => q.Id == n.Key); return $"R{n.Key}@{r.Floor:0} {n.Value:0}"; })));
                sb.AppendLine("   e.g. " + string.Join(", ", kv.Value.Take(4).Select(x => x.r.name)));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static string FloorGroup(Transform t)
        {
            for (; t != null; t = t.parent) if (t.name.StartsWith("Floor ")) return t.name;
            return "(no floor group)";
        }
    }
}
