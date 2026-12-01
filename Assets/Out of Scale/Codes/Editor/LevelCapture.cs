using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Renders the open level from the player's camera and from viewpoints spread across it, to
    // Temp/Captures/level_*.png, for checking lighting without walking around. Viewpoints come from the
    // light probe grid (head height, picked as far apart as possible), each looking down its longest open line.
    public static class LevelCapture
    {
        const string Folder = "Temp/Captures";
        const string ReportPath = "Temp/ClaudeCommands/LevelCapture.report";
        const int Views = 10;
        const int Width = 1280, Height = 720;

        [MenuItem("Tools/Out of Scale/Scene/Capture Level Views")]
        public static void CaptureViews()
        {
            Directory.CreateDirectory(Folder);
            foreach (string old in Directory.GetFiles(Folder, "level_*.png")) File.Delete(old);
            var report = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();

            Camera source = Camera.main;
            var go = new GameObject("Level Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (source != null) cam.CopyFrom(source);
            cam.fieldOfView = 75f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 500f;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            try
            {
                if (source != null)
                {
                    Capture(cam, source.transform.position, source.transform.rotation, $"{Folder}/level_00_player.png");
                    report.AppendLine($"level_00_player: {source.transform.position}");
                }

                var points = Viewpoints(scene);
                for (int i = 0; i < points.Count; i++)
                {
                    Vector3 p = points[i];
                    Quaternion look = Quaternion.Euler(8f, OpenestYaw(p), 0f);
                    string name = $"level_{i + 1:00}";
                    Capture(cam, p, look, $"{Folder}/{name}.png");
                    report.AppendLine($"{name}: {p} yaw {look.eulerAngles.y:0}");
                }
            }
            finally { Object.DestroyImmediate(go); }

            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[LevelCapture]\n" + report);
        }

        // Head-height probes, farthest-point sampled so the views cover the whole level
        static List<Vector3> Viewpoints(Scene scene)
        {
            var probes = scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<LightProbeGroup>(true))
                .SelectMany(g => g.probePositions.Select(g.transform.TransformPoint))
                .ToList();
            // Head-height probes under a ceiling: indoors, not on the roof or past the level's edge
            Physics.SyncTransforms();
            var high = probes
                .Where(p => !probes.Any(q => q.x == p.x && q.z == p.z && q.y > p.y + 0.5f && q.y < p.y + 3f))
                .Where(p => Physics.Raycast(p, Vector3.up, 8f, ~0, QueryTriggerInteraction.Ignore))
                .ToList();
            var candidates = high.Count > 0 ? high : probes;
            var picked = new List<Vector3>();
            if (candidates.Count == 0) return picked;

            Vector3 centre = candidates.Aggregate(Vector3.zero, (a, b) => a + b) / candidates.Count;
            picked.Add(candidates.OrderBy(p => (p - centre).sqrMagnitude).First());
            while (picked.Count < Views && picked.Count < candidates.Count)
                picked.Add(candidates.OrderByDescending(p => picked.Min(q => (p - q).sqrMagnitude)).First());
            return picked.Select(p => p + Vector3.up * -0.4f).ToList();
        }

        static float OpenestYaw(Vector3 p)
        {
            float best = 0f, bestDistance = -1f;
            for (int i = 0; i < 16; i++)
            {
                float yaw = i * 22.5f;
                Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                float d = Physics.Raycast(p, dir, out RaycastHit hit, 200f, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : 200f;
                if (d > bestDistance) { bestDistance = d; best = yaw; }
            }
            return best;
        }

        static void Capture(Camera cam, Vector3 position, Quaternion rotation, string path)
        {
            cam.transform.SetPositionAndRotation(position, rotation);
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            for (int i = 0; i < 4; i++) cam.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            RenderTexture.active = previous;

            cam.targetTexture = null;
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
        }
    }
}
