using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Finds holes in room walls: for every room (one per "Fill · Room" area light) it fires rays from 1.2 m inside the
    // room at each wall, on a 0.25 m grid. A ray that passes the wall line without hitting a visible object is "open".
    // Open spots are grouped; groups that start at the floor and are tall are doorways, the rest are listed as gaps.
    // Read-only. Report: Temp/ClaudeCommands/GapFinder.report (gap numbers are used by Shot).
    // Shot: Temp/ClaudeCommands/gapfinder.shot = "<gap number> <label>" -> Temp/Captures/gap_<n>_<label>.png
    public static class GapFinder
    {
        const string ReportPath = "Temp/ClaudeCommands/GapFinder.report";
        const string ListPath = "Temp/ClaudeCommands/GapFinder.list";
        const float Step = 0.25f, Inset = 1.2f;

        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Scan")]
        static void Scan()
        {
            var sb = new StringBuilder();
            var list = new StringBuilder();
            try
            {
                var scene = SceneManager.GetActiveScene();
                var fills = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(false)).Where(l => l.type == LightType.Rectangle).ToList();
                int n = 0, doors = 0, open = 0;
                var seen = new List<Vector3>();
                foreach (var f in fills)
                {
                    Vector3 p = f.transform.position;
                    if (!Hit(p + Vector3.down * 0.1f, Vector3.down, 15f, out var fh, h => h.normal.y > 0.9f)) continue;
                    float floorY = fh.point.y;
                    float ceilY = Hit(new Vector3(p.x, floorY + 1f, p.z), Vector3.up, 15f, out var ch, h => h.normal.y < -0.9f) ? ch.point.y : p.y;
                    Vector3 right = Flat(f.transform.right), fwd = Flat(f.transform.up), c = new Vector3(p.x, floorY, p.z);
                    float W = f.areaSize.x + 0.06f, D = f.areaSize.y + 0.06f;
                    // the four walls: (outward normal, along axis, half length, half depth)
                    var walls = new[] { (right, fwd, D / 2, W / 2, "+x"), (-right, fwd, D / 2, W / 2, "-x"), (fwd, right, W / 2, D / 2, "+z"), (-fwd, right, W / 2, D / 2, "-z") };
                    foreach (var (nrm, along, halfLen, halfDepth, side) in walls)
                    {
                        int nu = Mathf.FloorToInt((2 * halfLen - 0.6f) / Step) + 1, nv = Mathf.FloorToInt((ceilY - floorY - 0.35f) / Step) + 1;
                        if (nu < 2 || nv < 2) continue;
                        var isOpen = new bool[nu, nv];
                        for (int i = 0; i < nu; i++)
                            for (int j = 0; j < nv; j++)
                            {
                                float u = -halfLen + 0.3f + i * Step, y = floorY + 0.15f + j * Step;
                                Vector3 o = c + along * u + nrm * (halfDepth - Inset) + Vector3.up * (y - floorY);
                                isOpen[i, j] = !Hit(o, nrm, Inset + 0.5f, out _, h => true);
                            }
                        // group open cells
                        var done = new bool[nu, nv];
                        for (int i = 0; i < nu; i++)
                            for (int j = 0; j < nv; j++)
                            {
                                if (!isOpen[i, j] || done[i, j]) continue;
                                var q = new Queue<(int, int)>(); q.Enqueue((i, j)); done[i, j] = true;
                                int imin = i, imax = i, jmin = j, jmax = j, cnt = 0;
                                while (q.Count > 0)
                                {
                                    var (a, b) = q.Dequeue(); cnt++;
                                    imin = Mathf.Min(imin, a); imax = Mathf.Max(imax, a); jmin = Mathf.Min(jmin, b); jmax = Mathf.Max(jmax, b);
                                    foreach (var (da, db) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                                    {
                                        int x = a + da, z = b + db;
                                        if (x < 0 || z < 0 || x >= nu || z >= nv || done[x, z] || !isOpen[x, z]) continue;
                                        done[x, z] = true; q.Enqueue((x, z));
                                    }
                                }
                                float w = (imax - imin + 1) * Step, h = (jmax - jmin + 1) * Step;
                                Vector3 centre = c + along * (-halfLen + 0.3f + (imin + imax) / 2f * Step) + nrm * halfDepth + Vector3.up * (0.15f + (jmin + jmax) / 2f * Step);
                                bool atFloor = jmin == 0, atCeil = jmax == nv - 1;
                                if (atFloor && h >= 1.8f && w <= 4.5f) { doors++; continue; }
                                if (w > 4f && h > 3f) { open++; continue; }           // an open side of the room, not a gap
                                if (seen.Any(s => (s - centre).magnitude < 0.6f)) continue; // same hole seen from the next room
                                seen.Add(centre);
                                n++;
                                var near = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                                    .Where(r => r.enabled && (r.bounds.ClosestPoint(centre) - centre).magnitude < 0.5f)
                                    .OrderBy(r => (r.bounds.ClosestPoint(centre) - centre).magnitude).Take(6)
                                    .Select(r => $"{Path(r.transform)} [{(r.sharedMaterial ? r.sharedMaterial.name : "-")}]");
                                sb.AppendLine($"gap {n}: {f.name} wall {side} | centre {V(centre)} | {w:0.##} x {h:0.##} m, {cnt} open cells{(atFloor ? ", at floor" : "")}{(atCeil ? ", at ceiling" : "")}");
                                sb.AppendLine("    near: " + string.Join("; ", near));
                                list.AppendLine($"{n} {V(centre)} {V(-nrm)} {w:0.##} {h:0.##}");
                            }
                    }
                }
                sb.Insert(0, $"rooms scanned {fills.Count}; doorways skipped {doors}; open room sides skipped {open}; gaps {n}\n\n");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, sb.ToString());
            File.WriteAllText(ListPath, list.ToString());
        }

        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Shot")]
        static void Shot()
        {
            string msg;
            try
            {
                var arg = File.ReadAllText("Temp/ClaudeCommands/gapfinder.shot").Trim().Split(' ');
                var line = File.ReadAllLines(ListPath).First(l => l.Split(' ')[0] == arg[0]).Split(' ');
                Vector3 centre = P(line[1]), look = P(line[2]);   // look = into the wall from the room
                float w = float.Parse(line[3], CultureInfo.InvariantCulture), h = float.Parse(line[4], CultureInfo.InvariantCulture);
                float dist = Mathf.Clamp(Mathf.Max(w, h) * 2.2f, 1.6f, 4.5f);
                Vector3 pos = centre - look * dist + Vector3.up * 0.2f;
                var go = new GameObject("gapcam") { hideFlags = HideFlags.HideAndDontSave };
                var cam = go.AddComponent<Camera>(); cam.fieldOfView = 55f; cam.nearClipPlane = 0.05f;
                go.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
                cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(centre - pos));
                var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
                cam.targetTexture = rt; cam.Render();
                var resolved = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(rt, resolved);
                var prev = RenderTexture.active; RenderTexture.active = resolved;
                var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
                RenderTexture.active = prev; cam.targetTexture = null;
                Directory.CreateDirectory("Temp/Captures");
                string file = $"Temp/Captures/gap_{arg[0]}_{(arg.Length > 1 ? arg[1] : "shot")}.png";
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(rt); Object.DestroyImmediate(resolved); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
                msg = $"wrote {file} from {V(pos)}";
            }
            catch (System.Exception e) { msg = "FAILED: " + e; }
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.shot.report", msg);
        }

        // Fills a hole with a copy of a nearby wall block, stretched over it (one Undo step, scene not saved).
        // Temp/ClaudeCommands/gapfill.txt: "<source object name>|<min x,y,z>|<max x,y,z>" (world box to cover)
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Fill")]
        static void Fill()
        {
            string msg;
            try
            {
                var a = File.ReadAllText("Temp/ClaudeCommands/gapfill.txt").Trim().Split('|');
                Vector3 min = P(a[1]), max = P(a[2]);
                var src = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)).Single(r => r.name == a[0]);
                var mesh = src.GetComponent<MeshFilter>().sharedMesh;
                var copy = Object.Instantiate(src.gameObject, src.transform.parent);
                copy.name = "Wall Gap Fill";
                Undo.RegisterCreatedObjectUndo(copy, "Gap Fill");
                // scale so the mesh's own bounds stretch over the box (mesh axes follow the object's rotation)
                Vector3 size = max - min, local = Quaternion.Inverse(copy.transform.rotation) * size;
                local = new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z));
                Vector3 ms = mesh.bounds.size;
                var parentScale = copy.transform.parent ? copy.transform.parent.lossyScale : Vector3.one;
                copy.transform.localScale = new Vector3(local.x / ms.x / parentScale.x, local.y / ms.y / parentScale.y, local.z / ms.z / parentScale.z);
                // put the mesh's bounds centre on the box centre
                Vector3 off = copy.transform.TransformVector(mesh.bounds.center);
                copy.transform.position = (min + max) / 2 - off;
                var r = copy.GetComponent<MeshRenderer>();
                msg = $"created {Path(copy.transform)} bounds {V(r.bounds.min)} .. {V(r.bounds.max)} | lightmap {r.lightmapIndex} (copied from {src.name}; rebake to light it properly)";
                EditorUtility.SetDirty(copy);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(copy.scene);
            }
            catch (System.Exception e) { msg = "FAILED: " + e; }
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.fill.report", msg);
        }

        // Hides (SetActive false, one Undo step) the objects named in Temp/ClaudeCommands/gaphide.txt, one per line.
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Hide Listed")]
        static void Hide()
        {
            var sb = new StringBuilder();
            var all = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
            foreach (var n in File.ReadAllLines("Temp/ClaudeCommands/gaphide.txt").Select(l => l.Trim()).Where(l => l.Length > 0))
            {
                var hits = all.Where(t => t.name == n).ToList();
                if (hits.Count != 1) { sb.AppendLine($"{n}: {hits.Count} matches, skipped"); continue; }
                Undo.RecordObject(hits[0].gameObject, "Gap Hide");
                hits[0].gameObject.SetActive(false);
                sb.AppendLine($"{Path(hits[0])}: hidden");
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.hide.report", sb.ToString());
        }

        // Undoes Fill + Hide Listed: deletes "Wall Gap Fill" objects and shows the objects in gaphide.txt again.
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Revert Fill")]
        static void RevertFill()
        {
            var sb = new StringBuilder();
            var all = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
            foreach (var t in all.Where(t => t && t.name == "Wall Gap Fill").ToList()) { sb.AppendLine($"deleted {Path(t)}"); Undo.DestroyObjectImmediate(t.gameObject); }
            if (File.Exists("Temp/ClaudeCommands/gaphide.txt"))
                foreach (var n in File.ReadAllLines("Temp/ClaudeCommands/gaphide.txt").Select(l => l.Trim()).Where(l => l.Length > 0))
                    foreach (var t in all.Where(t => t && t.name == n && !t.gameObject.activeSelf))
                    { Undo.RecordObject(t.gameObject, "Gap Revert"); t.gameObject.SetActive(true); sb.AppendLine($"shown {Path(t)}"); }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.revert.report", sb.ToString());
        }

        // Finds clusters of small blocks (every side under 0.4 m) set into walls - the corner pieces of shaped openings -
        // and describes each: block count and turn, the opening they frame, and what a ray through the middle hits behind.
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Shaped Openings Report")]
        static void Shapes()
        {
            var sb = new StringBuilder();
            try
            {
                var small = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                    .Where(r => r.enabled && r.gameObject.activeInHierarchy && r.sharedMaterial && Mathf.Max(r.bounds.size.x, Mathf.Max(r.bounds.size.y, r.bounds.size.z)) < 0.4f
                             && r.bounds.size.magnitude > 0.15f && r.name.StartsWith("Cube")).ToList();
                var used = new HashSet<MeshRenderer>();
                int n = 0;
                foreach (var s in small)
                {
                    if (used.Contains(s)) continue;
                    var group = small.Where(o => !used.Contains(o) && (o.bounds.center - s.bounds.center).magnitude < 1.0f).ToList();
                    if (group.Count < 3) continue;
                    foreach (var g in group) used.Add(g);
                    var b = group[0].bounds; foreach (var g in group) b.Encapsulate(g.bounds);
                    Vector3 c = b.center;
                    // wall normal: the thin axis of the group box
                    Vector3 nrm = b.size.x < b.size.z ? Vector3.right : Vector3.forward;
                    string Behind(Vector3 dir)
                    {
                        var hits = Physics.RaycastAll(c, dir, 30f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).ToList();
                        var h0 = hits.FirstOrDefault(h => { var r = h.collider.GetComponent<Renderer>() ?? h.collider.GetComponentInParent<Renderer>(); return r; });
                        return h0.collider ? $"{h0.collider.name} at {h0.distance:0.##} m" : "nothing within 30 m";
                    }
                    var rots = group.Select(g => Mathf.Round(Mathf.Repeat(g.transform.eulerAngles.z, 90f))).Distinct();
                    n++;
                    sb.AppendLine($"opening {n}: centre {V(c)} | blocks {group.Count} ({string.Join(",", group.Select(g => g.name))}) | block turn {string.Join("/", rots)} deg | frame box {V(b.size)}"
                        + $" | mats {string.Join(",", group.Select(g => g.sharedMaterial.name).Distinct())}");
                    sb.AppendLine($"    through +{(nrm == Vector3.right ? "x" : "z")}: {Behind(nrm)} | through -{(nrm == Vector3.right ? "x" : "z")}: {Behind(-nrm)}");
                    var near = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                        .Where(r => r.enabled && r.gameObject.activeInHierarchy && !group.Contains(r) && (r.bounds.ClosestPoint(c) - c).magnitude < 0.6f)
                        .Select(r => $"{r.name} [{(r.sharedMaterial ? r.sharedMaterial.name : "-")}] {V(r.bounds.min)}..{V(r.bounds.max)}");
                    sb.AppendLine("    around: " + string.Join("; ", near));
                    foreach (var g in group) sb.AppendLine($"      {g.name}: pos {V(g.transform.position)} rot {V(g.transform.eulerAngles)} bounds {V(g.bounds.min)}..{V(g.bounds.max)} mesh verts {g.GetComponent<MeshFilter>()?.sharedMesh?.vertexCount}");
                }
                sb.Insert(0, $"shaped openings: {n}\n\n");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.shapes.report", sb.ToString());
        }

        // Shows the objects in gaphide.txt again, then turns shadow casting off on every small block (all sides under
        // 0.4 m, name starting "Cube") that sits in a cluster of 3+ within 1 m - the corner pieces of shaped wall openings.
        // One Undo step, scene not saved. Baked shadows change at the next bake.
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Opening Blocks No Shadows")]
        static void NoShadows()
        {
            var sb = new StringBuilder();
            try
            {
                var all = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
                Undo.IncrementCurrentGroup(); int grp = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Opening Blocks No Shadows");
                if (File.Exists("Temp/ClaudeCommands/gaphide.txt"))
                    foreach (var n in File.ReadAllLines("Temp/ClaudeCommands/gaphide.txt").Select(l => l.Trim()).Where(l => l.Length > 0))
                        foreach (var t in all.Where(t => t.name == n && !t.gameObject.activeSelf))
                        { Undo.RecordObject(t.gameObject, "show"); t.gameObject.SetActive(true); sb.AppendLine($"shown again: {Path(t)}"); }

                var small = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                    .Where(r => r.enabled && r.gameObject.activeInHierarchy && r.name.StartsWith("Cube")
                             && Mathf.Max(r.bounds.size.x, Mathf.Max(r.bounds.size.y, r.bounds.size.z)) < 0.4f && r.bounds.size.magnitude > 0.15f).ToList();
                var used = new HashSet<MeshRenderer>();
                int openings = 0, changed = 0;
                foreach (var s in small)
                {
                    if (used.Contains(s)) continue;
                    var group = small.Where(o => !used.Contains(o) && (o.bounds.center - s.bounds.center).magnitude < 1.0f).ToList();
                    if (group.Count < 3) continue;
                    foreach (var g in group) used.Add(g);
                    var b = group[0].bounds; foreach (var g in group) b.Encapsulate(g.bounds);
                    openings++;
                    sb.AppendLine($"opening {openings} at {V(b.center)}: {string.Join(", ", group.Select(g => $"{g.name} [{g.sharedMaterial?.name}] was {g.shadowCastingMode}"))}");
                    foreach (var g in group)
                    {
                        if (g.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off) continue;
                        Undo.RecordObject(g, "no shadows");
                        g.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(g);
                        changed++;
                    }
                }
                Undo.CollapseUndoOperations(grp);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                sb.Insert(0, $"openings {openings}, blocks set to cast no shadows: {changed} (scene not saved; shows after a bake)\n\n");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.noshadow.report", sb.ToString());
        }

        // Moves/scales pieces so their world bounds land exactly on given edges (one Undo step, scene not saved).
        // Temp/ClaudeCommands/gapsnap.txt, one rule per line:  <name>|<near x,y,z>|<axis x|y|z>|fit|<min>|<max>
        //                                                  or  <name>|<near x,y,z>|<axis>|centre|<value>
        // fit scales along the local axis that lines up with the world axis, then moves the bounds onto min..max;
        // centre only moves the bounds centre (for turned blocks). The object with that name nearest to "near" is used.
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Snap Pieces")]
        static void Snap()
        {
            var sb = new StringBuilder();
            try
            {
                var rends = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)).ToList();
                Undo.IncrementCurrentGroup(); int grp = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Snap Pieces");
                foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/gapsnap.txt").Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")))
                {
                    var a = line.Split('|');
                    Vector3 near = P(a[1]);
                    var r = rends.Where(x => x.name == a[0]).OrderBy(x => (x.bounds.ClosestPoint(near) - near).magnitude).FirstOrDefault();
                    if (!r || (r.bounds.ClosestPoint(near) - near).magnitude > 3f) { sb.AppendLine($"{a[0]}: not found near {a[1]}"); continue; }
                    var t = r.transform;
                    int ax = a[2] == "x" ? 0 : a[2] == "y" ? 1 : 2;
                    Vector3 wa = Vector3.zero; wa[ax] = 1;
                    string before = $"{r.bounds.min[ax]:0.###}..{r.bounds.max[ax]:0.###}";
                    Undo.RecordObject(t, "snap");
                    if (a[3] == "between")
                    {
                        // between <lower name>|<lower near>|<upper name>|<upper near>: fit from the lower piece's max to the upper piece's min, exactly
                        MeshRenderer Find(string nm, string nr) { var q = P(nr); return rends.Where(x => x.name == nm).OrderBy(x => (x.bounds.ClosestPoint(q) - q).magnitude).First(); }
                        var lower = Find(a[4], a[5]); var upper = Find(a[6], a[7]);
                        a = new[] { a[0], a[1], a[2], "fit", lower.bounds.max[ax].ToString("R", CultureInfo.InvariantCulture), upper.bounds.min[ax].ToString("R", CultureInfo.InvariantCulture) };
                    }
                    if (a[3] == "after" || a[3] == "before")
                    {
                        // after <other>|<near>: move (no scaling) so this piece starts exactly where the other ends; before: ends where it starts
                        var q = P(a[5]); var o = rends.Where(x => x.name == a[4]).OrderBy(x => (x.bounds.ClosestPoint(q) - q).magnitude).First();
                        float d = a[3] == "after" ? o.bounds.max[ax] - r.bounds.min[ax] : o.bounds.min[ax] - r.bounds.max[ax];
                        Vector3 p0 = t.position; p0[ax] += d; t.position = p0;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                        sb.AppendLine($"{Path(t)} {a[2]}: {before} -> {r.bounds.min[ax]:0.####}..{r.bounds.max[ax]:0.####} ({a[3]} {o.name})");
                        continue;
                    }
                    if (a[3] == "match")
                    {
                        // match <other name>|<other near>: take the other piece's exact min..max on this axis (same face planes)
                        var q = P(a[5]); var o = rends.Where(x => x.name == a[4]).OrderBy(x => (x.bounds.ClosestPoint(q) - q).magnitude).First();
                        a = new[] { a[0], a[1], a[2], "fit", o.bounds.min[ax].ToString("R", CultureInfo.InvariantCulture), o.bounds.max[ax].ToString("R", CultureInfo.InvariantCulture) };
                    }
                    if (a[3] == "fit")
                    {
                        float min = F(a[4]), max = F(a[5]);
                        int li = -1;
                        for (int i = 0; i < 3; i++) { Vector3 e = Vector3.zero; e[i] = 1; if (Mathf.Abs(Vector3.Dot(t.rotation * e, wa)) > 0.99f) li = i; }
                        if (li < 0) { sb.AppendLine($"{Path(t)}: no local axis along {a[2]}, skipped"); continue; }
                        var s = t.localScale; s[li] *= (max - min) / r.bounds.size[ax]; t.localScale = s;
                        Vector3 p = t.position; p[ax] += min - r.bounds.min[ax]; t.position = p;
                    }
                    else
                    {
                        float v = F(a[4]);
                        Vector3 p = t.position; p[ax] += v - r.bounds.center[ax]; t.position = p;
                    }
                    PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                    sb.AppendLine($"{Path(t)} {a[2]}: {before} -> {r.bounds.min[ax]:0.###}..{r.bounds.max[ax]:0.###}");
                }
                Undo.CollapseUndoOperations(grp);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.snap.report", sb.ToString());
        }

        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        // Seams between building pieces (static, square-on, every side over 0.15 m):
        //   gap    - two pieces side by side on the same face with 1 mm - 6 cm of air between them (light leaks / dark slit)
        //   step   - two pieces side by side whose faces are 2 mm - 3 cm out of line (visible ledge)
        //   overlap- two pieces on the same face overlapping each other (flicker, dark lightmap seam)
        // Output: Temp/ClaudeCommands/GapFinder.seams.report (+ .csv)
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Seam Report")]
        static void Seams()
        {
            var sb = new StringBuilder(); var csv = new StringBuilder("kind,size_cm,a,b,x,y,z,room\n");
            try
            {
                bool Square(Transform t)
                {
                    var e = t.rotation.eulerAngles;
                    bool ok(float v) { float m = Mathf.Repeat(v, 90f); return m < 0.5f || m > 89.5f; }
                    return ok(e.x) && ok(e.y) && ok(e.z);
                }
                var parts = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                    .Where(r => r.enabled && r.gameObject.activeInHierarchy && GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)
                             && Square(r.transform) && Mathf.Min(r.bounds.size.x, Mathf.Min(r.bounds.size.y, r.bounds.size.z)) > 0.02f
                             && Mathf.Max(r.bounds.size.x, Mathf.Max(r.bounds.size.y, r.bounds.size.z)) > 0.3f && r.bounds.size.magnitude < 80f
                             && r.sharedMaterial && !r.sharedMaterial.name.ToLower().Contains("glass"))
                    .ToList();
                var fills = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(false)).Where(l => l.type == LightType.Rectangle).ToList();
                string RoomOf(Vector3 p)
                {
                    var f = fills.OrderBy(l => { var d = l.transform.position - p; d.y *= 3; return d.magnitude; }).FirstOrDefault();
                    return f ? f.name.Replace("Fill · ", "") : "-";
                }
                // spatial hash on 2 m cells
                var grid = new Dictionary<Vector3Int, List<int>>();
                Vector3Int Cell(Vector3 v) => new Vector3Int(Mathf.FloorToInt(v.x / 2f), Mathf.FloorToInt(v.y / 2f), Mathf.FloorToInt(v.z / 2f));
                for (int i = 0; i < parts.Count; i++)
                {
                    var b = parts[i].bounds; var lo = Cell(b.min - Vector3.one * 0.06f); var hi = Cell(b.max + Vector3.one * 0.06f);
                    for (int x = lo.x; x <= hi.x; x++) for (int y = lo.y; y <= hi.y; y++) for (int z = lo.z; z <= hi.z; z++)
                            { var k = new Vector3Int(x, y, z); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>(); l.Add(i); }
                }
                var pairs = new HashSet<long>();
                var found = new List<(string kind, float cm, MeshRenderer a, MeshRenderer b, Vector3 at)>();
                foreach (var cell in grid.Values)
                    for (int ii = 0; ii < cell.Count; ii++) for (int jj = ii + 1; jj < cell.Count; jj++)
                        {
                            int i = Mathf.Min(cell[ii], cell[jj]), j = Mathf.Max(cell[ii], cell[jj]);
                            if (!pairs.Add(((long)i << 32) | (uint)j)) continue;
                            Bounds A = parts[i].bounds, B = parts[j].bounds;
                            // per axis: separation (>0 air, <0 overlap length)
                            float[] sep = new float[3]; for (int a = 0; a < 3; a++) sep[a] = Mathf.Max(B.min[a] - A.max[a], A.min[a] - B.max[a]);
                            // thin axis of each piece (a wall's thickness / a floor's height)
                            int ta = Thin(A), tb = Thin(B);
                            if (ta != tb) continue;
                            int n = ta;
                            float aThin = A.size[n], bThin = B.size[n];
                            if (aThin > 0.6f || bThin > 0.6f) continue;     // only slabs (walls, floors, ceilings)
                            // they must sit on the same layer: thickness ranges overlap most of the thinner one
                            float layer = Mathf.Min(A.max[n], B.max[n]) - Mathf.Max(A.min[n], B.min[n]);
                            if (layer < 0.5f * Mathf.Min(aThin, bThin)) continue;
                            int u = (n + 1) % 3, v = (n + 2) % 3;
                            float faceLo = Mathf.Abs(A.min[n] - B.min[n]), faceHi = Mathf.Abs(A.max[n] - B.max[n]);
                            Vector3 at = Vector3.Lerp(A.ClosestPoint(B.center), B.ClosestPoint(A.center), 0.5f);
                            for (int k = 0; k < 2; k++)
                            {
                                int along = k == 0 ? u : v, other = k == 0 ? v : u;
                                // side by side along "along", sharing an edge of at least 10 cm along "other"
                                if (-sep[other] < 0.1f) continue;
                                if (sep[along] > 0.001f && sep[along] < 0.06f) found.Add(("gap", sep[along] * 100f, parts[i], parts[j], at));
                                else if (sep[along] <= 0.001f && sep[along] > -0.005f && (Mathf.Max(faceLo, faceHi) > 0.002f && Mathf.Max(faceLo, faceHi) < 0.03f))
                                    found.Add(("step", Mathf.Max(faceLo, faceHi) * 100f, parts[i], parts[j], at));
                                else if (sep[along] < -0.005f && faceLo < 0.003f || sep[along] < -0.005f && faceHi < 0.003f)
                                {
                                    // overlapping on the same face; skip one piece wholly inside the other's area (a deliberate patch)
                                    bool inside = (A.min[u] >= B.min[u] && A.max[u] <= B.max[u] && A.min[v] >= B.min[v] && A.max[v] <= B.max[v])
                                               || (B.min[u] >= A.min[u] && B.max[u] <= A.max[u] && B.min[v] >= A.min[v] && B.max[v] <= A.max[v]);
                                    if (!inside && -sep[along] < 1f) found.Add(("overlap", -sep[along] * 100f, parts[i], parts[j], at));
                                }
                            }
                        }
                var dedup = found.GroupBy(f => (f.kind, f.a, f.b)).Select(g => g.First()).OrderBy(f => f.kind).ThenBy(f => RoomOf(f.at)).ToList();
                sb.AppendLine($"pieces checked {parts.Count}; gaps {dedup.Count(f => f.kind == "gap")}, steps {dedup.Count(f => f.kind == "step")}, overlaps {dedup.Count(f => f.kind == "overlap")}\n");
                foreach (var f in dedup)
                {
                    string room = RoomOf(f.at);
                    sb.AppendLine($"{f.kind,-7} {f.cm,5:0.0} cm | {Path(f.a.transform)} [{f.a.sharedMaterial.name}]  <->  {Path(f.b.transform)} [{f.b.sharedMaterial.name}] | at {V(f.at)} | near {room}");
                    csv.AppendLine($"{f.kind},{f.cm.ToString("0.0", CultureInfo.InvariantCulture)},\"{Path(f.a.transform)}\",\"{Path(f.b.transform)}\",{f.at.x.ToString("0.##", CultureInfo.InvariantCulture)},{f.at.y.ToString("0.##", CultureInfo.InvariantCulture)},{f.at.z.ToString("0.##", CultureInfo.InvariantCulture)},\"{room}\"");
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.seams.report", sb.ToString());
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.seams.csv", csv.ToString());
        }

        // Renders a close-up of every "gap" (and "step" if seamshots.txt says steps) row in GapFinder.seams.csv, skipping
        // props (pipes, furniture, lamps, lift, fans), from the open side of the wall, 1.3 m away, looking at the seam.
        // Output: Temp/Captures/seams/<kind>_<n>.png and index.txt ("n|kind|cm|a|b|room")
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Seam Shots")]
        static void SeamShots()
        {
            var log = new StringBuilder();
            try
            {
                string kinds = File.Exists("Temp/ClaudeCommands/seamshots.txt") ? File.ReadAllText("Temp/ClaudeCommands/seamshots.txt") : "gap";
                var rends = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).ToList();
                var byPath = new Dictionary<string, MeshRenderer>();
                foreach (var r in rends) byPath[Path(r.transform)] = r;
                string[] skip = { "Pipe", "Cabinet", "Bookshelf", "Lamps/", "Lift", "Fan" };
                Directory.CreateDirectory("Temp/Captures/seams");
                var index = new StringBuilder();
                var go = new GameObject("seamcam") { hideFlags = HideFlags.HideAndDontSave };
                var cam = go.AddComponent<Camera>(); cam.fieldOfView = 50f; cam.nearClipPlane = 0.03f;
                go.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
                var rt = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
                var resolved = new RenderTexture(640, 360, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var tex = new Texture2D(640, 360, TextureFormat.RGB24, false);
                int n = 0;
                foreach (var line in File.ReadAllLines("Temp/ClaudeCommands/GapFinder.seams.csv").Skip(1))
                {
                    var f = SplitCsv(line);
                    if (!kinds.Contains(f[0]) || skip.Any(s => f[2].Contains(s) || f[3].Contains(s))) continue;
                    if (!byPath.TryGetValue(f[2], out var A) || !byPath.TryGetValue(f[3], out var B)) { log.AppendLine("not found: " + line); continue; }
                    Vector3 at = new Vector3(F(f[4]), F(f[5]), F(f[6]));
                    int t = Thin(A.bounds);
                    Vector3 nrm = Vector3.zero; nrm[t] = 1;
                    // the open side: the one where a ray from the seam travels further
                    float Free(Vector3 d) { var o = at + d * (A.bounds.size[t] / 2 + 0.05f); return Physics.Raycast(o, d, out var h, 3f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 3f; }
                    // render from both sides, keep the brighter picture (the back of a wall is unlit)
                    byte[] best = null; float bestLum = -1;
                    foreach (var side in new[] { nrm, -nrm })
                    {
                        float dist = Mathf.Min(1.3f, Free(side) - 0.1f);
                        if (dist < 0.25f) continue;
                        Vector3 tilt = t == 1 ? Vector3.Cross(side, Vector3.right) * 0.3f : Vector3.up * 0.25f;
                        Vector3 pos = at + side * (A.bounds.size[t] / 2 + dist) + tilt;
                        cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(at - pos, t == 1 ? Vector3.forward : Vector3.up));
                        cam.targetTexture = rt; cam.Render(); Graphics.Blit(rt, resolved);
                        var prev = RenderTexture.active; RenderTexture.active = resolved;
                        tex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0); tex.Apply(); RenderTexture.active = prev;
                        float lum = 0; var px = tex.GetPixels32();
                        for (int k = 0; k < px.Length; k += 37) lum += px[k].r + px[k].g + px[k].b;
                        if (lum > bestLum) { bestLum = lum; best = tex.EncodeToPNG(); }
                    }
                    if (best == null) { log.AppendLine("no room for camera: " + line); continue; }
                    n++;
                    File.WriteAllBytes($"Temp/Captures/seams/{f[0]}_{n}.png", best);
                    index.AppendLine($"{n}|{f[0]}|{f[1]}|{f[2]}|{f[3]}|{f[7]}");
                }
                cam.targetTexture = null;
                Object.DestroyImmediate(rt); Object.DestroyImmediate(resolved); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
                File.WriteAllText("Temp/Captures/seams/index.txt", index.ToString());
                log.Insert(0, $"rendered {n}\n");
            }
            catch (System.Exception e) { log.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.seamshots.report", log.ToString());
        }

        static string[] SplitCsv(string line)
        {
            var o = new List<string>(); var cur = new StringBuilder(); bool q = false;
            foreach (char ch in line) { if (ch == '"') q = !q; else if (ch == ',' && !q) { o.Add(cur.ToString()); cur.Clear(); } else cur.Append(ch); }
            o.Add(cur.ToString()); return o.ToArray();
        }

        static int Thin(Bounds b) => b.size.x <= b.size.y && b.size.x <= b.size.z ? 0 : b.size.y <= b.size.z ? 1 : 2;

        // lists the renderers within 1.5 m of a gap: Temp/ClaudeCommands/gapfinder.shot first word = gap number
        [MenuItem("Tools/Out of Scale/Level/Gap Finder/Inspect")]
        static void Inspect()
        {
            var sb = new StringBuilder();
            try
            {
                var arg = File.ReadAllText("Temp/ClaudeCommands/gapfinder.shot").Trim().Split(' ');
                var line = File.ReadAllLines(ListPath).First(l => l.Split(' ')[0] == arg[0]).Split(' ');
                Vector3 centre = P(line[1]);
                foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                             .Where(r => r.enabled && (r.bounds.ClosestPoint(centre) - centre).magnitude < 1.5f)
                             .OrderBy(r => (r.bounds.ClosestPoint(centre) - centre).magnitude))
                {
                    var t = r.transform; var mf = r.GetComponent<MeshFilter>();
                    sb.AppendLine($"{Path(t)} | mesh {(mf && mf.sharedMesh ? mf.sharedMesh.name : "-")} | mat {(r.sharedMaterial ? r.sharedMaterial.name : "-")} | pos {V(t.position)} rot {V(t.eulerAngles)} scale {V(t.lossyScale)} | bounds {V(r.bounds.min)} .. {V(r.bounds.max)}"
                        + $" | GI {GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI)} lm {r.lightmapIndex} | prefab {PrefabUtility.IsPartOfPrefabInstance(r)} | collider {(r.GetComponent<Collider>() ? r.GetComponent<Collider>().GetType().Name : "none")}");
                }
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText("Temp/ClaudeCommands/GapFinder.inspect.report", sb.ToString());
        }

        // first hit (triggers ignored) on a collider whose object has a visible renderer
        static bool Hit(Vector3 o, Vector3 d, float dist, out RaycastHit best, System.Func<RaycastHit, bool> ok)
        {
            best = default;
            foreach (var h in Physics.RaycastAll(o, d, dist, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                var r = h.collider.GetComponent<Renderer>();
                if (!r) r = h.collider.GetComponentInParent<Renderer>();
                if (r && r.enabled && ok(h)) { best = h; return true; }
            }
            return false;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.normalized; }
        static string V(Vector3 v) => $"{v.x.ToString("0.##", CultureInfo.InvariantCulture)},{v.y.ToString("0.##", CultureInfo.InvariantCulture)},{v.z.ToString("0.##", CultureInfo.InvariantCulture)}";
        static Vector3 P(string s) { var a = s.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray(); return new Vector3(a[0], a[1], a[2]); }
        static string Path(Transform t) => t.parent ? Path(t.parent) + "/" + t.name : t.name;
    }
}
