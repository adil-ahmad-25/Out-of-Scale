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
    // Sets the light modes and tidies the hierarchy without changing the light layout.
    //   Preview            lists the mode each light would get and where objects would be filed. Changes nothing.
    //   Apply (Does Not Save)
    //                      fixed lamps become Baked (no runtime cost); interactive lights (on moving or resizable objects, or read /
    //                      driven by a gameplay script) become Realtime. The moon, the sky and area lights are left
    //                      alone. Then runs the hierarchy organizer. Only light modes and parents change: it checks
    //                      that every object's world transform and every other light setting stayed the same.
    //                      One Undo step. Does not save.
    public static class LightModes
    {
        const string ReportPath = "Temp/ClaudeCommands/LightModes.report";

        static List<T> All<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToList();

        static bool IsScenery(Light l) =>
            SceneOrganizer.IsUnder(l.transform, "Sky World") || SceneOrganizer.IsUnder(l.transform, MoonWindowLight.GroupName);

        // The lights a player's actions can change, with the reason for each
        internal static Dictionary<Light, string> Interactive(Scene scene, StringBuilder nearby = null)
        {
            var result = new Dictionary<Light, string>();
            var lights = All<Light>(scene);
            foreach (var l in lights)
            {
                if (IsScenery(l)) continue;
                if (LightingSetup.IsDynamic(l.gameObject)) result[l] = "on a moving or resizable object";
                else if (l.GetComponentInParent<LightRevealObject>(true) != null || l.GetComponentInParent<LightHideObject>(true) != null)
                    result[l] = "on an object a puzzle shows or hides";
            }

            foreach (var script in All<MonoBehaviour>(scene))
            {
                // only the project's own gameplay scripts: package components don't make a light interactive
                if (script == null || script is MoonlightVolumeSource || script.GetType().Assembly.GetName().Name != "Assembly-CSharp") continue;
                var it = new SerializedObject(script).GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    Object target = it.objectReferenceValue;
                    var light = target as Light;
                    if (light == null && target is GameObject go) light = go.GetComponent<Light>();
                    if (light != null && light.gameObject.scene == scene)
                    {
                        if (!IsScenery(light) && !result.ContainsKey(light)) result[light] = $"used by {script.GetType().Name} on '{script.name}'";
                        continue;
                    }
                    if (nearby == null || it.name == "m_GameObject") continue;
                    GameObject holder = target is GameObject g ? g : target is Component c ? c.gameObject : null;
                    if (holder == null || holder.scene != scene || script.transform.IsChildOf(holder.transform)) continue;
                    int inside = holder.GetComponentsInChildren<Light>(true).Length;
                    if (inside > 0) nearby.AppendLine($"  {script.GetType().Name} on '{script.name}' .{it.propertyPath} -> '{LampLights.PathOfPublic(holder.transform)}' ({inside} lights inside)");
                }
            }
            return result;
        }

        static (LightmapBakeType mode, string why) Wanted(Light l, Dictionary<Light, string> interactive)
        {
            if (IsScenery(l)) return (l.lightmapBakeType, "sky / moonlight, left alone");
            if (interactive.TryGetValue(l, out string why)) return (LightmapBakeType.Realtime, why);
            if (l.type == LightType.Directional) return (l.lightmapBakeType, "directional, left alone");
            if (l.type == LightType.Rectangle || l.type == LightType.Disc) return (l.lightmapBakeType, "area light (URP can only bake it), left alone");
            return (LightmapBakeType.Baked, "fixed");
        }

        static string LightSettings(Light l) =>
            $"{l.type} I={l.intensity:R} R={l.range:R} spot={l.spotAngle:R}/{l.innerSpotAngle:R} colour={l.color} temp={l.colorTemperature:R} " +
            $"shadows={l.shadows} strength={l.shadowStrength:R} bounce={l.bounceIntensity:R} mask={l.cullingMask} enabled={l.enabled} cookie={(l.cookie ? l.cookie.name : "-")}";

        static void Describe(Scene scene, StringBuilder sb)
        {
            var nearby = new StringBuilder();
            var interactive = Interactive(scene, nearby);
            var lights = All<Light>(scene);
            sb.AppendLine($"{scene.name}: dirty={scene.isDirty}, {lights.Count} lights");
            sb.AppendLine("current -> wanted (reason): count");
            foreach (var group in lights.GroupBy(l => $"{l.lightmapBakeType} -> {Wanted(l, interactive).mode} ({(interactive.ContainsKey(l) ? "interactive" : Wanted(l, interactive).why)})").OrderBy(g => g.Key))
                sb.AppendLine($"  {group.Key}: {group.Count()}");
            sb.AppendLine("every light that is not simply fixed:");
            foreach (var l in lights.Where(l => !IsScenery(l)))
            {
                var w = Wanted(l, interactive);
                if (w.why == "fixed") continue;
                sb.AppendLine($"  {l.lightmapBakeType} -> {w.mode}: {LampLights.PathOfPublic(l.transform)} at {l.transform.position:F2} {l.type} I={l.intensity:0.##} R={l.range:0.##} shadows={l.shadows} on={l.isActiveAndEnabled} ({w.why})");
            }
            var fixedLights = lights.Where(l => Wanted(l, interactive).why == "fixed").ToList();
            sb.AppendLine($"fixed lights: {fixedLights.Count}; shadows none {fixedLights.Count(l => l.shadows == LightShadows.None)}, enabled and active {fixedLights.Count(l => l.isActiveAndEnabled)}");
            sb.AppendLine("script references to objects that contain lights (for information):");
            sb.Append(nearby);
            sb.AppendLine("light puzzle scripts and the light each one points at:");
            foreach (var script in All<MonoBehaviour>(scene).Where(m => m is LightHideObject || m is LightRevealObject || m is LightRevealTMP || m is ResizableLightIntensity))
            {
                var field = new SerializedObject(script).FindProperty(script is ResizableLightIntensity ? "targetLight" : "puzzleLight");
                var target = field.objectReferenceValue as Light;
                sb.AppendLine($"  {script.GetType().Name} on '{LampLights.PathOfPublic(script.transform)}' -> {(target ? LampLights.PathOfPublic(target.transform) : "NO LIGHT")}");
            }
        }

        [MenuItem("Tools/Out of Scale/Lighting/Light Modes/Preview")]
        static void PreviewMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            Describe(scene, sb);
            sb.AppendLine("objects the organizer would move (from -> to):");
            var moves = SceneOrganizer.Plan(scene)
                .Select(p => (p.go, from: p.go.transform.parent == null ? "(top level)" : LampLights.PathOfPublic(p.go.transform.parent), to: p.path))
                .Where(p => p.from != p.to).ToList();
            foreach (var g in moves.GroupBy(m => $"{m.from} -> {m.to}").OrderBy(g => g.Key))
                sb.AppendLine($"  {g.Key}: {g.Count()} e.g. {string.Join(", ", g.Take(4).Select(m => m.go.name))}");
            sb.AppendLine($"total moves: {moves.Count}");
            foreach (var m in moves.Where(m => m.from.StartsWith(SceneOrganizer.Gameplay)))
                sb.AppendLine($"  out of Gameplay: {m.go.name} at {m.go.transform.position:F2}, lights {m.go.GetComponentsInChildren<Light>(true).Length}, " +
                              $"scripts [{string.Join(",", m.go.GetComponents<MonoBehaviour>().Where(c => c != null).Select(c => c.GetType().Name))}]");
            Write(sb.ToString());
        }

        // Every Mixed light becomes Baked, except interactive ones. Only the mode changes; the hierarchy is left alone.
        // One Undo step. Does not save or bake.
        [MenuItem("Tools/Out of Scale/Lighting/Light Modes/Mixed To Baked (Does Not Save)")]
        static void MixedToBakedMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write("Leave Play mode first."); return; }
            var lights = All<Light>(scene);
            string Rest(Light l) => $"{LightSettings(l)} shape={l.shapeRadius} at {l.transform.localToWorldMatrix}";
            var before = lights.ToDictionary(l => l, Rest);
            var interactive = Interactive(scene);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Mixed To Baked");
            int changed = 0, kept = 0;
            foreach (var l in lights.Where(l => l.lightmapBakeType == LightmapBakeType.Mixed))
            {
                if (interactive.ContainsKey(l)) { kept++; sb.AppendLine($"  kept Mixed (interactive): {LampLights.PathOfPublic(l.transform)} ({interactive[l]})"); continue; }
                Undo.RecordObject(l, "Mixed To Baked");
                l.lightmapBakeType = LightmapBakeType.Baked;
                EditorUtility.SetDirty(l);
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                changed++;
            }
            Undo.CollapseUndoOperations(group);
            if (changed > 0) EditorSceneManager.MarkSceneDirty(scene);
            sb.Insert(0, $"Mixed -> Baked: {changed}; interactive Mixed lights kept: {kept}\n");
            sb.AppendLine("modes now: " + string.Join(", ", lights.GroupBy(l => l.lightmapBakeType).Select(g => $"{g.Key} {g.Count()}")));
            sb.AppendLine("interactive lights and their modes: " + string.Join(", ", interactive.Keys.GroupBy(l => l.lightmapBakeType).Select(g => $"{g.Key} {g.Count()}")));
            sb.AppendLine($"lights with anything else changed (intensity, range, colour, shadows, position...): {before.Count(kv => Rest(kv.Key) != kv.Value)}");
            sb.AppendLine("NOT saved, not baked. Ctrl+Z undoes it.");
            Write(sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Lighting/Light Modes/Apply (Does Not Save)")]
        static void ApplyMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write("Leave Play mode first."); return; }
            sb.AppendLine($"before: dirty={scene.isDirty}");

            var places = All<Transform>(scene).ToDictionary(t => t, t => (t.localToWorldMatrix, t.gameObject.activeInHierarchy));
            var settings = All<Light>(scene).ToDictionary(l => l, LightSettings);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Light Modes And Hierarchy");

            var interactive = Interactive(scene);
            var changed = new Dictionary<string, int>();
            foreach (var l in All<Light>(scene))
            {
                var mode = Wanted(l, interactive).mode;
                if (l.lightmapBakeType == mode) continue;
                string key = $"{l.lightmapBakeType} -> {mode}";
                Undo.RecordObject(l, "Light Modes And Hierarchy");
                l.lightmapBakeType = mode;
                EditorUtility.SetDirty(l);
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                changed[key] = changed.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            foreach (var kv in changed) sb.AppendLine($"mode {kv.Key}: {kv.Value}");
            sb.AppendLine("modes now: " + string.Join(", ", All<Light>(scene).GroupBy(l => l.lightmapBakeType).Select(g => $"{g.Key} {g.Count()}")));

            SceneOrganizer.Organize(scene, sb);
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);

            // proof that nothing but modes and parents changed
            int moved = 0, toggled = 0, lost = 0;
            float worst = 0f;
            foreach (var kv in places)
            {
                if (kv.Key == null) { lost++; continue; }
                Matrix4x4 now = kv.Key.localToWorldMatrix;
                float d = 0f;
                for (int i = 0; i < 16; i++) d = Mathf.Max(d, Mathf.Abs(now[i] - kv.Value.localToWorldMatrix[i]));
                worst = Mathf.Max(worst, d);
                if (d > 0.0005f) { moved++; sb.AppendLine($"  MOVED {LampLights.PathOfPublic(kv.Key)} by {d}"); }
                if (kv.Key.gameObject.activeInHierarchy != kv.Value.activeInHierarchy) toggled++;
            }
            int altered = 0;
            foreach (var kv in settings)
                if (kv.Key == null || LightSettings(kv.Key) != kv.Value) { altered++; sb.AppendLine($"  ALTERED {(kv.Key ? LampLights.PathOfPublic(kv.Key.transform) : "(deleted light)")}"); }
            sb.AppendLine($"check: {places.Count} transforms, {moved} moved (largest difference {worst:0.000000}), {toggled} switched on/off, " +
                          $"{lost} removed (empty groups only if 0 lights lost); {settings.Count} lights now {All<Light>(scene).Count}, {altered} with a changed setting other than mode");
            sb.AppendLine("NOT saved. Ctrl+Z undoes it all.");
            Write(sb.ToString());
        }

        // The "Shadow Resolution" dropdown on every light. Nothing else changes. One Undo step. Does not save.
        [MenuItem("Tools/Out of Scale/Lighting/Light Modes/Shadow Resolution High (Does Not Save)")]
        static void HighShadowsMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write("Leave Play mode first."); return; }
            sb.AppendLine($"before: dirty={scene.isDirty}");

            var lights = All<Light>(scene);
            var settings = lights.ToDictionary(l => l, l => $"{LightSettings(l)} mode={l.lightmapBakeType} at {l.transform.localToWorldMatrix}");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Shadow Resolution High");

            int high = UnityEngine.Rendering.Universal.UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierHigh;
            int changed = 0, already = 0, added = 0;
            foreach (var l in lights)
            {
                var data = l.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalLightData>();
                if (data == null) { data = Undo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalLightData>(l.gameObject); added++; }
                var so = new SerializedObject(data);
                var tier = so.FindProperty("m_AdditionalLightsShadowResolutionTier");
                if (tier.intValue == high) { already++; continue; }
                tier.intValue = high;
                so.ApplyModifiedProperties();
                changed++;
            }
            Undo.CollapseUndoOperations(group);
            if (changed > 0 || added > 0) EditorSceneManager.MarkSceneDirty(scene);

            int atHigh = lights.Count(l => new SerializedObject(l.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalLightData>())
                .FindProperty("m_AdditionalLightsShadowResolutionTier").intValue == high);
            int altered = settings.Count(kv => $"{LightSettings(kv.Key)} mode={kv.Key.lightmapBakeType} at {kv.Key.transform.localToWorldMatrix}" != kv.Value);
            sb.AppendLine($"shadow resolution -> High: {changed} changed, {already} already High, {added} light data components added; now High: {atHigh} of {lights.Count}");
            sb.AppendLine($"lights with any other setting, mode or transform changed: {altered}");
            sb.AppendLine("NOT saved. Ctrl+Z undoes it all.");
            Write(sb.ToString());
        }

        // ---------------------------------------------------------------- lamp brightness by type

        // The lamp model a light belongs to (outermost lamp prefab instance), or null
        static GameObject LampRoot(Light l)
        {
            GameObject found = null;
            for (Transform t = l.transform; t != null; t = t.parent)
                if (PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject))
                {
                    string src = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
                    if (src.StartsWith("Assets/Out of Scale/3D Assets/Light/") || src.EndsWith("/Lmap.prefab")) found = t.gameObject;
                }
            return found;
        }

        static string Source(GameObject lamp) =>
            lamp == null ? "(no lamp model)" : Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(lamp));

        // The user's lamp types, by model: pendants and chandeliers share the chandelier model and the same settings
        static string LampKind(Light l)
        {
            var lamp = LampRoot(l);
            string src = Source(lamp);
            if (src == "Chandelier") return "Pendant";
            if (src == "WallLightHang") return "Wall hanging light";
            if (src == "WallLight") return "Wall light";
            return null;
        }

        static readonly Dictionary<string, (float intensity, float range)> LampSettings = new Dictionary<string, (float, float)>
        {
            { "Pendant", (25f, 10f) },
            { "Wall light", (5f, 2f) },
            { "Wall hanging light", (10f, 3f) },
        };

        [MenuItem("Tools/Out of Scale/Lighting/Light Modes/Lamp Types Report")]
        static void LampTypesMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            sb.AppendLine($"{scene.name}: dirty={scene.isDirty}, baking={Lightmapping.isRunning}");
            foreach (var g in All<Light>(scene).Where(l => !IsScenery(l)).GroupBy(l => (kind: LampKind(l) ?? "-", src: Source(LampRoot(l)), name: Regex.Replace(LampRoot(l) ? LampRoot(l).name : l.name, @"\s*(R\d+.*|\(\d+\))$", ""))).OrderBy(g => g.Key.kind))
                sb.AppendLine($"  {g.Key.kind} | model {g.Key.src} | name '{g.Key.name}' : {g.Count()} lights, I {string.Join("/", g.Select(l => l.intensity.ToString("0.#")).Distinct().Take(6))} R {string.Join("/", g.Select(l => l.range.ToString("0.#")).Distinct().Take(6))}");
            Write(sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Lighting/Bake/Cancel Bake")]
        static void CancelBakeMenu()
        {
            bool was = Lightmapping.isRunning;
            Lightmapping.Cancel();
            Write($"bake was running: {was}; cancelled. The scene was not saved by this.");
        }

        // Sets intensity and range by lamp type. Nothing else changes. One Undo step. Does not save.
        [MenuItem("Tools/Out of Scale/Lighting/Light Modes/Apply Lamp Settings (Does Not Save)")]
        static void ApplyLampSettingsMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write("Leave Play mode first."); return; }
            if (Lightmapping.isRunning) { Write("A bake is running; cancel it first."); return; }
            var lights = All<Light>(scene);
            string Rest(Light l) => $"{l.type} spot={l.spotAngle} colour={l.color} shadows={l.shadows} mode={l.lightmapBakeType} enabled={l.enabled} at {l.transform.localToWorldMatrix}";
            var before = lights.ToDictionary(l => l, Rest);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply Lamp Settings");
            var counts = new Dictionary<string, int>();
            foreach (var l in lights)
            {
                string kind = LampKind(l);
                if (kind == null || IsScenery(l)) continue;
                var (intensity, range) = LampSettings[kind];
                Undo.RecordObject(l, "Apply Lamp Settings");
                l.intensity = intensity;
                l.range = range;
                EditorUtility.SetDirty(l);
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                counts[kind] = counts.TryGetValue(kind, out int n) ? n + 1 : 1;
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            foreach (var kv in counts) sb.AppendLine($"{kv.Key}: {kv.Value} lights -> intensity {LampSettings[kv.Key].intensity}, range {LampSettings[kv.Key].range}");
            sb.AppendLine($"lights with anything else changed (type, colour, shadows, mode, on/off, position): {before.Count(kv => Rest(kv.Key) != kv.Value)}");
            sb.AppendLine("NOT saved. Ctrl+Z undoes it.");
            Write(sb.ToString());
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
            Debug.Log("[LightModes]\n" + text);
        }
    }
}
