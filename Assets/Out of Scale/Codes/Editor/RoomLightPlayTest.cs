using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Play-mode test of the Room Light Manager. Enters Play, moves the player (kinematic) to rooms along the
    // spawn route, waits for fades / hysteresis, and records which rooms are lit and which lamps are on.
    // Also tests 5 rooms lit and Nearby mode. Leaves Play mode. Changes nothing in the scene.
    // Report: Temp/ClaudeCommands/RoomLightPlayTest.report
    [InitializeOnLoad]
    public static class RoomLightPlayTest
    {
        const string PendingKey = "OutOfScale.RoomLightPlayTest.Pending";
        const string ReportPath = "Temp/ClaudeCommands/RoomLightPlayTest.report";
        const float Settle = 1.6f;   // > hysteresis 0.5 + fade 0.3 + tick 0.2

        struct Step { public int routeStep; public int roomsLit; public RoomLightManager.LitMode mode; }

        static readonly Step[] Steps =
        {
            new Step { routeStep = 0, roomsLit = 3, mode = RoomLightManager.LitMode.Route },
            new Step { routeStep = 5, roomsLit = 3, mode = RoomLightManager.LitMode.Route },
            new Step { routeStep = 10, roomsLit = 3, mode = RoomLightManager.LitMode.Route },
            new Step { routeStep = 15, roomsLit = 3, mode = RoomLightManager.LitMode.Route },
            new Step { routeStep = 21, roomsLit = 3, mode = RoomLightManager.LitMode.Route },
            new Step { routeStep = 10, roomsLit = 5, mode = RoomLightManager.LitMode.Route },
            new Step { routeStep = 10, roomsLit = 1, mode = RoomLightManager.LitMode.Route },
            new Step { routeStep = 10, roomsLit = 3, mode = RoomLightManager.LitMode.Nearby },
        };

        static int step = -1;
        static double startAt;
        static float stepGameTime; static int stepFrame;
        static readonly StringBuilder sb = new StringBuilder();
        static int errors;
        static bool anyFail;

        static RoomLightPlayTest()
        {
            EditorApplication.playModeStateChanged += st =>
            {
                if (st == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
                {
                    step = -1; errors = 0; anyFail = false; sb.Clear();
                    startAt = EditorApplication.timeSinceStartup;
                    Application.logMessageReceived += OnLog;
                    EditorApplication.update += Tick;
                }
            };
        }

        [MenuItem("Tools/Out of Scale/Lighting/Room Lights/Play Test Route Lighting")]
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
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                errors++;
                if (errors <= 5) sb.AppendLine($"  [console {type}] {msg.Split('\n')[0]}");
            }
        }

        static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (step == -1)
            {
                if (now - startAt < 2.0) return;   // let the scene start
                step = 0; Mark();
                if (!Begin(0)) { Finish("failed: setup"); return; }
                return;
            }
            // wait on game frames and game time (the editor throttles Play mode when its window is in the background)
            if (Time.frameCount - stepFrame < 40 || Time.unscaledTime - stepGameTime < Settle) return;
            Record(step);
            step++;
            if (step >= Steps.Length) { Finish(anyFail ? "done: SOME CHECKS FAILED" : "done: all checks passed"); return; }
            Mark();
            Begin(step);
        }

        static void Mark() { stepFrame = Time.frameCount; stepGameTime = Time.unscaledTime; }

        static RoomLightManager Mgr() => Object.FindAnyObjectByType<RoomLightManager>();
        static FPSController Player() => Object.FindAnyObjectByType<FPSController>();

        static bool Begin(int i)
        {
            var mgr = Mgr(); var pl = Player();
            if (mgr == null || pl == null || mgr.registry == null) { sb.AppendLine("no manager / player / registry in play"); return false; }
            var s = Steps[i];
            var reg = mgr.registry;
            int room = Enumerable.Range(0, reg.rooms.Count).Where(r => reg.rooms[r].routeOrder == s.routeStep && !reg.rooms[r].routeFromNearest)
                                 .OrderByDescending(r => reg.rooms[r].lamps.Count).DefaultIfEmpty(-1).First();
            if (room < 0) { sb.AppendLine($"step {i}: no room at route #{s.routeStep}"); return true; }
            var rm = reg.rooms[room];
            Vector3 p = rm.volumes != null && rm.volumes.Count > 0 ? rm.volumes.OrderByDescending(v => v.size.x * v.size.z).First().center : rm.bounds.center;
            var rb = pl.GetComponent<Rigidbody>();
            if (rb) { rb.isKinematic = true; rb.position = p; }
            pl.transform.position = p;
            Physics.SyncTransforms();
            mgr.mode = s.mode;
            mgr.SetRoomsLit(s.roomsLit);
            mgr.RefreshLights();   // snap so each step starts clean
            return true;
        }

        static void Record(int i)
        {
            var mgr = Mgr(); var s = Steps[i];
            var reg = mgr.registry;
            var lit = new List<int>();
            mgr.GetLitRooms(lit);
            int cur = mgr.CurrentRoom;
            string N(int r) => r < 0 ? "none" : $"{reg.rooms[r].name.Split('(')[0].Trim()} #{reg.rooms[r].routeOrder}";
            sb.AppendLine($"\nSTEP {i + 1}: player at route #{s.routeStep}, rooms lit {s.roomsLit}, mode {s.mode}");
            sb.AppendLine($"  player room: {N(cur)}   (frames {Time.frameCount - stepFrame}, game time {Time.unscaledTime - stepGameTime:0.0}s, player at {Player().transform.position:F1})");
            sb.AppendLine($"  lit (rank order): {string.Join("  ->  ", lit.Select((r, k) => k == 0 ? N(r) : $"{N(r)} ({Rel(reg, r, cur, s.mode)})"))}");

            var on = Enumerable.Range(0, reg.rooms.Count).Where(mgr.IsRoomOn).ToList();
            var managed = reg.rooms.SelectMany(r => r.lamps).Where(l => l).SelectMany(l => l.GetComponentsInChildren<Light>(true))
                                   .Where(l => l.lightmapBakeType != LightmapBakeType.Baked && l.type != LightType.Rectangle && l.type != LightType.Disc).Distinct().ToList();
            int lightsOn = managed.Count(l => l.enabled && l.intensity > 0f);
            int shadowed = managed.Count(l => l.enabled && l.shadows != LightShadows.None);
            sb.AppendLine($"  rooms with lamps on: {on.Count}; managed lights on: {lightsOn} / {managed.Count}; with live shadows: {shadowed}");

            var checks = new List<string>();
            Check(checks, "player's room is ranked first", lit.Count > 0 && lit[0] == cur);
            Check(checks, $"{Mathf.Min(s.roomsLit, reg.rooms.Count)} rooms lit", lit.Count == Mathf.Min(s.roomsLit, reg.rooms.Count));
            Check(checks, "exactly the lit rooms have lamps on", on.OrderBy(x => x).SequenceEqual(lit.OrderBy(x => x)));
            if (s.mode == RoomLightManager.LitMode.Route && s.roomsLit >= 3 && cur >= 0)
            {
                int c = reg.rooms[cur].routeOrder;
                bool hasAfter = reg.rooms.Any(r => r.routeOrder > c), hasBefore = reg.rooms.Any(r => r.routeOrder >= 0 && r.routeOrder < c);
                bool litAfter = lit.Skip(1).Any(r => reg.rooms[r].routeOrder > c), litBefore = lit.Skip(1).Any(r => reg.rooms[r].routeOrder < c);
                Check(checks, "a room after is lit (if one exists)", !hasAfter || litAfter);
                Check(checks, "a room before is lit (if one exists)", !hasBefore || litBefore);
            }
            sb.AppendLine("  checks: " + string.Join(", ", checks));
        }

        static string Rel(RoomRegistry reg, int r, int cur, RoomLightManager.LitMode mode)
        {
            if (cur < 0) return "";
            int d = reg.rooms[r].routeOrder - reg.rooms[cur].routeOrder;
            return d > 0 ? $"after +{d}" : d < 0 ? $"before {d}" : "same step";
        }

        static void Check(List<string> list, string name, bool ok)
        {
            if (!ok) anyFail = true;
            list.Add((ok ? "PASS " : "FAIL ") + name);
        }

        static void Finish(string result)
        {
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            SessionState.SetBool(PendingKey, false);
            sb.Insert(0, result + $"\nconsole errors during test: {errors}\n");
            File.WriteAllText(ReportPath, sb.ToString());
            EditorApplication.ExitPlaymode();
        }
    }
}
