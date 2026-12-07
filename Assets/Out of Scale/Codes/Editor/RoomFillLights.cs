using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Soft ceiling fill for each room: one rectangle area light per room, on the ceiling facing down, about 70% of the
    // room's floor, warm like the lamps, at a low strength. Rooms come from the reflection probe boxes (one per room).
    // Area lights are bake-only in URP: nothing shows until the lighting is baked, and they cost nothing at runtime.
    //   Add     builds (or rebuilds) the "Room Fill Lights" group next to the reflection probes. Strength = light at the
    //           room's floor (+1 m) from the fill alone, same units as LampTuning; optional number in
    //           Temp/ClaudeCommands/roomfill.strength (default 3). One Undo step; does NOT save.
    //   Remove  deletes the group.
    public static class RoomFillLights
    {
        const string GroupName = "Room Fill Lights";
        const string ReportPath = "Temp/ClaudeCommands/RoomFillLights.report";
        const float Cover = 0.7f, MaxRoom = 40f, MaxIntensity = 6f;

        [MenuItem("Tools/Out of Scale/Lighting/Room Fill Lights/Add")]
        static void Add()
        {
            Scene scene = SceneManager.GetActiveScene();
            float strength = 3f;
            const string file = "Temp/ClaudeCommands/roomfill.strength";
            if (File.Exists(file)) float.TryParse(File.ReadAllText(file).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out strength);

            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
            var probes = all.Select(t => t.GetComponent<ReflectionProbe>()).Where(p => p != null && !SceneOrganizer.IsUnder(p.transform, "Sky World")).ToList();
            if (probes.Count == 0) { Write("no reflection probes (rooms) in the open scene"); return; }

            // warm colour: the median of the lamp colours
            var lampCols = all.Select(t => t.GetComponent<Light>()).Where(l => l && LampTuning.LampKind(l) != "(loose light)").Select(l => l.color).ToList();
            Color warm = lampCols.Count > 0 ? lampCols.OrderBy(c => c.r + c.g + c.b).ElementAt(lampCols.Count / 2) : new Color(1f, 0.8f, 0.6f);

            int probeGroups = all.Count(t => t.GetComponent<LightProbeGroup>() != null);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Room Fill Lights");
            foreach (var old in SceneOrganizer.FindAllAnywhere(scene, GroupName)) Undo.DestroyObjectImmediate(old);

            var sb = new StringBuilder();
            var root = new GameObject(GroupName);
            Undo.RegisterCreatedObjectUndo(root, "Room Fill Lights");
            SceneManager.MoveGameObjectToScene(root, scene);
            Undo.SetTransformParent(root.transform, probes[0].transform.parent, "Room Fill Lights");
            root.transform.SetSiblingIndex(probes[0].transform.GetSiblingIndex());
            root.transform.localPosition = Vector3.zero; root.transform.localRotation = Quaternion.identity; root.transform.localScale = Vector3.one;

            int made = 0;
            // rooms: the reflection probe boxes, plus a measured box for every lamp that sits in none of them
            var rooms = probes.OrderBy(p => p.name, System.StringComparer.Ordinal).Select(p => (name: p.name, box: p.bounds))
                              .Where(r => r.box.size.x <= MaxRoom && r.box.size.z <= MaxRoom).ToList();
            var lampRoots = all.Where(t => t != null).Select(t => t.GetComponent<Light>()).Where(l => l && LampTuning.LampKind(l) != "(loose light)")
                               .Select(l => LampSpotlights.Root(l.transform)).Distinct().ToList();
            int lampRooms = 0;
            foreach (var lamp in lampRoots)
            {
                Vector3 lp = lamp.position;
                if (rooms.Any(r => Contains(r.box, lp, 0.5f))) continue;
                if (!MeasureRoom(lp, lamp, out Bounds measured)) continue;
                if (rooms.Any(r => Overlap(measured, r.box) > 0.5f || Overlap(r.box, measured) > 0.5f)) continue;   // same room found from another lamp
                rooms.Add(($"Room at {lamp.name}", measured));
                lampRooms++;
            }
            sb.AppendLine($"rooms: {rooms.Count - lampRooms} from reflection probes, {lampRooms} measured around lamps that had no room");

            foreach (var (pname, pbox) in rooms)
            {
                var p = new { name = pname };
                Bounds box = pbox;
                Vector3 c = box.center;
                // floor and ceiling straight above/below the room centre, inside the box
                float floorY = Physics.Raycast(c, Vector3.down, out RaycastHit f, box.extents.y + 1f, ~0, QueryTriggerInteraction.Ignore) ? f.point.y : box.min.y;
                float ceilY = Physics.Raycast(c, Vector3.up, out RaycastHit u, box.extents.y + 1f, ~0, QueryTriggerInteraction.Ignore) ? u.point.y : box.max.y;
                float w = box.size.x * Cover, d = box.size.z * Cover;
                if (w < 0.5f || d < 0.5f || ceilY - floorY < 1.5f) { sb.AppendLine($"  skipped {p.name}: room too small ({box.size:F1})"); continue; }
                if (box.size.x > MaxRoom || box.size.z > MaxRoom) { sb.AppendLine($"  skipped {p.name}: covers the whole level ({box.size:F0}), not a room"); continue; }
                Vector3 pos = new Vector3(c.x, ceilY - 0.05f, c.z);

                float h = Mathf.Max(ceilY - 0.05f - (floorY + 1f), 0.5f);
                float ff = FormFactor(w, d, h);
                float intensity = Mathf.Min(strength / (Mathf.PI * Mathf.Max(ff, 0.02f)), MaxIntensity);   // tall narrow shafts: no bright small panels

                var go = new GameObject($"Fill · {p.name}");
                Undo.RegisterCreatedObjectUndo(go, "Room Fill Lights");
                go.transform.SetParent(root.transform, false);
                go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(Vector3.down, Vector3.forward));
                var l = go.AddComponent<Light>();
                l.type = LightType.Rectangle;
                l.lightmapBakeType = LightmapBakeType.Baked;
                l.areaSize = new Vector2(w, d);
                l.color = warm;
                l.intensity = intensity;
                l.bounceIntensity = 1f;
                l.shadows = LightShadows.Soft;
                l.range = Mathf.Max(ceilY - floorY + 2f, 6f);
                made++;
                sb.AppendLine($"  {go.name}: {w:0.0} x {d:0.0} m at {pos:F1}, {ceilY - floorY:0.0} m tall room, intensity {intensity:0.##}");
            }
            Undo.CollapseUndoOperations(group);
            Write($"added {made} ceiling fill lights (rectangle area, baked only, facing down, {Cover:P0} of each room, colour #{ColorUtility.ToHtmlStringRGB(warm)}, fill strength {strength:0.##}) under {Path(root.transform)}\n" +
                  $"light probe groups in the scene (for moving objects): {probeGroups}\n{sb}Nothing shows until you bake. Not saved.");
        }

        static float Overlap(Bounds a, Bounds b)
        {
            Vector3 min = Vector3.Max(a.min, b.min), max = Vector3.Min(a.max, b.max), d = max - min;
            if (d.x <= 0 || d.y <= 0 || d.z <= 0) return 0f;
            return d.x * d.y * d.z / Mathf.Max(a.size.x * a.size.y * a.size.z, 0.001f);
        }

        static bool Contains(Bounds b, Vector3 p, float pad) { b.Expand(pad * 2f); return b.Contains(p); }

        // the room around a lamp: floor under it, ceiling over it, nearest walls along +-x and +-z (open sides: 6 m)
        static bool MeasureRoom(Vector3 lamp, Transform ignore, out Bounds box)
        {
            box = default;
            float floorD = LampSpotlights.Ray(lamp, Vector3.down, ignore);
            if (floorD > 30f) return false;
            Vector3 s = lamp + Vector3.down * (floorD - 1.2f);
            float ceil = Mathf.Min(LampSpotlights.Ray(s, Vector3.up, ignore), 30f);
            float Side(Vector3 d) { float r = LampSpotlights.Ray(s, d, ignore); return r > 25f ? 6f : r; }
            float px = Side(Vector3.right), nx = Side(Vector3.left), pz = Side(Vector3.forward), nz = Side(Vector3.back);
            Vector3 min = new Vector3(s.x - nx, s.y - 1.2f, s.z - nz), max = new Vector3(s.x + px, s.y + ceil, s.z + pz);
            box = new Bounds((min + max) / 2f, max - min);
            return box.size.x > 1f && box.size.z > 1f;
        }

        [MenuItem("Tools/Out of Scale/Lighting/Room Fill Lights/Remove")]
        static void Remove()
        {
            Scene scene = SceneManager.GetActiveScene();
            var olds = SceneOrganizer.FindAllAnywhere(scene, GroupName).ToList();
            foreach (var o in olds) Undo.DestroyObjectImmediate(o);
            Write($"removed {olds.Count} '{GroupName}' group(s). Not saved.");
        }

        // fraction of a Lambertian rectangle's light reaching a point h below its centre (numerical, 12x12 cells)
        static float FormFactor(float w, float d, float h)
        {
            const int n = 12;
            float sum = 0f, dA = w / n * (d / n);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    float x = (i + 0.5f) / n * w - w / 2f, z = (j + 0.5f) / n * d - d / 2f;
                    float r2 = x * x + z * z + h * h;
                    sum += h * h / (r2 * r2) * dA;   // cos·cos / r², both cosines = h / r
                }
            return sum / Mathf.PI;
        }

        static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;

        static void Write(string text)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
