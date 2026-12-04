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
    // Gathers the lighting set-up of "OutOfScale Final Lit" under one parent, "== LIGHTING ==", so it can be copied
    // into "OutOfScale Final" in one piece.
    //   Report: lists the lighting objects in Final Lit (lights, probes, volumes, moonlight) and whether the same object
    //           (same path) already exists in Final. Touches nothing.
    //   Group:  moves the lighting objects that are NOT already in Final under "== LIGHTING ==" (world positions kept).
    //           Lights that belong to a lamp model or a prefab stay where they are: the lamp itself is in both scenes.
    // Both scenes are opened alongside whatever is open; Final is closed again untouched. Writes
    // Temp/ClaudeCommands/LightingGroup.report.
    public static class LightingGroup
    {
        const string LitScene = "Assets/Out of Scale/OutOfScale Final Lit.unity";
        const string FinalScene = "Assets/Out of Scale/OutOfScale Final.unity";
        const string GroupName = "== LIGHTING ==";

        [MenuItem("Tools/Out of Scale/Lighting/Group Final Lit Lighting/Report")]
        static void Report() => Run(false);

        [MenuItem("Tools/Out of Scale/Lighting/Group Final Lit Lighting/Group")]
        static void Group() => Run(true);

        static void Run(bool group)
        {
            var sb = new StringBuilder();
            var lit = Open(LitScene, out bool litWasOpen);
            var fin = Open(FinalScene, out bool finWasOpen);

            var finPaths = new HashSet<string>(All(fin).Select(t => PathOf(t)));
            var candidates = All(lit).Where(IsLighting).ToList();

            // keep only the top-most candidate of each branch (a moonlight rig moves as one)
            var tops = candidates.Where(t => !candidates.Any(o => o != t && t.IsChildOf(o))).ToList();

            sb.AppendLine($"{tops.Count} lighting objects in {lit.name} (top-most of each branch):");
            var move = new List<Transform>();
            foreach (var t in tops.OrderBy(t => PathOf(t)))
            {
                string path = PathOf(t);
                bool inFinal = finPaths.Contains(path);
                bool locked = PrefabUtility.IsPartOfPrefabInstance(t.gameObject) && !PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject);
                bool lamp = !locked && IsPartOfLamp(t);
                bool interactive = t.GetComponentsInParent<Transform>(true).Any(p => p.name == "Interactive Lamps");
                string why = inFinal ? "already in Final" : locked ? "inside a prefab" : interactive ? "interactive lamp (switched by script)"
                           : lamp ? "part of a lamp model" : "MOVE";
                sb.AppendLine($"  [{why}] {path}  ({Kinds(t)})");
                if (why == "MOVE" && t.name != GroupName) move.Add(t);
            }

            if (group)
            {
                var parent = lit.GetRootGameObjects().FirstOrDefault(g => g.name == GroupName);
                if (parent == null)
                {
                    parent = new GameObject(GroupName);
                    SceneManager.MoveGameObjectToScene(parent, lit);
                    Undo.RegisterCreatedObjectUndo(parent, "Group Lighting");
                }
                // Lamp lights go under  LIGHTING / Lamp Lights / <floor> / <lamp>  so they stay easy to find; everything
                // else (the world rig, moonlight, sky town glows) sits directly under LIGHTING, or under Sky Town Glow.
                // Holders sit at the origin with no rotation or scale, so every light keeps its exact world placement.
                var holders = new Dictionary<Transform, Transform>();
                foreach (var t in move)
                {
                    if (t.IsChildOf(parent.transform)) continue;
                    Transform dest = parent.transform;
                    var oldParent = t.parent;
                    if (t.name == "Town Glow" && oldParent != null)
                        dest = Holder(Holder(parent.transform, "Sky Town Glow"), oldParent.name);
                    else if (PathOf(t).Contains("/Lamps/") && oldParent != null)
                    {
                        if (!holders.TryGetValue(oldParent, out var lampHolder))
                        {
                            string floor = t.GetComponentsInParent<Transform>(true).Last(p => p.name.Contains("FLOOR")).name
                                            .Replace("━", "").Trim();
                            lampHolder = Holder(Holder(Holder(parent.transform, "Lamp Lights"), floor), oldParent.name, unique: true);
                            holders[oldParent] = lampHolder;
                        }
                        dest = lampHolder;
                    }
                    Undo.SetTransformParent(t, dest, true, "Group Lighting");
                }
                EditorSceneManager.MarkSceneDirty(lit);
                EditorSceneManager.SaveScene(lit);
                sb.AppendLine($"moved {move.Count} under {GroupName}, saved {lit.name}");
            }

            sb.AppendLine();
            sb.AppendLine("Scene-wide lighting settings (these don't travel with objects):");
            sb.AppendLine($"  {lit.name}: skybox {RenderSettings.skybox?.name ?? "none"}");

            if (!finWasOpen) EditorSceneManager.CloseScene(fin, true);
            if (!litWasOpen) EditorSceneManager.CloseScene(lit, true);
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/LightingGroup.report", sb.ToString());
        }

        // Final has no lamps, so the lamps themselves go into the group with their lights:
        //   1. every lamp light that Group put under "Lamp Lights" goes back onto its own lamp (the same-named lamp
        //      on that floor nearest to it; world placement kept);
        //   2. each floor's whole "Lamps" object (all lamp models with their lights, interactive ones too) moves
        //      under LIGHTING / Lamps / <floor>.
        [MenuItem("Tools/Out of Scale/Lighting/Group Final Lit Lighting/Move Lamps In")]
        static void MoveLampsIn()
        {
            var sb = new StringBuilder();
            var lit = Open(LitScene, out bool litWasOpen);
            var parent = lit.GetRootGameObjects().FirstOrDefault(g => g.name == GroupName);
            if (parent == null) { sb.AppendLine("no " + GroupName + " in " + lit.name); Finish(sb, lit, litWasOpen); return; }
            var floors = lit.GetRootGameObjects().Where(g => g.name.Contains("FLOOR")).ToList();

            // 1. lights back onto their lamps
            var lampLights = parent.transform.Find("Lamp Lights");
            int back = 0;
            if (lampLights != null)
            {
                foreach (Transform floorHolder in lampLights.Cast<Transform>().ToList())
                {
                    var floor = floors.FirstOrDefault(f => f.name.Replace("━", "").Trim() == floorHolder.name);
                    foreach (Transform holder in floorHolder.Cast<Transform>().ToList())
                    {
                        var lights = holder.Cast<Transform>().ToList();
                        if (lights.Count == 0) { Undo.DestroyObjectImmediate(holder.gameObject); continue; }
                        Vector3 c = lights.Aggregate(Vector3.zero, (v, t) => v + t.position) / lights.Count;
                        var lamp = floor == null ? null : floor.GetComponentsInChildren<Transform>(true)
                            .Where(t => t.name == holder.name && PathOf(t).Contains("/Lamps/"))
                            .OrderBy(t => (t.position - c).sqrMagnitude).FirstOrDefault();
                        if (lamp == null) { sb.AppendLine($"  no lamp found for {floorHolder.name}/{holder.name}, lights left in the group"); continue; }
                        float d = Vector3.Distance(lamp.position, c);
                        if (d > 4f) sb.AppendLine($"  check: {holder.name} lights went back onto a lamp {d:0.0} m away");
                        foreach (var l in lights) { Undo.SetTransformParent(l, lamp, true, "Move Lamps In"); back++; }
                        Undo.DestroyObjectImmediate(holder.gameObject);
                    }
                    if (floorHolder.childCount == 0) Undo.DestroyObjectImmediate(floorHolder.gameObject);
                }
                if (lampLights.childCount == 0) Undo.DestroyObjectImmediate(lampLights.gameObject);
            }
            sb.AppendLine($"{back} lamp lights back on their lamps");

            // 2. whole Lamps objects into the group
            var lampsRoot = Holder(parent.transform, "Lamps");
            int moved = 0;
            foreach (var floor in floors)
                foreach (var lamps in floor.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Lamps").ToList())
                {
                    if (lamps.IsChildOf(parent.transform)) continue;
                    var dest = Holder(lampsRoot, floor.name.Replace("━", "").Trim());
                    int n = lamps.childCount;
                    Undo.SetTransformParent(lamps, dest, true, "Move Lamps In");
                    sb.AppendLine($"  {PathOf(lamps)}  ({lamps.GetComponentsInChildren<Light>(true).Length} lights)");
                    moved++;
                }
            sb.AppendLine($"moved {moved} Lamps objects");

            // anything that still looks like a lamp outside the group
            foreach (var l in lit.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)))
                if (!l.transform.IsChildOf(parent.transform))
                    sb.AppendLine($"  light still outside the group: {PathOf(l.transform)}");

            EditorSceneManager.MarkSceneDirty(lit);
            EditorSceneManager.SaveScene(lit);
            Finish(sb, lit, litWasOpen);
        }

        static void Finish(StringBuilder sb, Scene lit, bool litWasOpen)
        {
            if (!litWasOpen) EditorSceneManager.CloseScene(lit, true);
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/LightingGroup.report", sb.ToString());
        }

        static Transform Holder(Transform under, string name, bool unique = false)
        {
            if (!unique)
            {
                var found = under.Find(name);
                if (found != null) return found;
            }
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Group Lighting");
            go.transform.SetParent(under, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        static Scene Open(string path, out bool wasOpen)
        {
            var s = SceneManager.GetSceneByPath(path);
            wasOpen = s.IsValid() && s.isLoaded;
            return wasOpen ? s : EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        static IEnumerable<Transform> All(Scene s) =>
            s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true));

        static bool IsLighting(Transform t)
        {
            var g = t.gameObject;
            if (g.name == GroupName) return true;
            if (g.GetComponent<Light>() || g.GetComponent<LightProbeGroup>() || g.GetComponent<ReflectionProbe>() || g.GetComponent<Volume>())
                return true;
            string n = g.name.ToLowerInvariant();
            return n.Contains("moon") || n.Contains("lighting") || n.Contains("fill light");
        }

        // a light inside a lamp: some ancestor (or itself) draws a mesh, i.e. it's part of a model
        static bool IsPartOfLamp(Transform t)
        {
            if (t.GetComponent<Light>() == null) return false;
            for (var p = t; p != null; p = p.parent)
                if (p.GetComponent<MeshRenderer>() != null) return true;
            return false;
        }

        static string Kinds(Transform t)
        {
            var k = new List<string>();
            int lights = t.GetComponentsInChildren<Light>(true).Length;
            if (lights > 0) k.Add($"{lights} light{(lights == 1 ? "" : "s")}");
            if (t.GetComponentsInChildren<LightProbeGroup>(true).Length > 0) k.Add("light probes");
            if (t.GetComponentsInChildren<ReflectionProbe>(true).Length > 0) k.Add("reflection probe");
            if (t.GetComponentsInChildren<Volume>(true).Length > 0) k.Add("volume");
            return string.Join(", ", k.DefaultIfEmpty("named lighting"));
        }

        static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;
    }
}
