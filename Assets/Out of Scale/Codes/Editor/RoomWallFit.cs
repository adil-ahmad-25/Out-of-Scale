using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Fits room boxes to the scene's architecture with raycasts. Read only: nothing in the scene is changed.
    // Architecture = AssetCategories-style rules (architecture materials, floor materials, Wall/Floor/Ceiling/Stairs/
    // DoorWay names, everything under "== ARCHITECTURE =="); props, puzzles, the player, lamps, glass, moving doors,
    // lifts and triggers never count. Rays use the architecture colliders; architecture renderers that have no collider
    // are tested as AABBs (only thin ones, < 1 m on their smallest axis, so a whole-shell mesh never swallows a room).
    internal static class RoomWallFit
    {
        static readonly string[] ArchMaterials = { "WallShade", "WallShade1", "WallWoodShade", "WallBrick", "BrickStone", "Brick", "Dupe Wall", "DarkRoom", "DarkPlatforms", "x MetalWall", "Roof", "RoofBrick", "Ceiling", "DarkCeiling" };
        static readonly string[] FloorMaterialPrefixes = { "floorwood", "concretefloor", "floor_mat", "floormarble", "floormable", "floor_concrete" };
        static readonly string[] ArchNameHints = { "stairs", "doorway", "doorwall", "mainwindow", "entrancebrick", "window frame", "windowframe", "window_frame" };
        static readonly string[] StructureHints = { "wall", "floor", "ceiling", "skirting", "stair", "roof", "beam", "pillar", "column", "perim" };
        static readonly string[] LampWords = { "lamp", "chandelier", "lantern", "lmap", "walllight" };
        static readonly string[] MovingScriptWords = { "Door", "Lift", "Moveable", "Resizable", "Resettable", "Magnet", "Switch", "Plate", "Socket" };
        const string ArchRoot = "== ARCHITECTURE ==";

        // ---------------------------------------------------------------- architecture set

        internal sealed class ArchSet : IDisposable
        {
            public readonly HashSet<Collider> colliders = new HashSet<Collider>();
            // colliderless architecture renderers get a MeshCollider copy in a private preview scene (exact geometry,
            // doorway holes kept); the Final scene is never touched. AABBs only for renderers without a mesh.
            public Scene preview;
            public PhysicsScene previewPhysics;
            public bool previewOk;
            public readonly List<Bounds> boxes = new List<Bounds>();
            public readonly List<string> boxNames = new List<string>();
            public int archRenderers, rendererWithCollider, meshCopies, meshCopyFailed, archColliders, rejectedColliders;
            public bool hasArchRoot;
            public Scene scene;
            readonly RaycastHit[] buf = new RaycastHit[64];
            readonly Collider[] obuf = new Collider[64];

            public string Stats() =>
                $"architecture: {archColliders} scene colliders used ({rejectedColliders} non-architecture/trigger colliders ignored); " +
                $"{archRenderers} architecture renderers, {rendererWithCollider} with a collider, {meshCopies} without one raycast as exact mesh copies in a private preview physics scene" +
                $"{(previewOk ? "" : " (PREVIEW PHYSICS SCENE NOT AVAILABLE)")}, {boxes.Count} as AABB (no mesh), {meshCopyFailed} failed; '{ArchRoot}' root {(hasArchRoot ? "present" : "absent")}. " +
                $"Method: {(archColliders > 0 ? "collider raycasts" : "NO SCENE COLLIDERS")}{(meshCopies > 0 ? " + mesh-copy raycasts" : "")}{(boxes.Count > 0 ? " + AABB" : "")}";

            // nearest architecture hit along dir within max
            public bool Hit(Vector3 o, Vector3 dir, float max, out float dist) => Nearest(o, dir, max, out dist, out _);

            bool Nearest(Vector3 o, Vector3 dir, float max, out float dist, out string what)
            {
                dist = max; what = null;
                bool hit = false;
                if (max <= 0f) return false;
                int n = Physics.RaycastNonAlloc(o, dir, buf, max, ~0, QueryTriggerInteraction.Ignore);
                RaycastHit[] hs = buf;
                if (n == buf.Length) { hs = Physics.RaycastAll(o, dir, max, ~0, QueryTriggerInteraction.Ignore); n = hs.Length; }
                for (int i = 0; i < n; i++)
                {
                    var h = hs[i];
                    if (h.distance < dist && colliders.Contains(h.collider)) { dist = h.distance; hit = true; what = h.collider.name + " (" + h.collider.GetType().Name + ")"; }
                }
                if (previewOk && previewPhysics.Raycast(o, dir, out RaycastHit ph, max, ~0, QueryTriggerInteraction.Ignore) && ph.distance < dist)
                { dist = ph.distance; hit = true; what = "mesh copy of " + ph.collider.name; }
                var ray = new Ray(o, dir);
                for (int i = 0; i < boxes.Count; i++)
                {
                    if (boxes[i].Contains(o)) continue;
                    if (boxes[i].IntersectRay(ray, out float d) && d < dist) { dist = d; hit = true; what = "AABB of " + boxNames[i]; }
                }
                return hit;
            }

            // name of the architecture object blocking a->b, or null
            public string Blocker(Vector3 a, Vector3 b)
            {
                Vector3 d = b - a; float len = d.magnitude;
                if (len < 1e-4f) return null;
                return Nearest(a, d / len, len, out _, out string what) ? what : null;
            }

            public bool Blocked(Vector3 a, Vector3 b)
            {
                Vector3 d = b - a;
                float len = d.magnitude;
                return len > 1e-4f && Hit(a, d / len, len, out _);
            }

            public bool Solid(Vector3 centre, Vector3 half)
            {
                int n = Physics.OverlapBoxNonAlloc(centre, half, obuf, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++) if (colliders.Contains(obuf[i])) return true;
                if (previewOk && previewPhysics.OverlapBox(centre, half, obuf, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore) > 0) return true;
                var q = new Bounds(centre, half * 2f);
                for (int i = 0; i < boxes.Count; i++) if (boxes[i].Intersects(q)) return true;
                return false;
            }

            public void Dispose()
            {
                if (preview.IsValid()) EditorSceneManager.ClosePreviewScene(preview);
                preview = default; previewOk = false;
            }
        }

        static Dictionary<Transform, bool> excludedCache = new Dictionary<Transform, bool>();
        static Dictionary<Transform, bool> underArchCache = new Dictionary<Transform, bool>();
        static int skyLayer = -1;

        // Caller must Dispose the result (closes the preview scene).
        public static ArchSet Collect(Scene scene)
        {
            excludedCache.Clear(); underArchCache.Clear();
            skyLayer = LayerMask.NameToLayer("SkyWorld");
            Physics.SyncTransforms();
            var set = new ArchSet { scene = scene };
            set.hasArchRoot = scene.GetRootGameObjects().Any(g => g.name == ArchRoot);
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var c in root.GetComponentsInChildren<Collider>(false))
                {
                    if (!c.enabled || c.isTrigger) { set.rejectedColliders++; continue; }
                    if (IsArchCollider(c)) { set.colliders.Add(c); set.archColliders++; }
                    else set.rejectedColliders++;
                }
            }
            set.preview = EditorSceneManager.NewPreviewScene();
            set.previewPhysics = set.preview.GetPhysicsScene();
            set.previewOk = set.previewPhysics.IsValid() && set.previewPhysics != Physics.defaultPhysicsScene;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled || !IsArchRenderer(r)) continue;
                    set.archRenderers++;
                    bool has = r.GetComponents<Collider>().Any(c => set.colliders.Contains(c)) ||
                               r.GetComponentsInChildren<Collider>(false).Any(c => set.colliders.Contains(c)) ||
                               (r.transform.parent != null && r.transform.parent.GetComponents<Collider>().Any(c => set.colliders.Contains(c)));
                    if (has) { set.rendererWithCollider++; continue; }
                    var mf = r.GetComponent<MeshFilter>();
                    Mesh mesh = mf != null ? mf.sharedMesh : null;
                    if (set.previewOk && mesh != null && mesh.vertexCount > 0)
                    {
                        try
                        {
                            var go = new GameObject(PathOf(r.transform));
                            SceneManager.MoveGameObjectToScene(go, set.preview);
                            go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                            go.transform.localScale = r.transform.lossyScale;
                            var mc = go.AddComponent<MeshCollider>();
                            mc.sharedMesh = mesh;
                            set.meshCopies++;
                            continue;
                        }
                        catch (Exception) { set.meshCopyFailed++; }
                    }
                    set.boxes.Add(r.bounds); set.boxNames.Add(PathOf(r.transform));
                }
            }
            Physics.SyncTransforms();
            return set;
        }

        static readonly string[] OpeningWords = { "door", "arch", "window", "frame", "gate", "portal", "opening" };
        static bool HasOpening(Transform t)
        {
            for (int k = 0; t != null && k < 3; t = t.parent, k++)
            {
                string ln = t.name.ToLowerInvariant();
                if (OpeningWords.Any(w => ln.Contains(w))) return true;
            }
            return false;
        }

        internal static string PathOf(Transform t)
        {
            var n = new List<string>();
            for (; t != null; t = t.parent) n.Add(t.name);
            n.Reverse();
            return string.Join("/", n);
        }

        static bool IsOurs(Type t) => string.IsNullOrEmpty(t.Namespace) || t.Namespace == "OutOfScale";

        // props, puzzles, player, lamps, moving doors, lifts, sky
        static bool Excluded(Transform t)
        {
            if (t == null) return false;
            if (excludedCache.TryGetValue(t, out bool v)) return v;
            v = false;
            string ln = t.name.ToLowerInvariant();
            if (t.gameObject.layer == skyLayer && skyLayer >= 0) v = true;
            else if (ln == "sky world" || ln.Contains("sky props") || ln == "== lighting ==" || ln == "== sky ==") v = true;
            else if (LampWords.Any(w => ln.Contains(w))) v = true;
            else if (ln.StartsWith("door") && !ln.Contains("wall") && !ln.Contains("frame") && !ln.Contains("way")) v = true;
            else if ((ln.Contains("lift") && !ln.Contains("shift")) || ln.Contains("blocker")) v = true;
            else
            {
                foreach (var c in t.GetComponents<Component>())
                {
                    if (c == null) continue;
                    if (c is Rigidbody || c is CharacterController) { v = true; break; }
                    var ty = c.GetType();
                    if (ty.Name == "FPSController") { v = true; break; }
                    if (c is MonoBehaviour && IsOurs(ty) && MovingScriptWords.Any(w => ty.Name.Contains(w))) { v = true; break; }
                }
            }
            if (!v) v = Excluded(t.parent);
            excludedCache[t] = v;
            return v;
        }

        static bool UnderArchRoot(Transform t)
        {
            if (t == null) return false;
            if (underArchCache.TryGetValue(t, out bool v)) return v;
            v = t.name == ArchRoot || UnderArchRoot(t.parent);
            underArchCache[t] = v;
            return v;
        }

        static bool NameHint(Transform t)
        {
            for (var x = t; x != null; x = x.parent)
            {
                string ln = x.name.ToLowerInvariant();
                foreach (string h in ArchNameHints) if (ln.Contains(h)) return true;
            }
            string own = t.name.ToLowerInvariant();
            foreach (string h in StructureHints) if (own.Contains(h)) return true;
            if (t.parent != null)
            {
                string pn = t.parent.name.ToLowerInvariant();
                foreach (string h in StructureHints) if (pn.Contains(h)) return true;
            }
            return false;
        }

        public static bool IsArchRenderer(Renderer r)
        {
            var mr = r as MeshRenderer;
            if (mr == null) return false;
            var mats = mr.sharedMaterials.Where(m => m != null).Select(m => m.name.Replace(" (Instance)", "")).ToList();
            if (mats.Any(n => { string l = n.ToLowerInvariant(); return l.Contains("glass") || l.Contains("water") || l.Contains("acid"); })) return false;
            if (Excluded(r.transform)) return false;
            if (UnderArchRoot(r.transform)) return true;
            foreach (string n in mats)
            {
                if (Array.IndexOf(ArchMaterials, n) >= 0) return true;
                string ln = n.ToLowerInvariant();
                if (FloorMaterialPrefixes.Any(f => ln.StartsWith(f))) return true;
            }
            if (NameHint(r.transform)) return true;
            Vector3 s = r.bounds.size;
            return s.y < 0.5f && Mathf.Min(s.x, s.z) > 0.5f && s.x * s.z > 1f;   // floor/ceiling slab
        }

        static bool IsArchCollider(Collider c)
        {
            if (Excluded(c.transform)) return false;
            var r = c.GetComponent<Renderer>();
            if (r != null) return IsArchRenderer(r) || UnderArchRoot(c.transform) || NameHint(c.transform);
            if (UnderArchRoot(c.transform) || NameHint(c.transform)) return true;
            var pr = c.transform.parent != null ? c.transform.parent.GetComponent<Renderer>() : null;
            return pr != null && IsArchRenderer(pr);
        }

        // ---------------------------------------------------------------- fitting

        internal struct DebugRay { public Vector3 a, b; public bool ok; }

        internal sealed class FitResult
        {
            public List<Bounds> volumes = new List<Bounds>();
            public string[] how = new string[6];   // -x +x -y +y -z +z
            public int[] hits = new int[6], rays = new int[6];
            public float[] face = new float[6];
            public bool split;
            public string note = "";
            public List<DebugRay> debug = new List<DebugRay>();
            public Bounds Combined()
            {
                Bounds b = volumes[0];
                for (int i = 1; i < volumes.Count; i++) b.Encapsulate(volumes[i]);
                return b;
            }
            public string FaceText()
            {
                string[] n = { "-x", "+x", "floor", "ceil", "-z", "+z" };
                return string.Join(", ", Enumerable.Range(0, 6).Select(i => $"{n[i]} {how[i]} {hits[i]}/{rays[i]}"));
            }
        }

        class Sample { public int i, j; public Vector3 o; public float v; public bool hit; public Vector3 end; }

        static readonly float[] Frac = { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f };
        const float Outlier = 0.75f;
        const int MinHits = 3;

        static float Median(List<float> v)
        {
            var s = v.OrderBy(x => x).ToList();
            int n = s.Count;
            return n == 0 ? float.NaN : (n % 2 == 1 ? s[n / 2] : 0.5f * (s[n / 2 - 1] + s[n / 2]));
        }

        // face index: axis*2 + (sign > 0 ? 1 : 0)
        static int FaceIndex(int axis, int sign) => axis * 2 + (sign > 0 ? 1 : 0);

        const float ClusterShare = 0.3f;   // a wall must be hit by at least this share of the rays of that direction

        // Robust inner face: the NEAREST cluster of hits (within Outlier m) that at least ClusterShare of the rays agree on,
        // face = that cluster's median. Doorway rays go further and lone pillars are too few, so neither moves the face.
        // Hits behind the seed centre (rays from sample points outside the room hitting the far side of a wall) are ignored.
        static float FaceOf(List<Sample> samples, float seedFace, float centre, int sign, out string how, out int hits, List<DebugRay> dbg)
        {
            var hv = samples.Where(s => s.hit && (sign > 0 ? s.v >= centre - 0.05f : s.v <= centre + 0.05f)).Select(s => s.v)
                            .OrderBy(v => sign * v).ToList();   // nearest first
            hits = hv.Count;
            int need = Math.Max(MinHits, Mathf.CeilToInt(ClusterShare * samples.Count));
            float f = seedFace; how = "seed";
            bool found = false;
            for (int i = 0; i < hv.Count && !found; i++)
            {
                var cl = hv.Where(v => sign * (v - hv[i]) >= 0f && sign * (v - hv[i]) <= Outlier).ToList();
                if (cl.Count >= need) { f = Median(cl); how = "wall"; hits = cl.Count; found = true; }
            }
            if (!found && hv.Count >= MinHits) { f = Median(hv); how = "spread"; }
            if (dbg != null)
                foreach (var s in samples) dbg.Add(new DebugRay { a = s.o, b = s.end, ok = s.hit && Mathf.Abs(s.v - f) <= Outlier });
            return f;
        }

        // Fits one seed. clamp limits every ray (and so every face). Never changes the scene.
        public static FitResult Fit(ArchSet arch, Bounds seed, Bounds clamp)
        {
            var R = new FitResult();
            Vector3 c = seed.center;
            float y0 = Mathf.Clamp(c.y, clamp.min.y + 0.1f, clamp.max.y - 0.1f);

            // vertical
            var downs = new List<Sample>(); var ups = new List<Sample>();
            for (int i = 0; i < 5; i++)
                for (int j = 0; j < 5; j++)
                {
                    var p = new Vector3(seed.min.x + Frac[i] * seed.size.x, y0, seed.min.z + Frac[j] * seed.size.z);
                    float md = p.y - clamp.min.y, mu = clamp.max.y - p.y;
                    bool hd = arch.Hit(p, Vector3.down, md, out float dd);
                    downs.Add(new Sample { i = i, j = j, o = p, hit = hd, v = p.y - dd, end = p + Vector3.down * dd });
                    bool hu = arch.Hit(p, Vector3.up, mu, out float du);
                    ups.Add(new Sample { i = i, j = j, o = p, hit = hu, v = p.y + du, end = p + Vector3.up * du });
                }
            float floor = FaceOf(downs, seed.min.y, y0, -1, out R.how[2], out R.hits[2], R.debug); R.rays[2] = downs.Count;
            float ceil = FaceOf(ups, seed.max.y, y0, 1, out R.how[3], out R.hits[3], R.debug); R.rays[3] = ups.Count;
            if (ceil - floor < 1.5f) { R.note += $"floor/ceiling fit {floor:F1}-{ceil:F1} too low, seed heights used; "; floor = seed.min.y; ceil = seed.max.y; R.how[2] = R.how[3] = "seed"; }

            var heights = new List<float> { floor + 1.2f };
            float mid = 0.5f * (floor + ceil);
            if (mid - heights[0] > 0.5f) heights.Add(mid);

            // horizontal
            var hs = new Dictionary<int, List<Sample>>();
            foreach (int axis in new[] { 0, 2 })
                foreach (int sign in new[] { -1, 1 })
                {
                    var list = new List<Sample>();
                    Vector3 dir = Vector3.zero; dir[axis] = sign;
                    foreach (float h in heights)
                        for (int i = 0; i < 5; i++)
                            for (int j = 0; j < 5; j++)
                            {
                                var p = new Vector3(seed.min.x + Frac[i] * seed.size.x, h, seed.min.z + Frac[j] * seed.size.z);
                                float max = sign > 0 ? clamp.max[axis] - p[axis] : p[axis] - clamp.min[axis];
                                if (max <= 0f) continue;
                                bool hit = arch.Hit(p, dir, max, out float d);
                                list.Add(new Sample { i = i, j = j, o = p, hit = hit, v = p[axis] + sign * d, end = p + dir * d });
                            }
                    hs[FaceIndex(axis, sign)] = list;
                }

            var faces = new float[6];
            faces[2] = floor; faces[3] = ceil;
            var dbgFirst = new List<DebugRay>();
            foreach (int axis in new[] { 0, 2 })
                foreach (int sign in new[] { -1, 1 })
                {
                    int fi = FaceIndex(axis, sign);
                    float seedFace = sign > 0 ? seed.max[axis] : seed.min[axis];
                    faces[fi] = FaceOf(hs[fi], seedFace, seed.center[axis], sign, out R.how[fi], out R.hits[fi], dbgFirst);
                    R.rays[fi] = hs[fi].Count;
                }
            R.debug.AddRange(dbgFirst);
            Array.Copy(faces, R.face, 6);

            // L-shape: rows (along the other horizontal axis) of one direction split into two consistent groups
            float bestDiff = 0f; int bAxis = -1, bSign = 0, bK = 0; float nearM = 0f, farM = 0f; bool farIsHigh = false;
            foreach (int axis in new[] { 0, 2 })
                foreach (int sign in new[] { -1, 1 })
                {
                    var list = hs[FaceIndex(axis, sign)];
                    var rowMed = new float[5];
                    bool ok = true;
                    for (int r = 0; r < 5; r++)
                    {
                        var v = list.Where(s => s.hit && (axis == 0 ? s.j : s.i) == r).Select(s => s.v).ToList();
                        if (v.Count < 2) { ok = false; break; }
                        rowMed[r] = Median(v);
                    }
                    if (!ok) continue;
                    foreach (int k in new[] { 2, 3 })
                    {
                        var g1 = rowMed.Take(k).ToList(); var g2 = rowMed.Skip(k).ToList();
                        if (g1.Max() - g1.Min() > 1f || g2.Max() - g2.Min() > 1f) continue;
                        float m1 = Median(g1), m2 = Median(g2), diff = Mathf.Abs(m1 - m2);
                        if (diff <= 1.5f || diff <= bestDiff) continue;
                        bool g2Far = sign > 0 ? m2 > m1 : m2 < m1;
                        bestDiff = diff; bAxis = axis; bSign = sign; bK = k;
                        nearM = g2Far ? m1 : m2; farM = g2Far ? m2 : m1; farIsHigh = g2Far;   // far rows have the higher row index
                    }
                }

            Bounds main = FromFaces(faces);
            if (bAxis >= 0)
            {
                int pAxis = bAxis == 0 ? 2 : 0;   // the axis the rows run along
                float RowCoord(int r) => seed.min[pAxis] + Frac[r] * seed.size[pAxis];
                var farRows = farIsHigh ? Enumerable.Range(bK, 5 - bK).ToList() : Enumerable.Range(0, bK).ToList();
                var nearRows = Enumerable.Range(0, 5).Except(farRows).ToList();
                float farMid = farRows.Average(r => RowCoord(r));
                var q = new Vector3(0f, heights[0], 0f);
                q[bAxis] = nearM + bSign * 0.5f;
                q[pAxis] = farMid;
                Vector3 pdir = Vector3.zero; pdir[pAxis] = 1f;
                float wPlus = arch.Hit(q, pdir, 15f, out float dp) ? dp : 15f;
                float wMinus = arch.Hit(q, -pdir, 15f, out float dm) ? dm : 15f;
                float width = wPlus + wMinus;
                // the notch wall: from q towards the near rows
                bool nearIsLow = !farIsHigh;
                float notch = nearIsLow ? q[pAxis] - wMinus : q[pAxis] + wPlus;
                float nearLo = RowCoord(nearRows.Min()), nearHi = RowCoord(nearRows.Max());
                float farLo = RowCoord(farRows.Min()), farHi = RowCoord(farRows.Max());
                bool notchBetween = nearIsLow ? notch > nearHi - 0.5f && notch < farLo + 0.5f : notch < nearLo + 0.5f && notch > farHi - 0.5f;
                if (width >= 2.5f && notchBetween)
                {
                    bool InG(Sample s, List<int> rows) => rows.Contains(pAxis == 2 ? s.j : s.i);
                    float[] FacesFor(List<int> rows)
                    {
                        var f = new float[6];
                        f[2] = floor; f[3] = ceil;
                        foreach (int axis in new[] { 0, 2 })
                            foreach (int sign in new[] { -1, 1 })
                            {
                                int fi = FaceIndex(axis, sign);
                                var sub = hs[fi].Where(s => InG(s, rows)).ToList();
                                float seedFace = sign > 0 ? seed.max[axis] : seed.min[axis];
                                f[fi] = FaceOf(sub, seedFace, seed.center[axis], sign, out _, out _, null);
                            }
                        return f;
                    }
                    var fn = FacesFor(nearRows); var ff = FacesFor(farRows);
                    // shared edge at the notch wall
                    if (nearIsLow) { fn[FaceIndex(pAxis, 1)] = notch; ff[FaceIndex(pAxis, -1)] = notch; }
                    else { fn[FaceIndex(pAxis, -1)] = notch; ff[FaceIndex(pAxis, 1)] = notch; }
                    var vn = FromFaces(fn); var vf = FromFaces(ff);
                    if (vn.size.x > 0.5f && vn.size.z > 0.5f && vf.size.x > 0.5f && vf.size.z > 0.5f)
                    {
                        R.volumes.Add(vn); R.volumes.Add(vf); R.split = true;
                        R.note += $"split along {(pAxis == 0 ? "x" : "z")} at {notch:F2} ({(bAxis == 0 ? "x" : "z")}{(bSign > 0 ? "+" : "-")} faces {nearM:F1} vs {farM:F1}, opening {width:F1} m); ";
                    }
                }
                else R.note += $"L-split candidate rejected ({(bAxis == 0 ? "x" : "z")}{(bSign > 0 ? "+" : "-")} {nearM:F1} vs {farM:F1}, opening {width:F1} m{(notchBetween ? "" : ", notch outside")}: doorway); ";
            }
            if (R.volumes.Count == 0) R.volumes.Add(main);
            return R;
        }

        static Bounds FromFaces(float[] f)
        {
            float x0 = Mathf.Min(f[0], f[1]), x1 = Mathf.Max(f[0], f[1]);
            float y0 = Mathf.Min(f[2], f[3]), y1 = Mathf.Max(f[2], f[3]);
            float z0 = Mathf.Min(f[4], f[5]), z1 = Mathf.Max(f[4], f[5]);
            var b = new Bounds();
            b.SetMinMax(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));
            return b;
        }

        // ---------------------------------------------------------------- volume helpers

        public static float Vol(Bounds b) => b.size.x * b.size.y * b.size.z;

        public static float Intersect(Bounds a, Bounds b)
        {
            Vector3 d = Vector3.Min(a.max, b.max) - Vector3.Max(a.min, b.min);
            return d.x <= 0f || d.y <= 0f || d.z <= 0f ? 0f : d.x * d.y * d.z;
        }

        public static float TotalVol(List<Bounds> v) => v.Sum(Vol);

        // overlap of two unions as a share of the smaller one (volumes inside a list do not overlap)
        public static float OverlapShare(List<Bounds> a, List<Bounds> b)
        {
            float inter = 0f;
            foreach (var x in a) foreach (var y in b) inter += Intersect(x, y);
            float m = Mathf.Min(TotalVol(a), TotalVol(b));
            return m <= 0f ? 0f : inter / m;
        }

        public static bool ContainsPoint(List<Bounds> v, Vector3 p) => v.Any(b => b.Contains(p));

        public static float Distance(List<Bounds> v, Vector3 p) => v.Count == 0 ? float.MaxValue : v.Min(b => Mathf.Sqrt(b.SqrDistance(p)));
    }
}
