using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Gives the ceiling fill lights (rectangle area lights) of chosen room types the same brightness as one reference
    // room. "Brightness" is what FillFit sizes them by: the light reaching the middle of the room 1 m above the floor,
    // i.e. intensity x the panel's form factor at that height, so big and small rooms end up equally lit.
    //   Report   reference = the fill light over the Scene view's pivot; lists every fill with its room type (wall
    //            material straight out from the middle of the room), current and matched intensity. Changes nothing.
    //   Apply    sets the intensity of every fill in a green (WallShade1) or metal (MetalWall) room to the matched
    //            value. Brick and other rooms are left alone. One Undo step; NOT saved; needs a bake to show.
    public static class FillMatch
    {
        const string ReportPath = "Temp/ClaudeCommands/FillMatch.report";

        [MenuItem("Tools/Out of Scale/Lighting/Fill Match/Report")]
        static void ReportMenu() => Run(false);

        [MenuItem("Tools/Out of Scale/Lighting/Fill Match/Apply")]
        static void ApplyMenu() => Run(true);

        struct Fill { public Light l; public float floorY, hgt, ff; public string kind, walls; }

        static void Run(bool apply)
        {
            var sb = new StringBuilder(apply ? "APPLY (not saved)\n" : "REPORT (nothing changed)\n");
            Scene scene = SceneManager.GetActiveScene();
            var fills = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Rectangle && l.enabled && l.gameObject.activeInHierarchy).Select(Measure).ToList();

            var sv = SceneView.lastActiveSceneView;
            Vector3 pivot = sv ? sv.pivot : Vector3.zero;
            var refFill = fills.Where(f => Inside(f.l, pivot) && pivot.y > f.floorY - 0.5f && pivot.y < f.l.transform.position.y + 0.5f)
                               .OrderBy(f => Mathf.Abs(f.l.transform.position.y - pivot.y)).FirstOrDefault();
            if (refFill.l == null) refFill = fills.OrderBy(f => Vector3.Distance(f.l.transform.position, pivot)).First();
            float strength = refFill.l.intensity * refFill.ff;
            sb.AppendLine($"reference {refFill.l.name} ({refFill.kind}) at {refFill.l.transform.position:F1}, Scene view pivot {pivot:F1}: intensity {refFill.l.intensity:0.##}, brightness {strength:0.###}\n");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Fill Match");
            foreach (var f in fills.OrderBy(f => f.kind).ThenBy(f => f.l.transform.position.y))
            {
                bool target = f.kind == "green" || f.kind == "metal";
                float want = strength / Mathf.Max(f.ff, 0.02f);
                sb.AppendLine($"  [{f.kind}] {f.l.name} {f.l.areaSize.x:0.0}x{f.l.areaSize.y:0.0} h {f.hgt:0.0}: intensity {f.l.intensity:0.##} (brightness {f.l.intensity * f.ff:0.###})" +
                              (target ? $" -> {want:0.##}" : "  left alone") + $"   walls {f.walls}");
                if (apply && target && Mathf.Abs(f.l.intensity - want) > 0.005f)
                {
                    Undo.RecordObject(f.l, "Fill Match");
                    f.l.intensity = want;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(f.l);
                    EditorUtility.SetDirty(f.l);
                }
            }
            Undo.CollapseUndoOperations(group);
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static bool Inside(Light l, Vector3 p)
        {
            Vector3 q = p - l.transform.position;
            return Mathf.Abs(Vector3.Dot(q, l.transform.right)) < l.areaSize.x / 2f + 0.5f && Mathf.Abs(Vector3.Dot(q, l.transform.up)) < l.areaSize.y / 2f + 0.5f;
        }

        static Fill Measure(Light l)
        {
            Vector3 p = l.transform.position;
            float floorY = Physics.Raycast(p + Vector3.down * 0.1f, Vector3.down, out RaycastHit fh, 15f, ~0, QueryTriggerInteraction.Ignore) ? fh.point.y : p.y - 3f;
            float hgt = Mathf.Max(p.y - (floorY + 1f), 0.5f);
            var counts = new Dictionary<string, int>();
            Vector3 wp = new Vector3(p.x, floorY + 1.5f, p.z);
            for (int a = 0; a < 16; a++)
            {
                Vector3 d = Quaternion.Euler(0, a * 22.5f, 0) * Vector3.forward;
                if (!Physics.Raycast(wp, d, out RaycastHit h, 25f, ~0, QueryTriggerInteraction.Ignore)) continue;
                var r = h.collider.GetComponent<Renderer>() ?? h.collider.GetComponentInParent<Renderer>();
                string m = r && r.sharedMaterial ? r.sharedMaterial.name : "-";
                counts[m] = counts.TryGetValue(m, out int n) ? n + 1 : 1;
            }
            int green = counts.Where(k => k.Key.Contains("WallShade")).Sum(k => k.Value);
            int metal = counts.Where(k => k.Key.Contains("MetalWall")).Sum(k => k.Value);
            int brick = counts.Where(k => k.Key.Contains("Brick")).Sum(k => k.Value);
            int best = Mathf.Max(green, Mathf.Max(metal, brick));
            string kind = best == 0 ? "other" : best == green ? "green" : best == metal ? "metal" : "brick";
            return new Fill { l = l, floorY = floorY, hgt = hgt, ff = SumFF(l.areaSize.x, l.areaSize.y, hgt), kind = kind,
                              walls = string.Join(", ", counts.OrderByDescending(k => k.Value).Take(3).Select(k => $"{k.Value}x {k.Key}")) };
        }

        // same as FillFit: light reaching a point h below the middle of a w x d panel, per unit intensity
        static float SumFF(float w, float d, float h)
        {
            const int n = 16; float sum = 0f, dA = w / n * (d / n);
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
                {
                    float x = (i + 0.5f) / n * w - w / 2f, z = (j + 0.5f) / n * d - d / 2f, r2 = x * x + z * z + h * h;
                    sum += h * h / (r2 * r2) * dA;
                }
            return sum;
        }
    }
}
