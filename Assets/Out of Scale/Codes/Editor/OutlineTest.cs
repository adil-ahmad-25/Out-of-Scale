using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Play-mode check of the object outlines: for every OutlineTarget it reports the outline materials, the mesh
    // sub-meshes, and from how many directions the idle outline's line-of-sight test passes (and what blocks it);
    // then it photographs a few objects with the outline forced on. Writes Temp/ClaudeCommands/OutlineTest.report
    // and Temp/Captures/outline_*.png. Changes nothing in the scene.
    [InitializeOnLoad]
    public static class OutlineTest
    {
        const string Key = "OutOfScale.OutlineTest.Running";
        const string ReportPath = "Temp/ClaudeCommands/OutlineTest.report";
        static readonly string[] photoNames = { "Cube_SteamPunk", "Pipe_cross", "Magnet", "Container", "Case", "FanV2", "StatuePuzzle1" };
        static readonly StringBuilder sb = new StringBuilder();
        static readonly List<string> errors = new List<string>();
        static double stepAt;
        static int photo;
        static bool surveyed;
        static Camera cam;
        static List<OutlineTarget> photos;

        static OutlineTest()
        {
            if (!SessionState.GetBool(Key, false)) return;
            Application.logMessageReceived += OnLog; // before any Awake, so failures there are caught
            EditorApplication.playModeStateChanged += s =>
            {
                if (s != PlayModeStateChange.EnteredPlayMode) return;
                stepAt = EditorApplication.timeSinceStartup + 4.0;
                EditorApplication.update += Tick;
            };
        }

        [MenuItem("Tools/Out of Scale/Debug/Outline Test")]
        static void Run()
        {
            SessionState.SetBool(Key, true);
            File.WriteAllText(ReportPath, "running");
            EditorApplication.EnterPlaymode();
        }

        static void OnLog(string msg, string stack, LogType type)
        {
            if ((type == LogType.Error || type == LogType.Exception) && errors.Count < 40)
                errors.Add(msg.Split('\n')[0] + " @ " + string.Join(" < ", (stack ?? "").Split('\n').Take(4)));
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { Finish(); return; }
            if (surveyed && stage > 0 && cam) cam.transform.SetPositionAndRotation(camPos, camRot); // hold it still
            if (EditorApplication.timeSinceStartup < stepAt) return;
            try { Step(); }
            catch (System.Exception e) { sb.AppendLine("TEST FAILED: " + e); Finish(); EditorApplication.ExitPlaymode(); }
        }

        static void Step()
        {
            if (!surveyed)
            {
                surveyed = true;
                cam = new GameObject("OutlineTestCam").AddComponent<Camera>();
                cam.enabled = false;
                cam.nearClipPlane = 0.05f;
                var all = Object.FindObjectsByType<OutlineTarget>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(t => t.name).ToList();
                foreach (var t in all) Survey(t);
                photos = photoNames.SelectMany(n => all.Where(t => t.isActiveAndEnabled && t.name.StartsWith(n)).Take(3)).ToList();
                UseMainCamera();
                return;
            }
            if (photo >= photos.Count) { Finish(); EditorApplication.ExitPlaymode(); return; }
            // the real thing: the player's camera near the object, the scripts' own Update deciding; then aimed at
            var target = photos[photo];
            if (stage == 0) { Place(target); stage = 1; stepAt = EditorApplication.timeSinceStartup + 0.6; return; }
            if (stage == 1) { Capture(target, "idle"); target.ShowOutline(); stage = 2; stepAt = EditorApplication.timeSinceStartup + 0.4; return; }
            Capture(target, "aimed");
            target.HideOutline();
            stage = 0; photo++;
        }

        static int stage;
        static Vector3 camPos;
        static Quaternion camRot;

        static void UseMainCamera()
        {
            cam = Camera.main;
            // the opening scene drives the camera: stop it
            foreach (var d in Object.FindObjectsByType<UnityEngine.Playables.PlayableDirector>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) { d.Stop(); d.enabled = false; }
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (mb.GetType().Name.Contains("Opening") || mb.GetType().Name.Contains("CinemachineBrain")) { mb.StopAllCoroutines(); mb.enabled = false; }
            foreach (var mb in cam.transform.root.GetComponentsInChildren<MonoBehaviour>())
                if (mb.GetType().Namespace == "OutOfScale" || mb.GetType().Assembly.GetName().Name == "Assembly-CSharp") mb.enabled = false;
            foreach (var c in cam.GetComponents<Behaviour>()) if (c.GetType().Name.Contains("Cinemachine")) c.enabled = false;
            cam.transform.SetParent(null, true);
            foreach (var w in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(c => c.name == "Wall (235)"))
                sb.AppendLine($"Wall (235): {w.GetType().Name} convex={(w as MeshCollider)?.convex} bounds {w.bounds.min}..{w.bounds.max}");
        }

        static void Place(OutlineTarget t)
        {
            var b = BoundsOf(t);
            Vector3 best = Vector3.zero; float bestD = -1;
            for (int i = 0; i < 16; i++)
            {
                Vector3 dir = Quaternion.Euler(0, i * 22.5f + 10f, 0) * new Vector3(0, i % 2 == 0 ? 0.2f : -0.3f, 1).normalized;
                float want = b.extents.magnitude + 2.5f;
                // walk outwards from the object until something solid, so the camera is in open space with it
                float d = want;
                foreach (var h in Physics.RaycastAll(b.center, dir, want, ~0, QueryTriggerInteraction.Ignore))
                    if (h.collider.GetComponentInParent<OutlineTarget>() != t) d = Mathf.Min(d, h.distance - 0.2f);
                if (d > bestD) { bestD = d; best = b.center + dir * d; }
            }
            cam.transform.position = best;
            cam.transform.LookAt(b.center);
            camPos = cam.transform.position; camRot = cam.transform.rotation;
        }

        static void Capture(OutlineTarget t, string what)
        {
            var o = t.GetComponent<Outline>();
            var c = t.GetComponentsInChildren<Collider>().First(x => !x.isTrigger);
            string first = Physics.Raycast(cam.transform.position, (c.bounds.center - cam.transform.position).normalized, out var hit, 100f, ~LayerMask.GetMask("Glass", "ObjectBarrier")) ? hit.collider.name + "/" + hit.collider.GetType().Name + (hit.collider.isTrigger ? "(trigger)" : "") : "nothing";
            float near = Vector3.Distance(cam.transform.position, c.ClosestPoint(cam.transform.position));
            sb.AppendLine($"{what} {t.name} at {t.transform.position}: outline={o.enabled} width={o.OutlineWidth} color={o.OutlineColor} dist={near:0.0} first hit={first} cam={cam.transform.position}");
            string file = $"Temp/Captures/outline_{photo:00}_{t.name}_{what}.png";
            var rt = new RenderTexture(720, 540, 32);
            cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            var tex = new Texture2D(720, 540, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 720, 540), 0, 0);
            RenderTexture.active = null; cam.targetTexture = null;
            Directory.CreateDirectory("Temp/Captures");
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.Destroy(tex); rt.Release();
        }

        static Bounds BoundsOf(OutlineTarget t)
        {
            var rs = t.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled).ToArray();
            if (rs.Length == 0) return new Bounds(t.transform.position, Vector3.one);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        static void Survey(OutlineTarget t)
        {
            var outline = t.GetComponent<Outline>();
            sb.AppendLine($"## {t.name} active={t.gameObject.activeInHierarchy} outline={(outline ? outline.enabled.ToString() : "NONE")} pos={t.transform.position} scale={t.transform.lossyScale}");
            if (!t.gameObject.activeInHierarchy) return;
            foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                var m = mf ? mf.sharedMesh : null;
                sb.AppendLine($"   r {r.name} on={r.enabled && r.gameObject.activeInHierarchy} batched={r.isPartOfStaticBatch} mats={r.sharedMaterials.Length} mesh={(m ? $"{m.name} sub={m.subMeshCount} verts={m.vertexCount} readable={m.isReadable} uv3={m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord3)} [{string.Join(",", Enumerable.Range(0, m.subMeshCount).Select(i => m.GetIndexCount(i)))}]" : "NULL")}");
            }
            foreach (var c in t.GetComponentsInChildren<Collider>(true))
                sb.AppendLine($"   c {c.name} {c.GetType().Name} trigger={c.isTrigger} on={c.enabled && c.gameObject.activeInHierarchy} layer={LayerMask.LayerToName(c.gameObject.layer)} size={c.bounds.size}");

            // the same test the idle outline uses, from 12 directions 2 m outside the object
            var visible = typeof(OutlineTarget).GetMethod("IsVisibleToPlayer", BindingFlags.NonPublic | BindingFlags.Instance);
            var b = BoundsOf(t);
            int pass = 0;
            var blockers = new Dictionary<string, int>();
            for (int i = 0; i < 12; i++)
            {
                Vector3 dir = Quaternion.Euler(0, i * 30f, 0) * new Vector3(0, 0.3f, 1).normalized;
                cam.transform.position = b.center + dir * (b.extents.magnitude + 2f);
                if ((bool)visible.Invoke(t, new object[] { cam })) { pass++; continue; }
                if (Physics.Raycast(cam.transform.position, -dir, out var hit, 100f, ~LayerMask.GetMask("Glass", "ObjectBarrier")))
                {
                    string k = $"{hit.collider.name}{(hit.collider.isTrigger ? "(trigger)" : "")}";
                    blockers[k] = blockers.TryGetValue(k, out int n) ? n + 1 : 1;
                }
            }
            sb.AppendLine($"   idle sight test passes {pass}/12; blocked by {string.Join(", ", blockers.Select(k => k.Key + " x" + k.Value))}");
        }

        static void Finish()
        {
            SessionState.SetBool(Key, false);
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            sb.AppendLine($"errors: {errors.Count}");
            foreach (var g in errors.GroupBy(e => e)) sb.AppendLine($"  x{g.Count()} {g.Key}");
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
