using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Lamp lights as spotlights shaped like the real fixture.
    //   Undo Wall Spotlights   steps back over the last "Wall Lamps To Spotlights" run (only if it is the newest Undo step).
    //   Survey                 per lamp model: how many lights, where the light sits inside the model, distance to
    //                          floor / ceiling / wall, current type and values. Changes nothing.
    public static class LampSpotlights
    {
        const string ReportPath = "Temp/ClaudeCommands/LampSpotlights.report";

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Undo Wall Spotlights")]
        static void UndoWallSpots() => UndoIf("Wall Lamps To Spotlights");

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Undo All Lamps To Spotlights")]
        static void UndoAllSpots() => UndoIf("All Lamps To Spotlights");

        static void UndoIf(string name)
        {
            string top = NewestUndo();
            if (top == null) { Write("can't read the Undo history; use Ctrl+Z in Unity instead"); return; }
            if (top != name) { Write($"newest Undo step is '{top}', not '{name}'; nothing undone"); return; }
            Undo.PerformUndo();
            Write($"undid '{top}'; newest Undo step is now '{NewestUndo()}'");
        }

        static string NewestUndo()
        {
            var m = typeof(Undo).GetMethod("GetRecords", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
                                           null, new[] { typeof(List<string>), typeof(List<string>) }, null);
            if (m == null) return null;
            var undo = new List<string>(); var redo = new List<string>();
            m.Invoke(null, new object[] { undo, redo });
            return undo.Count == 0 ? "" : undo[undo.Count - 1];
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Survey")]
        static void Survey()
        {
            Scene scene = SceneManager.GetActiveScene();
            var interactive = LightModes.Interactive(scene);
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Point || l.type == LightType.Spot).ToList();
            var sb = new StringBuilder();
            foreach (var g in lights.GroupBy(LampTuning.LampKind).OrderBy(g => g.Key))
            {
                var v = g.ToList();
                sb.AppendLine($"== {g.Key}: {v.Count} lights ({v.Count(l => interactive.ContainsKey(l))} gameplay, {v.Count(l => l.type == LightType.Spot)} spot)");
                // the model's parts (in the lamp's own space), to find bulbs and shades
                Transform r0 = Root(v[0].transform);
                sb.AppendLine($"  parts of {Path(r0)} (lamp space, scale {r0.lossyScale:F2}):");
                foreach (var r in r0.GetComponentsInChildren<Renderer>(true))
                {
                    Vector3 c = r0.InverseTransformPoint(r.bounds.center);
                    sb.AppendLine($"    {r.name}  centre {c:F2}  world size {r.bounds.size:F2}  mats {string.Join(",", r.sharedMaterials.Where(m => m).Select(m => m.name))}  submeshes {(r is MeshRenderer ? r.GetComponent<MeshFilter>()?.sharedMesh?.subMeshCount : 0)}");
                }
                foreach (var l in v.Where(l => Root(l.transform) == r0)) sb.AppendLine($"    light {l.name} at {r0.InverseTransformPoint(l.transform.position):F2}");
                sb.AppendLine($"  lights per lamp: {string.Join(", ", v.GroupBy(l => Root(l.transform)).GroupBy(x => x.Count()).Select(x => $"{x.Count()} lamps with {x.Key}"))}");
                foreach (var l in v.Take(3))
                {
                    Transform root = Root(l.transform);
                    Bounds b = ModelBounds(root, l);
                    Vector3 rel = new Vector3(Rel(l.transform.position.x, b.min.x, b.max.x), Rel(l.transform.position.y, b.min.y, b.max.y), Rel(l.transform.position.z, b.min.z, b.max.z));
                    float floor = Ray(l.transform.position, Vector3.down, root), ceil = Ray(l.transform.position, Vector3.up, root);
                    sb.AppendLine($"  {Path(l.transform)}");
                    sb.AppendLine($"    light on model root: {l.transform == root}; model size {b.size:F2}; light at {rel:F2} of the model (0 bottom..1 top); floor {floor:0.0} m below, ceiling {ceil:0.0} m above");
                    sb.AppendLine($"    {l.type} {l.lightmapBakeType} int {l.intensity:0.##} range {l.range:0.#} indirect {l.bounceIntensity:0.##} spot {l.spotAngle:0}/{l.innerSpotAngle:0} shadows {l.shadows} rot {l.transform.rotation.eulerAngles:F0} lamp rot {root.rotation.eulerAngles:F0}");
                }
            }
            Write(sb.ToString());
        }

        //   All Lamps To Spotlights   every light of the five lamp models becomes a spotlight shaped like the fixture
        //   (metal shade = narrower, pointing down; glass = wide). One spotlight per bulb: the chandelier has 8 bulbs
        //   (its "Light" material parts), so it gets 8 spots, one in each glass cup, aimed out and down. Then it checks
        //   the floor each lamp lights against how it was lit when all lamps were point lights (the look before any
        //   spotlight change) and scales the lamp's brightness (0.8x..1.8x) so the room is lit as much as before.
        //   Lamp models don't move; only the light objects. Gameplay lamps get the shape but keep their brightness.
        //   Moonlight, sky and lanterns are left alone. One Undo step; does NOT save.
        enum Aim { Down, Out, OutDown, PerBulb }
        struct Shape { public Aim aim; public float outer, inner, tilt, bounce; }
        static readonly Dictionary<string, Shape> Shapes = new Dictionary<string, Shape>
        {
            ["BegLamp"]       = new Shape { aim = Aim.Down,    outer = 150, inner = 100, tilt = 0,  bounce = 0.8f },  // stained-glass dome: wide glow
            ["StandLmap"]     = new Shape { aim = Aim.Down,    outer = 100, inner = 60,  tilt = 0,  bounce = 0.8f },  // metal cone shade: focused down
            ["WallLight"]     = new Shape { aim = Aim.Out,     outer = 160, inner = 110, tilt = 20, bounce = 0.8f },  // caged glass bulkhead: wide, off the wall
            ["WallLightHang"] = new Shape { aim = Aim.OutDown, outer = 150, inner = 100, tilt = 15, bounce = 0.8f },  // metal cap over frosted glass: down, wide
            ["Chandelier"]    = new Shape { aim = Aim.PerBulb, outer = 150, inner = 100, tilt = 50, bounce = 1.0f },  // 8 glass cups: each out and down
        };

        struct V { public Vector3 p, d; public bool spot; public float outer, inner, i, r; }

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/All Lamps To Spotlights")]
        static void Convert()
        {
            Scene scene = SceneManager.GetActiveScene();
            var interactive = LightModes.Interactive(scene);
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => (l.type == LightType.Point || l.type == LightType.Spot) && Shapes.ContainsKey(LampTuning.LampKind(l))).ToList();
            var lamps = lights.GroupBy(l => Root(l.transform)).ToList();

            // floor spots each lamp is meant to light, and how lit they were with every lamp a point light
            var samples = lamps.ToDictionary(g => g.Key, g => SamplesFor(g.Key, g.First(), Shapes[LampTuning.LampKind(g.First())]));
            var asPoints = lights.Select(l => new V { p = l.transform.position, spot = false, i = l.intensity, r = l.range }).ToList();
            var before = samples.ToDictionary(kv => kv.Key, kv => kv.Value.Select(p => Received(asPoints, p)).ToList());

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("All Lamps To Spotlights");
            var sb = new StringBuilder();
            var lampLights = new Dictionary<Transform, List<Light>>();
            int added = 0;
            foreach (var g in lamps)
            {
                Transform root = g.Key;
                string kind = LampTuning.LampKind(g.First());
                Shape s = Shapes[kind];
                var own = g.ToList();
                if (s.aim == Aim.PerBulb)
                {
                    var bulbs = root.GetComponentsInChildren<Renderer>(true).Where(r => r.sharedMaterials.Any(m => m && m.name == "Light")).Select(r => r.bounds.center).ToList();
                    if (bulbs.Count > 1)
                    {
                        Light src = own[0];
                        float each = src.intensity / 4f;   // the compensation below settles the final value
                        foreach (var extra in own.Skip(1)) { Undo.DestroyObjectImmediate(extra.gameObject); }
                        own = new List<Light> { src };
                        for (int k = 1; k < bulbs.Count; k++)
                        {
                            var go = Object.Instantiate(src.gameObject, src.transform.parent);
                            Undo.RegisterCreatedObjectUndo(go, "All Lamps To Spotlights");
                            own.Add(go.GetComponent<Light>());
                            added++;
                        }
                        Vector3 c = root.position;
                        for (int k = 0; k < own.Count; k++)
                        {
                            var l = own[k];
                            Undo.RecordObject(l, "All Lamps To Spotlights");
                            Undo.RecordObject(l.transform, "All Lamps To Spotlights");
                            Undo.RecordObject(l.gameObject, "All Lamps To Spotlights");
                            l.gameObject.name = $"Bulb Light {k + 1}";
                            l.transform.position = bulbs[k];
                            Vector3 outward = Flat(bulbs[k] - c);
                            Spot(l, s, Tilt(outward, s.tilt));
                            if (!interactive.ContainsKey(l)) l.intensity = each;
                        }
                        lampLights[root] = own;
                        continue;
                    }
                }
                foreach (var l in own)
                {
                    Vector3 fwd = Flat(root.forward);
                    Vector3 dir = s.aim == Aim.Down ? Vector3.down
                                : s.aim == Aim.Out ? Tilt(fwd, s.tilt)
                                : Tilt(fwd, 90f - s.tilt);
                    Undo.RecordObject(l, "All Lamps To Spotlights");
                    Undo.RecordObject(l.transform, "All Lamps To Spotlights");
                    Spot(l, s, dir);
                }
                lampLights[root] = own;
            }

            // keep each room as lit as it was: scale each lamp so its floor spots get what they got before
            List<V> Now() => lampLights.Values.SelectMany(x => x).Select(l => new V { p = l.transform.position, d = l.transform.forward, spot = true, outer = l.spotAngle, inner = l.innerSpotAngle, i = l.intensity, r = l.range }).ToList();
            var scaleOf = lampLights.Keys.ToDictionary(k => k, k => 1f);
            for (int pass = 0; pass < 4; pass++)
            {
                var now = Now();
                foreach (var root in lampLights.Keys)
                {
                    if (lampLights[root].Any(interactive.ContainsKey)) continue;
                    float b = before[root].Sum(), a = samples[root].Sum(p => Received(now, p));
                    if (a < 0.001f || b < 0.001f) continue;
                    float f = Mathf.Clamp(Mathf.Sqrt(b / a), 0.85f, 1.25f);
                    float target = Mathf.Clamp(scaleOf[root] * f, 0.8f, 1.8f);
                    float step = target / scaleOf[root];
                    scaleOf[root] = target;
                    foreach (var l in lampLights[root]) { l.intensity *= step; l.range = Mathf.Max(l.range, Mathf.Sqrt(l.intensity / 0.35f)); }
                }
            }
            foreach (var l in lampLights.Values.SelectMany(x => x)) EditorUtility.SetDirty(l);
            Undo.CollapseUndoOperations(group);

            var after = Now();
            var ratios = lampLights.Keys.Where(k => before[k].Sum() > 0.001f).Select(k => samples[k].Sum(p => Received(after, p)) / before[k].Sum()).OrderBy(x => x).ToList();
            foreach (var g in lampLights.GroupBy(kv => LampTuning.LampKind(kv.Value[0])))
            {
                Shape s = Shapes[g.Key];
                sb.AppendLine($"{g.Key}: {g.Count()} lamps, {g.Sum(kv => kv.Value.Count)} spotlights, cone {s.outer}°/{s.inner}°, aim {s.aim}{(s.tilt > 0 ? $" {s.tilt}°" : "")}, brightness x{Median(g.Select(kv => scaleOf[kv.Key])):0.##} (median)");
            }
            sb.AppendLine($"chandelier bulb lights added: {added}");
            sb.AppendLine($"floor light under each lamp vs. the all-point-light look: lowest {ratios.First():0.00}, median {ratios[ratios.Count / 2]:0.00}, highest {ratios.Last():0.00}; under 70%: {ratios.Count(x => x < 0.7f)} lamps");
            foreach (var k in lampLights.Keys.Where(k => before[k].Sum() > 0.001f).OrderBy(k => samples[k].Sum(p => Received(after, p)) / before[k].Sum()).Take(12))
                sb.AppendLine($"  darkest: {k.name} ({LampTuning.LampKind(lampLights[k][0])}) {samples[k].Sum(p => Received(after, p)) / before[k].Sum():0.00} of before, x{scaleOf[k]:0.##}{(lampLights[k].Any(interactive.ContainsKey) ? " (gameplay)" : "")}");
            sb.AppendLine($"  no floor found under: {lampLights.Keys.Count(k => samples[k].Count == 0)} lamps; nothing reached before: {lampLights.Keys.Count(k => samples[k].Count > 0 && before[k].Sum() <= 0.001f)}");
            sb.AppendLine("Not saved.");
            Write(sb.ToString());
        }

        static void Spot(Light l, Shape s, Vector3 dir)
        {
            l.type = LightType.Spot;
            l.spotAngle = s.outer;
            l.innerSpotAngle = s.inner;
            l.bounceIntensity = s.bounce;
            l.transform.rotation = Quaternion.LookRotation(dir, Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized; }
        static Vector3 Tilt(Vector3 flat, float down) => (flat * Mathf.Cos(down * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(down * Mathf.Deg2Rad)).normalized;
        static float Median(IEnumerable<float> xs) { var v = xs.OrderBy(x => x).ToList(); return v[v.Count / 2]; }

        // 1 m above the floor under the lamp, plus (for wall lamps) 2 m out into the room
        static List<Vector3> SamplesFor(Transform root, Light l, Shape s)
        {
            var pts = new List<Vector3>();
            void Add(Vector3 from)
            {
                if (Physics.Raycast(from, Vector3.down, out RaycastHit h, 15f, ~0, QueryTriggerInteraction.Ignore)) pts.Add(h.point + Vector3.up);
            }
            Vector3 p = l.transform.position;
            if (s.aim == Aim.Out || s.aim == Aim.OutDown) { Add(p + Flat(root.forward) * 2f); Add(p + Flat(root.forward) * 4f); }   // the room, not the wall under it
            else Add(p + Vector3.down * 0.5f);
            if (s.aim == Aim.PerBulb) { Add(p + Vector3.down * 0.5f + Vector3.right * 2.5f); Add(p + Vector3.down * 0.5f + Vector3.left * 2.5f); }
            return pts;
        }

        // URP falloff: smooth inverse square inside the range, spot cone smoothstep between outer and inner
        static float Received(List<V> vs, Vector3 p)
        {
            float sum = 0f;
            foreach (var v in vs)
            {
                Vector3 to = p - v.p;
                float d = to.magnitude;
                if (d >= v.r || d < 0.01f) continue;
                float r = d / v.r, w = Mathf.Clamp01(1f - r * r * r * r);
                float e = v.i * w * w / Mathf.Max(d * d, 0.25f);
                if (v.spot)
                {
                    float cosO = Mathf.Cos(v.outer * 0.5f * Mathf.Deg2Rad), cosI = Mathf.Cos(v.inner * 0.5f * Mathf.Deg2Rad);
                    float t = Mathf.Clamp01((Vector3.Dot(v.d, to / d) - cosO) / Mathf.Max(cosI - cosO, 0.001f));
                    e *= t * t;
                }
                if (e > 0.001f && d > 1f && Physics.Raycast(v.p + to / d * 0.5f, to / d, d - 0.8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                sum += e;
            }
            return sum;
        }

        //   Fix Backwards Wall Lamps   wall lamps whose model faces into the wall (wall in front, open room behind): their
        //   light is re-aimed the other way, into the room. Lamp models don't move. One Undo step; does NOT save.
        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Fix Backwards Wall Lamps")]
        static void FixBackwards()
        {
            Scene scene = SceneManager.GetActiveScene();
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Spot).Where(l => { var k = LampTuning.LampKind(l); return k == "WallLight" || k == "WallLightHang"; }).ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Fix Backwards Wall Lamps");
            var sb = new StringBuilder();
            int fixedN = 0, unsure = 0;
            foreach (var l in lights)
            {
                Transform root = Root(l.transform);
                Vector3 f = Flat(root.forward), p = l.transform.position;
                float front = Ray(p, f, root), back = Ray(p, -f, root);
                if (front < 1.2f && back > front + 1f)
                {
                    Vector3 d = l.transform.forward; d.x = -d.x; d.z = -d.z;   // mirror the horizontal part, keep the downward tilt
                    Undo.RecordObject(l.transform, "Fix Backwards Wall Lamps");
                    l.transform.rotation = Quaternion.LookRotation(d, Mathf.Abs(d.y) > 0.99f ? Vector3.forward : Vector3.up);
                    fixedN++;
                    sb.AppendLine($"  re-aimed {Path(l.transform)} (wall {front:0.0} m in front, {back:0.0} m open behind)");
                }
                else if (front < 1.2f) { unsure++; sb.AppendLine($"  walls both sides, left: {Path(l.transform)} (front {front:0.0}, back {back:0.0})"); }
            }
            Undo.CollapseUndoOperations(group);
            Write($"wall lamp lights checked: {lights.Count}; re-aimed into the room: {fixedN}; walls both sides, left alone: {unsure}\n{sb}Not saved.");
        }

        //   Check Wall Aim   for every WallLight: the nearest wall (and its outward normal), the lamp model's forward,
        //   where the light points now, and where the light sits relative to the glass lens. Changes nothing.
        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Check Wall Aim")]
        static void CheckWallAim()
        {
            Scene scene = SceneManager.GetActiveScene();
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => LampTuning.LampKind(l) == "WallLight").ToList();
            var sb = new StringBuilder();
            int agree = 0, opposite = 0, side = 0, noWall = 0;
            foreach (var l in lights)
            {
                Transform root = Root(l.transform);
                Vector3 p = l.transform.position;
                bool wall = NearestWall(p, root, out Vector3 n, out float dist);
                Vector3 fwd = Flat(root.forward), aim = l.transform.forward;
                var lens = root.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.Contains("Glass_Lens"));
                var back = root.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.Contains("Back_Housing"));
                Vector3 modelOut = lens && back ? Flat(lens.bounds.center - back.bounds.center) : fwd;
                string cls;
                if (!wall) { cls = "no wall"; noWall++; }
                else
                {
                    float dot = Vector3.Dot(Flat(aim), n);
                    if (dot > 0.7f) { cls = "into room"; agree++; } else if (dot < -0.7f) { cls = "INTO WALL"; opposite++; } else { cls = "ALONG WALL"; side++; }
                }
                sb.AppendLine($"{root.name}: {cls}; wall {(wall ? $"{dist:0.00} m, normal {n:F2}" : "-")}; model fwd {fwd:F2}; lens-from-back {modelOut:F2}; light aims {aim:F2}; lamp rot {root.rotation.eulerAngles:F0} scale {root.lossyScale:F2}");
            }
            Write($"WallLight lights: {lights.Count}; into room {agree}, into wall {opposite}, along wall {side}, no wall within 1.5 m {noWall}\n{sb}");
        }

        //   Wall Lights In Front Of Glass   a WallLight's light sat inside the lamp, behind the glass and the cage, so the
        //   lamp's own model shadowed it: the lamp looked unlit and the light seemed to come from elsewhere. This moves each
        //   WallLight's light (not the lamp) to 3 cm in front of the lamp's front-most part, keeping its aim. One Undo
        //   step; does NOT save.
        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Wall Lights In Front Of Glass")]
        static void WallLightsForward()
        {
            Scene scene = SceneManager.GetActiveScene();
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => LampTuning.LampKind(l) == "WallLight").ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Wall Lights In Front Of Glass");
            var moved = new List<float>();
            foreach (var l in lights)
            {
                Transform root = Root(l.transform);
                Vector3 p = l.transform.position;
                Vector3 outDir = Flat(l.transform.forward);   // already aimed into the room
                float front = float.MinValue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    Bounds b = r.bounds;
                    float reach = Vector3.Dot(b.center, outDir) + Mathf.Abs(b.extents.x * outDir.x) + Mathf.Abs(b.extents.z * outDir.z);
                    front = Mathf.Max(front, reach);
                }
                if (front == float.MinValue) continue;
                float shift = front + 0.03f - Vector3.Dot(p, outDir);
                if (shift <= 0f || shift > 0.5f) continue;
                Undo.RecordObject(l.transform, "Wall Lights In Front Of Glass");
                l.transform.position = p + outDir * shift;
                moved.Add(shift);
            }
            Undo.CollapseUndoOperations(group);
            Write($"WallLight lights: {lights.Count}; moved in front of the glass: {moved.Count} (by {moved.DefaultIfEmpty().Min():0.00}..{moved.DefaultIfEmpty().Max():0.00} m); lamps not moved. Not saved.");
        }

        //   Widen Wall Lamps   caged WallLights: cone 179° outer / 100° inner, aimed straight out with only 10° down, so the
        //   wall right around the lamp catches light again (the cone's edge grazes the wall). Light stays at the bulb.
        //   One Undo step; does NOT save.
        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Widen Wall Lamps")]
        static void WidenWallLamps()
        {
            Scene scene = SceneManager.GetActiveScene();
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Spot && LampTuning.LampKind(l) == "WallLight").ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Widen Wall Lamps");
            int n = 0;
            foreach (var l in lights)
            {
                Vector3 outDir = Flat(l.transform.forward);   // keeps each lamp's current outward direction (incl. re-aimed ones)
                Undo.RecordObject(l, "Widen Wall Lamps");
                Undo.RecordObject(l.transform, "Widen Wall Lamps");
                l.spotAngle = 179f;
                l.innerSpotAngle = 100f;
                l.transform.rotation = Quaternion.LookRotation(Tilt(outDir, 10f), Vector3.up);
                EditorUtility.SetDirty(l);
                n++;
            }
            Undo.CollapseUndoOperations(group);
            Write($"widened {n} WallLight spotlights: cone 179°/100°, aimed out, 10° down. Not saved.");
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Undo Wall Lights In Front Of Glass")]
        static void UndoForward() => UndoIf("Wall Lights In Front Of Glass");

        //   Light Poses   for WallLight / WallLightHang: each light's position and aim in the lamp's own space, grouped,
        //   so a hand-adjusted lamp stands out. Changes nothing.
        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Light Poses")]
        static void LightPoses()
        {
            Scene scene = SceneManager.GetActiveScene();
            var sb = new StringBuilder();
            foreach (string kind in new[] { "WallLightHang", "WallLight" })
            {
                var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => LampTuning.LampKind(l) == kind).ToList();
                sb.AppendLine($"== {kind}: {lights.Count}");
                var rows = lights.Select(l =>
                {
                    Transform root = Root(l.transform);
                    Vector3 lp = root.InverseTransformPoint(l.transform.position);
                    Vector3 ld = root.InverseTransformDirection(l.transform.forward);
                    return (l, root, key: $"pos {lp.x:0.00},{lp.y:0.00},{lp.z:0.00} aim {ld.x:0.0},{ld.y:0.0},{ld.z:0.0}");
                }).ToList();
                foreach (var g in rows.GroupBy(r => r.key).OrderByDescending(g => g.Count()))
                    sb.AppendLine($"  {g.Count(),3} x {g.Key}  e.g. {Path(g.First().l.transform)}  int {g.First().l.intensity:0.#} range {g.First().l.range:0.#} spot {g.First().l.spotAngle:0}/{g.First().l.innerSpotAngle:0}");
            }
            Write(sb.ToString());
        }

        //   Lights Into Bulbs   puts each wall lamp's light back inside the lamp, at the bulb:
        //     WallLightHang: up inside the cap, at the spot hand-set on WallLightHang (30) (lamp space 0, -0.05, 0.43);
        //     WallLight: the centre of the bulb (the "Light" material part of _Lamp_Interior).
        //   Aim and brightness are kept; lamp models don't move. One Undo step; does NOT save.
        static readonly Vector3 HangBulb = new Vector3(0f, -0.05f, 0.43f);

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Lights Into Bulbs")]
        static void LightsIntoBulbs()
        {
            Scene scene = SceneManager.GetActiveScene();
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => { var k = LampTuning.LampKind(l); return k == "WallLight" || k == "WallLightHang"; }).ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Lights Into Bulbs");
            int hang = 0, wall = 0, noBulb = 0;
            foreach (var l in lights)
            {
                Transform root = Root(l.transform);
                Vector3 target;
                if (LampTuning.LampKind(l) == "WallLightHang") { target = root.TransformPoint(HangBulb); hang++; }
                else
                {
                    var bulb = BulbCentre(root);
                    if (bulb == null) { noBulb++; continue; }
                    target = bulb.Value; wall++;
                }
                Quaternion aim = l.transform.rotation;
                Undo.RecordObject(l.transform, "Lights Into Bulbs");
                l.transform.SetPositionAndRotation(target, aim);
            }
            Undo.CollapseUndoOperations(group);
            Write($"hanging wall lamps: {hang} lights moved up into the cap; caged wall lamps: {wall} lights put on the bulb; no bulb found: {noBulb}. Aim kept, lamps not moved. Not saved.");
        }

        // world centre of the part of the lamp drawn with the "Light" material (the bulb)
        static Vector3? BulbCentre(Transform root)
        {
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = mr.sharedMaterials;
                var mesh = mr.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                for (int i = 0; i < mats.Length && i < mesh.subMeshCount; i++)
                    if (mats[i] && mats[i].name == "Light")
                        return mr.transform.TransformPoint(mesh.subMeshCount == 1 ? mesh.bounds.center : mesh.GetSubMesh(i).bounds.center);
            }
            return null;
        }

        // pictures of a few WallLights from the room, to Temp/ClaudeCommands/wallshots/
        [MenuItem("Tools/Out of Scale/Lighting/Lamp Spotlights/Capture Wall Lights")]
        static void CaptureWallLights()
        {
            Scene scene = SceneManager.GetActiveScene();
            Physics.SyncTransforms();
            var picks = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => LampTuning.LampKind(l) == "WallLight").GroupBy(l => Root(l.transform).name).Select(g => g.First()).Take(6).ToList();
            const string folder = "Temp/ClaudeCommands/wallshots";
            Directory.CreateDirectory(folder);
            var go = new GameObject("Wall Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.fieldOfView = 70f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 300f;
            var rt = new RenderTexture(1024, 640, 24, RenderTextureFormat.ARGB32);
            var sb = new StringBuilder();
            // test switch: "noshadow" in wallshots.mode renders with every WallLight's shadows off (restored after)
            string mode = File.Exists("Temp/ClaudeCommands/wallshots.mode") ? File.ReadAllText("Temp/ClaudeCommands/wallshots.mode").Trim() : "";
            var wall = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(x => LampTuning.LampKind(x) == "WallLight").ToList();
            var savedShadows = wall.ToDictionary(x => x, x => x.shadows);
            if (mode == "noshadow") foreach (var x in wall) x.shadows = LightShadows.None;
            try
            {
                for (int i = 0; i < picks.Count; i++)
                {
                    var l = picks[i];
                    Transform root = Root(l.transform);
                    Vector3 p = l.transform.position;
                    Vector3 outDir = NearestWall(p, root, out Vector3 n, out _) ? n : Flat(l.transform.forward);
                    Vector3 side = Vector3.Cross(Vector3.up, outDir);
                    Vector3 eye = p + outDir * 3.5f + side * 1.5f + Vector3.down * 0.3f;
                    if (Physics.Linecast(p + outDir * 0.3f, eye, out RaycastHit h, ~0, QueryTriggerInteraction.Ignore)) eye = h.point - (eye - p).normalized * 0.2f;
                    cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(p + Vector3.down * 0.8f - eye));
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    string file = $"{folder}/wall_{i:00}{(mode.Length > 0 ? "_" + mode : "")}.png";
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    sb.AppendLine($"{file}: {root.name} light aims {l.transform.forward:F2}");
                }
            }
            finally
            {
                foreach (var kv in savedShadows) kv.Key.shadows = kv.Value;
                RenderTexture.active = null; cam.targetTexture = null;
                Object.DestroyImmediate(rt); Object.DestroyImmediate(go);
            }
            Write(sb.ToString());
        }

        static bool NearestWall(Vector3 p, Transform lampRoot, out Vector3 normal, out float dist)
        {
            normal = Vector3.zero; dist = 1.5f;
            for (int i = 0; i < 36; i++)
            {
                float a = i * Mathf.PI * 2f / 36f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                foreach (var hit in Physics.RaycastAll(p, dir, 1.5f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider.transform.IsChildOf(lampRoot) || hit.distance >= dist || hit.distance <= 0f) continue;
                    if (Mathf.Abs(hit.normal.y) > 0.5f) continue;
                    dist = hit.distance; normal = Flat(hit.normal);
                }
            }
            return normal != Vector3.zero;
        }

        internal static Transform Root(Transform t)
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

        internal static Bounds ModelBounds(Transform root, Light l)
        {
            var rs = root.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(l.transform.position, Vector3.zero);
            Bounds b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        static float Rel(float v, float a, float b) => b - a < 0.001f ? 0.5f : (v - a) / (b - a);

        internal static float Ray(Vector3 p, Vector3 dir, Transform ignore)
        {
            float best = 99f;
            foreach (var h in Physics.RaycastAll(p, dir, 30f, ~0, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(ignore) && h.distance < best) best = h.distance;
            return best;
        }

        static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;

        static void Write(string text)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
