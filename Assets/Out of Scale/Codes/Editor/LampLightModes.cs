using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // User's light-mode plan (2026-12-09):
    //   wall + hanging lamps        -> Mixed (scene Mixed Lighting = Shadowmask)
    //   chandeliers / pendants      -> stay Baked
    //   area lights (room fills)    -> stay Baked
    //   Realtime lights (interactive/desk lamps, moonlight) -> untouched
    // Only lightmapBakeType changes. Also assigns the Shadowmask lighting settings asset and
    // sets every quality level's Shadowmask Mode to Shadowmask (not Distance Shadowmask).
    // Reports: Temp/ClaudeCommands/LampLightModes.report
    public static class LampLightModes
    {
        const string ReportPath = "Temp/ClaudeCommands/LampLightModes.report";
        const string ShadowmaskSettings = "Assets/Out of Scale/Lighting/OutOfScale Final HQ Shadows.lighting";
        const int ShadowmaskChannels = 4;

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Light Modes/Dry Run")]
        static void DryRun() => Run(false);

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Light Modes/Apply (Lamps To Mixed)")]
        static void Apply() => Run(true);

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Light Modes/Shadowmask Overlap After Bake")]
        static void AfterBake()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var mixed = AllLights(scene).Where(l => l.lightmapBakeType == LightmapBakeType.Mixed).ToList();
            var sb = new StringBuilder($"Scene {scene.path}\nMixed lights: {mixed.Count}\n");
            var lost = mixed.Where(l => l.bakingOutput.isBaked && l.bakingOutput.lightmapBakeType == LightmapBakeType.Baked).ToList();
            var noChannel = mixed.Where(l => l.shadows != LightShadows.None && l.bakingOutput.isBaked && l.bakingOutput.occlusionMaskChannel < 0).ToList();
            int notBaked = mixed.Count(l => !l.bakingOutput.isBaked);
            sb.AppendLine($"not baked yet: {notBaked}");
            sb.AppendLine($"fell back to fully Baked (shadowmask overlap > {ShadowmaskChannels}): {lost.Count}");
            foreach (var l in lost) sb.AppendLine($"  {PathOf(l.transform)} at {l.transform.position:F1} range {l.range:0.#}");
            sb.AppendLine($"shadow-casting Mixed lights without a shadowmask channel: {noChannel.Count}");
            foreach (var l in noChannel.Except(lost)) sb.AppendLine($"  {PathOf(l.transform)}");
            Write(sb.Append("done\n"));
        }

        // Baked Indirect: no 4-light shadowmask limit, so every Mixed lamp light gets shadows back (live, budgeted by
        // RoomLightManager). Sets the scene's lighting settings asset to IndirectOnly, gives every lit room at least
        // Low shadows in the manager, backs up and saves. No bake.
        [MenuItem("Tools/Out of Scale/Lighting/Lamp Light Modes/Baked Indirect (Shadows On All Lamps)")]
        static void BakedIndirect()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder($"Scene {scene.path} dirty={scene.isDirty}\n");
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write(sb.Append("failed: in Play mode\n")); return; }
            var ls = Lightmapping.lightingSettings;
            if (ls == null) { Write(sb.Append("failed: no lighting settings asset\n")); return; }

            string stamp = System.DateTime.Now.ToString("yyyyMMdd-HHmmss");
            const string temp = "Assets/__lampmodes_temp.unity";
            EditorSceneManager.SaveScene(scene, temp, true);
            Directory.CreateDirectory("Backups");
            string backup = $"Backups/{scene.name} before baked indirect {stamp}.unity";
            File.Copy(temp, backup, true);
            AssetDatabase.DeleteAsset(temp);
            sb.AppendLine($"Backup: {backup}");

            var mixed = AllLights(scene).Where(l => l.lightmapBakeType == LightmapBakeType.Mixed && l.type != LightType.Rectangle && l.type != LightType.Disc).ToList();
            int turnedOn = mixed.Count(l => l.shadows == LightShadows.None);
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            foreach (var l in mixed)
            {
                Undo.RecordObject(l, "Baked Indirect Shadows");
                TuneShadows(l);
                EditorUtility.SetDirty(l);
            }
            Undo.CollapseUndoOperations(undoGroup);
            sb.AppendLine($"Mixed lamp lights: {mixed.Count}; shadows turned back on: {turnedOn}; all tuned (soft, radius {BakedRadius}, bias {DepthBias}|{NormalBias}, near {NearPlane})");

            var oldMode = ls.mixedBakeMode;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            EditorUtility.SetDirty(ls);
            AssetDatabase.SaveAssetIfDirty(ls);
            sb.AppendLine($"lighting settings {AssetDatabase.GetAssetPath(ls)}: mixed mode {oldMode} -> {ls.mixedBakeMode}");

            foreach (var mgr in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<RoomLightManager>(true)))
            {
                Undo.RecordObject(mgr, "Baked Indirect Shadows");
                var old = mgr.otherRoomShadows;
                if (mgr.otherRoomShadows == RoomLightManager.ShadowTier.Off) mgr.otherRoomShadows = RoomLightManager.ShadowTier.Low;
                EditorUtility.SetDirty(mgr);
                sb.AppendLine($"RoomLightManager tiers: player {mgr.playerRoomShadows}, second {mgr.secondRoomShadows}, other lit rooms {old} -> {mgr.otherRoomShadows}");
            }

            int stillOff = mixed.Count(l => l.shadows == LightShadows.None);
            if (stillOff != 0) { Undo.RevertAllDownToGroup(undoGroup); Write(sb.Append($"failed: {stillOff} lights still without shadows, reverted\n")); return; }
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"scene {(saved ? "SAVED" : "NOT saved")}; NOT baked");
            Write(sb.Append("done\n"));
        }

        static void Run(bool apply)
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder($"MODE: {(apply ? "APPLY" : "DRY RUN (nothing changed)")}\nScene: {scene.path} dirty={scene.isDirty}\n");
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Write(sb.Append("failed: in Play mode\n")); return; }

            var lights = AllLights(scene);
            var toMixed = new List<(Light l, string group)>();
            var keepChandelier = new List<(Light l, string group)>();
            var keepArea = new List<Light>();
            var realtime = new List<Light>();
            int alreadyMixed = 0;
            foreach (var l in lights)
            {
                if (l.type == LightType.Rectangle || l.type == LightType.Disc) { keepArea.Add(l); continue; }
                if (l.lightmapBakeType == LightmapBakeType.Realtime) { realtime.Add(l); continue; }
                string group = Group(l.transform, out bool chandelier);
                if (chandelier) { keepChandelier.Add((l, group)); continue; }
                if (l.lightmapBakeType == LightmapBakeType.Mixed) alreadyMixed++;
                toMixed.Add((l, group));
            }

            sb.AppendLine($"lights: {lights.Count}; area kept Baked: {keepArea.Count}; chandelier/pendant kept Baked: {keepChandelier.Count}; " +
                          $"Realtime left alone: {realtime.Count}; lamp lights -> Mixed: {toMixed.Count} (already Mixed: {alreadyMixed})");
            sb.AppendLine("\nLAMP LIGHTS -> MIXED, by lamp type:");
            foreach (var g in toMixed.GroupBy(c => c.group).OrderByDescending(g => g.Count()))
                sb.AppendLine($"  {g.Count(),4} x {g.Key}  (shadows on {g.Count(c => c.l.shadows != LightShadows.None)}, type {string.Join("/", g.Select(c => c.l.type).Distinct())})  e.g. {PathOf(g.First().l.transform)}");
            var shadowed = toMixed.Where(c => c.l.shadows != LightShadows.None).Select(c => c.l).ToList();
            if (shadowed.Count > 0)
                sb.AppendLine($"\nSHADOW SETTINGS NOW on lamp lights with shadows ({shadowed.Count}): shape radius {string.Join("/", shadowed.Select(l => l.shapeRadius.ToString("0.##")).Distinct().Take(6))}, " +
                              $"bias {string.Join("/", shadowed.Select(l => $"{l.shadowBias:0.##}|{l.shadowNormalBias:0.##}").Distinct().Take(6))}, near {string.Join("/", shadowed.Select(l => l.shadowNearPlane.ToString("0.##")).Distinct().Take(6))}, " +
                              $"soft {shadowed.Count(l => l.shadows == LightShadows.Soft)} / hard {shadowed.Count(l => l.shadows == LightShadows.Hard)}. Apply sets: Soft, radius {BakedRadius}, bias {DepthBias}|{NormalBias} (custom), near {NearPlane}");
            sb.AppendLine("\nKEPT BAKED, chandeliers/pendants:");
            foreach (var g in keepChandelier.GroupBy(c => c.group).OrderByDescending(g => g.Count()))
                sb.AppendLine($"  {g.Count(),4} x {g.Key}  e.g. {PathOf(g.First().l.transform)}");
            sb.AppendLine("\nREALTIME, left alone:");
            foreach (var l in realtime) sb.AppendLine($"  {PathOf(l.transform)} ({l.type})");

            // Estimate shadowmask overlap: at each Mixed shadow-casting light, how many such lights reach it.
            var casters = toMixed.Select(c => c.l).Where(l => l.shadows != LightShadows.None).ToList();
            var over = new List<(Light l, int n)>();
            foreach (var a in casters)
            {
                // sample where A's light lands, then count lights whose cone (or sphere for points) actually covers it
                Vector3 p = a.transform.position + a.transform.forward * Mathf.Min(a.range * 0.5f, 2f);
                int n = casters.Count(b => Reaches(b, p));
                if (n > ShadowmaskChannels) over.Add((a, n));
            }
            sb.AppendLine($"\nSHADOWMASK OVERLAP ESTIMATE (limit {ShadowmaskChannels} shadow-casting Mixed lights per spot; real result comes from the bake):");
            sb.AppendLine($"  shadow-casting lamp lights: {casters.Count}; lights standing where more than {ShadowmaskChannels} reach: {over.Count}");
            foreach (var g in over.GroupBy(o => Mathf.FloorToInt(o.l.transform.position.y / 6f) * 6).OrderBy(g => g.Key))
                sb.AppendLine($"  y{g.Key}: {g.Count()} lights, worst {g.Max(o => o.n)} overlapping, e.g. {PathOf(g.OrderByDescending(o => o.n).First().l.transform)}");

            // Thinning: keep shadows on at most 4 lamps reaching any sample spot. Most important first
            // (intensity x range^2 x cone width); a lamp keeps its shadow only if every spot it reaches still has a free channel.
            var samples = new List<Vector3>();
            foreach (var a in casters)
            {
                float reach = Mathf.Min(a.range, 4f);
                foreach (float f in new[] { 0.25f, 0.5f, 0.9f })
                    samples.Add(a.transform.position + a.transform.forward * reach * f);
            }
            var used = new int[samples.Count];
            var keepShadow = new HashSet<Light>();
            foreach (var a in casters.OrderByDescending(Importance))
            {
                var hits = new List<int>();
                for (int s = 0; s < samples.Count; s++) if (Reaches(a, samples[s])) hits.Add(s);
                if (hits.All(s => used[s] < ShadowmaskChannels))
                {
                    keepShadow.Add(a);
                    foreach (int s in hits) used[s]++;
                }
            }
            var dropShadow = casters.Where(l => !keepShadow.Contains(l)).ToList();
            sb.AppendLine($"\nSHADOW THINNING: keep shadows on {keepShadow.Count}, turn shadows off on {dropShadow.Count} (they stay Mixed, lit and switchable)");
            foreach (var g in dropShadow.GroupBy(l => Floor(l)).OrderBy(g => g.Key))
                sb.AppendLine($"  {g.Key}: {g.Count()} lose shadows ({string.Join(", ", g.GroupBy(l => LampName(l)).Select(x => x.Count() > 1 ? $"{x.Key} x{x.Count()}" : x.Key).Take(10))}{(g.Count() > 10 ? ", ..." : "")})");
            foreach (var g in keepShadow.GroupBy(l => Floor(l)).OrderBy(g => g.Key))
                sb.AppendLine($"  {g.Key}: {g.Count()} keep shadows");
            sb.AppendLine($"  worst overlap of shadow-casting lamps after thinning: {(used.Length > 0 ? used.Max() : 0)} (limit {ShadowmaskChannels})");

            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(ShadowmaskSettings);
            var cur = Lightmapping.lightingSettings;
            sb.AppendLine($"\nLighting settings now: {AssetDatabase.GetAssetPath(cur)} (mixed mode {(cur ? cur.mixedBakeMode.ToString() : "none")}, realtime GI {(cur ? cur.realtimeGI.ToString() : "-")})");
            sb.AppendLine($"Will use: {ShadowmaskSettings} (mixed mode {(ls ? ls.mixedBakeMode.ToString() : "MISSING")}, realtime GI {(ls ? ls.realtimeGI.ToString() : "-")}, {(ls ? ls.lightmapResolution : 0)} texels/m)");
            var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = qs.FindProperty("m_QualitySettings");
            for (int i = 0; i < levels.arraySize; i++)
            {
                var lvl = levels.GetArrayElementAtIndex(i);
                var sm = lvl.FindPropertyRelative("shadowmaskMode");
                sb.AppendLine($"Quality '{lvl.FindPropertyRelative("name").stringValue}': shadowmask mode {(sm != null ? (sm.intValue == 0 ? "Shadowmask" : "Distance Shadowmask") : "n/a")} -> Shadowmask");
            }

            if (!apply) { Write(sb.Append("done\n")); return; }
            if (!ls || ls.mixedBakeMode != MixedLightingMode.Shadowmask) { Write(sb.Append("failed: Shadowmask lighting settings asset missing or not Shadowmask\n")); return; }

            string stamp = System.DateTime.Now.ToString("yyyyMMdd-HHmmss");
            const string temp = "Assets/__lampmodes_temp.unity";
            EditorSceneManager.SaveScene(scene, temp, true);
            Directory.CreateDirectory("Backups");
            string backup = $"Backups/{scene.name} before lamp light modes {stamp}.unity";
            File.Copy(temp, backup, true);
            AssetDatabase.DeleteAsset(temp);
            sb.AppendLine($"\nBackup: {backup}");

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Lamp Lights To Mixed");
            int undoGroup = Undo.GetCurrentGroup();
            int shadowsTuned = 0;
            foreach (var (l, _) in toMixed)
            {
                Undo.RecordObject(l, "Lamp Lights To Mixed");
                l.lightmapBakeType = LightmapBakeType.Mixed;
                if (keepShadow.Contains(l))
                {
                    TuneShadows(l);
                    shadowsTuned++;
                }
                else if (l.shadows != LightShadows.None)
                    l.shadows = LightShadows.None;   // thinned: stays Mixed and switchable, needs no shadowmask channel
                EditorUtility.SetDirty(l);
            }
            sb.AppendLine($"shadow settings tuned on {shadowsTuned} lamp lights: Soft, baked shape radius {BakedRadius} m, strength 1, " +
                          $"custom bias depth {DepthBias} / normal {NormalBias}, near plane {NearPlane} m, soft quality from pipeline (manager raises the player's room)");
            Undo.CollapseUndoOperations(undoGroup);

            int bad = toMixed.Count(c => c.l.lightmapBakeType != LightmapBakeType.Mixed)
                      + keepArea.Count(l => l.lightmapBakeType != LightmapBakeType.Baked)
                      + keepChandelier.Count(c => c.l.lightmapBakeType == LightmapBakeType.Mixed && !c.l.name.Contains("Mixed"))
                      + realtime.Count(l => l.lightmapBakeType != LightmapBakeType.Realtime);
            int after = AllLights(scene).Count;
            sb.AppendLine($"verify: wrong modes {bad}; light count {lights.Count} -> {after}");
            if (bad != 0 || after != lights.Count)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                Write(sb.Append("failed: verification failed, reverted, not saved\n"));
                return;
            }

            Lightmapping.lightingSettings = ls;
            for (int i = 0; i < levels.arraySize; i++)
            {
                var sm = levels.GetArrayElementAtIndex(i).FindPropertyRelative("shadowmaskMode");
                if (sm != null) sm.intValue = 0;
            }
            qs.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"lamp lights -> Mixed: {toMixed.Count}; lighting settings: {AssetDatabase.GetAssetPath(Lightmapping.lightingSettings)}; quality shadowmask mode: Shadowmask; scene {(saved ? "SAVED" : "NOT saved")}");
            sb.AppendLine("NOT baked. Until the next bake the Mixed lamps have no baked shadows/bounce and the old lightmaps are out of date.");
            Write(sb.Append("done\n"));
        }

        // Lamp shadow tuning (URP 17, Mixed + Shadowmask):
        //  - baked shape radius: a lamp bulb/shade is ~10 cm, gives a soft but grounded baked penumbra at 64 texels/m
        //  - realtime part (only moving objects cast it in Shadowmask): soft, full strength so it matches the baked shadows
        //  - custom bias: point/spot lights in small rooms peter-pan with the pipeline's 1/1; 0.5/0.35 keeps contact without acne
        //  - near plane 0.2 m: skips the lamp's own shade/bulb so the lamp doesn't shadow itself
        //  - resolution tier is left to RoomLightManager (player's room High, next Low, others off)
        const float BakedRadius = 0.1f, DepthBias = 0.5f, NormalBias = 0.35f, NearPlane = 0.2f;

        static void TuneShadows(Light l)
        {
            l.shadows = LightShadows.Soft;
            l.shapeRadius = BakedRadius;
            l.shadowStrength = 1f;
            l.shadowBias = DepthBias;
            l.shadowNormalBias = NormalBias;
            l.shadowNearPlane = NearPlane;
            if (l.TryGetComponent(out UnityEngine.Rendering.Universal.UniversalAdditionalLightData data))
            {
                Undo.RecordObject(data, "Lamp Lights To Mixed");
                data.usePipelineSettings = false;   // use the per-light bias above
                EditorUtility.SetDirty(data);
            }
        }

        static float Importance(Light l) =>
            l.intensity * l.range * l.range * (l.type == LightType.Spot ? Mathf.Max(l.spotAngle, 10f) / 90f : 2f);

        static string Floor(Light l)
        {
            for (var p = l.transform; p != null; p = p.parent)
                if (p.name.StartsWith("FLOOR ")) return p.name.Split('·')[0].Trim();
            return $"y{Mathf.FloorToInt(l.transform.position.y / 6f) * 6}";
        }

        static string LampName(Light l)
        {
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(l.gameObject);
            string n = root ? root.name : (l.transform.parent ? l.transform.parent.name : l.name);
            int i = n.IndexOf(" (");
            return i > 0 ? n.Substring(0, i) : n;
        }

        static bool Reaches(Light b, Vector3 p)
        {
            Vector3 d = p - b.transform.position;
            if (d.sqrMagnitude > b.range * b.range) return false;
            if (b.type != LightType.Spot || d.sqrMagnitude < 1e-6f) return true;
            return Vector3.Angle(b.transform.forward, d) <= b.spotAngle * 0.5f;
        }

        static List<Light> AllLights(UnityEngine.SceneManagement.Scene scene) =>
            scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).ToList();

        // Lamp type: source file of the outermost prefab instance (else top two path names); chandelier if the
        // source or any parent name says chandelier/pendant.
        static string Group(Transform t, out bool chandelier)
        {
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject);
            string src = root ? Path.GetFileName(AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromOriginalSource(root))) : "";
            chandelier = src.ToLowerInvariant().Contains("chandelier");
            for (var p = t; p != null && !chandelier; p = p.parent)
            {
                string n = p.name.ToLowerInvariant();
                if (n.Contains("chandelier") || n.Contains("pendant")) chandelier = true;
            }
            if (src != "") return src;
            var parts = PathOf(t).Split('/');
            return parts.Length > 1 ? parts[0] + "/" + parts[1] : parts[0];
        }

        static string PathOf(Transform t)
        {
            string p = t.name;
            for (t = t.parent; t != null; t = t.parent) p = t.name + "/" + p;
            return p;
        }

        static void Write(StringBuilder sb)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
