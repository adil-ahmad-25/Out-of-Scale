using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Play-mode check for the sky props: enters Play mode, records every prop under "== SKY PROPS ==" after 2 s and
    // after 22 s (position, rotation, movement), counts frames for the average frame time, collects console errors and
    // warnings, renders the south window view at both times, then leaves Play mode.
    // Survives the script reload on entering Play mode through SessionState. Output: SkyProps.play.report
    [InitializeOnLoad]
    public static class SkyPlayCheck
    {
        const string Key = "SkyPlayCheck.active";
        const string ReportPath = "Temp/ClaudeCommands/SkyProps.play.report";
        static double start = -1;
        static int frames;
        static string first;
        static float gameT0;
        static readonly StringBuilder log = new StringBuilder();
        static int errors, warnings;

        static SkyPlayCheck()
        {
            if (!SessionState.GetBool(Key, false)) return;
            EditorApplication.playModeStateChanged += OnState;
            if (EditorApplication.isPlaying) Hook();
        }

        [MenuItem("Tools/Out of Scale/Sky Props/Play Check (20 s)")]
        static void Run()
        {
            File.Delete(ReportPath);
            SessionState.SetBool(Key, true);
            EditorApplication.playModeStateChanged -= OnState;
            EditorApplication.playModeStateChanged += OnState;
            EditorApplication.EnterPlaymode();
        }

        static void OnState(PlayModeStateChange s)
        {
            if (s == PlayModeStateChange.EnteredPlayMode) Hook();
            if (s == PlayModeStateChange.EnteredEditMode) SessionState.SetBool(Key, false);
        }

        static void Hook()
        {
            start = -1; frames = 0; first = null; errors = warnings = 0; log.Clear();
            Application.logMessageReceived -= OnLog; Application.logMessageReceived += OnLog;
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
        }

        static void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) { errors++; if (errors <= 15) log.AppendLine($"  ERROR: {msg.Split('\n')[0]}"); }
            else if (type == LogType.Warning) { warnings++; if (warnings <= 10) log.AppendLine($"  warning: {msg.Split('\n')[0]}"); }
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (start < 0) start = EditorApplication.timeSinceStartup;
            double t = EditorApplication.timeSinceStartup - start;
            if (t >= 2 && first == null) { frames = 0; gameT0 = Time.time; first = Snapshot(); Shot("Temp/Captures/skyplay_t2.png"); }
            if (first != null) frames++;
            if (t < 22) return;
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            var sb = new StringBuilder();
            try
            {
                var second = Snapshot();
                var a = first.Split('\n'); var b = second.Split('\n');
                sb.AppendLine($"frames over 20 s: {frames} (avg {20000f / Mathf.Max(frames, 1):0.0} ms per frame, {frames / 20f:0} fps in the editor)");
                sb.AppendLine($"game time advanced {Time.time - gameT0:0.0} s over 20 s of real time; timeScale {Time.timeScale}; editor focused {UnityEditorInternal.InternalEditorUtility.isApplicationActive}; runInBackground {Application.runInBackground}");
                sb.AppendLine("prop | moved (m) | turned (deg) | position at 22 s | components");
                foreach (var line in b.Where(l => l.Length > 0))
                {
                    var f = line.Split('|'); var g = a.FirstOrDefault(l => l.StartsWith(f[0] + "|"))?.Split('|');
                    if (g == null) continue;
                    Vector3 P(string s) { var v = s.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); return new Vector3(v[0], v[1], v[2]); }
                    float moved = Vector3.Distance(P(f[1]), P(g[1]));
                    float turned = Quaternion.Angle(Quaternion.Euler(P(f[2])), Quaternion.Euler(P(g[2])));
                    sb.AppendLine($"{f[0]} | {moved:0.00} | {turned:0.0} | {f[1]} | {f[3]}");
                }
                var spins = Object.FindObjectsByType<SkySpin>(FindObjectsSortMode.None);
                sb.AppendLine($"spinning parts {spins.Length}; blinking parts {Object.FindObjectsByType<SkyBlink>(FindObjectsSortMode.None).Length}");
                sb.AppendLine($"realtime lights in sky props {GameObject.Find("== SKY PROPS ==")?.GetComponentsInChildren<Light>().Length}");
                sb.AppendLine($"console during play: {errors} errors, {warnings} warnings");
                sb.Append(log);
                Shot("Temp/Captures/skyplay_t22.png");
            }
            catch (System.Exception e) { sb.AppendLine("FAILED: " + e); }
            File.WriteAllText(ReportPath, sb.ToString());
            SessionState.SetBool(Key, false);
            EditorApplication.ExitPlaymode();
        }

        static string Snapshot()
        {
            var root = GameObject.Find("== SKY PROPS ==");
            if (!root) return "";
            var sb = new StringBuilder();
            string V(Vector3 v) => $"{v.x.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)},{v.y.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)},{v.z.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}";
            foreach (Transform c in root.transform)
                sb.AppendLine($"{c.name}|{V(c.position)}|{V(c.eulerAngles)}|{(c.GetComponent<SkyDrift>() ? "SkyDrift" : c.GetComponent<SkyBob>() ? "SkyBob" : "none")}");
            return sb.ToString();
        }

        // south brick window, looking up at the airship's loop
        static void Shot(string file)
        {
            var go = new GameObject("playcheckcam") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var cam = go.AddComponent<Camera>(); cam.fieldOfView = 60f; cam.farClipPlane = 1000f; cam.nearClipPlane = 0.05f;
                go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>().renderPostProcessing = true;
                go.transform.position = new Vector3(-1f, 40.4f, -17.5f); go.transform.LookAt(new Vector3(-13f, 64f, -110f));
                var rt = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
                var res = new RenderTexture(960, 540, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
                cam.targetTexture = rt; cam.Render(); Graphics.Blit(rt, res);
                var prev = RenderTexture.active; RenderTexture.active = res; tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply(); RenderTexture.active = prev;
                cam.targetTexture = null;
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(rt); Object.DestroyImmediate(res); Object.DestroyImmediate(tex);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
