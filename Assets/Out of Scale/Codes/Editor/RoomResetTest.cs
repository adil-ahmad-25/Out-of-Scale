using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Tools > Out of Scale > Debug > Room Reset Test
    // Enters Play, solves a socket in one room and upsets another room, presses Restart from the pause and You Died
    // pages, and checks: only the current room went back, earlier progress stayed, the player stands at a checkpoint
    // and the game runs. Leaves Play mode and writes Temp/ClaudeCommands/RoomResetTest.report. Saves nothing.
    [InitializeOnLoad]
    public static class RoomResetTest
    {
        const string Key = "OutOfScale.RoomResetTest.Running";
        const string ReportPath = "Temp/ClaudeCommands/RoomResetTest.report";
        static readonly StringBuilder sb = new StringBuilder();
        static readonly List<string> errors = new List<string>();
        static IEnumerator steps;
        static double resumeAt;

        static RoomResetTest()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
                sb.Clear(); errors.Clear(); steps = Steps(); resumeAt = 0;
                Application.logMessageReceived += OnLog;
                EditorApplication.update += Tick;
            };
        }

        [MenuItem("Tools/Out of Scale/Debug/Room Reset Test")]
        static void Run()
        {
            SessionState.SetBool(Key, true);
            File.WriteAllText(ReportPath, "running");
            EditorApplication.EnterPlaymode();
        }

        static void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception) errors.Add(msg.Split('\n')[0] + " @ " + (stack ?? "").Split('\n').FirstOrDefault(l => l.Contains("Assets/")));
            else if (msg.StartsWith("Room reset")) sb.AppendLine("  log: " + msg);
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { Finish(); return; }
            if (EditorApplication.timeSinceStartup < resumeAt) return;
            if (PauseMenu.PromptOpen) PauseMenu.ReleasePrompt();
            bool more;
            try { more = steps.MoveNext(); }
            catch (System.Exception e) { sb.AppendLine("TEST FAILED TO RUN: " + e); more = false; }
            if (more) { resumeAt = EditorApplication.timeSinceStartup + (steps.Current is float f ? f : 0.1f); return; }
            Finish();
            EditorApplication.ExitPlaymode();
        }

        static void Check(string what, bool ok) => sb.AppendLine((ok ? "PASS " : "FAIL ") + what);

        static IEnumerator Steps()
        {
            double limit = EditorApplication.timeSinceStartup + 60;
            yield return 2f;
            while (PauseMenu.InCutscene && EditorApplication.timeSinceStartup < limit) yield return 0.5f;
            Check("opening finished", !PauseMenu.InCutscene);

            var player = Object.FindAnyObjectByType<FPSController>();
            var body = player.GetComponent<Rigidbody>();
            var pause = Object.FindAnyObjectByType<PauseMenu>();
            var checkpoints = Object.FindObjectsByType<Checkpoint>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            void GoTo(Vector3 p) { body.position = p; player.transform.position = p; body.linearVelocity = Vector3.zero; }

            var door = Object.FindObjectsByType<SocketDoor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .First(d => d.door != null && d.sockets.Length > 0 && d.sockets.All(s => s != null && s.requiredObject != null));
            Vector3 a = checkpoints.OrderBy(c => (c.transform.position - door.door.position).sqrMagnitude).First().transform.position;
            Vector3 b = checkpoints.Select(c => c.transform.position).OrderBy(p => (p - a).sqrMagnitude).First(p => (p - a).magnitude > 12f);
            sb.AppendLine($"room A {a}, socket door {door.name} with {door.sockets.Length} socket(s); room B {b}");

            GoTo(a); yield return 1.5f;
            var loose = door.sockets.Select(s => s.requiredObject.transform).Distinct().ToList();
            var before = loose.Select(t => (t.position, t.rotation, t.localScale, t.parent, t.GetComponent<Rigidbody>().isKinematic)).ToList();
            Quaternion closed = door.door.rotation;
            void Solve()
            {
                foreach (var s in door.sockets)
                {
                    var t = s.requiredObject.transform;
                    t.localScale = Vector3.one * s.targetScale;
                    t.position = s.snapPoint.position;
                    var rb = t.GetComponent<Rigidbody>();
                    if (rb) rb.position = t.position;
                }
            }
            bool Restored() => loose.Select((t, i) => Vector3.Distance(t.position, before[i].position) < 0.3f && t.localScale == before[i].localScale
                && t.parent == before[i].parent && t.GetComponent<Rigidbody>().isKinematic == before[i].isKinematic).All(x => x);

            // 1. Solve the room, then Restart from the pause menu
            Solve(); yield return 3f;
            Check("sockets solved and door opened", door.sockets.All(s => s.IsSolved) && Quaternion.Angle(door.door.rotation, closed) > 20f);
            GoTo(a + Vector3.up * 0.1f); pause.Pause(); yield return 0.5f; pause.Restart(); yield return 1.5f;
            Check("Restart: game running", Time.timeScale == 1f && !PauseMenu.IsPaused);
            Check("Restart: sockets empty again", door.sockets.All(s => !s.IsSolved));
            Check($"Restart: door closed again ({Quaternion.Angle(door.door.rotation, closed):0.0} deg off)", Quaternion.Angle(door.door.rotation, closed) < 1f);
            Check("Restart: objects back in place", Restored());
            for (int i = 0; i < loose.Count; i++) sb.AppendLine($"   {loose[i].name}: {Vector3.Distance(loose[i].position, before[i].position):0.00} m off, scale {loose[i].localScale.x:0.00}/{before[i].localScale.x:0.00}, kinematic {loose[i].GetComponent<Rigidbody>().isKinematic}/{before[i].isKinematic}");
            Check($"Restart: player at checkpoint ({Vector3.Distance(player.transform.position, a):0.0} m)", Vector3.Distance(player.transform.position, a) < 2f);

            // 2. Solve it again (proves the reset room still works), go on to room B, upset something, die there
            Solve(); yield return 3f;
            Check("room can be solved again", door.sockets.All(s => s.IsSolved) && Quaternion.Angle(door.door.rotation, closed) > 20f);
            GoTo(b); yield return 1.5f;
            var other = Object.FindObjectsByType<ResizableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(r => r.enabled && r.allowScaling && !loose.Contains(r.transform) && !r.GetComponent<LightRevealObject>())
                .OrderBy(r => (r.transform.position - b).sqrMagnitude).First();
            var at = other.transform.position; var size = other.transform.localScale; float mass = other.GetComponent<Rigidbody>().mass;
            for (int i = 0; i < 20; i++) { other.Grow(); yield return 0.03f; }
            other.transform.position = at + Vector3.up * 1f; other.GetComponent<Rigidbody>().position = at + Vector3.up * 1f;
            yield return 0.1f;
            sb.AppendLine($"   {other.name}: grown {size.x:0.00} -> {other.transform.localScale.x:0.00}, mass {mass:0.0} -> {other.GetComponent<Rigidbody>().mass:0.0}");
            Check("object was changed", other.transform.localScale != size);
            PauseMenu.Die(); yield return 1f;
            Check("You Died froze the game", PauseMenu.IsDead && Time.timeScale == 0f);
            pause.Restart(); yield return 1.5f;
            Check("Retry: game running", Time.timeScale == 1f && !PauseMenu.IsDead && !PauseMenu.IsPaused);
            Check($"Retry: object back ({Vector3.Distance(other.transform.position, at):0.00} m off)", Vector3.Distance(other.transform.position, at) < 0.3f
                && other.transform.localScale == size && Mathf.Approximately(other.GetComponent<Rigidbody>().mass, mass));
            Check($"Retry: player at checkpoint B ({Vector3.Distance(player.transform.position, b):0.0} m)", Vector3.Distance(player.transform.position, b) < 2f);
            Check("Retry: room A still solved, door still open", door.sockets.All(s => s.IsSolved) && Quaternion.Angle(door.door.rotation, closed) > 20f);
        }

        static void Finish()
        {
            if (!SessionState.GetBool(Key, false)) return;
            SessionState.SetBool(Key, false);
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            sb.AppendLine($"console errors: {errors.Count}");
            foreach (var g in errors.GroupBy(e => e).Take(15)) sb.AppendLine($"  {g.Count()}x {g.Key}");
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
