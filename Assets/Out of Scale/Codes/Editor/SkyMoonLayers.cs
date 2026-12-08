using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Keeps "Moonlight (sky world only)" on the sky world. The URP renderer is Forward+, which ignores a light's
    // Culling Mask, so that unshadowed moon lit every level surface facing it (the white sheen on smooth metal walls).
    // Rendering Layers are the Forward+ way to limit a light:
    //   Report   what Apply would change in the open scene. Changes nothing.
    //   Apply    turns on Rendering Layers in the URP asset, adds a "SkyWorld" rendering layer, puts the sky-world
    //            moon on that layer only, every other realtime/mixed light on Default only, renderers on the SkyWorld
    //            GameObject layer on SkyWorld only, and takes SkyWorld off any other renderer. One Undo step for the
    //            scene; the scene is NOT saved. Safe to run again.
    public static class SkyMoonLayers
    {
        const string ReportPath = "Temp/ClaudeCommands/SkyMoonLayers.report";
        const string LayerName = "SkyWorld";
        const string UrpAssetPath = "Assets/Settings/URP/OutOfScale_URP.asset";

        [MenuItem("Tools/Out of Scale/Lighting/Sky Moon Layers/Report")]
        static void ReportMenu() => Run(false);

        [MenuItem("Tools/Out of Scale/Lighting/Sky Moon Layers/Apply")]
        static void ApplyMenu() => Run(true);

        static void Run(bool apply)
        {
            var sb = new StringBuilder(apply ? "APPLY\n" : "REPORT (nothing changed)\n");
            Scene scene = SceneManager.GetActiveScene();
            int goLayer = LayerMask.NameToLayer(LayerName);
            if (goLayer < 0) { Write($"no GameObject layer named {LayerName}"); return; }

            // project settings
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            var urpSo = new SerializedObject(urp);
            var useLayers = urpSo.FindProperty("m_SupportsLightLayers");
            sb.AppendLine($"URP asset rendering layers: {useLayers.boolValue}");
            var tagSo = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var names = tagSo.FindProperty("m_RenderingLayers");
            int index = -1;
            for (int i = 0; i < names.arraySize; i++) if (names.GetArrayElementAtIndex(i).stringValue == LayerName) index = i;
            sb.AppendLine($"rendering layers: {string.Join(", ", Enumerable.Range(0, names.arraySize).Select(i => names.GetArrayElementAtIndex(i).stringValue))}");
            if (apply)
            {
                if (index < 0)
                {
                    index = names.arraySize;
                    names.InsertArrayElementAtIndex(index);
                    names.GetArrayElementAtIndex(index).stringValue = LayerName;
                    tagSo.ApplyModifiedPropertiesWithoutUndo();
                    sb.AppendLine($"  added rendering layer {LayerName} at {index}");
                }
                if (!useLayers.boolValue)
                {
                    useLayers.boolValue = true;
                    urpSo.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(urp);
                    sb.AppendLine("  turned on rendering layers in the URP asset");
                }
                AssetDatabase.SaveAssets();
            }
            if (index < 0) index = names.arraySize;   // where it would go
            uint skyBit = 1u << index, defBit = 1u;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Sky Moon Layers");
            var roots = scene.GetRootGameObjects();

            foreach (var l in roots.SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => l.lightmapBakeType != LightmapBakeType.Baked))
            {
                bool skyOnly = l.cullingMask == (1 << goLayer);
                uint want = skyOnly ? skyBit : defBit;
                var data = l.GetComponent<UniversalAdditionalLightData>();
                uint now = data ? (uint)data.renderingLayers : (uint)l.renderingLayerMask;
                if (now == want) continue;
                sb.AppendLine($"  light {l.name}: {now} -> {want}{(skyOnly ? " (sky world only)" : "")}");
                if (!apply) continue;
                if (!data) data = Undo.AddComponent<UniversalAdditionalLightData>(l.gameObject);
                Undo.RecordObject(data, "Sky Moon Layers");
                Undo.RecordObject(l, "Sky Moon Layers");
                data.renderingLayers = want;
                l.renderingLayerMask = (int)want;
                PrefabUtility.RecordPrefabInstancePropertyModifications(data);
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
            }

            sb.AppendLine($"  scene {scene.name} ({scene.path}), open scenes {SceneManager.sceneCount}, SkyWorld layer {goLayer}");
            foreach (var l in roots.SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => l.cullingMask == (1 << goLayer)).Take(2))
            { var t = l.transform; string p = t.name; while (t.parent) { t = t.parent; p = t.name + "/" + p; } sb.AppendLine($"  sky light path {p}"); }
            sb.AppendLine("  renderer layers: " + string.Join(", ", roots.SelectMany(g => g.GetComponentsInChildren<Renderer>(true)).GroupBy(r => r.gameObject.layer).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
            foreach (var t in roots.SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Where(t => t.name == "Sky World"))
                sb.AppendLine($"  under {t.name}: " + string.Join(", ", t.GetComponentsInChildren<Renderer>(true).GroupBy(r => $"layer {r.gameObject.layer} mask {r.renderingLayerMask}").Select(g => $"{g.Key} x{g.Count()}")));
            int sky = 0, cleared = 0;
            foreach (var r in roots.SelectMany(g => g.GetComponentsInChildren<Renderer>(true)))
            {
                uint want = r.gameObject.layer == goLayer ? skyBit : (r.renderingLayerMask & ~skyBit);
                if (r.renderingLayerMask == want) continue;
                if (r.gameObject.layer == goLayer) sky++; else cleared++;
                if (!apply) continue;
                Undo.RecordObject(r, "Sky Moon Layers");
                r.renderingLayerMask = want;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }
            sb.AppendLine($"  sky-world renderers set to {LayerName} only: {sky}; other renderers that lose {LayerName}: {cleared}");
            Undo.CollapseUndoOperations(group);
            Write(sb.ToString());
        }

        static void Write(string s)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, s);
        }
    }
}
