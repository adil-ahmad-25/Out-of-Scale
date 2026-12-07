using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Measuring and tuning lamp brightness against a reference room.
    //   Measure   finds the room with the telescope and the gramophone (vinyl music box) in the open scene, lists every
    //             lamp lighting it (intensity, range, indirect multiplier, colour, mode, distance), estimates how much
    //             light reaches the room, and prints per-lamp-type stats for the whole scene. Changes nothing; works
    //             on unsaved scenes.
    public static class LampTuning
    {
        const string ReportPath = "Temp/ClaudeCommands/LampTuning.report";
        static readonly string[] AnchorWords = { "telescope", "gramophone", "vinyl", "music box", "musicbox", "record player" };

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Tuning/Measure")]
        static void MeasureMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var sb = new StringBuilder();
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();

            var anchors = all.Where(t => AnchorWords.Any(w => t.name.ToLowerInvariant().Contains(w)))
                             .Where(t => !all.Any(o => o != t && t.IsChildOf(o) && AnchorWords.Any(w => o.name.ToLowerInvariant().Contains(w))))
                             .ToList();
            sb.AppendLine($"anchors: {string.Join("; ", anchors.Select(a => $"{Path(a)} @ {Center(a):F1}"))}");

            var lights = all.Select(t => t.GetComponent<Light>()).Where(l => l != null && l.type != LightType.Directional).ToList();
            foreach (var a in anchors)
            {
                Vector3 c = Center(a);
                sb.AppendLine($"\n== around {a.name} at {c:F1}");
                var near = lights.Where(l => Vector3.Distance(l.transform.position, c) < l.range + 1f && Mathf.Abs(l.transform.position.y - c.y) < 6f)
                                 .OrderBy(l => Vector3.Distance(l.transform.position, c)).ToList();
                float lux = 0f;
                foreach (var l in near)
                {
                    float d = Vector3.Distance(l.transform.position, c);
                    float contrib = Contribution(l, d);
                    lux += contrib;
                    sb.AppendLine($"  {Path(l.transform)}  d {d:F1}  {l.type} {l.lightmapBakeType}  int {l.intensity:0.##}  range {l.range:0.#}  indirect {l.bounceIntensity:0.##}  col {ColorUtility.ToHtmlStringRGB(l.color)}  shadows {l.shadows}  reach {contrib:0.###}");
                }
                sb.AppendLine($"  total light reaching it (relative): {lux:0.###} from {near.Count} lamps");
            }

            // every lamp light's own "reach" at 2.5 m (a typical spot under it), to compare rooms
            sb.AppendLine("\n== whole scene, per lamp model");
            foreach (var g in lights.GroupBy(l => LampKind(l)).OrderBy(g => g.Key))
            {
                var v = g.ToList();
                sb.AppendLine($"  {g.Key}: {v.Count} lights; intensity {Stat(v.Select(l => l.intensity))}; range {Stat(v.Select(l => l.range))}; indirect {Stat(v.Select(l => l.bounceIntensity))}; modes {string.Join("/", v.GroupBy(l => l.lightmapBakeType).Select(m => $"{m.Key} {m.Count()}"))}");
            }
            File.WriteAllText(ReportPath, sb.ToString());
        }

        //   Apply     tunes every lamp light so the spot it lights (1 m above the floor under it) gets about as much light as
        //             the reference room does: brighter areas are dimmed, clearly dark ones lifted a little, with a dead
        //             band so already-good areas stay as they are. Range follows the new intensity (the same falloff
        //             cut-off the reference lamps use), the indirect multiplier follows the change gently. Walls block
        //             light between rooms in the estimate. The reference room's lamps, gameplay lamps, the sky world and
        //             the moonlight are left alone. Lamps aren't moved, added or removed. One Undo step; does NOT save.
        const float Below = 0.75f, Above = 1.2f;          // dead band around the target
        const float MinScale = 0.35f, MaxScale = 1.5f;     // total change allowed per lamp
        const float CutOff = 0.35f;                        // range = where intensity / d² falls to this (reference lamps: ~0.32-0.4)

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Tuning/Apply")]
        static void ApplyMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var sb = new StringBuilder();
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
            var lights = all.Select(t => t.GetComponent<Light>()).Where(l => l != null && (l.type == LightType.Point || l.type == LightType.Spot)).ToList();

            var anchors = all.Where(t => AnchorWords.Any(w => t.name.ToLowerInvariant().Contains(w))).Select(Center).ToList();
            if (anchors.Count == 0) { File.WriteAllText(ReportPath, "no telescope / gramophone found in the open scene"); return; }

            var interactive = LightModes.Interactive(scene);
            bool Scenery(Light l) => SceneOrganizer.IsUnder(l.transform, "Sky World") || SceneOrganizer.IsUnder(l.transform, MoonWindowLight.GroupName);
            // reference lamps: the ones putting real light on the telescope / gramophone
            var reference = lights.Where(l => !Scenery(l) && anchors.Any(a => Vector3.Distance(l.transform.position, a) < 8f && Mathf.Abs(l.transform.position.y - a.y) < 4f
                                                                           && Contribution(l, Vector3.Distance(l.transform.position, a)) > 0.5f)).ToList();
            var tunable = lights.Where(l => !Scenery(l) && !interactive.ContainsKey(l) && !reference.Contains(l)).ToList();
            var lit = lights.Where(l => !Scenery(l)).ToList();

            var sample = lit.ToDictionary(l => l, SamplePoint);
            var orig = tunable.ToDictionary(l => l, l => (i: l.intensity, r: l.range, b: l.bounceIntensity));
            var scale = tunable.ToDictionary(l => l, l => 1f);
            float intensityOf(Light l) => scale.TryGetValue(l, out float s) ? orig[l].i * s : l.intensity;

            float Received(Vector3 p) => lit.Sum(l =>
            {
                float d = Vector3.Distance(l.transform.position, p);
                if (d >= l.range) return 0f;
                if (Blocked(l.transform.position, p)) return 0f;
                float r = d / l.range, w = Mathf.Clamp01(1f - r * r * r * r);
                return intensityOf(l) * w * w / Mathf.Max(d * d, 0.25f);
            });

            // optional "<target factor> <max lift>" in Temp/ClaudeCommands/lamptuning.settings, e.g. "0.8 1" = 80% of the reference, never brighten
            float factor = 1f, maxLift = MaxScale;
            const string settings = "Temp/ClaudeCommands/lamptuning.settings";
            if (File.Exists(settings))
            {
                var parts = File.ReadAllText(settings).Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);   // split on any whitespace
                if (parts.Length > 0) float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out factor);
                if (parts.Length > 1) float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out maxLift);
            }
            float target = (reference.Count > 0 ? Median(reference.Select(l => Received(sample[l]))) : 8f) * factor;
            sb.AppendLine($"settings: target {factor:0.##} x reference, max lift {maxLift:0.##}");
            sb.AppendLine($"reference lamps ({reference.Count}): {string.Join(", ", reference.Select(l => l.transform.parent ? l.transform.parent.name : l.name))}");
            sb.AppendLine($"target light at the lit spot: {target:0.##}");

            var before = tunable.ToDictionary(l => l, l => Received(sample[l]));
            for (int pass = 0; pass < 6; pass++)
            {
                var now = tunable.ToDictionary(l => l, l => Received(sample[l]));
                foreach (var l in tunable)
                {
                    float e = Mathf.Max(now[l], 0.01f);
                    if (e > target * Above || e < target * Below)
                        scale[l] = Mathf.Clamp(scale[l] * Mathf.Clamp(Mathf.Sqrt(target / e), 0.8f, 1.2f), MinScale, maxLift);
                }
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Lamp Tuning");
            int dimmed = 0, lifted = 0, same = 0;
            foreach (var l in tunable)
            {
                float s = scale[l];
                if (Mathf.Abs(s - 1f) < 0.03f) { same++; continue; }
                Undo.RecordObject(l, "Lamp Tuning");
                l.intensity = orig[l].i * s;
                l.range = Mathf.Clamp(Mathf.Sqrt(l.intensity / CutOff), 2f, Mathf.Max(orig[l].r, 2f) * 1.2f);
                l.bounceIntensity = Mathf.Clamp(orig[l].b * Mathf.Sqrt(s), 0.6f, 1.2f);
                EditorUtility.SetDirty(l);
                if (s < 1f) dimmed++; else lifted++;
            }
            Undo.CollapseUndoOperations(group);
            var after = tunable.ToDictionary(l => l, l => Received(sample[l]));

            sb.AppendLine($"tuned {tunable.Count} lamps: {dimmed} dimmed, {lifted} lifted, {same} already right; left alone: {reference.Count} reference, {interactive.Count} gameplay, {lights.Count(Scenery)} sky/moonlight");
            sb.AppendLine($"light at lit spots, before: {Spread(before.Values, target)}");
            sb.AppendLine($"light at lit spots, after:  {Spread(after.Values, target)}");
            sb.AppendLine("biggest changes:");
            foreach (var l in tunable.OrderBy(l => Mathf.Abs(Mathf.Log(scale[l]))).Reverse().Take(25))
                sb.AppendLine($"  {l.transform.parent?.name}/{l.name} [{LampKind(l)}]: intensity {orig[l].i:0.#} -> {l.intensity:0.#}, range {orig[l].r:0.#} -> {l.range:0.#}, indirect {orig[l].b:0.##} -> {l.bounceIntensity:0.##}  (spot {before[l]:0.#} -> {after[l]:0.#})");
            sb.AppendLine("Not saved: review, then Ctrl+S, or Ctrl+Z to undo.");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        //   Use Gameplay Volume   points the open scene's post-processing volume that uses the main menu's profile at
        //                         OutOfScale Final Volume (calmer exposure, bloom and ACES tonemapping) and renames it.
        //   Dim All Lamps         multiplies every lamp light's intensity by the factor in Temp/ClaudeCommands/lampdim.factor
        //                         (default 0.75), range follows; sky world, moonlight and gameplay lamps are left alone.
        //   Both: one Undo step each, do NOT save.
        const string GameplayProfilePath = "Assets/Out of Scale/Lighting/OutOfScale Final Volume.asset";

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Tuning/Use Gameplay Volume")]
        static void UseGameplayVolume()
        {
            Scene scene = SceneManager.GetActiveScene();
            var profile = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.VolumeProfile>(GameplayProfilePath);
            if (profile == null) { File.WriteAllText(ReportPath, $"no profile at {GameplayProfilePath}"); return; }
            var sb = new StringBuilder();
            foreach (var v in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UnityEngine.Rendering.Volume>(true)))
            {
                string was = v.sharedProfile ? v.sharedProfile.name : "none";
                if (!was.Contains("MainMenu")) { sb.AppendLine($"left {v.name} ({was})"); continue; }
                Undo.RecordObject(v, "Use Gameplay Volume");
                Undo.RecordObject(v.gameObject, "Use Gameplay Volume");
                v.sharedProfile = profile;
                v.gameObject.name = "Gameplay Volume";
                EditorUtility.SetDirty(v);
                sb.AppendLine($"{v.name}: {was} -> {profile.name}");
            }
            sb.AppendLine("Not saved.");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Tuning/Dim All Lamps")]
        static void DimAll()
        {
            Scene scene = SceneManager.GetActiveScene();
            float f = 0.75f;
            const string file = "Temp/ClaudeCommands/lampdim.factor";
            if (File.Exists(file)) float.TryParse(File.ReadAllText(file).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f);
            var interactive = LightModes.Interactive(scene);
            var lamps = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => (l.type == LightType.Point || l.type == LightType.Spot) && !interactive.ContainsKey(l)
                            && !SceneOrganizer.IsUnder(l.transform, "Sky World") && !SceneOrganizer.IsUnder(l.transform, MoonWindowLight.GroupName)).ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Dim All Lamps");
            foreach (var l in lamps)
            {
                Undo.RecordObject(l, "Dim All Lamps");
                l.intensity *= f;
                l.range = Mathf.Max(2f, l.range * Mathf.Sqrt(f));
                EditorUtility.SetDirty(l);
            }
            Undo.CollapseUndoOperations(group);
            File.WriteAllText(ReportPath, $"dimmed {lamps.Count} lamps x{f:0.##} (range x{Mathf.Sqrt(f):0.##}); left alone {interactive.Count} gameplay lamps, sky and moonlight. Not saved.");
        }

        //   Wall Lamps To Spotlights   wall-mounted lamps (WallLight, WallLightHang) become wide spotlights aimed away from
        //                              their wall and tilted down, so the wall right behind the lamp gets no direct light
        //                              (no hot spot) while the room in front is lit as before. Their indirect multiplier
        //                              drops to 0.6 so less light bounces back off the walls. Lamps without a wall within
        //                              1.5 m stay point lights. Only the light's type, aim and bounce change; lamp models
        //                              don't move. Gameplay lamps are left alone. One Undo step; does NOT save.
        const float SpotTilt = 35f, SpotOuter = 150f, SpotInner = 90f, WallBounce = 0.6f;

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Tuning/Wall Lamps To Spotlights")]
        static void WallLampsToSpots()
        {
            Scene scene = SceneManager.GetActiveScene();
            var interactive = LightModes.Interactive(scene);
            var lamps = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => (l.type == LightType.Point || l.type == LightType.Spot) && !interactive.ContainsKey(l))
                .Where(l => { string k = LampKind(l); return k == "WallLight" || k == "WallLightHang"; })
                .ToList();

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Wall Lamps To Spotlights");
            int converted = 0, noWall = 0;
            var sb = new StringBuilder();
            foreach (var l in lamps)
            {
                Transform lampRoot = LampRootOf(l.transform);
                if (!FindWall(l.transform.position, lampRoot, out Vector3 normal)) { noWall++; continue; }
                Vector3 outward = new Vector3(normal.x, 0f, normal.z).normalized;
                Vector3 dir = (outward * Mathf.Cos(SpotTilt * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(SpotTilt * Mathf.Deg2Rad)).normalized;
                Undo.RecordObject(l, "Wall Lamps To Spotlights");
                Undo.RecordObject(l.transform, "Wall Lamps To Spotlights");
                l.type = LightType.Spot;
                l.spotAngle = SpotOuter;
                l.innerSpotAngle = SpotInner;
                l.bounceIntensity = Mathf.Min(l.bounceIntensity, WallBounce);
                l.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                EditorUtility.SetDirty(l);
                converted++;
            }
            Undo.CollapseUndoOperations(group);
            sb.AppendLine($"wall lamps: {lamps.Count}; turned into spotlights aimed off the wall: {converted}; no wall within 1.5 m, left as point lights: {noWall}");
            sb.AppendLine($"spot {SpotOuter}° outer / {SpotInner}° inner, tilted {SpotTilt}° down, indirect multiplier at most {WallBounce}. Not saved.");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static Transform LampRootOf(Transform t)
        {
            Transform found = t;
            for (; t != null; t = t.parent)
                if (PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject))
                {
                    string p = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
                    if (p.Contains("/3D Assets/Light/") || p.EndsWith("Lmap.prefab")) found = t;
                }
            return found;
        }

        // nearest wall around a point (horizontal rays), ignoring the lamp's own parts
        static bool FindWall(Vector3 p, Transform lampRoot, out Vector3 normal)
        {
            normal = Vector3.zero;
            float best = 1.5f;
            for (int i = 0; i < 24; i++)
            {
                float a = i * Mathf.PI * 2f / 24f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                foreach (var hit in Physics.RaycastAll(p, dir, best, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider.transform.IsChildOf(lampRoot) || hit.distance >= best) continue;
                    if (Mathf.Abs(hit.normal.y) > 0.5f) continue;   // floors and ceilings aren't walls
                    best = hit.distance;
                    normal = hit.normal;
                }
            }
            return normal != Vector3.zero;
        }

        // 1 m above the floor under the lamp (or the lamp position if there's no floor below)
        static Vector3 SamplePoint(Light l)
        {
            Vector3 p = l.transform.position + Vector3.down * 0.4f;
            return Physics.Raycast(p, Vector3.down, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore) ? hit.point + Vector3.up : l.transform.position + Vector3.down * 1.5f;
        }

        static bool Blocked(Vector3 from, Vector3 to)
        {
            Vector3 dir = to - from;
            float d = dir.magnitude;
            if (d < 1f) return false;
            return Physics.Raycast(from + dir / d * 0.5f, dir / d, d - 0.8f, ~0, QueryTriggerInteraction.Ignore);
        }

        static float Median(IEnumerable<float> xs) { var v = xs.OrderBy(x => x).ToList(); return v.Count == 0 ? 0f : v[v.Count / 2]; }

        static string Spread(IEnumerable<float> xs, float target)
        {
            var v = xs.ToList();
            int over = v.Count(x => x > target * Above), under = v.Count(x => x < target * Below);
            return $"median {Median(v):0.#}, {over} too bright, {under} too dark, {v.Count - over - under} about right";
        }

        // URP point/spot falloff: smooth inverse square inside the range
        internal static float Contribution(Light l, float d)
        {
            if (d >= l.range) return 0f;
            float r = d / l.range;
            float window = Mathf.Clamp01(1f - r * r * r * r);
            return l.intensity * window * window / Mathf.Max(d * d, 0.25f);
        }

        internal static string LampKind(Light l)
        {
            for (Transform t = l.transform; t != null; t = t.parent)
                if (PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject))
                {
                    string p = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
                    if (p.Contains("/3D Assets/Light/") || p.EndsWith("Lmap.prefab")) return System.IO.Path.GetFileNameWithoutExtension(p);
                }
            return "(loose light)";
        }

        static string Stat(IEnumerable<float> xs)
        {
            var v = xs.OrderBy(x => x).ToList();
            return $"{v.First():0.##}..{v.Last():0.##} (median {v[v.Count / 2]:0.##})";
        }

        static Vector3 Center(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return t.position;
            Bounds b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b.center;
        }

        static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
    }
}
