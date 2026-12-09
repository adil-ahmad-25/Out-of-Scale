using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OutOfScale
{
    // Visual check of the RoomRegistry: writes PNGs to Docs/Renders/room lights/ (read only, nothing in the scene changes).
    //   floor N plan.png   top-down orthographic render cut at 1.6 m above the floor, darkened, with an architecture map
    //                      (dark grey = an architecture collider/renderer at 1.2 m), room volumes (room colour, number),
    //                      doorway openings (white), lamps (yellow, magenta = in no room), player spawn (cyan)
    //   view *.png         perspective shots inside rooms with the room's volumes drawn as lines
    internal static class RoomLightCapture
    {
        const string ScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string OutDir = "Docs/Renders/room lights";
        const string ReportPath = "Temp/ClaudeCommands/RoomLights.capture.report";

        static readonly Color32[] Palette =
        {
            new Color32(255, 90, 77, 255), new Color32(77, 217, 89, 255), new Color32(89, 140, 255, 255), new Color32(255, 217, 51, 255),
            new Color32(230, 102, 255, 255), new Color32(51, 230, 230, 255), new Color32(255, 153, 51, 255), new Color32(191, 191, 191, 255),
        };

        [MenuItem("Tools/Out of Scale/Lighting/Room Lights/Capture Room Views")]
        static void CaptureMenu()
        {
            var sb = new StringBuilder("CAPTURE ROOM VIEWS\n");
            try { sb.AppendLine(Capture(sb)); }
            catch (Exception e) { sb.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, sb.ToString());
        }

        static string Capture(StringBuilder sb)
        {
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded) return "failed: Final scene is not open";
            var reg = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<RoomRegistry>(true)).FirstOrDefault();
            if (reg == null || reg.rooms.Count == 0) return "failed: no registry rooms, run Build Room List";
            Directory.CreateDirectory(OutDir);
            bool dirty0 = scene.isDirty;
            string res;
            using (var arch = RoomWallFit.Collect(scene))
                res = CaptureWith(sb, scene, reg, arch);
            sb.AppendLine($"Final scene dirty before capture: {dirty0}, after: {scene.isDirty}");
            return res;
        }

        static string CaptureWith(StringBuilder sb, Scene scene, RoomRegistry reg, RoomWallFit.ArchSet arch)
        {
            sb.AppendLine(arch.Stats());
            var floors = RoomLightRegistryBuilder.Floors(scene);
            var rooms = reg.rooms;
            var inRoom = new HashSet<GameObject>(rooms.SelectMany(r => r.lamps).Where(g => g));
            var allLamps = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                .Where(t => PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) && (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject) ?? "").Contains("/3D Assets/Light/"))
                .Select(t => t.gameObject).ToList();
            var player = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FPSController>(true)).Select(f => f.transform).FirstOrDefault();

            int files = 0;
            foreach (var f in floors)
            {
                var fr = rooms.Where(r => RoomLightRegistryBuilder.FloorOf(floors, r.bounds.min.y + 0.5f) == f.n).ToList();
                if (fr.Count == 0) continue;
                string file = $"{OutDir}/floor {f.n} plan.png";
                Plan(arch, fr, rooms, allLamps, inRoom, player, file);
                sb.AppendLine($"{file}: {fr.Count} rooms [{string.Join(",", fr.Select(r => r.index))}]");
                files++;
            }

            // perspective: spawn room, a split room, an auto room (else the largest)
            var picks = new List<(RoomRegistry.Room r, string why)>();
            int spawn = player != null ? reg.FindRoom(player.position) : -1;
            if (spawn >= 0) picks.Add((rooms[spawn], "spawn"));
            var split = rooms.FirstOrDefault(r => Flagged(r, "SPLIT") && !picks.Any(p => p.r == r));
            if (split != null) picks.Add((split, "split"));
            var auto = rooms.FirstOrDefault(r => Flagged(r, "AUTO") && !picks.Any(p => p.r == r));
            if (auto != null) picks.Add((auto, "auto"));
            foreach (var r in rooms.OrderByDescending(r => r.TotalVolume()))
            {
                if (picks.Count >= 3) break;
                if (!picks.Any(p => p.r == r)) picks.Add((r, "largest"));
            }
            foreach (var (r, why) in picks)
            {
                string file = $"{OutDir}/view room {r.index} ({why}).png";
                View(r, rooms, allLamps, file);
                sb.AppendLine($"{file}: {r.name}");
                files++;
            }
            return $"done: {files} images in {OutDir}";
        }

        static bool Flagged(RoomRegistry.Room r, string flag) =>
            r.fitInfo != null && r.fitInfo.StartsWith("[") && r.fitInfo.Substring(0, Math.Max(0, r.fitInfo.IndexOf(']'))).Contains(flag);

        static List<Bounds> Vols(RoomRegistry.Room r) => r.volumes != null && r.volumes.Count > 0 ? r.volumes : new List<Bounds> { r.bounds };

        // ---------------------------------------------------------------- top-down plan

        static void Plan(RoomWallFit.ArchSet arch, List<RoomRegistry.Room> fr, List<RoomRegistry.Room> all, List<GameObject> lamps, HashSet<GameObject> inRoom, Transform player, string file)
        {
            Bounds ext = fr[0].bounds;
            foreach (var r in fr) ext.Encapsulate(r.bounds);
            ext.Expand(new Vector3(6f, 0f, 6f));
            float floorY = Median(fr.Select(r => r.bounds.min.y).ToList());
            float cutY = floorY + 1.6f;
            float ppm = Mathf.Min(24f, 1800f / Mathf.Max(ext.size.x, ext.size.z));
            int W = Mathf.CeilToInt(ext.size.x * ppm), H = Mathf.CeilToInt(ext.size.z * ppm);

            var go = new GameObject("tmp room plan camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            Color32[] px;
            try
            {
                cam.orthographic = true;
                cam.orthographicSize = ext.size.z * 0.5f;
                cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                cam.transform.position = new Vector3(ext.center.x, cutY + 100f, ext.center.z);
                cam.nearClipPlane = 100f; cam.farClipPlane = 100f + 40f;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
                px = RenderTo(cam, W, H);
            }
            finally { Object.DestroyImmediate(go); }

            for (int i = 0; i < px.Length; i++) px[i] = new Color32((byte)(px[i].r * 0.55f), (byte)(px[i].g * 0.55f), (byte)(px[i].b * 0.55f), 255);
            Vector2Int P(Vector3 w) => new Vector2Int(Mathf.RoundToInt((w.x - ext.min.x) * ppm), Mathf.RoundToInt((w.z - ext.min.z) * ppm));

            // architecture map at 1.2 m
            float cell = 0.25f;
            var half = new Vector3(cell * 0.5f, 0.3f, cell * 0.5f);
            var wallCol = new Color32(170, 170, 170, 255);
            for (float x = ext.min.x; x < ext.max.x; x += cell)
                for (float z = ext.min.z; z < ext.max.z; z += cell)
                    if (arch.Solid(new Vector3(x + cell * 0.5f, floorY + 1.2f, z + cell * 0.5f), half))
                    {
                        var a = P(new Vector3(x, 0f, z)); var b = P(new Vector3(x + cell, 0f, z + cell));
                        FillRect(px, W, H, a.x, a.y, b.x, b.y, wallCol, 1f);
                    }

            foreach (var r in fr)
            {
                var c = Palette[Mathf.Abs(r.layerColour) % Palette.Length];
                foreach (var v in Vols(r))
                {
                    var a = P(v.min); var b = P(v.max);
                    FillRect(px, W, H, a.x, a.y, b.x, b.y, c, 0.18f);
                }
                foreach (var v in Vols(r))
                {
                    var a = P(v.min); var b = P(v.max);
                    Rect(px, W, H, a.x, a.y, b.x, b.y, c, 2);
                }
            }
            foreach (var r in fr)
            {
                for (int k = 0; k < r.neighbours.Count && r.openings != null && k < r.openings.Count; k++)
                {
                    var o = P(r.openings[k]);
                    bool otherFloor = r.neighbours[k] < all.Count && Mathf.Abs(all[r.neighbours[k]].bounds.min.y - r.bounds.min.y) > 2.5f;
                    Dot(px, W, H, o.x, o.y, 4, otherFloor ? new Color32(120, 200, 255, 255) : new Color32(255, 255, 255, 255));
                }
                var lp = P(RoomLightRegistryBuilder.LabelPoint(r));
                Number(px, W, H, lp.x, lp.y, r.index, new Color32(255, 255, 255, 255), 3);
            }
            foreach (var l in lamps)
            {
                if (!l.activeInHierarchy) continue;
                Vector3 w = l.transform.position;
                if (w.y < floorY - 0.5f || w.y > floorY + 8f) continue;
                var p = P(w);
                bool ok = inRoom.Contains(l);
                Dot(px, W, H, p.x, p.y, ok ? 2 : 4, ok ? new Color32(255, 230, 60, 255) : new Color32(255, 40, 255, 255));
            }
            if (player != null && player.position.y > floorY - 1f && player.position.y < floorY + 6f)
            {
                var p = P(player.position);
                Line(px, W, H, p.x - 8, p.y, p.x + 8, p.y, new Color32(0, 255, 255, 255), 2);
                Line(px, W, H, p.x, p.y - 8, p.x, p.y + 8, new Color32(0, 255, 255, 255), 2);
            }
            Save(px, W, H, file);
        }

        // ---------------------------------------------------------------- perspective

        static void View(RoomRegistry.Room r, List<RoomRegistry.Room> all, List<GameObject> lamps, string file)
        {
            var v0 = Vols(r).OrderByDescending(RoomWallFit.Vol).First();
            bool alongX = v0.size.x >= v0.size.z;
            Vector3 dir = alongX ? Vector3.right : Vector3.forward;
            float len = alongX ? v0.size.x : v0.size.z;
            Vector3 pos = v0.center - dir * Mathf.Max(0f, len * 0.5f - 0.4f);
            pos.y = v0.min.y + 1.6f;
            const int W = 1280, H = 720;
            var go = new GameObject("tmp room view camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            Color32[] px;
            try
            {
                cam.fieldOfView = 70f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 300f;
                cam.transform.position = pos;
                cam.transform.rotation = Quaternion.LookRotation(dir + Vector3.down * 0.08f);
                cam.aspect = W / (float)H;
                px = RenderTo(cam, W, H);
                foreach (var n in r.neighbours.Where(n => n < all.Count))
                    foreach (var v in Vols(all[n])) Box(px, W, H, cam, v, Palette[Mathf.Abs(all[n].layerColour) % Palette.Length], 1);
                foreach (var v in Vols(r)) Box(px, W, H, cam, v, Palette[Mathf.Abs(r.layerColour) % Palette.Length], 3);
                for (int k = 0; k < r.neighbours.Count && r.openings != null && k < r.openings.Count; k++)
                    if (Project(cam, r.openings[k], W, H, out var o)) Dot(px, W, H, o.x, o.y, 6, new Color32(255, 255, 255, 255));
                foreach (var l in r.lamps) if (l && Project(cam, l.transform.position, W, H, out var lp)) Dot(px, W, H, lp.x, lp.y, 4, new Color32(255, 230, 60, 255));
            }
            finally { Object.DestroyImmediate(go); }
            Save(px, W, H, file);
        }

        static void Box(Color32[] px, int W, int H, Camera cam, Bounds b, Color32 c, int t)
        {
            Vector3 mn = b.min, mx = b.max;
            var p = new Vector3[8];
            for (int i = 0; i < 8; i++) p[i] = new Vector3((i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z);
            int[,] e = { { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };
            for (int k = 0; k < 12; k++) Segment(px, W, H, cam, p[e[k, 0]], p[e[k, 1]], c, t);
        }

        // world segment clipped at the near plane, projected, drawn
        static void Segment(Color32[] px, int W, int H, Camera cam, Vector3 a, Vector3 b, Color32 c, int t)
        {
            Matrix4x4 v = cam.worldToCameraMatrix;
            Vector3 ca = v.MultiplyPoint(a), cb = v.MultiplyPoint(b);
            float zn = -cam.nearClipPlane - 0.01f;
            if (ca.z > zn && cb.z > zn) return;
            if (ca.z > zn) ca = Vector3.Lerp(cb, ca, (zn - cb.z) / (ca.z - cb.z));
            if (cb.z > zn) cb = Vector3.Lerp(ca, cb, (zn - ca.z) / (cb.z - ca.z));
            var pa = ToPixel(cam, ca, W, H); var pb = ToPixel(cam, cb, W, H);
            Line(px, W, H, pa.x, pa.y, pb.x, pb.y, c, t);
        }

        static Vector2Int ToPixel(Camera cam, Vector3 camSpace, int W, int H)
        {
            Vector4 clip = cam.projectionMatrix * new Vector4(camSpace.x, camSpace.y, camSpace.z, 1f);
            float x = clip.x / clip.w, y = clip.y / clip.w;
            x = Mathf.Clamp(x, -20f, 20f); y = Mathf.Clamp(y, -20f, 20f);
            return new Vector2Int(Mathf.RoundToInt((x * 0.5f + 0.5f) * W), Mathf.RoundToInt((y * 0.5f + 0.5f) * H));
        }

        static bool Project(Camera cam, Vector3 w, int W, int H, out Vector2Int p)
        {
            Vector3 c = cam.worldToCameraMatrix.MultiplyPoint(w);
            p = default;
            if (c.z > -cam.nearClipPlane) return false;
            p = ToPixel(cam, c, W, H);
            return p.x >= 0 && p.y >= 0 && p.x < W && p.y < H;
        }

        // ---------------------------------------------------------------- raster helpers

        static Color32[] RenderTo(Camera cam, int W, int H)
        {
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            var prev = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                return tex.GetPixels32();
            }
            finally
            {
                RenderTexture.active = prev; cam.targetTexture = null;
                Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
            }
        }

        static void Save(Color32[] px, int W, int H, string file)
        {
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.SetPixels32(px); tex.Apply();
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        static void Put(Color32[] px, int W, int H, int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            int i = y * W + x;
            if (a >= 1f) { px[i] = c; return; }
            var o = px[i];
            px[i] = new Color32((byte)(o.r + (c.r - o.r) * a), (byte)(o.g + (c.g - o.g) * a), (byte)(o.b + (c.b - o.b) * a), 255);
        }

        static void FillRect(Color32[] px, int W, int H, int x0, int y0, int x1, int y1, Color32 c, float a)
        {
            if (x1 < x0) (x0, x1) = (x1, x0);
            if (y1 < y0) (y0, y1) = (y1, y0);
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(H, y1); y++)
                for (int x = Mathf.Max(0, x0); x < Mathf.Min(W, x1); x++) Put(px, W, H, x, y, c, a);
        }

        static void Rect(Color32[] px, int W, int H, int x0, int y0, int x1, int y1, Color32 c, int t)
        {
            Line(px, W, H, x0, y0, x1, y0, c, t); Line(px, W, H, x1, y0, x1, y1, c, t);
            Line(px, W, H, x1, y1, x0, y1, c, t); Line(px, W, H, x0, y1, x0, y0, c, t);
        }

        static void Line(Color32[] px, int W, int H, int x0, int y0, int x1, int y1, Color32 c, int t)
        {
            int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
            int guard = 0;
            while (guard++ < 20000)
            {
                for (int i = -(t / 2); i <= (t - 1) / 2; i++)
                    for (int j = -(t / 2); j <= (t - 1) / 2; j++) Put(px, W, H, x0 + i, y0 + j, c, 1f);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        static void Dot(Color32[] px, int W, int H, int x, int y, int r, Color32 c)
        {
            for (int i = -r; i <= r; i++) for (int j = -r; j <= r; j++) if (i * i + j * j <= r * r) Put(px, W, H, x + i, y + j, c, 1f);
        }

        // 3x5 digits
        static readonly string[] Glyph =
        {
            "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
            "111100111001111", "111100111101111", "111001001001001", "111101111101111", "111101111001111",
        };

        static void Number(Color32[] px, int W, int H, int cx, int cy, int n, Color32 c, int s)
        {
            string str = n.ToString();
            int w = str.Length * 4 * s - s, x0 = cx - w / 2, y0 = cy - 5 * s / 2;
            FillRect(px, W, H, x0 - s, y0 - s, x0 + w + s, y0 + 5 * s + s, new Color32(0, 0, 0, 255), 0.75f);
            for (int k = 0; k < str.Length; k++)
            {
                string g = Glyph[str[k] - '0'];
                for (int row = 0; row < 5; row++)
                    for (int col = 0; col < 3; col++)
                        if (g[row * 3 + col] == '1')
                            FillRect(px, W, H, x0 + k * 4 * s + col * s, y0 + (4 - row) * s, x0 + k * 4 * s + col * s + s, y0 + (4 - row) * s + s, c, 1f);
            }
        }

        static float Median(List<float> v)
        {
            var s = v.OrderBy(x => x).ToList();
            return s.Count == 0 ? 0f : s[s.Count / 2];
        }
    }
}
