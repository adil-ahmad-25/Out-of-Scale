using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Tools/Out of Scale/Setup Tool Glow Lights
    // Gives the player's size gun a "Coil Light" and the glove a "Disc Light": small realtime point lights with no
    // shadows that follow the coil / disc glow (GlowLight). Off at rest, full when resizing / holding, and the colour
    // of whatever the part glows.
    // The lights go into the Player prefabs, so every scene with the player has them. In the open scene, any copies
    // that were added to the scene's player only (not from the prefab) are removed, so there is one of each.
    // Rerunning updates the lights. Saves the prefabs and the scene. Writes Temp/ClaudeCommands/GlowLightSetup.report.
    public static class GlowLightSetup
    {
        const float Range = 1.3f;
        const float CoilIntensity = 0.9f;
        const float DiscIntensity = 0.45f;
        const string CoilName = "Coil Light", DiscName = "Disc Light";
        static readonly string[] PlayerPrefabs =
        {
            "Assets/Out of Scale/3D Assets/Player (1).prefab",
            "Assets/Out of Scale/Prefabs/Player (1).prefab",
        };

        [MenuItem("Tools/Out of Scale/Setup Tool Glow Lights")]
        static void Run()
        {
            var sb = new StringBuilder();

            foreach (var path in PlayerPrefabs)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { sb.AppendLine($"{path}: not found"); continue; }
                var root = PrefabUtility.LoadPrefabContents(path);
                sb.AppendLine($"{path}:");
                Apply(root.GetComponentsInChildren<SizeGun>(true), root.GetComponentsInChildren<UltraGlove>(true), sb);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                PrefabUtility.UnloadPrefabContents(root);
            }

            // the open scene: drop lights that exist only on the scene's player, keep the prefab's
            var scene = EditorSceneManager.GetActiveScene();
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                                    .Where(t => t.gameObject.scene == scene && (t.name == CoilName || t.name == DiscName)).ToArray())
            {
                if (!PrefabUtility.IsPartOfPrefabInstance(t.gameObject) && t.parent != null &&
                    PrefabUtility.GetNearestPrefabInstanceRoot(t.parent.gameObject) != null)
                {
                    sb.AppendLine($"scene: removed scene-only {t.name} under {t.parent.name}");
                    Undo.DestroyObjectImmediate(t.gameObject);
                }
            }
            // a player in the scene that isn't from a prefab still gets its own lights
            var guns = Object.FindObjectsByType<SizeGun>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                             .Where(g => g.gameObject.scene == scene && !PrefabUtility.IsPartOfPrefabInstance(g)).ToArray();
            var gloves = Object.FindObjectsByType<UltraGlove>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                               .Where(g => g.gameObject.scene == scene && !PrefabUtility.IsPartOfPrefabInstance(g)).ToArray();
            if (guns.Length + gloves.Length > 0) { sb.AppendLine("scene (not from a prefab):"); Apply(guns, gloves, sb); }

            foreach (var g in Object.FindObjectsByType<GlowLight>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(g => g.gameObject.scene == scene))
                sb.AppendLine($"scene now has {g.name} under {g.transform.parent.name} (from prefab: {PrefabUtility.IsPartOfPrefabInstance(g)})");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            System.IO.Directory.CreateDirectory("Temp/ClaudeCommands");
            System.IO.File.WriteAllText("Temp/ClaudeCommands/GlowLightSetup.report", sb.ToString());
        }

        static void Apply(SizeGun[] guns, UltraGlove[] gloves, StringBuilder sb)
        {
            foreach (var gun in guns)
            {
                if (gun.materialTargets == null) continue;
                // the coil is the part that has a resizing material
                var coil = gun.materialTargets.FirstOrDefault(t => t.renderer != null && t.resizingMaterial != null && t.resizingMaterial.name == "GunGlow")
                           ?? gun.materialTargets.FirstOrDefault(t => t.renderer != null && t.resizingMaterial != null);
                if (coil == null) { sb.AppendLine($"  {gun.name}: no coil target found"); continue; }
                Make(gun.transform, CoilName, new[] { coil.renderer }, coil.baseMaterial, coil.resizingMaterial, CoilIntensity, new Color(0.05f, 0.62f, 1f));
                sb.AppendLine($"  {gun.name}: {CoilName} on {coil.renderer.name} (off {Name(coil.baseMaterial)}, full {Name(coil.resizingMaterial)})");
            }

            foreach (var glove in gloves)
            {
                if (glove.materialTargets == null) continue;
                var ts = glove.materialTargets.Where(t => t.renderer != null).ToArray();
                if (ts.Length == 0) { sb.AppendLine($"  {glove.name}: no targets"); continue; }
                var hold = ts.FirstOrDefault(t => t.holdingMaterial != null) ?? ts[0];
                // the disc is right next to the light and has no brass around it: plain coil teal, softer
                Make(glove.transform, DiscName, ts.Select(t => t.renderer).Distinct().ToArray(), hold.baseMaterial, hold.holdingMaterial, DiscIntensity, new Color(0f, 0.75f, 0.68f));
                sb.AppendLine($"  {glove.name}: {DiscName} following {ts.Length} parts (off {Name(hold.baseMaterial)}, full {Name(hold.holdingMaterial)})");
            }
        }

        static GlowLight Make(Transform parent, string name, Renderer[] sources, Material off, Material full, float intensity, Color fullColor)
        {
            Transform t = parent.Find(name);
            GameObject go = t != null ? t.gameObject : new GameObject(name);
            if (t == null) { Undo.RegisterCreatedObjectUndo(go, "Tool Glow Light"); go.transform.SetParent(parent, false); }
            go.transform.position = sources[0].bounds.center;

            var light = go.GetComponent<Light>();
            if (light == null) light = Undo.AddComponent<Light>(go);
            light.type = LightType.Point;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            light.shadows = LightShadows.None;
            light.range = Range;
            light.intensity = 0f;
            light.color = fullColor;

            var gl = go.GetComponent<GlowLight>();
            if (gl == null) gl = Undo.AddComponent<GlowLight>(go);
            gl.sources = sources;
            gl.offMaterial = off;
            gl.fullMaterial = full;
            gl.maxIntensity = intensity;
            gl.fullColor = fullColor;
            EditorUtility.SetDirty(gl);
            return gl;
        }

        static string Name(Material m) => m != null ? m.name : "none";
    }
}
