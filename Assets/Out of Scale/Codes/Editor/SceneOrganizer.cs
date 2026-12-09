using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Keeps the open level's hierarchy tidy.
    //   Report Hierarchy     lists every top-level object with what it holds. Changes nothing.
    //   Organize Hierarchy   files every top-level object into sections, by what it is and which floor it stands on:
    //                          --- Systems ---    player, game manager, UI, audio
    //                          --- Gameplay ---   Checkpoints & Zones, then puzzle objects by floor
    //                          --- Level ---      by floor: Rooms, Walls, Floors & Stairs, Doors & Windows, Pipes & Vents, Props
    //                          --- Lighting ---   Level Lamps by floor and lamp type, Interactive Lamps (the ones on
    //                                             puzzle objects), moonlight
    //                          --- Sky ---        the sky world
    //                          --- Unused ---
    //                        World positions don't change; groups sit at the origin. Children of each group are sorted by
    //                        name. Groups other tools look for at the top level stay there. Safe to run again: it
    //                        re-files anything new. Saves the scene; refuses to run on a scene with unsaved edits.
    public static class SceneOrganizer
    {
        const string ReportPath = "Temp/ClaudeCommands/Hierarchy.report";

        internal const string Systems = "--- Systems ---", Audio = "--- Audio ---", Gameplay = "--- Gameplay ---", Level = "--- Level ---",
            Lighting = "--- Lighting ---", Sky = "--- Sky ---", Unused = "--- Unused ---";
        static readonly string[] SectionOrder = { Systems, Audio, Gameplay, Level, Lighting, Sky, Unused };

        // Sound objects: music cue, ambience/reverb zones, pipe and ambient emitters
        static readonly HashSet<string> AudioNames = new HashSet<string> { "Audio Zones", "Pipe Sounds", "Ambient Sounds", "MusicCue", "AudioManager" };
        static readonly HashSet<string> AudioScripts = new HashSet<string> { "SoundEmitter", "RandomSoundEmitter", "AmbienceZone", "MusicCue", "AudioManager" };

        // The user places the lamps in the moonlit level by hand: there, lamps are never re-filed
        static bool LeaveLamps(Scene scene) => scene.name.Contains("Moon");

        // other tools look these up at the top level, so they stay there
        static readonly HashSet<string> KeepAtRoot = new HashSet<string> { "[Lighting]", "Menu Camera", "Level" };

        static readonly HashSet<string> SystemNames = new HashSet<string> { "GameManager", "HUD", "Canvas", "GameUI", "EventSystem" };
        static readonly HashSet<string> GameplayScripts = new HashSet<string>
        {
            "ResizableObject", "MoveableObject", "PuzzleObject", "ObjectSwitch", "ShapeSocket", "MultiSwitchDoor", "WeightPlate",
            "TimedSwitch", "MazeGoal", "MultiPlateDoor", "SocketDoor", "Checkpoint", "ReleaseHeldObjectZone", "LightRevealObject",
            "LightHideObject", "FanBladeSpinner", "ResettableObject", "AxisLimiter", "ResizableLightIntensity", "CheckpointManager",
        };
        static readonly string[] LightingNames = { "Level Lamps", "Added Lamps", "Moonlight Through Windows", "OBS Lights", "Light_N_Chandelier", "Moonlight", "Dust Motes" };

        // storeys: an object belongs to the floor its base stands on
        static readonly float[] FloorBreaks = { 6f, 13f, 20f, 28f, 37f, 43f };

        // ---------------------------------------------------------------- helpers other tools use

        // A group anywhere in the scene, by name (tools used to keep these at the top level)
        internal static GameObject FindAnywhere(Scene scene, string name) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == name)?.gameObject;

        internal static List<GameObject> FindAllAnywhere(Scene scene, string name) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Where(t => t.name == name).Select(t => t.gameObject).ToList();

        internal static bool IsUnder(Transform t, string name)
        {
            for (; t != null; t = t.parent) if (t.name == name) return true;
            return false;
        }

        // Put a tool-made group into its section, if the scene has been organized
        internal static void PlaceInSection(GameObject go, string section)
        {
            var s = go.scene.GetRootGameObjects().FirstOrDefault(r => r.name == section);
            if (s != null) Undo.SetTransformParent(go.transform, s.transform, "Place in section");
        }

        // ---------------------------------------------------------------- report

        [MenuItem("Tools/Out of Scale/Scene/Report Hierarchy")]
        static void ReportMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            sb.AppendLine($"{scene.name}: {scene.rootCount} top-level objects, dirty={scene.isDirty}");
            foreach (var g in scene.GetRootGameObjects())
            {
                var all = g.GetComponentsInChildren<Transform>(true);
                var rs = g.GetComponentsInChildren<Renderer>(true);
                int cols = g.GetComponentsInChildren<Collider>(true).Length;
                int lights = g.GetComponentsInChildren<Light>(true).Length;
                var scripts = g.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m != null).Select(m => m.GetType().Name).Distinct().Take(6);
                string prefab = PrefabUtility.IsAnyPrefabInstanceRoot(g) ? Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(g)) : "";
                string direct = string.Join(", ", g.transform.Cast<Transform>().Take(6).Select(t => t.name));
                sb.AppendLine($"- {g.name} [{(g.activeSelf ? "on" : "off")}] {(prefab != "" ? $"prefab:{prefab} " : "")}nodes {all.Length} rend {rs.Length} col {cols} light {lights} scripts [{string.Join(",", scripts)}] children: {direct}{(g.transform.childCount > 6 ? ", ..." : "")}");
            }
            Write(sb.ToString());
        }

        // Everything about one object (path, transform, every component and its serialized values, materials),
        // to see exactly how something was set up by hand. Name it in Temp/ClaudeCommands/inspect.name.
        [MenuItem("Tools/Out of Scale/Scene/Inspect Object")]
        static void InspectMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            string name = File.Exists("Temp/ClaudeCommands/inspect.name") ? File.ReadAllText("Temp/ClaudeCommands/inspect.name").Trim() : "";
            foreach (var go in FindAllAnywhere(scene, name))
            {
                var path = new List<string>();
                for (var t = go.transform; t != null; t = t.parent) path.Insert(0, t.name);
                sb.AppendLine($"== {string.Join("/", path)} active={go.activeInHierarchy} layer={LayerMask.LayerToName(go.layer)}");
                sb.AppendLine($"   world pos {go.transform.position:F2} rot {go.transform.eulerAngles:F1} lossyScale {go.transform.lossyScale:F2}; local pos {go.transform.localPosition:F2} rot {go.transform.localEulerAngles:F1} scale {go.transform.localScale:F2}");
                sb.AppendLine($"   up(beam axis) {go.transform.up:F2} forward {go.transform.forward:F2}");
                foreach (var c in go.GetComponents<Component>())
                {
                    if (c == null || c is Transform) continue;
                    sb.AppendLine($"   [{c.GetType().Name}]");
                    var so = new SerializedObject(c);
                    var it = so.GetIterator();
                    bool enter = true;
                    int lines = 0;
                    while (it.NextVisible(enter) && lines < 60)
                    {
                        enter = it.propertyType == SerializedPropertyType.Generic && it.depth < 2;
                        if (it.name == "m_Script") continue;
                        string v = it.propertyType switch
                        {
                            SerializedPropertyType.Float => it.floatValue.ToString("0.###"),
                            SerializedPropertyType.Integer => it.intValue.ToString(),
                            SerializedPropertyType.Boolean => it.boolValue.ToString(),
                            SerializedPropertyType.Enum => it.enumValueIndex >= 0 && it.enumValueIndex < it.enumDisplayNames.Length ? it.enumDisplayNames[it.enumValueIndex] : it.intValue.ToString(),
                            SerializedPropertyType.Color => it.colorValue.ToString(),
                            SerializedPropertyType.Vector3 => it.vector3Value.ToString("F3"),
                            SerializedPropertyType.ObjectReference => it.objectReferenceValue ? $"{it.objectReferenceValue.name} ({AssetDatabase.GetAssetPath(it.objectReferenceValue)})" : "none",
                            SerializedPropertyType.String => it.stringValue,
                            _ => null
                        };
                        if (v != null) { sb.AppendLine($"     {it.propertyPath} = {v}"); lines++; }
                    }
                }
                foreach (var r in go.GetComponents<Renderer>())
                    foreach (var m in r.sharedMaterials.Where(m => m != null))
                    {
                        sb.AppendLine($"   material {m.name} ({AssetDatabase.GetAssetPath(m)}) shader {m.shader.name}");
                        for (int i = 0; i < m.shader.GetPropertyCount(); i++)
                        {
                            string pn = m.shader.GetPropertyName(i);
                            var pt = m.shader.GetPropertyType(i);
                            string pv = pt == UnityEngine.Rendering.ShaderPropertyType.Color ? m.GetColor(pn).ToString()
                                : pt == UnityEngine.Rendering.ShaderPropertyType.Vector ? m.GetVector(pn).ToString()
                                : pt == UnityEngine.Rendering.ShaderPropertyType.Texture ? (m.GetTexture(pn) ? m.GetTexture(pn).name : "none")
                                : m.GetFloat(pn).ToString("0.###");
                            sb.AppendLine($"     {pn} = {pv}");
                        }
                    }
                foreach (Transform ch in go.transform) sb.AppendLine($"   child {ch.name}");
            }
            if (sb.Length == 0) sb.AppendLine($"nothing named '{name}'");
            Write(sb.ToString());
        }

        // ---------------------------------------------------------------- organize

        [MenuItem("Tools/Out of Scale/Scene/Organize Hierarchy")]
        static void OrganizeMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty) { Write($"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again."); return; }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Organize Hierarchy");
            Organize(scene, sb);
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved");
            Write(sb.ToString());
        }

        // Everything Organize would file: loose top-level objects and whatever sits directly in an organizer group
        static List<GameObject> Candidates(Scene scene)
        {
            var candidates = scene.GetRootGameObjects().Where(g => !SectionOrder.Contains(g.name) && !KeepAtRoot.Contains(g.name)).ToList();
            foreach (var section in scene.GetRootGameObjects().Where(g => SectionOrder.Contains(g.name)))
                foreach (var t in section.GetComponentsInChildren<Transform>(true))
                    if (t.parent != null && IsOrganizerGroup(t.parent) && !IsOrganizerGroup(t)) candidates.Add(t.gameObject);
            return candidates;
        }

        // Where each object would go, for a dry run
        internal static List<(GameObject go, string path)> Plan(Scene scene) =>
            Candidates(scene).Where(g => !(LeaveLamps(scene) && IsLamp(g))).Select(g => (g, Classify(g))).ToList();

        // Files and sorts without saving
        internal static void Organize(Scene scene, StringBuilder sb)
        {
            int before = scene.rootCount;
            var groups = new Dictionary<string, Transform>();
            Transform Group(string path)
            {
                if (groups.TryGetValue(path, out var t)) return t;
                string[] parts = path.Split('/');
                Transform parent = null;
                string sofar = "";
                foreach (string p in parts)
                {
                    sofar = sofar == "" ? p : sofar + "/" + p;
                    if (!groups.TryGetValue(sofar, out var g))
                    {
                        g = parent == null
                            ? scene.GetRootGameObjects().FirstOrDefault(r => r.name == p)?.transform
                            : parent.Cast<Transform>().FirstOrDefault(c => c.name == p);
                        if (g == null)
                        {
                            var go = new GameObject(p);
                            Undo.RegisterCreatedObjectUndo(go, "Organize Hierarchy");
                            if (parent != null) go.transform.SetParent(parent, false);
                            g = go.transform;
                        }
                        groups[sofar] = g;
                    }
                    parent = g;
                }
                return parent;
            }

            var counts = new Dictionary<string, int>();
            int moved = 0;
            foreach (var (g, path) in Plan(scene)) // classified before anything moves, so the current parents still count
            {
                Transform target = Group(path);
                if (g.transform.parent != target) { Undo.SetTransformParent(g.transform, target, "Organize Hierarchy"); moved++; }
                counts[path] = (counts.TryGetValue(path, out int c) ? c : 0) + 1;
            }
            // groups left empty by re-filing
            foreach (var section in scene.GetRootGameObjects().Where(g => SectionOrder.Contains(g.name)))
                foreach (var t in section.GetComponentsInChildren<Transform>(true).Reverse())
                    if (t != section.transform && IsOrganizerGroup(t) && t.childCount == 0) Undo.DestroyObjectImmediate(t.gameObject);
            sb.AppendLine($"filed or re-filed: {moved}");

            // sort every group's children by name (numbers in names count as numbers)
            foreach (var t in groups.Values.Distinct().Where(t => t != null))
            {
                var kids = t.Cast<Transform>().OrderBy(k => SectionOrder.Contains(k.name) ? 0 : 1).ThenBy(k => NaturalKey(k.name)).ToList();
                for (int i = 0; i < kids.Count; i++) if (kids[i].GetSiblingIndex() != i) Undo.SetSiblingIndex(kids[i], i, "Organize Hierarchy");
            }
            // sections in a fixed order at the top, kept-at-root groups after them
            int idx = 0;
            foreach (string s in SectionOrder)
            {
                var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == s);
                if (root != null) root.transform.SetSiblingIndex(idx++);
            }

            sb.AppendLine($"top-level objects: {before} -> {scene.rootCount}");
            foreach (var kv in counts.OrderBy(k => k.Key)) sb.AppendLine($"  {kv.Key}: {kv.Value}");
        }

        internal static string Classify(GameObject g)
        {
            string n = g.name, low = n.ToLowerInvariant();
            var ownScripts = g.GetComponents<MonoBehaviour>().Where(m => m != null).Select(m => m.GetType().Name).ToList();

            if (low.StartsWith("unused")) return Unused;
            if (n == "Sky World") return Sky;
            if (AudioNames.Contains(n) || ownScripts.Any(AudioScripts.Contains) || g.GetComponent<AudioReverbZone>() != null) return Audio;
            if (SystemNames.Contains(n) || g.GetComponentInChildren<FPSController>(true) != null || ownScripts.Contains("CheckpointManager")) return Systems;
            string floor = FloorOf(g);
            bool gameplay = ownScripts.Any(GameplayScripts.Contains);
            if (!LightingNames.Any(l => n.StartsWith(l)) && IsLamp(g))
                return gameplay ? $"{Lighting}/{InteractiveLamps}" : $"{Lighting}/{LevelLamps}/{floor}/{LampType(g)}";
            if (!gameplay && (LightingNames.Any(l => n.StartsWith(l)) || IsLampOnly(g))) return Lighting;
            if (ownScripts.Contains("Checkpoint") || ownScripts.Contains("ReleaseHeldObjectZone") || low.Contains("checkpoint")) return $"{Gameplay}/Checkpoints & Zones";
            if (gameplay || low.Contains("scanner") || low.Contains("puzzle") || low.Contains("maze") || low.StartsWith("area"))
                return $"{Gameplay}/Puzzles · {floor}";

            string kind;
            if (low.StartsWith("room") || low == "ttlvl" || g.transform.childCount >= 8) kind = "Rooms";
            else if (low.Contains("door") || low.Contains("window") || low.Contains("gate") || low.Contains("arch")) kind = "Doors & Windows";
            else if (low.Contains("floor") || low.Contains("stair") || low.Contains("step") || low.Contains("platform")) kind = "Floors & Stairs";
            else if (low.Contains("pipe") || low.Contains("vent") || low.Contains("valve") || low.Contains("gear") || low.Contains("tank") || low.Contains("gauge")) kind = "Pipes & Vents";
            else if (low.Contains("wall") || low.Contains("brick") || low.Contains("pillar") || low.Contains("entrance") || low.StartsWith("cube") || low.StartsWith("prism")
                     || low.StartsWith("cylinder") || low.StartsWith("sphere") || low.Contains("ceiling") || low.Contains("roof") || g.GetComponent("ProBuilderMesh") != null) kind = "Walls";
            else kind = "Props";
            return $"{Level}/{floor}/{kind}";
        }

        // a group the organizer made: only a Transform, named like a section, floor or kind
        internal static bool IsOrganizerGroup(Transform t)
        {
            if (t.GetComponents<Component>().Length != 1) return false;
            string n = t.name;
            return SectionOrder.Contains(n) || n == LevelLamps || n == "Proposal Lamps" || n == InteractiveLamps || LampTypes.Contains(n) || n.StartsWith("Floor ") || n.StartsWith("Puzzles · ") || n == "Checkpoints & Zones"
                || n == "Rooms" || n == "Walls" || n == "Floors & Stairs" || n == "Doors & Windows" || n == "Pipes & Vents" || n == "Props";
        }

        const string LevelLamps = "Level Lamps", InteractiveLamps = "Interactive Lamps";
        static readonly string[] LampTypes = { "Chandeliers & Pendants", "Wall Lamps", "Hanging Wall Lamps", "Lanterns", "Table & Standing Lamps", "Other Lamps" };

        // A lamp model (or a bare light), or anything already filed as one in a lamp group
        static bool IsLamp(GameObject g)
        {
            if (IsLampOnly(g)) return true;
            var p = g.transform.parent;
            return p != null && (p.name == LevelLamps || p.name == "Proposal Lamps" || p.name == InteractiveLamps || LampTypes.Contains(p.name))
                   && g.GetComponentInChildren<Light>(true) != null;
        }

        // by the lamp model it is made from
        static string LampType(GameObject g)
        {
            var names = g.GetComponentsInChildren<Transform>(true)
                .Where(t => PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject))
                .Select(t => Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject)))
                .Append(g.name).Select(s => s.ToLowerInvariant()).ToList();
            bool Has(string word) => names.Any(s => s.Contains(word));
            if (Has("walllighthang")) return "Hanging Wall Lamps";
            if (Has("walllight")) return "Wall Lamps";
            if (Has("chandelier") || Has("pendant")) return "Chandeliers & Pendants";
            if (Has("beglamp") || Has("standlmap")) return "Table & Standing Lamps";
            if (Has("lmap")) return "Lanterns";
            return "Other Lamps";
        }

        static bool IsLampOnly(GameObject g)
        {
            string src = PrefabUtility.IsAnyPrefabInstanceRoot(g) ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(g) : "";
            if (src.StartsWith("Assets/Out of Scale/3D Assets/Light/") || src.EndsWith("/Lmap.prefab")) return true;
            var comps = g.GetComponentsInChildren<Component>(true);
            return comps.Any(c => c is Light) && comps.All(c => c is Transform || c is Light || c.GetType().Name == "UniversalAdditionalLightData");
        }

        internal static string FloorOf(GameObject g)
        {
            var rs = g.GetComponentsInChildren<Renderer>(true);
            float y;
            if (rs.Length > 0) { Bounds b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); y = b.min.y + 0.6f; }
            else y = g.transform.position.y;
            int i = 0;
            while (i < FloorBreaks.Length && y >= FloorBreaks[i]) i++;
            float lo = i == 0 ? float.NegativeInfinity : FloorBreaks[i - 1];
            string range = i == 0 ? $"below {FloorBreaks[0]:0} m" : (i == FloorBreaks.Length ? $"{lo:0} m and up" : $"{lo:0}-{FloorBreaks[i]:0} m");
            return $"Floor {i + 1} ({range})";
        }

        internal static string NaturalKey(string s) => Regex.Replace(s, @"\d+", m => m.Value.PadLeft(8, '0'));

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
