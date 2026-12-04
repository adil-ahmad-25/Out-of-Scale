using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Lamp values per level section (wood, metal, brick walls), worked out from the real layout.
    //   Measure    for each value set in Temp/ClaudeCommands/lampsets.txt, how much direct lamp light reaches the floor
    //              of every indoor room at 1 m (URP point-light falloff, blocked by walls), per section. Changes nothing.
    //   Preview    puts one value set (named in Temp/ClaudeCommands/preview.txt) on the lamps for a moment, renders the
    //              level and room views to Temp/Captures/preview_<name>, then puts every value back. The scene is never
    //              marked changed. Mixed lamps draw their direct light live, so the direct light is exact; the bounce
    //              light still comes from the last bake.
    //   Apply      puts the named value set on the lamps. One Undo step. Does not save or bake.
    // lampsets.txt, one set per line:
    //   name | sections (wood,metal,brick) | chandelier I R | wall I R | hanging I R | door cue I R | other xScale
    // "-" keeps that lamp type as it is. Lamps outside the listed sections are never touched.
    public static class LightingValues
    {
        const string ReportPath = "Temp/ClaudeCommands/LightingValues.report";
        const string SetsPath = "Temp/ClaudeCommands/lampsets.txt";
        const string PreviewPath = "Temp/ClaudeCommands/preview.txt";
        const float SampleHeight = 1.0f;

        internal enum Kind { Chandelier, Wall, Hanging, DoorCue, Other }
        internal enum Section { Wood, Metal, Brick, Unknown }

        class LampSet
        {
            public string Name;
            public HashSet<Section> Sections = new HashSet<Section>();
            public Dictionary<Kind, (float i, float r)> Values = new Dictionary<Kind, (float, float)>();
            public float OtherScale = 1f;
        }

        static List<LampSet> ReadSets()
        {
            var sets = new List<LampSet>();
            if (!File.Exists(SetsPath)) return sets;
            foreach (string line in File.ReadAllLines(SetsPath).Where(l => l.Trim().Length > 0 && !l.StartsWith("#")))
            {
                var p = line.Split('|').Select(s => s.Trim()).ToArray();
                var set = new LampSet { Name = p[0] };
                foreach (string s in p[1].Split(',')) set.Sections.Add((Section)System.Enum.Parse(typeof(Section), s.Trim(), true));
                var kinds = new[] { Kind.Chandelier, Kind.Wall, Kind.Hanging, Kind.DoorCue };
                for (int k = 0; k < 4; k++)
                {
                    if (p[k + 2] == "-") continue;
                    var v = p[k + 2].Split(' ').Where(s => s.Length > 0).Select(float.Parse).ToArray();
                    set.Values[kinds[k]] = (v[0], v[1]);
                }
                if (p.Length > 6 && p[6] != "-") set.OtherScale = float.Parse(p[6]);
                sets.Add(set);
            }
            return sets;
        }

        static GameObject LampRoot(Transform t)
        {
            GameObject found = null;
            for (; t != null; t = t.parent)
                if (PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject))
                {
                    string src = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
                    if (src.StartsWith("Assets/Out of Scale/3D Assets/Light/") || src.EndsWith("/Lmap.prefab")) found = t.gameObject;
                }
            return found;
        }

        internal static Kind KindOf(Light l)
        {
            var root = LampRoot(l.transform);
            if (root == null) return Kind.Other;
            string model = Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root));
            if (model == "Chandelier") return Kind.Chandelier;
            if (model == "WallLight") return root.name.StartsWith("Door Cue") || root.name.StartsWith("Upper Door Cue") ? Kind.DoorCue : Kind.Wall;
            if (model == "WallLightHang") return Kind.Hanging;
            return Kind.Other;
        }

        static Section MaterialSection(Material m)
        {
            if (m == null) return Section.Unknown;
            string n = m.name;
            if (n.StartsWith("WallShade1")) return Section.Wood;
            if (n.Contains("MetalWall") || n == "Roof" || n == "floor_mat" || n == "WireFence") return Section.Metal;
            if (n.StartsWith("WallBrick") || n.StartsWith("BrickStone")) return Section.Brick;
            return Section.Unknown;
        }

        // The wall material around a point: rays out in 16 directions at the given height, majority of known walls
        internal static Section SectionAt(Vector3 p, GameObject ignore = null)
        {
            var votes = new Dictionary<Section, int>();
            for (int a = 0; a < 360; a += 22)
            {
                Vector3 dir = Quaternion.Euler(0, a, 0) * Vector3.forward;
                var hits = Physics.RaycastAll(p, dir, 25f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance);
                foreach (var h in hits)
                {
                    if (ignore != null && h.collider.transform.IsChildOf(ignore.transform)) continue;
                    var r = h.collider.GetComponentInChildren<MeshRenderer>() ?? h.collider.GetComponentInParent<MeshRenderer>();
                    var s = r == null ? Section.Unknown : r.sharedMaterials.Select(MaterialSection).FirstOrDefault(x => x != Section.Unknown);
                    if (s != Section.Unknown) votes[s] = votes.TryGetValue(s, out int n) ? n + 1 : 1;
                    break;
                }
            }
            return votes.Count == 0 ? Section.Unknown : votes.OrderByDescending(v => v.Value).First().Key;
        }

        static List<Light> Lamps(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Point
                            && !SceneOrganizer.IsUnder(l.transform, "Sky World") && !SceneOrganizer.IsUnder(l.transform, MoonWindowLight.GroupName)).ToList();

        static Dictionary<Light, Section> sectionCache;

        static Section LampSection(Light l)
        {
            if (sectionCache == null) sectionCache = new Dictionary<Light, Section>();
            if (!sectionCache.TryGetValue(l, out var s))
            {
                // look from just in front of the lamp at its own height, so the wall it hangs on counts
                var root = LampRoot(l.transform);
                Vector3 p = l.transform.position;
                if (root != null && Mathf.Abs(Vector3.Dot(root.transform.forward, Vector3.up)) < 0.7f) p += root.transform.forward * 0.4f;
                s = SectionAt(p, root);
                if (s == Section.Unknown) s = SectionAt(p + Vector3.down * 1.5f, root);
                sectionCache[l] = s;
            }
            return s;
        }

        static (float i, float r) ValueFor(Light l, LampSet set)
        {
            if (set == null || !set.Sections.Contains(LampSection(l))) return (l.intensity, l.range);
            var k = KindOf(l);
            if (set.Values.TryGetValue(k, out var v)) return v;
            return k == Kind.Other ? (l.intensity * set.OtherScale, l.range) : (l.intensity, l.range);
        }

        static float Falloff(float d2, float range)
        {
            float f = d2 / (range * range);
            float s = Mathf.Clamp01(1f - f * f);
            return s * s / Mathf.Max(d2, 0.0001f);
        }

        [MenuItem("Tools/Out of Scale/Lighting/Values/Measure")]
        static void MeasureMenu()
        {
            sectionCache = null;
            Scene scene = SceneManager.GetActiveScene();
            Physics.SyncTransforms();
            var sb = new StringBuilder();
            var sets = new List<LampSet> { null };
            sets.AddRange(ReadSets());
            var lamps = Lamps(scene).Where(l => l.isActiveAndEnabled).Select(l => (light: l, kind: KindOf(l), sec: LampSection(l), pos: l.transform.position)).ToList();
            foreach (var g1 in lamps.GroupBy(x => x.sec).OrderBy(g1 => g1.Key))
                sb.AppendLine($"{g1.Key} lamps: {g1.Count()} — " + string.Join(", ", g1.GroupBy(x => x.kind).Select(k => $"{k.Key} {k.Count()} (I {string.Join("/", k.Select(x => x.light.intensity).Distinct().Take(4))} R {string.Join("/", k.Select(x => x.light.range).Distinct().Take(4))})")));

            var g = LevelLampLayout.BuildGrid(scene);
            var rooms = LevelLampLayout.FindRooms(g).Where(r => r.Cells.Count >= LevelLampLayout.MinLitRoomCells && !LevelLampLayout.RoomIsOutdoor(g, r)).ToList();
            var roomSection = rooms.ToDictionary(r => r.Id, r => SectionAt(new Vector3(r.Centre.x, r.Floor + 1.5f, r.Centre.z)));
            sb.AppendLine("rooms by section: " + string.Join("; ", roomSection.GroupBy(kv => kv.Value).OrderBy(x => x.Key).Select(x => $"{x.Key} {x.Count()}: " + string.Join(" ", x.Select(kv => "R" + kv.Key)))));

            float maxRange = sets.Where(s => s != null).SelectMany(s => s.Values.Values.Select(v => v.r)).DefaultIfEmpty(0).Max();
            maxRange = Mathf.Max(maxRange, lamps.Max(x => x.light.range));
            var samples = new List<(int room, Vector3 p, List<int> seen)>();
            foreach (var room in rooms)
                foreach (var c in room.Cells)
                {
                    Vector3 p = g.World(c.x, c.y, room.Floor + SampleHeight);
                    var seen = new List<int>();
                    for (int i = 0; i < lamps.Count; i++)
                    {
                        Vector3 d = lamps[i].pos - p;
                        if (d.sqrMagnitude > maxRange * maxRange) continue;
                        if (!Physics.Raycast(p, d.normalized, d.magnitude - 0.35f, ~0, QueryTriggerInteraction.Ignore)) seen.Add(i);
                    }
                    samples.Add((room.Id, p, seen));
                }

            foreach (var set in sets)
            {
                sb.AppendLine($"== {(set == null ? "current" : set.Name)}");
                var light = samples.Select(s => (s.room, e: s.seen.Sum(i =>
                {
                    var (I, R) = ValueFor(lamps[i].light, set);
                    float d2 = (lamps[i].pos - s.p).sqrMagnitude;
                    return d2 >= R * R ? 0f : I * Falloff(d2, R);
                }))).ToList();
                foreach (Section sec in new[] { Section.Wood, Section.Metal, Section.Brick, Section.Unknown })
                {
                    var mine = light.Where(x => roomSection[x.room] == sec).ToList();
                    if (mine.Count == 0) continue;
                    var all = mine.Select(x => x.e).OrderBy(x => x).ToList();
                    float Q(float q) => all[Mathf.Clamp((int)(q * (all.Count - 1)), 0, all.Count - 1)];
                    var byRoom = mine.GroupBy(x => x.room).Select(r => { var v = r.Select(x => x.e).OrderBy(x => x).ToList(); return (room: r.Key, median: v[v.Count / 2], p10: v[v.Count / 10]); }).OrderBy(r => r.median).ToList();
                    sb.AppendLine($"   {sec,-7} floor light p10 {Q(0.1f):0.00} p25 {Q(0.25f):0.00} median {Q(0.5f):0.00} p75 {Q(0.75f):0.00} p95 {Q(0.95f):0.00}; " +
                                  $"below 0.5: {all.Count(x => x < 0.5f) * 100f / all.Count:0}%, below 2: {all.Count(x => x < 2f) * 100f / all.Count:0}%; " +
                                  $"darkest rooms: " + string.Join(" ", byRoom.Take(6).Select(r => $"R{r.room}({r.median:0.0}/{r.p10:0.0})")));
                }
            }
            Write(sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Lighting/Values/Preview")]
        static void PreviewMenu()
        {
            sectionCache = null;
            Scene scene = SceneManager.GetActiveScene();
            string want = File.Exists(PreviewPath) ? File.ReadAllText(PreviewPath).Trim() : "";
            var set = ReadSets().FirstOrDefault(s => s.Name == want);
            if (set == null) { Write($"no value set named '{want}' in {SetsPath}"); return; }
            bool wasDirty = scene.isDirty;
            var lamps = Lamps(scene);
            var saved = lamps.ToDictionary(l => l, l => (l.intensity, l.range));
            var targets = lamps.ToDictionary(l => l, l => ValueFor(l, set));
            string folder = $"Temp/Captures/preview_{set.Name}";
            try
            {
                foreach (var l in lamps) { l.intensity = targets[l].i; l.range = targets[l].r; }
                EditorApplication.ExecuteMenuItem("Tools/Out of Scale/Lighting/Polish/Capture With Dust");
            }
            finally
            {
                foreach (var kv in saved) { kv.Key.intensity = kv.Value.intensity; kv.Key.range = kv.Value.range; }
            }
            Directory.CreateDirectory(folder);
            foreach (string f in Directory.GetFiles("Temp/Captures", "*.png")) File.Copy(f, Path.Combine(folder, Path.GetFileName(f)), true);
            int restored = saved.Count(kv => kv.Key.intensity == kv.Value.intensity && kv.Key.range == kv.Value.range);
            Write($"previewed '{set.Name}' ({targets.Count(t => t.Value != saved[t.Key])} lamps changed for the renders); renders in {folder}; values put back on {restored} of {saved.Count}; scene dirty before {wasDirty}, now {scene.isDirty}");
        }

        [MenuItem("Tools/Out of Scale/Lighting/Values/Apply (Does Not Save)")]
        static void ApplyMenu()
        {
            sectionCache = null;
            Scene scene = SceneManager.GetActiveScene();
            string want = File.Exists(PreviewPath) ? File.ReadAllText(PreviewPath).Trim() : "";
            var set = ReadSets().FirstOrDefault(s => s.Name == want);
            if (set == null) { Write($"no value set named '{want}' in {SetsPath}"); return; }
            var sb = new StringBuilder();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName($"Lamp values {set.Name}");
            var counts = new Dictionary<string, int>();
            foreach (var l in Lamps(scene))
            {
                var (i, r) = ValueFor(l, set);
                if (i == l.intensity && r == l.range) continue;
                string key = $"{LampSection(l)} {KindOf(l)}: I {l.intensity:0.##} R {l.range:0.##} -> I {i:0.##} R {r:0.##}";
                Undo.RecordObject(l, "Lamp values");
                l.intensity = i;
                l.range = r;
                EditorUtility.SetDirty(l);
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            sb.AppendLine($"applied '{set.Name}' to sections {string.Join(",", set.Sections)}:");
            foreach (var kv in counts.OrderBy(k => k.Key)) sb.AppendLine($"  {kv.Key}  x{kv.Value}");
            sb.AppendLine("NOT saved, not baked. Ctrl+Z undoes it.");
            Write(sb.ToString());
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
            Debug.Log("[LightingValues]\n" + text);
        }
    }
}
