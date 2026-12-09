using System;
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
    // Raises the room fill lights (Baked rectangle lights, "Fill · Room Probe N") to make up for the lamp lights that the
    // lamp prefab swap removes. Reads Temp/ClaudeCommands/RemovedLampLights.json (else RemovedLampLights.dryrun.json).
    //   Compensate Fills (Dry Run)  report only: Temp/ClaudeCommands/FillCompensation.report
    //   Compensate Fills            applies, one Undo step, SAVES the scene, writes FillCompensation.before.json
    //   Restore Fills               puts the before.json values back (Undo step, saves), then deletes before.json
    // Only the active scene Assets/Out of Scale/OutOfScale Final.unity is accepted for apply/restore.
    //
    // Model (same "brightness" idea as FillMatch/LampTuning: light reaching a point 1 m above the floor):
    //  - Room of a fill = the reflection probe box with the same name ("Room Probe N", what RoomFillLights/FillFit use);
    //    without a probe, the panel footprint / 0.7 (RoomFillLights' cover) from 6 m below to just above the panel.
    //  - A removed light goes to the smallest room volume containing it (0.3 m pad). None: the nearest room, flagged.
    //  - Samples: a 5x5 grid over the room footprint, 1 m above the floor under the fill. Brightness of a lamp at a sample =
    //    intensity x URP window / d^2 (d >= 0.5 m) x spot cone x colour luma (vs the fill) x (0.75 + 0.25 x bounce) x
    //    (0.35 + 0.65 x cosine to the up direction): a fixture lights floors AND walls, so it isn't a pure floor term.
    //    Fill brightness = intensity x panel form factor at the sample (numerical, 8x8 cells), as in FillMatch.
    //    No occlusion: only the lights assigned to the room are summed, over its own samples.
    //  - Target = fill now + Replace x (lost lamp brightness), Replace 1 by default. The fill is soft and shadowless, so
    //    it can't copy the pools of light under the lamps; it restores the room's average level, not its contrast.
    //  - The fill's intensity is raised linearly to hit the target, capped at MaxMult x old and max(MaxAbs, old). If the
    //    cap isn't enough the panel grows (up to MaxGrow x, never past 95% of the room box), then range is raised so it
    //    reaches the floor. Still short = listed as CLAMPED. Rooms that lost less than 1% of the fill's brightness stay.
    //  - Brick vs wood/metal needs no special case: the added light equals the light lost, so dim brick rooms stay dim.
    //  Optional Temp/ClaudeCommands/fillcomp.txt lines: replace=1  maxmult=3  maxabs=40  maxgrow=1.3
    public static class FillCompensation
    {
        const string ScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string Dir = "Temp/ClaudeCommands";
        const string JsonPath = Dir + "/RemovedLampLights.json", DryPath = Dir + "/RemovedLampLights.dryrun.json";
        const string ReportPath = Dir + "/FillCompensation.report", BeforePath = Dir + "/FillCompensation.before.json";
        const float Cover = 0.7f, Pad = 0.3f, MinShare = 0.01f;
        const int Grid = 5;
        static float replace = 1f, maxMult = 3f, maxAbs = 40f, maxGrow = 1.3f;

        [Serializable] class RemovedLight
        {
            public string path, lampPath, lampSource;
            public int type; public Vector3 position, rotation; public Color color;
            public float intensity, range, spotAngle, innerSpotAngle, bounceIntensity; public int lightmapBakeType;
        }
        [Serializable] class RemovedFile { public List<RemovedLight> lights = new List<RemovedLight>(); }

        [Serializable] class SavedFill { public string name, path; public Vector3 position; public float intensity, range, areaX, areaY; }
        [Serializable] class SavedFile { public string scene; public List<SavedFill> fills = new List<SavedFill>(); }

        class Room
        {
            public Light fill; public string name; public Bounds box; public bool fromProbe;
            public List<RemovedLight> lost = new List<RemovedLight>(), flagged = new List<RemovedLight>();
            public Vector3[] samples; public float floorY, h;
            public float fillNow, lostB, keptB, perUnit, newB;
            public float newIntensity, newRange; public Vector2 newArea; public bool clamped, changed;
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Swap/Compensate Fills (Dry Run)")]
        static void DryRun() => Run(false);

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Swap/Compensate Fills")]
        static void Apply() => Run(true);

        static void Run(bool apply)
        {
            var sb = new StringBuilder();
            try { Compensate(apply, sb); }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory(Dir);
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static void Compensate(bool apply, StringBuilder sb)
        {
            Scene scene = SceneManager.GetActiveScene();
            sb.AppendLine(apply ? "APPLY" : "DRY RUN (nothing changed)");
            if (apply && scene.path != ScenePath) { sb.AppendLine($"Active scene is '{scene.path}', not {ScenePath}. Nothing done."); return; }
            if (!apply && scene.path != ScenePath) sb.AppendLine($"WARNING: active scene is '{scene.path}', not {ScenePath}.");
            if (apply && File.Exists(BeforePath)) { sb.AppendLine("FillCompensation.before.json exists: the fills were already compensated. Run Restore Fills first. Nothing done."); return; }

            string file = File.Exists(JsonPath) ? JsonPath : File.Exists(DryPath) ? DryPath : null;
            if (file == null) { sb.AppendLine($"Neither {JsonPath} nor {DryPath} exists. Nothing done."); return; }
            var removed = JsonUtility.FromJson<RemovedFile>(File.ReadAllText(file))?.lights ?? new List<RemovedLight>();
            sb.AppendLine($"removed lights: {removed.Count} from {file}");
            ReadConfig();
            sb.AppendLine($"settings: replace {replace:0.##}, max multiplier {maxMult:0.##}, max intensity {maxAbs:0.##}, max panel growth {maxGrow:0.##}");

            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToList();
            var fills = all.Where(l => l.type == LightType.Rectangle && l.enabled && l.gameObject.activeInHierarchy && l.name.StartsWith("Fill")).ToList();
            if (fills.Count == 0) { sb.AppendLine("no Fill rectangle lights found in the scene. Nothing done."); return; }
            var probes = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(true))
                              .Where(p => !SceneOrganizer.IsUnder(p.transform, "Sky World")).ToList();
            var rooms = fills.Select(f => MakeRoom(f, probes)).ToList();
            sb.AppendLine($"fills: {rooms.Count} ({rooms.Count(r => r.fromProbe)} with a reflection probe room box, {rooms.Count(r => !r.fromProbe)} with a footprint box)");

            // assign removed lights to rooms
            foreach (var l in removed)
            {
                var inside = rooms.Where(r => Contains(r.box, l.position)).OrderBy(r => r.box.size.x * r.box.size.y * r.box.size.z).FirstOrDefault();
                if (inside != null) { inside.lost.Add(l); continue; }
                var near = rooms.OrderBy(r => (r.box.ClosestPoint(l.position) - l.position).sqrMagnitude).First();
                near.lost.Add(l); near.flagged.Add(l);
            }

            // lights that stay count only for the report (they're not removed, so they cancel out of the target)
            var kept = all.Where(l => (l.type == LightType.Point || l.type == LightType.Spot) && l.enabled && !SceneOrganizer.IsUnder(l.transform, "Sky World")
                                      && !removed.Any(r => r.type == (int)l.type && (r.position - l.transform.position).sqrMagnitude < 0.0004f)).ToList();

            foreach (var r in rooms) Solve(r, kept);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Compensate Fills");
            var saved = new SavedFile { scene = scene.path };
            sb.AppendLine("\nroom | removed (flagged) | brightness fill now / lost / kept lamps | intensity | area | range | after (est.)");
            foreach (var r in rooms.OrderBy(r => r.name, StringComparer.Ordinal))
            {
                Light f = r.fill;
                string line = $"{r.name}: removed {r.lost.Count} ({r.flagged.Count} flagged), brightness fill {r.fillNow:0.##} / lost {r.lostB:0.##} / kept lamps {r.keptB:0.##}";
                if (!r.changed) { sb.AppendLine(line + " -> unchanged" + (r.lost.Count == 0 ? " (lost nothing)" : " (lost under 1% of the fill)")); continue; }
                sb.AppendLine(line + $" -> intensity {f.intensity:0.##} -> {r.newIntensity:0.##} (x{r.newIntensity / f.intensity:0.##}), area {f.areaSize.x:0.#}x{f.areaSize.y:0.#} -> {r.newArea.x:0.#}x{r.newArea.y:0.#}, range {f.range:0.#} -> {r.newRange:0.#}, fill brightness after {r.newB:0.##}" +
                              (r.clamped ? $"  CLAMPED (wanted {r.fillNow + replace * r.lostB:0.##})" : ""));
                saved.fills.Add(new SavedFill { name = f.name, path = HPath(f.transform), position = f.transform.position, intensity = f.intensity, range = f.range, areaX = f.areaSize.x, areaY = f.areaSize.y });
                if (!apply) continue;
                Undo.RecordObject(f, "Compensate Fills");
                f.intensity = r.newIntensity; f.range = r.newRange; f.areaSize = r.newArea;
                PrefabUtility.RecordPrefabInstancePropertyModifications(f);
                EditorUtility.SetDirty(f);
            }
            Undo.CollapseUndoOperations(group);

            if (rooms.Any(r => r.flagged.Count > 0))
            {
                sb.AppendLine("\nlights outside every room volume (given to the nearest fill, check these):");
                foreach (var r in rooms) foreach (var l in r.flagged) sb.AppendLine($"  {l.path} at {l.position:F1} -> {r.name} (box distance {(r.box.ClosestPoint(l.position) - l.position).magnitude:0.#} m)");
            }
            var clamped = rooms.Where(r => r.clamped).ToList();
            sb.AppendLine($"\nclamped rooms: {(clamped.Count == 0 ? "none" : string.Join(", ", clamped.Select(r => r.name)))}");
            sb.AppendLine($"fills changed: {rooms.Count(r => r.changed)} of {rooms.Count}; removed lights per room: {string.Join(" ", rooms.OrderBy(r => r.name, StringComparer.Ordinal).Select(r => r.lost.Count))}");

            if (apply)
            {
                File.WriteAllText(BeforePath, JsonUtility.ToJson(saved, true));
                EditorSceneManager.MarkSceneDirty(scene);
                bool ok = EditorSceneManager.SaveScene(scene);
                sb.AppendLine($"\nAPPLIED. Old values in {BeforePath}. Scene {(ok ? "SAVED" : "SAVE FAILED")}. Bake to see it (fills are baked only).");
            }
            Emission(sb);
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Swap/Restore Fills")]
        static void Restore()
        {
            var sb = new StringBuilder("RESTORE FILLS\n");
            try
            {
                Scene scene = SceneManager.GetActiveScene();
                if (scene.path != ScenePath) sb.AppendLine($"Active scene is '{scene.path}', not {ScenePath}. Nothing done.");
                else if (!File.Exists(BeforePath)) sb.AppendLine($"{BeforePath} not found. Nothing done.");
                else
                {
                    var saved = JsonUtility.FromJson<SavedFile>(File.ReadAllText(BeforePath));
                    var fills = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => l.type == LightType.Rectangle).ToList();
                    Undo.IncrementCurrentGroup();
                    int group = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("Restore Fills");
                    int n = 0;
                    foreach (var s in saved.fills)
                    {
                        var l = fills.Where(x => x.name == s.name).OrderBy(x => (x.transform.position - s.position).sqrMagnitude).FirstOrDefault();
                        if (!l) { sb.AppendLine($"{s.name}: not found"); continue; }
                        Undo.RecordObject(l, "Restore Fills");
                        sb.AppendLine($"{s.name}: intensity {l.intensity:0.##} -> {s.intensity:0.##}, range {l.range:0.#} -> {s.range:0.#}, area {l.areaSize.x:0.#}x{l.areaSize.y:0.#} -> {s.areaX:0.#}x{s.areaY:0.#}");
                        l.intensity = s.intensity; l.range = s.range; l.areaSize = new Vector2(s.areaX, s.areaY);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                        EditorUtility.SetDirty(l);
                        n++;
                    }
                    Undo.CollapseUndoOperations(group);
                    EditorSceneManager.MarkSceneDirty(scene);
                    bool ok = EditorSceneManager.SaveScene(scene);
                    File.Delete(BeforePath);
                    sb.AppendLine($"restored {n} of {saved.fills.Count} fills; scene {(ok ? "SAVED" : "SAVE FAILED")}; before.json deleted.");
                }
            }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory(Dir);
            File.WriteAllText(ReportPath, sb.ToString());
        }

        // ---------------------------------------------------------------- model

        static Room MakeRoom(Light f, List<ReflectionProbe> probes)
        {
            string name = f.name;
            int dot = name.IndexOf('·');
            string key = dot >= 0 ? name.Substring(dot + 1).Trim() : name;
            var probe = probes.FirstOrDefault(p => p.name == key);
            Vector3 p0 = f.transform.position;
            Bounds box;
            if (probe) box = probe.bounds;
            else
            {
                Vector2 a = f.areaSize / Cover;
                box = new Bounds(new Vector3(p0.x, p0.y - 2.9f, p0.z), new Vector3(a.x, 6.2f, a.y));
            }
            var r = new Room { fill = f, name = key, box = box, fromProbe = probe != null };
            float floorY = Physics.Raycast(p0 + Vector3.down * 0.1f, Vector3.down, out RaycastHit fh, 15f, ~0, QueryTriggerInteraction.Ignore) ? fh.point.y : p0.y - 3f;
            r.floorY = floorY;
            r.h = Mathf.Max(p0.y - (floorY + 1f), 0.5f);
            // samples over the panel footprint / cover (the room), in the fill's own axes
            Vector2 half = f.areaSize / Cover / 2f;
            var list = new List<Vector3>();
            for (int i = 0; i < Grid; i++)
                for (int j = 0; j < Grid; j++)
                {
                    float x = ((i + 0.5f) / Grid * 2f - 1f) * half.x, y = ((j + 0.5f) / Grid * 2f - 1f) * half.y;
                    Vector3 q = p0 + f.transform.right * x + f.transform.up * y;
                    list.Add(new Vector3(q.x, floorY + 1f, q.z));
                }
            r.samples = list.ToArray();
            return r;
        }

        static bool Contains(Bounds b, Vector3 p) { b.Expand(Pad * 2f); return b.Contains(p); }

        static void Solve(Room r, List<Light> kept)
        {
            Light f = r.fill;
            float fillLum = Luma(f.color);
            r.perUnit = FillBrightness(f, f.areaSize, r);
            r.fillNow = f.intensity * r.perUnit;
            r.lostB = r.lost.Sum(l => LampBrightness(l, r, fillLum));
            r.keptB = kept.Where(l => Contains(r.box, l.transform.position)).Sum(l => LampBrightness(Of(l), r, fillLum));
            r.newIntensity = f.intensity; r.newRange = f.range; r.newArea = f.areaSize; r.newB = r.fillNow;
            if (r.lost.Count == 0 || r.lostB < MinShare * r.fillNow) return;

            float target = r.fillNow + replace * r.lostB;
            float cap = Mathf.Min(f.intensity * maxMult, Mathf.Max(maxAbs, f.intensity));
            float want = target / Mathf.Max(r.perUnit, 1e-4f);
            r.newIntensity = Mathf.Min(want, cap);
            r.newB = r.newIntensity * r.perUnit;
            if (r.newB < target * 0.995f)
            {
                // intensity capped: grow the panel toward the room walls
                float limit = Mathf.Min(maxGrow, 0.95f * r.box.size.x / Mathf.Max(f.areaSize.x, 0.1f), 0.95f * r.box.size.z / Mathf.Max(f.areaSize.y, 0.1f));
                for (float s = 1.05f; s <= limit + 1e-4f && r.newB < target * 0.995f; s += 0.05f)
                {
                    r.newArea = f.areaSize * s;
                    r.newB = r.newIntensity * FillBrightness(f, r.newArea, r);
                }
                r.clamped = r.newB < target * 0.995f;
            }
            float reach = r.h + 1.5f;
            if (f.range < reach) r.newRange = reach;
            r.changed = Mathf.Abs(r.newIntensity - f.intensity) > 0.005f || r.newArea != f.areaSize || r.newRange != f.range;
        }

        // mean over the samples of (intensity 1) x panel form factor
        static float FillBrightness(Light f, Vector2 area, Room r)
        {
            float sum = 0f;
            foreach (var s in r.samples)
            {
                Vector3 q = s - f.transform.position;
                sum += FormFactor(area.x, area.y, r.h, Vector3.Dot(q, f.transform.right), Vector3.Dot(q, f.transform.up));
            }
            return sum / r.samples.Length;
        }

        static float FormFactor(float w, float d, float h, float ox, float oz)
        {
            const int n = 8; float sum = 0f, dA = w / n * (d / n);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    float x = (i + 0.5f) / n * w - w / 2f - ox, z = (j + 0.5f) / n * d - d / 2f - oz, r2 = x * x + z * z + h * h;
                    sum += h * h / (r2 * r2) * dA;
                }
            return sum;
        }

        static float LampBrightness(RemovedLight l, Room r, float fillLum)
        {
            float lum = Luma(l.color) / Mathf.Max(fillLum, 0.01f);
            float bounce = 0.75f + 0.25f * l.bounceIntensity;
            Vector3 fwd = Quaternion.Euler(l.rotation) * Vector3.forward;
            float sum = 0f;
            foreach (var s in r.samples)
            {
                Vector3 to = s - l.position;
                float d = to.magnitude;
                if (d >= l.range) continue;
                float rr = d / l.range, window = Mathf.Clamp01(1f - rr * rr * rr * rr);
                float e = l.intensity * window * window / Mathf.Max(d * d, 0.25f);
                if (l.type == (int)LightType.Spot)
                {
                    float cosA = Vector3.Dot(to / Mathf.Max(d, 1e-4f), fwd);
                    float cosO = Mathf.Cos(l.spotAngle * 0.5f * Mathf.Deg2Rad), cosI = Mathf.Cos(Mathf.Min(l.innerSpotAngle, l.spotAngle) * 0.5f * Mathf.Deg2Rad);
                    float t = Mathf.Clamp01((cosA - cosO) / Mathf.Max(cosI - cosO, 1e-3f));
                    e *= t * t;
                }
                float up = Mathf.Max(0f, (l.position.y - s.y) / Mathf.Max(d, 1e-4f));
                sum += e * (0.35f + 0.65f * up);
            }
            return sum / r.samples.Length * lum * bounce;
        }

        static RemovedLight Of(Light l) => new RemovedLight
        {
            type = (int)l.type, position = l.transform.position, rotation = l.transform.eulerAngles, color = l.color, intensity = l.intensity,
            range = l.range, spotAngle = l.spotAngle, innerSpotAngle = l.innerSpotAngle, bounceIntensity = l.bounceIntensity
        };

        static float Luma(Color c) => c.linear.grayscale;

        static void ReadConfig()
        {
            replace = 1f; maxMult = 3f; maxAbs = 40f; maxGrow = 1.3f;
            const string cfg = Dir + "/fillcomp.txt";
            if (!File.Exists(cfg)) return;
            foreach (var line in File.ReadAllLines(cfg))
            {
                int eq = line.IndexOf('='); if (eq < 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                if (!float.TryParse(line.Substring(eq + 1).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v)) continue;
                if (k == "replace") replace = v; else if (k == "maxmult") maxMult = v; else if (k == "maxabs") maxAbs = v; else if (k == "maxgrow") maxGrow = v;
            }
        }

        static string HPath(Transform t) => t.parent == null ? t.name : HPath(t.parent) + "/" + t.name;

        // ---------------------------------------------------------------- emissive lamp material (report only)

        static void Emission(StringBuilder sb)
        {
            sb.AppendLine("\n== Should the new lamp emissive material contribute to the bake? (not applied)");
            foreach (var guid in new[] { "87d4e3bfa2b9dab4da48536a322cce90", "0d1ddc6fd9c0bbd4fbd16ed7a241e177" })
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var m = string.IsNullOrEmpty(p) ? null : AssetDatabase.LoadAssetAtPath<Material>(p);
                sb.AppendLine(m ? $"  {guid}: {p}, emission {ColorUtility.ToHtmlStringRGB(m.GetColor("_EmissionColor"))} (HDR max {m.GetColor("_EmissionColor").maxColorComponent:0.##}), lightmap flags {m.globalIlluminationFlags}"
                                : $"  {guid}: not found");
            }
            sb.AppendLine("  Both currently use EmissiveIsBlack (flags 4), so the bake ignores their glow.\n" +
                "  Helps: only marginally. A bulb/shade mesh of a few hundredths of a m2 at emission ~1 gives a tiny area light; it adds soft warm colour bleed on\n" +
                "  the ceiling and wall next to each lamp (and the lamp itself shows in the lightmap-lit reflections), but nowhere near a Point light's pool of light,\n" +
                "  so it doesn't replace the fill compensation. It would need an HDR emission (3-10) to matter, which risks fireflies/noise on the lamp's own mesh.\n" +
                "  Cost: set the material's Global Illumination to Baked (flags 2) and keep the lamp meshes Contribute GI + lightmapped; the bake gets slightly slower\n" +
                "  (one extra emissive surface sample per lamp, ~330 lamps, with the GPU lightmapper a few percent), lightmap UV charts for ~330 small meshes\n" +
                "  (more charts, a little more 2048 lightmap space used), and the fill compensation estimate becomes slightly too bright where emission contributes.\n" +
                "  Suggestion: leave it off for now; try it on one room if the lamps look flat after the bake.");
        }
    }
}
