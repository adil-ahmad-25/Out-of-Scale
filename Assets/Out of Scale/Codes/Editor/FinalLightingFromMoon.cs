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
    // Gives OutOfScale Final the lighting of OutofScale Final Moon.
    //   Report     lists, for both scenes, every light, lamp model, reflection probe and light probe group with where it
    //              sits, which lights gameplay uses, and the top of each scene's hierarchy. Changes nothing.
    public static class FinalLightingFromMoon
    {
        const string FinalPath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string MoonPath = "Assets/Out of Scale/OutofScale Final Moon.unity";
        const string ReportPath = "Temp/ClaudeCommands/FinalLighting.report";

        [MenuItem("Tools/Out of Scale/Lighting/Final From Moon/Report")]
        static void ReportMenu()
        {
            foreach (var s in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt))
                if (s.isDirty) { Write($"{s.name} has unsaved edits. Save it and run this again."); return; }

            var sb = new StringBuilder();
            Scene final = EditorSceneManager.OpenScene(FinalPath, OpenSceneMode.Single);
            Scene moon = EditorSceneManager.OpenScene(MoonPath, OpenSceneMode.Additive);
            Describe(final, sb);
            Describe(moon, sb);
            EditorSceneManager.CloseScene(moon, true);
            Write(sb.ToString());
        }

        // Whole groups copied from Moon as they are
        static readonly string[] CopyRoots = { SceneOrganizer.Lighting, SceneOrganizer.Sky, "[Lighting]", "Moonlight" };
        const string FromLevelGroup = "Lamps In Level (from Moon)";
        const string FinalLightingSettingsPath = "Assets/Out of Scale/Lighting/OutOfScale Final.lighting";

        //   Apply      1. deletes every light in Final and every lamp model, reflection probe and light probe group, except
        //                 lamps gameplay uses (the resizable Lmaps): those stay, and take the light settings of the Moon lamp
        //                 with the same name.
        //              2. copies Moon's --- Lighting ---, --- Sky ---, [Lighting] (probes) and Moonlight (volume) groups, and
        //                 the lamps Moon keeps inside its level geometry, at the same world positions.
        //              3. gives Final Moon's sky, ambient, fog and reflection settings and a copy of its lighting settings.
        //              4. re-places the ambient sounds so the gas lamp hiss follows the new lamps.
        //              Moon is opened read-only and closed without saving. Nothing is baked. Saves Final.
        [MenuItem("Tools/Out of Scale/Lighting/Final From Moon/Apply")]
        static void ApplyMenu()
        {
            foreach (var s in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt))
                if (s.isDirty) { Write($"{s.name} has unsaved edits. Save it and run this again."); return; }

            var sb = new StringBuilder();
            Scene final = EditorSceneManager.OpenScene(FinalPath, OpenSceneMode.Single);
            Scene moon = EditorSceneManager.OpenScene(MoonPath, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(final);

            // ---- 1. delete Final's lights
            // lamps a previous run copied in are replaced, not kept
            var oldCopies = CopyRoots.SelectMany(n => SceneOrganizer.FindAllAnywhere(final, n)).ToList();   // may be filed by the floor organizer
            var keep = LightModes.Interactive(final).Keys.Where(l => !oldCopies.Any(r => l.transform.IsChildOf(r.transform))).ToList();
            var keepLamps = keep.Select(l => LampRoot(l.transform) ?? l.gameObject).Distinct().ToList();
            var doomed = new HashSet<GameObject>();
            int lightComponentsRemoved = 0;
            foreach (var l in All<Light>(final))
            {
                if (keep.Contains(l)) continue;
                var root = LampRoot(l.transform);
                if (root != null) doomed.Add(root);
                else if (LightOnly(l.gameObject)) doomed.Add(l.gameObject);
                else { RemoveLight(l); lightComponentsRemoved++; }
            }
            foreach (var lamp in LampLights.FindLampsPublic(final))
                if (!keepLamps.Contains(lamp)) doomed.Add(lamp);
            foreach (var p in All<ReflectionProbe>(final)) doomed.Add(p.GetComponents<Component>().Length == 2 ? p.gameObject : null);
            foreach (var p in All<LightProbeGroup>(final)) doomed.Add(p.GetComponents<Component>().Length == 2 ? p.gameObject : null);
            doomed.Remove(null);
            foreach (var r in oldCopies) doomed.Add(r);
            var emptied = doomed.Select(g => g.transform.parent).Where(p => p != null).Distinct().ToList();
            var doomedList = doomed.Where(g => !doomed.Any(o => o != g && g.transform.IsChildOf(o.transform))).ToList();
            sb.AppendLine($"deleted from Final: {doomedList.Count} objects ({string.Join(", ", doomedList.GroupBy(g => Kind(g)).Select(g => $"{g.Count()} {g.Key}"))}), {lightComponentsRemoved} light components on other objects");
            foreach (var g in doomedList) Object.DestroyImmediate(g);
            foreach (var p in emptied)
                if (p != null && p.childCount == 0 && p.GetComponents<Component>().Length == 1) { sb.AppendLine($"  removed now-empty group {PathOf(p)}"); Object.DestroyImmediate(p.gameObject); }
            sb.AppendLine($"kept (gameplay uses them): {string.Join(", ", keepLamps.Select(g => g.name))}");

            // ---- 2. copy Moon's lighting
            var copies = new List<GameObject>();
            var moonInteractive = SceneOrganizer.FindAnywhere(moon, "Interactive Lamps");
            foreach (var name in CopyRoots)
            {
                var src = moon.GetRootGameObjects().FirstOrDefault(r => r.name == name);
                if (src == null) { sb.AppendLine($"  {name}: not in Moon"); continue; }
                var copy = CopyInto(src, final, null);
                copies.Add(copy);
                sb.AppendLine($"  copied {name}: {copy.GetComponentsInChildren<Light>(true).Length} lights, {copy.GetComponentsInChildren<ReflectionProbe>(true).Length} reflection probes");
            }

            // Moon's own versions of the lamps Final kept: give Final's lamp the Moon lamp's light, drop the copy
            var copiedInteractive = copies.Select(c => c.transform.Find("Interactive Lamps")).FirstOrDefault(t => t != null);
            foreach (var kept in keepLamps)
            {
                var twin = copiedInteractive == null ? null : copiedInteractive.Cast<Transform>().FirstOrDefault(t => t.name == kept.name);
                if (twin == null) { sb.AppendLine($"  {kept.name}: no Moon lamp of that name, light left as it was"); continue; }
                var from = twin.GetComponentInChildren<Light>(true);
                var to = kept.GetComponentInChildren<Light>(true);
                if (from != null && to != null)
                {
                    UnityEditorInternal.ComponentUtility.CopyComponent(from);
                    UnityEditorInternal.ComponentUtility.PasteComponentValues(to);
                    var fromData = from.GetComponent("UniversalAdditionalLightData");
                    var toData = to.GetComponent("UniversalAdditionalLightData");
                    if (fromData != null && toData != null && UnityEditorInternal.ComponentUtility.CopyComponent(fromData))
                        UnityEditorInternal.ComponentUtility.PasteComponentValues(toData);
                    sb.AppendLine($"  {kept.name}: kept Final's lamp, gave it Moon's light settings");
                }
                Object.DestroyImmediate(twin.gameObject);
            }

            // lamps Moon keeps inside its level geometry (rooms, LastLevel, ...)
            GameObject fromLevel = null;
            var moonCopied = CopyRoots.Select(n => moon.GetRootGameObjects().FirstOrDefault(r => r.name == n)).Where(r => r != null).ToList();
            var levelOwners = All<Light>(moon)
                .Where(l => !moonCopied.Any(r => l.transform.IsChildOf(r.transform)))
                .Select(l => LampRoot(l.transform) ?? l.gameObject).Distinct().ToList();
            foreach (var owner in levelOwners)
            {
                if (fromLevel == null)
                {
                    fromLevel = new GameObject(FromLevelGroup);
                    SceneManager.MoveGameObjectToScene(fromLevel, final);
                    var lighting = final.GetRootGameObjects().FirstOrDefault(r => r.name == SceneOrganizer.Lighting);
                    if (lighting != null) fromLevel.transform.SetParent(lighting.transform, false);
                }
                CopyInto(owner, final, fromLevel.transform);
            }
            sb.AppendLine($"  copied {levelOwners.Count} lamps Moon keeps in its level: {string.Join(", ", levelOwners.Select(g => PathOf(g.transform)))}");

            // references from the copies to Moon objects that did not come across can't survive the save
            var touched = copies.Concat(keepLamps).Append(fromLevel).Where(g => g != null).ToList();
            int crossCleared = ClearCrossSceneReferences(touched, moon, sb);
            sb.AppendLine($"  references to Moon-only objects cleared: {crossCleared}");

            // ---- 3. sky, ambient, fog, reflections, lighting settings
            SceneManager.SetActiveScene(moon);
            var rs = ReadRenderSettings();
            Lightmapping.TryGetLightingSettings(out LightingSettings moonSettings);
            string sunPath = RenderSettings.sun ? PathOf(RenderSettings.sun.transform) : null;
            SceneManager.SetActiveScene(final);
            WriteRenderSettings(rs);
            if (sunPath != null)
            {
                var sun = All<Light>(final).FirstOrDefault(l => PathOf(l.transform) == sunPath);
                RenderSettings.sun = sun;
                sb.AppendLine($"  sun: {(sun ? sunPath : "not found")}");
            }
            if (moonSettings != null)
            {
                string moonSettingsPath = AssetDatabase.GetAssetPath(moonSettings);
                AssetDatabase.DeleteAsset(FinalLightingSettingsPath);
                if (AssetDatabase.CopyAsset(moonSettingsPath, FinalLightingSettingsPath))
                {
                    Lightmapping.lightingSettings = AssetDatabase.LoadAssetAtPath<LightingSettings>(FinalLightingSettingsPath);
                    sb.AppendLine($"  lighting settings: copy of {moonSettingsPath} at {FinalLightingSettingsPath}");
                }
                else
                {
                    Lightmapping.lightingSettings = moonSettings;
                    sb.AppendLine($"  lighting settings: could not copy, Final shares {moonSettingsPath}");
                }
            }
            sb.AppendLine($"  sky {(RenderSettings.skybox ? RenderSettings.skybox.name : "none")}, fog {RenderSettings.fog}, ambient {RenderSettings.ambientMode}");

            EditorSceneManager.CloseScene(moon, true);

            // ---- 4. ambient sounds follow the new lamps
            AmbientSoundPlacer.Place(final, sb);

            var lights = All<Light>(final);
            sb.AppendLine($"Final now: {lights.Count} lights ({string.Join(", ", lights.GroupBy(l => l.lightmapBakeType).Select(g => $"{g.Key} {g.Count()}"))}), " +
                          $"{LampLights.FindLampsPublic(final).Count} lamp models, {All<ReflectionProbe>(final).Count} reflection probes. Not baked.");
            EditorSceneManager.MarkSceneDirty(final);
            EditorSceneManager.SaveScene(final);
            sb.AppendLine("OutOfScale Final: saved");
            Write(sb.ToString());
        }

        // Copy and paste like the editor's Ctrl+C / Ctrl+V, so prefab instances stay linked to their prefabs (with overrides)
        static GameObject CopyInto(GameObject src, Scene scene, Transform parent)
        {
            Scene was = SceneManager.GetActiveScene();
            Selection.objects = new Object[] { src };
            Unsupported.CopyGameObjectsToPasteboard();
            SceneManager.SetActiveScene(scene);
            Selection.objects = new Object[0];
            Unsupported.PasteGameObjectsFromPasteboard();
            var copy = Selection.activeGameObject;
            SceneManager.SetActiveScene(was);
            if (copy == null || copy.scene != scene)
            {
                copy = Object.Instantiate(src);   // fallback: unlinked copy
                SceneManager.MoveGameObjectToScene(copy, scene);
            }
            copy.name = src.name;
            if (copy.transform.parent != null) copy.transform.SetParent(null, true);
            if (parent != null) copy.transform.SetParent(parent, true);
            copy.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);
            SetWorldScale(copy.transform, src.transform.lossyScale);
            copy.SetActive(src.activeSelf);
            return copy;
        }

        static void SetWorldScale(Transform t, Vector3 world)
        {
            Vector3 p = t.parent ? t.parent.lossyScale : Vector3.one;
            t.localScale = new Vector3(p.x != 0 ? world.x / p.x : world.x, p.y != 0 ? world.y / p.y : world.y, p.z != 0 ? world.z / p.z : world.z);
        }

        // the outermost lamp model a transform belongs to, if any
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

        static void RemoveLight(Light l)
        {
            var data = l.GetComponent("UniversalAdditionalLightData");
            if (data != null) Object.DestroyImmediate(data);
            Object.DestroyImmediate(l);
        }

        static string Kind(GameObject g) =>
            LampRoot(g.transform) == g ? "lamp models" : g.GetComponent<Light>() ? "lights" : g.GetComponent<ReflectionProbe>() ? "reflection probes" : g.GetComponent<LightProbeGroup>() ? "light probe groups" : "groups";

        static int ClearCrossSceneReferences(List<GameObject> roots, Scene moon, StringBuilder sb)
        {
            int n = 0;
            foreach (var c in roots.SelectMany(r => r.GetComponentsInChildren<Component>(true)))
            {
                if (c == null || c is Transform) continue;
                var so = new SerializedObject(c);
                var it = so.GetIterator();
                bool changed = false;
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var target = it.objectReferenceValue;
                    Scene ts = target is GameObject go ? go.scene : target is Component tc ? tc.gameObject.scene : default;
                    if (!ts.IsValid() || ts != moon) continue;
                    if (n < 30) sb.AppendLine($"    {PathOf(c.transform)} {c.GetType().Name}.{it.propertyPath} pointed at Moon's '{target.name}'");
                    it.objectReferenceValue = null;
                    changed = true;
                    n++;
                }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            }
            return n;
        }

        struct RS
        {
            public Material skybox; public UnityEngine.Rendering.AmbientMode ambientMode; public Color sky, equator, ground, ambient, fogColor, subtractive;
            public float ambientIntensity, reflectionIntensity, fogDensity, fogStart, fogEnd, halo, flare, flareFade;
            public bool fog; public FogMode fogMode; public int bounces, reflectionResolution;
            public UnityEngine.Rendering.DefaultReflectionMode reflectionMode; public Texture customReflection;
        }

        static RS ReadRenderSettings() => new RS
        {
            skybox = RenderSettings.skybox, ambientMode = RenderSettings.ambientMode, sky = RenderSettings.ambientSkyColor,
            equator = RenderSettings.ambientEquatorColor, ground = RenderSettings.ambientGroundColor, ambient = RenderSettings.ambientLight,
            ambientIntensity = RenderSettings.ambientIntensity, reflectionIntensity = RenderSettings.reflectionIntensity,
            fog = RenderSettings.fog, fogMode = RenderSettings.fogMode, fogColor = RenderSettings.fogColor, fogDensity = RenderSettings.fogDensity,
            fogStart = RenderSettings.fogStartDistance, fogEnd = RenderSettings.fogEndDistance, halo = RenderSettings.haloStrength,
            flare = RenderSettings.flareStrength, flareFade = RenderSettings.flareFadeSpeed, subtractive = RenderSettings.subtractiveShadowColor,
            bounces = RenderSettings.reflectionBounces, reflectionResolution = RenderSettings.defaultReflectionResolution,
            reflectionMode = RenderSettings.defaultReflectionMode, customReflection = RenderSettings.customReflectionTexture,
        };

        static void WriteRenderSettings(RS r)
        {
            RenderSettings.skybox = r.skybox; RenderSettings.ambientMode = r.ambientMode; RenderSettings.ambientSkyColor = r.sky;
            RenderSettings.ambientEquatorColor = r.equator; RenderSettings.ambientGroundColor = r.ground; RenderSettings.ambientLight = r.ambient;
            RenderSettings.ambientIntensity = r.ambientIntensity; RenderSettings.reflectionIntensity = r.reflectionIntensity;
            RenderSettings.fog = r.fog; RenderSettings.fogMode = r.fogMode; RenderSettings.fogColor = r.fogColor; RenderSettings.fogDensity = r.fogDensity;
            RenderSettings.fogStartDistance = r.fogStart; RenderSettings.fogEndDistance = r.fogEnd; RenderSettings.haloStrength = r.halo;
            RenderSettings.flareStrength = r.flare; RenderSettings.flareFadeSpeed = r.flareFade; RenderSettings.subtractiveShadowColor = r.subtractive;
            RenderSettings.reflectionBounces = r.bounces; RenderSettings.defaultReflectionResolution = r.reflectionResolution;
            RenderSettings.defaultReflectionMode = r.reflectionMode; RenderSettings.customReflectionTexture = r.customReflection;
        }

        static void Describe(Scene scene, StringBuilder sb)
        {
            sb.AppendLine($"######## {scene.name}");
            sb.AppendLine("roots:");
            foreach (var r in scene.GetRootGameObjects())
            {
                sb.AppendLine($"  {r.name}  ({r.transform.childCount} children, {r.GetComponentsInChildren<Light>(true).Length} lights)");
                if (r.name == SceneOrganizer.Lighting || r.name == SceneOrganizer.Sky)
                    foreach (Transform c in r.transform)
                    {
                        sb.AppendLine($"    {c.name}  ({c.childCount} children, {c.GetComponentsInChildren<Light>(true).Length} lights)");
                        foreach (Transform cc in c)
                            if (cc.childCount > 0) sb.AppendLine($"      {cc.name}  ({cc.childCount} children, {cc.GetComponentsInChildren<Light>(true).Length} lights)");
                    }
            }

            var interactive = LightModes.Interactive(scene);
            var lights = All<Light>(scene);
            sb.AppendLine($"lights: {lights.Count}  by type: {string.Join(", ", lights.GroupBy(l => l.type).Select(g => $"{g.Key} {g.Count()}"))}" +
                          $"  by mode: {string.Join(", ", lights.GroupBy(l => l.lightmapBakeType).Select(g => $"{g.Key} {g.Count()}"))}");
            sb.AppendLine($"gameplay lights ({interactive.Count}):");
            foreach (var kv in interactive) sb.AppendLine($"  {PathOf(kv.Key.transform)}  [{kv.Key.type}]  {kv.Value}");
            sb.AppendLine("non-point lights:");
            foreach (var l in lights.Where(l => l.type != LightType.Point)) sb.AppendLine($"  {PathOf(l.transform)}  [{l.type}, {l.lightmapBakeType}]");
            sb.AppendLine("lights not on a light-only object (on something with other parts):");
            foreach (var l in lights.Where(l => !LightOnly(l.gameObject)).Take(40)) sb.AppendLine($"  {PathOf(l.transform)}");

            var lamps = LampLights.FindLampsPublic(scene);
            sb.AppendLine($"lamp models: {lamps.Count}; parents: {string.Join(", ", lamps.GroupBy(g => g.transform.parent ? g.transform.parent.name : "(root)").Select(g => $"{g.Key} {g.Count()}"))}");
            var gameplayLamps = lamps.Where(g => g.GetComponentsInChildren<MonoBehaviour>(true).Any(m => m != null && m.GetType().Assembly.GetName().Name == "Assembly-CSharp")).ToList();
            sb.AppendLine($"lamp models carrying gameplay scripts: {gameplayLamps.Count}");
            foreach (var g in gameplayLamps.Take(30)) sb.AppendLine($"  {PathOf(g.transform)}");
            sb.AppendLine($"reflection probes: {All<ReflectionProbe>(scene).Count}; light probe groups: {All<LightProbeGroup>(scene).Count}; volumes: {string.Join(", ", All<Component>(scene).Where(c => c != null && c.GetType().Name == "Volume").Select(c => PathOf(c.transform)))}");
            SceneManager.SetActiveScene(scene);
            sb.AppendLine($"render settings: skybox {(RenderSettings.skybox ? RenderSettings.skybox.name : "none")}, ambient {RenderSettings.ambientMode}, fog {RenderSettings.fog}, sun {(RenderSettings.sun ? PathOf(RenderSettings.sun.transform) : "none")}, lighting settings {(Lightmapping.TryGetLightingSettings(out var ls) ? AssetDatabase.GetAssetPath(ls) : "none")}");
            sb.AppendLine();
        }

        internal static bool LightOnly(GameObject g) =>
            g.transform.childCount == 0 && g.GetComponents<Component>().All(c => c is Transform || c is Light || (c != null && c.GetType().Name == "UniversalAdditionalLightData"));

        static List<T> All<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToList();

        static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
