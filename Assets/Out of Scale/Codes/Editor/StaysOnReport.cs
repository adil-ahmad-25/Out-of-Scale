using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Read-only. Every active renderer and light that is NOT inside == DECORATIONS == / == PUZZLES == / == GAMEPLAY ==,
    // split into architecture (by material, like LightmapConsistency) and everything else, grouped by root and material.
    // Output: Temp/ClaudeCommands/StaysOn.report
    public static class StaysOnReport
    {
        static readonly string[] Groups = { "== DECORATIONS ==", "== PUZZLES ==", "== GAMEPLAY ==" };
        static readonly string[] Arch = { "WallShade", "WallShade1", "WallWoodShade", "WallBrick", "BrickStone", "Brick", "Dupe Wall",
            "DarkRoom", "DarkPlatforms", "x MetalWall", "Roof", "RoofBrick", "Ceiling", "DarkCeiling",
            "FloorWood", "FloorWood 1", "FloorWoodV2", "ConcreteFLoor", "floor_mat", "FloorMarble", "FloorMable", "Floor_Concrete_BaseMap" };

        [MenuItem("Tools/Out of Scale/Scene/Asset Categories/Stays On Report")]
        static void Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            var sb = new StringBuilder($"Scene {scene.path}\n");
            var other = new List<(string root, string path, string mats, bool gi)>();
            int arch = 0, grouped = 0;
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>()))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                Transform root = r.transform.root;
                if (Groups.Contains(root.name)) { grouped++; continue; }
                string first = r.sharedMaterials.FirstOrDefault(m => m) ? r.sharedMaterials.First(m => m).name : "";
                if (Arch.Contains(first)) { arch++; continue; }
                other.Add((root.name, PathOf(r.transform), string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null")),
                    GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)));
            }
            sb.AppendLine($"active renderers inside the 3 groups: {grouped}; architecture-material renderers outside: {arch}; OTHER renderers outside: {other.Count}");
            foreach (var g in other.GroupBy(o => TopFolder(o.path)).OrderByDescending(g => g.Count()))
            {
                sb.AppendLine($"\n[{g.Key}] {g.Count()} renderers, {g.Count(x => x.gi)} Contribute GI");
                foreach (var m in g.GroupBy(x => x.mats).OrderByDescending(m => m.Count()).Take(8))
                    sb.AppendLine($"   {m.Count(),4} x [{m.Key}] e.g. {m.First().path}");
            }
            sb.AppendLine("\nLIGHTS (enabled, active):");
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(l => l.enabled && l.gameObject.scene == scene))
                sb.AppendLine($"  {PathOf(l.transform)} | {l.type} {l.lightmapBakeType} I={l.intensity:0.##}");
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/StaysOn.report", sb.ToString());
        }

        // root plus the next level, enough to see which folder a leftover lives in
        static string TopFolder(string path)
        {
            var parts = path.Split('/');
            return parts.Length > 2 ? parts[0] + "/" + parts[1] : parts[0];
        }

        static string PathOf(Transform t)
        {
            string p = t.name;
            for (t = t.parent; t != null; t = t.parent) p = t.name + "/" + p;
            return p;
        }
    }
}
