using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Profiling;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace OutOfScale
{
    // Measures frame time in Play mode at several rooms, with one thing switched off at a time (dust, shadows,
    // lamps, post effects), to show what costs the most. Changes nothing in the scene.
    // Report: Temp/ClaudeCommands/PerformanceTest.report
    [InitializeOnLoad]
    public static class PerformanceTest
    {
        const string PendingKey = "OutOfScale.PerformanceTest.Pending";
        const string ReportPath = "Temp/ClaudeCommands/PerformanceTest.report";
        static readonly int[] RouteSteps = { 0, 5, 10, 15, 21 };
        static readonly string[] NormalCases = { "normal", "no dust", "no lamp shadows", "no room lamps", "no post/SSAO", "normal again" };
        // player's room shadows High against Medium, taking turns so a speed change of the machine hits both alike
        static readonly string[] ShadowCases = { "High", "Medium", "High", "Medium", "High", "Medium", "Low", "no lamp shadows" };
        static bool shadowTest;
        static string[] Cases => shadowTest ? ShadowCases : NormalCases;
        const int WarmFrames = 20, SampleFrames = 40;

        static int spot, test, frames, lastFrame;
        static double startAt;
        static readonly StringBuilder sb = new StringBuilder();
        static readonly List<float> cpu = new List<float>(), gpu = new List<float>(), wall = new List<float>();
        static readonly FrameTiming[] timing = new FrameTiming[1];
        static ProfilerRecorder draws, setPass, tris, casters;
        static List<ParticleSystemRenderer> dust;
        static List<Light> hiddenLamps = new List<Light>();
        static Dictionary<Light, LightShadows> hiddenShadows = new Dictionary<Light, LightShadows>();
        static int oldVSync, errors;
        static bool detailed;

        static PerformanceTest()
        {
            EditorApplication.playModeStateChanged += st =>
            {
                if (st == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
                {
                    SessionState.SetBool(PendingKey, false);
                    sb.Clear(); spot = -1; capStep = -1; errors = 0;
                    startAt = EditorApplication.timeSinceStartup;
                    detailed = SessionState.GetBool(PendingKey + ".Detailed", false);
                    SessionState.SetBool(PendingKey + ".Detailed", false);
                    shadowTest = SessionState.GetBool(PendingKey + ".Shadows", false);
                    SessionState.SetBool(PendingKey + ".Shadows", false);
                    capsOnly = SessionState.GetBool(PendingKey + ".Caps", false);
                    SessionState.SetBool(PendingKey + ".Caps", false);
                    if (detailed) { ProfilerDriver.profileEditor = false; ProfilerDriver.enabled = true; }
                    Application.runInBackground = true;
                    oldVSync = QualitySettings.vSyncCount;
                    Application.logMessageReceived += OnLog;
                    EditorApplication.update += Tick;
                }
                else if (st == PlayModeStateChange.ExitingPlayMode && draws.Valid) Stop();
            };
        }

        // Which live lights are drawing shadows in range of the camera, and what they draw.
        static void Shadows()
        {
            Vector3 eye = Camera.main.transform.position;
            var rends = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off).ToList();
            sb.AppendLine($"  {rends.Count} renderers cast shadows; dust shown {Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Count(p => p.enabled)}");
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(l => l.enabled && l.intensity > 0 && l.shadows != LightShadows.None && l.lightmapBakeType != LightmapBakeType.Baked))
            {
                float d = Vector3.Distance(eye, l.transform.position);
                if (l.type != LightType.Directional && d > 50 + l.range) continue;
                var hit = l.type == LightType.Directional ? rends : rends.Where(r => r.bounds.SqrDistance(l.transform.position) < l.range * l.range).ToList();
                int sub = hit.Sum(r => r.sharedMaterials.Length), contrib = hit.Count(r => GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI));
                var top = hit.GroupBy(r => r.name).OrderByDescending(g => g.Sum(r => r.sharedMaterials.Length)).Take(4).Select(g => $"{g.Key} x{g.Count()} ({g.Sum(r => r.sharedMaterials.Length)} mats)");
                sb.AppendLine($"   {l.type} {l.lightmapBakeType} '{l.name}' < '{l.transform.parent?.name}' {d:0} m, range {l.range:0.#}, casters {hit.Count} ({contrib} static, {sub} materials): {string.Join(", ", top)}");
            }
        }

        // What the processor does in a frame, from the Profiler: an average over the sampled frames, and the worst one.
        static void Breakdown()
        {
            int last = ProfilerDriver.lastFrameIndex, first = Mathf.Max(ProfilerDriver.firstFrameIndex, last - SampleFrames + 1);
            if (last < 0) { sb.AppendLine("  (no profiler data)"); return; }
            var sum = new Dictionary<string, (float total, float self, int calls)>();
            float worst = 0; Dictionary<string, (float, float, int)> worstMap = null;
            int n = 0;
            for (int f = first; f <= last; f++)
                using (var v = ProfilerDriver.GetHierarchyFrameDataView(f, 0, UnityEditor.Profiling.HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, UnityEditor.Profiling.HierarchyFrameDataView.columnSelfTime, false))
                {
                    if (v == null || !v.valid) continue;
                    n++;
                    var map = new Dictionary<string, (float total, float self, int calls)>();
                    var stack = new Stack<int>(); stack.Push(v.GetRootItemID());
                    var kids = new List<int>();
                    while (stack.Count > 0)
                    {
                        int id = stack.Pop();
                        string name = v.GetItemName(id);
                        map.TryGetValue(name, out var m);
                        map[name] = (m.total + v.GetItemColumnDataAsFloat(id, UnityEditor.Profiling.HierarchyFrameDataView.columnTotalTime), m.self + v.GetItemColumnDataAsFloat(id, UnityEditor.Profiling.HierarchyFrameDataView.columnSelfTime), m.calls + (int)v.GetItemColumnDataAsFloat(id, UnityEditor.Profiling.HierarchyFrameDataView.columnCalls));
                        v.GetItemChildren(id, kids);
                        foreach (int k in kids) stack.Push(k);
                    }
                    foreach (var kv in map) { sum.TryGetValue(kv.Key, out var m); sum[kv.Key] = (m.total + kv.Value.total, m.self + kv.Value.self, m.calls + kv.Value.calls); }
                    if (v.frameTimeMs > worst) { worst = v.frameTimeMs; worstMap = map.ToDictionary(k => k.Key, k => (k.Value.total, k.Value.self, k.Value.calls)); }
                }
            if (n == 0) { sb.AppendLine("  (no profiler data)"); return; }
            sb.AppendLine($"  -- average of {n} frames: total / self ms, calls");
            foreach (var kv in sum.OrderByDescending(k => k.Value.total).Take(45)) sb.AppendLine($"     {kv.Value.total / n,7:0.00} {kv.Value.self / n,7:0.00} {kv.Value.calls / n,6}  {kv.Key}");
            sb.AppendLine("  -- by self time");
            foreach (var kv in sum.OrderByDescending(k => k.Value.self).Take(22)) sb.AppendLine($"     {kv.Value.self / n,7:0.00} {kv.Value.calls / n,6}  {kv.Key}");
            sb.AppendLine($"  -- worst frame {worst:0.0} ms, by self time");
            foreach (var kv in worstMap.OrderByDescending(k => k.Value.Item2).Take(10)) sb.AppendLine($"     {kv.Value.Item2,7:0.00} {kv.Value.Item3,6}  {kv.Key}");
        }

        [MenuItem("Tools/Out of Scale/Performance Test (Detailed)")]
        static void RunDetailed()
        {
            SessionState.SetBool(PendingKey + ".Detailed", true);
            Run();
        }

        [MenuItem("Tools/Out of Scale/Performance Test (Room Shadow Quality)")]
        static void RunShadows()
        {
            SessionState.SetBool(PendingKey + ".Shadows", true);
            Run();
        }

        [MenuItem("Tools/Out of Scale/Performance Test (Frame Cap Only)")]
        static void RunCaps()
        {
            SessionState.SetBool(PendingKey + ".Caps", true);
            Run();
        }

        [MenuItem("Tools/Out of Scale/Performance Test")]
        static void Run()
        {
            if (EditorApplication.isPlaying) return;
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, "running\n");
            SessionState.SetBool(PendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        static void OnLog(string msg, string trace, LogType type)
        {
            if ((type == LogType.Error || type == LogType.Exception) && errors++ < 5) sb.AppendLine("[console] " + msg.Split('\n')[0]);
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (EditorApplication.timeSinceStartup - startAt > 300) { Finish("stopped: took longer than 5 minutes"); return; }
            if (spot < 0)
            {
                if (EditorApplication.timeSinceStartup - startAt < 4.0) return;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
                setPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
                tris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
                casters = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Shadow Casters Count");
                dust = Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Where(p => p.enabled && p.name.Contains("Dust")).ToList();
                sb.AppendLine($"{dust.Count} dust systems, {dust.Sum(d => d.GetComponent<ParticleSystem>().particleCount)} motes alive, {Screen.width}x{Screen.height}");
                spot = 0; test = 0; if (capsOnly) { BeginCapTest(); return; } Go(); Set(true); return;
            }
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            frames++;
            if (capStep >= 0) { CapTick(); return; }
            FrameTimingManager.CaptureFrameTimings();
            if (frames < WarmFrames) return;
            // look a quarter turn further for each quarter of the samples
            var cam = Camera.main;
            if (cam != null) cam.transform.rotation = Quaternion.Euler(0, (frames - WarmFrames) * 4 / SampleFrames * 90f, 0);
            wall.Add(Time.unscaledDeltaTime * 1000f);
            if (FrameTimingManager.GetLatestTimings(1, timing) > 0)
            {
                cpu.Add((float)timing[0].cpuMainThreadFrameTime);
                if (timing[0].gpuFrameTime > 0) gpu.Add((float)timing[0].gpuFrameTime);
            }
            if (frames < WarmFrames + SampleFrames) return;

            sb.AppendLine($"  {Cases[test],-16} frame {Med(wall),6:0.0} ms  worst {wall.Max(),6:0.0}  main {Med(cpu),6:0.0}  gpu {Med(gpu),6:0.0}  draws {draws.LastValue}  setpass {setPass.LastValue}  tris {tris.LastValue / 1000}k  shadowcasters {casters.LastValue}");
            if (shadowTest ? test == 4 || test == 5 : test == 0) ScreenCapture.CaptureScreenshot($"Temp/ClaudeCommands/perf_room{RouteSteps[spot]}{(shadowTest ? "_" + Cases[test] : "")}.png");
            Set(false);
            if (detailed) { Breakdown(); Shadows(); }
            test++;
            if (test >= Cases.Length || detailed)
            {
                test = 0; spot++;
                if (spot >= RouteSteps.Length) { if (shadowTest) Finish("done"); else BeginCapTest(); return; }
                Go();
            }
            Set(true);
        }

        // Last: the frame rate cap itself, then a picture of the settings page.
        static int capStep = -1, oldCap, capFrame;
        static double capFrom;
        static bool capsOnly;
        static void BeginCapTest() { oldCap = GameSettings.FpsCap; capStep = 0; NextCap(); }
        static void NextCap()
        {
            if (capStep < 3) GameSettings.SetFpsCap(capStep);
            else
            {
                GameSettings.SetFpsCap(oldCap);
                var view = Object.FindObjectsByType<SettingsView>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                if (view == null) sb.AppendLine("no settings page in this scene");
                else
                {
                    for (var t = view.transform.parent; t != null; t = t.parent) { t.gameObject.SetActive(true); if (t.TryGetComponent(out CanvasGroup g)) g.alpha = 1f; }
                    view.GetComponent<UIPanel>().Show();
                }
            }
            frames = 0; wall.Clear();
        }
        static void CapTick()
        {
            if (capStep < 3)
            {
                if (frames < 15) { capFrom = Time.realtimeSinceStartupAsDouble; capFrame = Time.frameCount; return; }
                double secs = Time.realtimeSinceStartupAsDouble - capFrom;
                if (secs < 4.0) return;
                sb.AppendLine($"cap {GameSettings.FpsNames[capStep]}: {(Time.frameCount - capFrame) / secs:0.0} frames a second over {secs:0.0} s, vSync {QualitySettings.vSyncCount}, target {Application.targetFrameRate}");
                capStep++; NextCap(); return;
            }
            if (frames == 120) ScreenCapture.CaptureScreenshot("Temp/ClaudeCommands/perf_settings.png");
            if (frames < 130) return;
            capStep = -1;
            Finish("done");
        }

        static float Med(List<float> l) { if (l.Count == 0) return 0; var o = l.OrderBy(x => x).ToList(); return o[o.Count / 2]; }

        static void Go()
        {
            var pl = Object.FindAnyObjectByType<FPSController>();
            var reg = Object.FindAnyObjectByType<RoomRegistry>();
            var rm = reg.rooms.Where(r => r != null && r.routeOrder == RouteSteps[spot]).OrderByDescending(r => r.lamps.Count).FirstOrDefault();
            if (pl == null || rm == null) { sb.AppendLine($"room #{RouteSteps[spot]}: not found"); return; }
            var rb = pl.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            var cc = pl.GetComponent<CharacterController>(); if (cc != null) cc.enabled = false;
            pl.enabled = false;
            pl.transform.position = rm.volumes != null && rm.volumes.Count > 0 ? rm.volumes.OrderByDescending(v => v.size.x * v.size.z).First().center : rm.bounds.center;
            sb.AppendLine($"room #{RouteSteps[spot]} {rm.name}");
        }

        static void Set(bool on)
        {
            frames = on ? (test == 0 ? -60 : 0) : 0;   // longer settle after moving: lamps fade, shadows re-tier
            cpu.Clear(); gpu.Clear(); wall.Clear();
            if (shadowTest)
            {
                if (on) frames = test == 0 ? -60 : -50;   // a drop in quality waits half a second
                var mgr = Object.FindAnyObjectByType<RoomLightManager>();
                if (on && mgr != null && System.Enum.TryParse(Cases[test], out RoomLightManager.ShadowTier tier)) mgr.playerRoomShadows = tier;
                if (test != 7) return;
            }
            switch (shadowTest ? 2 : test)
            {
                case 1: if (on) dust = Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Where(p => p.enabled && p.name.Contains("Dust")).ToList();
                    foreach (var d in dust) if (d != null) d.enabled = !on; break;
                case 2:
                    if (on) { hiddenShadows.Clear(); foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.shadows != LightShadows.None && l.type != LightType.Directional) { hiddenShadows[l] = l.shadows; l.shadows = LightShadows.None; } }
                    else foreach (var kv in hiddenShadows) if (kv.Key != null) kv.Key.shadows = kv.Value;
                    break;
                case 3:
                    if (on) { hiddenLamps = Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(l => l.enabled && l.type != LightType.Directional).ToList(); sb.AppendLine($"  ({hiddenLamps.Count} lights on, {hiddenLamps.Count(l => l.shadows != LightShadows.None)} with shadows)"); foreach (var l in hiddenLamps) l.enabled = false; }
                    else foreach (var l in hiddenLamps) if (l != null) l.enabled = true;
                    break;
                case 4:
                    var cam = Camera.main;
                    if (cam != null) cam.GetUniversalAdditionalCameraData().renderPostProcessing = !on;
                    break;
            }
        }

        static void Stop()
        {
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            if (detailed) ProfilerDriver.enabled = false;
            QualitySettings.vSyncCount = oldVSync;
            draws.Dispose(); setPass.Dispose(); tris.Dispose(); casters.Dispose();
        }

        static void Finish(string how)
        {
            File.WriteAllText(ReportPath, how + $", console errors {errors}\n" + sb);
            if (draws.Valid) Stop(); else { EditorApplication.update -= Tick; Application.logMessageReceived -= OnLog; }
            EditorApplication.ExitPlaymode();
        }
    }
}
