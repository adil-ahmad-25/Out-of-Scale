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
    // Files the open level's hierarchy by floor:
    //   Player                                     on its own, first
    //   ━━━━━━ SYSTEMS ━━━━━━                       game manager, UI, HUD, event system
    //   ━━━━━━ WORLD ━━━━━━                         Lighting (moonlight, dust, probes, volume) / Sky / Audio (music cue, zones)
    //   ━━━━━━ FLOOR 1 · below 6 m ━━━━━━  ...      Level (Rooms, Walls, ...) / Puzzles / Checkpoints & Zones / Lamps / Sounds
    //   ━━━━━━ UNUSED ━━━━━━
    // Uses SceneOrganizer's rules for what each object is and which floor it stands on. Only parents and sibling order
    // change: nothing moves in the world (checked; it refuses to save if anything did). Safe to run again: it re-files
    // anything new or anything another tool put back at the top level. Saves the scene; refuses to run with unsaved edits.
    public static class FloorOrganizer
    {
        const string Bar = "━━━━━━";
        internal static readonly string SystemsHeader = Header("SYSTEMS"), WorldHeader = Header("WORLD"), UnusedHeader = Header("UNUSED");
        const string ReportPath = "Temp/ClaudeCommands/FloorOrganizer.report";

        static string Header(string title) => $"{Bar} {title} {Bar}";

        // sub-groups, in the order they are shown
        static readonly string[] FloorParts = { "Level", "Puzzles", "Checkpoints & Zones", "Lamps", "Sounds" };
        static readonly string[] WorldParts = { "Lighting", "Sky", "Audio" };
        static readonly string[] LevelKinds = { "Rooms", "Walls", "Floors & Stairs", "Doors & Windows", "Pipes & Vents", "Props" };
        static readonly string[] LampTypes = { "Interactive Lamps", "Chandeliers & Pendants", "Wall Lamps", "Hanging Wall Lamps", "Lanterns", "Table & Standing Lamps", "Other Lamps" };

        // plain groups whose contents get filed one by one (old sections, lamp groups copied from Moon, this tool's groups)
        static readonly HashSet<string> OpenGroups = new HashSet<string>
        {
            SceneOrganizer.Systems, SceneOrganizer.Audio, SceneOrganizer.Gameplay, SceneOrganizer.Level, SceneOrganizer.Lighting,
            SceneOrganizer.Sky, SceneOrganizer.Unused, "Level Lamps", "Interactive Lamps", "Proposal Lamps", "Light_N_Chandelier",
            "Lamps In Level (from Moon)", "Checkpoints & Zones", "Rooms", "Walls", "Floors & Stairs", "Doors & Windows", "Pipes & Vents", "Props",
            "Chandeliers & Pendants", "Wall Lamps", "Hanging Wall Lamps", "Lanterns", "Table & Standing Lamps", "Other Lamps",
            "Level", "Puzzles", "Lamps", "Sounds", "Lighting", "Sky", "Audio",
        };
        // sound groups other tools rebuild by name: split per floor but keep the name, so the tools still find (and replace) all of them
        static readonly HashSet<string> SoundGroups = new HashSet<string> { "Ambient Sounds", "Pipe Sounds" };

        [MenuItem("Tools/Out of Scale/Scene/Organize By Floor")]
        static void OrganizeMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty) { Write($"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again."); return; }
            var sb = new StringBuilder();

            var before = Snapshot(scene);
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Organize By Floor");
            Organize(scene, sb);
            Undo.CollapseUndoOperations(undoGroup);

            var after = Snapshot(scene);
            var drifted = before.Where(kv => after.TryGetValue(kv.Key, out var a) && !Same(kv.Value, a)).Select(kv => kv.Key).ToList();
            if (drifted.Count > 0)
            {
                Undo.PerformUndo();
                Write($"stopped and undone: {drifted.Count} objects would have moved in the world, e.g. {string.Join(", ", drifted.Take(5).Select(t => t ? t.name : "?"))}");
                return;
            }
            sb.AppendLine($"world positions checked: {before.Count} objects, none moved");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved");
            Write(sb.ToString());
        }

        static void Organize(Scene scene, StringBuilder sb)
        {
            int rootsBefore = scene.rootCount;

            // 1. collect what to file: everything at the top level or directly inside a plain group we open up
            var items = new List<(GameObject go, string soundPath)>();
            void Collect(Transform t, string soundPath)
            {
                bool plain = t.GetComponents<Component>().Length == 1;
                if (plain && SoundGroups.Contains(t.name)) { foreach (Transform c in t.Cast<Transform>().ToList()) Collect(c, t.name); return; }
                if (plain && soundPath != null && t.childCount > 0) { foreach (Transform c in t.Cast<Transform>().ToList()) Collect(c, soundPath + "/" + t.name); return; }
                if (plain && (IsHeader(t.name) || OpenGroups.Contains(t.name) || t.name.StartsWith("Floor ") || t.name.StartsWith("Puzzles · ")))
                { foreach (Transform c in t.Cast<Transform>().ToList()) Collect(c, null); return; }
                items.Add((t.gameObject, soundPath));
            }
            foreach (var r in scene.GetRootGameObjects()) Collect(r.transform, null);

            // 2. decide where each goes (before anything moves, so current parents still count)
            var plan = items.Select(i => (i.go, path: Target(i.go, i.soundPath))).ToList();

            // 3. build groups and move
            var groups = new Dictionary<string, Transform>();
            Transform Group(string path)
            {
                if (groups.TryGetValue(path, out var g)) return g;
                int cut = path.LastIndexOf('/');
                Transform parent = cut < 0 ? null : Group(path.Substring(0, cut));
                string name = cut < 0 ? path : path.Substring(cut + 1);
                g = parent == null
                    ? scene.GetRootGameObjects().FirstOrDefault(r => r.name == name && r.GetComponents<Component>().Length == 1)?.transform
                    : parent.Cast<Transform>().FirstOrDefault(c => c.name == name && c.GetComponents<Component>().Length == 1);
                if (g == null)
                {
                    var go = new GameObject(name);
                    Undo.RegisterCreatedObjectUndo(go, "Organize By Floor");
                    SceneManager.MoveGameObjectToScene(go, scene);
                    if (parent != null) Undo.SetTransformParent(go.transform, parent, "Organize By Floor");
                    go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
                    g = go.transform;
                }
                groups[path] = g;
                return g;
            }

            int moved = 0;
            var counts = new Dictionary<string, int>();
            foreach (var (go, path) in plan)
            {
                Transform target = path == null ? null : Group(path);
                if (go.transform.parent != target) { Undo.SetTransformParent(go.transform, target, "Organize By Floor"); moved++; }
                string top = path == null ? go.name : path.Split('/')[0];
                counts[top] = (counts.TryGetValue(top, out int c) ? c : 0) + 1;
            }

            // 4. remove plain groups left empty (old sections, emptied lamp groups)
            bool removed;
            do
            {
                removed = false;
                foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList())
                    if (t != null && t.childCount == 0 && t.GetComponents<Component>().Length == 1
                        && (IsHeader(t.name) || OpenGroups.Contains(t.name) || SoundGroups.Contains(t.name) || t.name.StartsWith("Floor ") || t.name.StartsWith("Puzzles · ")
                            || SoundGroups.Any(n => SceneOrganizer.IsUnder(t, n))))   // emptied sound sub-groups (Gas Lamps, Windows, ...)
                    { Undo.DestroyObjectImmediate(t.gameObject); removed = true; }
            } while (removed);

            // 5. order: fixed order for sections and their parts, natural name order everywhere else
            foreach (var g in groups.Values.Where(g => g != null).Distinct())
            {
                var kids = g.Cast<Transform>().OrderBy(k => Rank(k.name)).ThenBy(k => SceneOrganizer.NaturalKey(k.name)).ToList();
                for (int i = 0; i < kids.Count; i++) if (kids[i].GetSiblingIndex() != i) Undo.SetSiblingIndex(kids[i], i, "Organize By Floor");
            }
            var roots = scene.GetRootGameObjects().OrderBy(r => RootRank(r)).ThenBy(r => SceneOrganizer.NaturalKey(r.name)).ToList();
            for (int i = 0; i < roots.Count; i++) if (roots[i].transform.GetSiblingIndex() != i) Undo.SetSiblingIndex(roots[i].transform, i, "Organize By Floor");

            sb.AppendLine($"top-level objects: {rootsBefore} -> {scene.rootCount}; filed or re-filed: {moved}");
            foreach (var r in scene.GetRootGameObjects())
                sb.AppendLine($"  {r.name}: {(counts.TryGetValue(r.name, out int n) ? n : 0)} filed, {r.transform.childCount} children");
        }

        // where one object belongs; null = stays at the top level
        static string Target(GameObject g, string soundPath)
        {
            if (g.GetComponentInChildren<FPSController>(true) != null) return null;   // the player stands alone
            if (soundPath != null) return $"{FloorHeader(g)}/Sounds/{soundPath}";
            if (g.name == "[Lighting]" || g.name == "Moonlight") return $"{WorldHeader}/Lighting";
            if (g.name == "Menu Camera") return null;

            string p = SceneOrganizer.Classify(g);
            string[] s = p.Split('/');
            if (s[0] == SceneOrganizer.Systems) return SystemsHeader;
            if (s[0] == SceneOrganizer.Unused) return UnusedHeader;
            if (s[0] == SceneOrganizer.Sky) return $"{WorldHeader}/Sky";
            if (s[0] == SceneOrganizer.Audio) return $"{WorldHeader}/Audio";
            if (s[0] == SceneOrganizer.Gameplay)
                return s[1] == "Checkpoints & Zones" ? $"{FloorHeader(g)}/Checkpoints & Zones" : $"{FloorHeader(s[1].Substring("Puzzles · ".Length))}/Puzzles";
            if (s[0] == SceneOrganizer.Level) return $"{FloorHeader(s[1])}/Level/{s[2]}";
            if (s[0] == SceneOrganizer.Lighting)
            {
                if (s.Length >= 2 && s[1] == "Interactive Lamps") return $"{FloorHeader(g)}/Lamps/Interactive Lamps";
                if (s.Length >= 4 && s[1] == "Level Lamps") return $"{FloorHeader(s[2])}/Lamps/{s[3]}";
                return $"{WorldHeader}/Lighting";
            }
            return $"{FloorHeader(g)}/Level/Props";
        }

        static string FloorHeader(GameObject g) => FloorHeader(SceneOrganizer.FloorOf(g));

        // "Floor 3 (13-20 m)" -> "━━━━━━ FLOOR 3 · 13-20 m ━━━━━━"
        static string FloorHeader(string floor)
        {
            int open = floor.IndexOf('(');
            string number = floor.Substring(0, open).Trim().ToUpperInvariant();
            string range = floor.Substring(open + 1).TrimEnd(')');
            return Header($"{number} · {range}");
        }

        static bool IsHeader(string n) => n.StartsWith(Bar) && n.EndsWith(Bar);

        static int Rank(string n)
        {
            int i = System.Array.IndexOf(FloorParts, n); if (i >= 0) return i;
            i = System.Array.IndexOf(WorldParts, n); if (i >= 0) return i;
            i = System.Array.IndexOf(LevelKinds, n); if (i >= 0) return i;
            i = System.Array.IndexOf(LampTypes, n); if (i >= 0) return i;
            return 100;
        }

        static int RootRank(GameObject r)
        {
            if (r.GetComponentInChildren<FPSController>(true) != null) return 0;
            if (r.name == SystemsHeader) return 1;
            if (r.name == WorldHeader) return 2;
            if (IsHeader(r.name) && r.name.Contains("FLOOR")) return 3;   // floors sort by number after this
            if (r.name == UnusedHeader) return 5;
            return 4;
        }

        static Dictionary<Transform, (Vector3 p, Quaternion r, Vector3 s)> Snapshot(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                .ToDictionary(t => t, t => (t.position, t.rotation, t.lossyScale));

        static bool Same((Vector3 p, Quaternion r, Vector3 s) a, (Vector3 p, Quaternion r, Vector3 s) b) =>
            (a.p - b.p).sqrMagnitude < 1e-6f && Quaternion.Angle(a.r, b.r) < 0.01f && (a.s - b.s).sqrMagnitude < 1e-6f;

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
