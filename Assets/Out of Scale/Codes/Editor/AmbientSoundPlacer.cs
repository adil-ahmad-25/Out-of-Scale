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
    // Places the level's background sounds in the open scene, next to what makes them (never inside it):
    //   Gas Lamps      quiet hiss at each lamp fixture            (SoundEmitter gas_lamp_hiss)
    //   Windows        wind whistling at the windows               (SoundEmitter window_wind)
    //   Steam Valves   valves and fans hissing                     (SoundEmitter ambience_steam_valves)
    //   Steam Bursts   pipe joints venting now and then            (RandomSoundEmitter steam_burst)
    //   Pipe Knocks    distant knocks in the pipework              (RandomSoundEmitter pipe_knock)
    //   Clockwork      gears and clocks clicking now and then      (RandomSoundEmitter clockwork_texture)
    //   Zone_Machinery the upper floors' pipe halls get the factory-hall bed (AmbienceZone ambience_factory_hall)
    // Everything goes in one "Ambient Sounds" group, rebuilt on every run, so it is safe to run again.
    // Nothing else in the scene is moved or changed. Saves the scene; refuses to run on unsaved edits.
    public static class AmbientSoundPlacer
    {
        const string GroupName = "Ambient Sounds";
        const string ReportPath = "Temp/ClaudeCommands/AmbientSounds.report";

        [MenuItem("Tools/Out of Scale/Audio/Place Ambient Sounds")]
        static void PlaceMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty) { Write($"{scene.name} has unsaved edits. Save it and run this again."); return; }
            var sb = new StringBuilder($"{scene.name}\n");
            Place(scene, sb);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine("saved");
            Write(sb.ToString());
        }

        internal static void Place(Scene scene, StringBuilder sb)
        {
            foreach (var old in SceneOrganizer.FindAllAnywhere(scene, GroupName)) Object.DestroyImmediate(old);

            // Everything in the level except the sky world and other sound objects
            var all = scene.GetRootGameObjects()
                .Where(r => r.name != "--- Sky ---" && r.name != "--- Unused ---" && !r.name.StartsWith("Unused"))
                .SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                .Where(t => !SceneOrganizer.IsUnder(t, "Sky World") && !SceneOrganizer.IsUnder(t, "Pipe Sounds") && !SceneOrganizer.IsUnder(t, "Audio Zones") && !SceneOrganizer.IsUnder(t, FloorOrganizer.UnusedHeader))
                .ToList();

            var root = new GameObject(GroupName);
            SceneManager.MoveGameObjectToScene(root, scene);

            // Lamps: every point or spot light in the level, except moonlight, dust and capture lights
            string[] notLamps = { "moon", "dust", "obs", "sky", "reflection" };
            var lamps = all.Select(t => t.GetComponent<Light>())
                .Where(l => l != null && (l.type == LightType.Point || l.type == LightType.Spot))
                .Where(l => !Ancestry(l.transform).Any(n => notLamps.Any(w => n.Contains(w))))
                .Select(l => l.transform.position);
            Loops(root, "Gas Lamps", "gas_lamp_hiss", Cluster(lamps, 2.5f), 4, sb);

            var windows = Named(all, "windows", "mainwindow", "windowbrick", "windowsbrick").Select(Center);
            Loops(root, "Windows", "window_wind", Cluster(windows, 5f), 3, sb);

            var valves = Named(all, "valve", "fanv", "pipe_cross").Select(Center);
            Loops(root, "Steam Valves", "ambience_steam_valves", Cluster(valves, 4f), 3, sb);

            var joints = Named(all, "pipe_curved").Select(Center);
            Randoms(root, "Steam Bursts", "steam_burst", Cluster(joints, 10f), new Vector2(20f, 40f), sb);

            var runs = Named(all, "pipe_extendable").Select(Center);
            Randoms(root, "Pipe Knocks", "pipe_knock", Cluster(runs, 12f), new Vector2(15f, 35f), sb);

            var gears = Named(all, "mechanical_gear", "pendulumclock", "gearsocket", "gear").Select(Center);
            Randoms(root, "Clockwork", "clockwork_texture", Cluster(gears, 4f), new Vector2(10f, 25f), sb);

            MachineryZone(root, all, sb);

            SceneOrganizer.PlaceInSection(root, SceneOrganizer.Audio);
        }

        // Prefab instance roots (or plain objects) whose name starts with one of the words; children of a match are skipped
        static IEnumerable<Transform> Named(List<Transform> all, params string[] starts)
        {
            var hits = all.Where(t => starts.Any(s => t.name.ToLowerInvariant().StartsWith(s))).ToList();
            return hits.Where(t => !hits.Any(o => o != t && t.IsChildOf(o)));
        }

        static IEnumerable<string> Ancestry(Transform t)
        {
            for (; t != null; t = t.parent) yield return t.name.ToLowerInvariant();
        }

        static Vector3 Center(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return t.position;
            Bounds b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b.center;
        }

        // Merge points closer than `size` into one, so a row of parts gets one sound instead of a stack
        static List<Vector3> Cluster(IEnumerable<Vector3> points, float size)
        {
            var groups = new List<(Vector3 sum, int n)>();
            foreach (var p in points)
            {
                int i = groups.FindIndex(g => Vector3.Distance(g.sum / g.n, p) < size);
                if (i < 0) groups.Add((p, 1));
                else groups[i] = (groups[i].sum + p, groups[i].n + 1);
            }
            return groups.Select(g => g.sum / g.n).ToList();
        }

        static void Loops(GameObject root, string name, string id, List<Vector3> at, int maxPlaying, StringBuilder sb)
        {
            var group = Child(root, name);
            for (int i = 0; i < at.Count; i++)
            {
                var go = Child(group, $"{name} {i + 1}");
                go.transform.position = at[i];
                var e = go.AddComponent<SoundEmitter>();
                e.sound = id;
                e.maxPlaying = maxPlaying;
            }
            sb.AppendLine($"  {name}: {at.Count} x {id} (loop, nearest {maxPlaying} play)");
        }

        static void Randoms(GameObject root, string name, string id, List<Vector3> at, Vector2 interval, StringBuilder sb)
        {
            var group = Child(root, name);
            for (int i = 0; i < at.Count; i++)
            {
                var go = Child(group, $"{name} {i + 1}");
                go.transform.position = at[i];
                var e = go.AddComponent<RandomSoundEmitter>();
                e.sound = id;
                e.interval = interval;
            }
            sb.AppendLine($"  {name}: {at.Count} x {id} (every {interval.x:0}-{interval.y:0} s)");
        }

        // A box around the pipework of the upper floors (Floor 5 and up), where the factory-hall bed fits
        static void MachineryZone(GameObject root, List<Transform> all, StringBuilder sb)
        {
            var rs = Named(all, "pipe").SelectMany(t => t.GetComponentsInChildren<Renderer>(true))
                .Where(r => r.bounds.center.y >= 28f).ToList();
            if (rs.Count == 0) { sb.AppendLine("  Zone_Machinery: no pipework above 28 m, skipped"); return; }
            Bounds b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            b.Expand(new Vector3(2f, 1f, 2f));
            var go = Child(root, "Zone_Machinery");
            go.transform.position = b.center;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = b.size;
            go.AddComponent<AmbienceZone>().ambience = "ambience_factory_hall";
            sb.AppendLine($"  Zone_Machinery: ambience_factory_hall, box {b.size.x:0}x{b.size.y:0}x{b.size.z:0} m at {b.center}");
        }

        static GameObject Child(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
