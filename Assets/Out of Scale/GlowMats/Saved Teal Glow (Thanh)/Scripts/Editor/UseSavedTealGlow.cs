using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Tools/Out of Scale/Glow/Use Saved Teal Glow
    // Puts Thanh's teal gun/glove glow back in one go:
    //   1. copies every "<name> Teal" material in this folder over GlowMats/<name> (the materials the gun and
    //      glove use), so the colours and glow strengths come back;
    //   2. ticks Smooth Glow on the size gun and the glove in the Player prefabs (eased state changes);
    //   3. runs Setup Tool Glow Lights (the small coil / disc lights that make the glow light the tool).
    // To go back to Adil's look afterwards, restore GlowMats/*.mat and the Player prefab from git (commit 427608e)
    // and untick Smooth Glow. Writes Temp/ClaudeCommands/UseSavedTealGlow.report.
    public static class UseSavedTealGlow
    {
        const string Saved = "Assets/Out of Scale/GlowMats/Saved Teal Glow (Thanh)";
        const string Live = "Assets/Out of Scale/GlowMats";
        static readonly string[] PlayerPrefabs =
        {
            "Assets/Out of Scale/3D Assets/Player (1).prefab",
            "Assets/Out of Scale/Prefabs/Player (1).prefab",
        };

        [MenuItem("Tools/Out of Scale/Glow/Use Saved Teal Glow")]
        static void Run()
        {
            var log = new System.Text.StringBuilder();
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { Saved }))
            {
                var teal = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (teal == null || !teal.name.EndsWith(" Teal")) continue;
                string liveName = teal.name.Substring(0, teal.name.Length - 5);
                var live = AssetDatabase.LoadAssetAtPath<Material>($"{Live}/{liveName}.mat");
                if (live == null) { log.AppendLine($"{teal.name}: no {liveName}.mat to copy into"); continue; }
                Undo.RecordObject(live, "Use Saved Teal Glow");
                live.shader = teal.shader;
                live.CopyPropertiesFromMaterial(teal);
                EditorUtility.SetDirty(live);
                log.AppendLine($"{liveName} <- {teal.name}");
            }
            AssetDatabase.SaveAssets();

            foreach (var path in PlayerPrefabs.Where(p => AssetDatabase.LoadAssetAtPath<GameObject>(p) != null))
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                foreach (var g in root.GetComponentsInChildren<SizeGun>(true)) g.smoothGlow = true;
                foreach (var g in root.GetComponentsInChildren<UltraGlove>(true)) g.smoothGlow = true;
                PrefabUtility.SaveAsPrefabAsset(root, path);
                PrefabUtility.UnloadPrefabContents(root);
                log.AppendLine($"{path}: Smooth Glow on");
            }

            bool lights = EditorApplication.ExecuteMenuItem("Tools/Out of Scale/Setup Tool Glow Lights");
            log.AppendLine(lights ? "glow lights added" : "Setup Tool Glow Lights not found");
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/UseSavedTealGlow.report", log.ToString());
        }
    }
}
