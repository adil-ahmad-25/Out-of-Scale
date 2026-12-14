using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace OutOfScale
{
    // Play test for the opening. Mode 1: full run, then presses W A S D for the pop-up. Mode 2: holds Space to skip.
    // Writes Temp/Playtest/OpeningPlayTest_<mode>.txt and screenshots Temp/Captures/opening_*.png. Changes no scene.
    [InitializeOnLoad]
    public static class OpeningPlayTest
    {
        const string SKey = "OutOfScale.OpeningPlayTest.Mode";
        static int mode; static double t0, lastSample; static int shotIdx, keyIdx;
        static readonly StringBuilder sb = new StringBuilder();
        static OpeningDirector dir; static MovePrompt prompt; static FPSController player;
        static readonly double[] shots = { 0.5, 2.0, 3.4, 4.6, 5.3, 6.9, 7.9, 9.3, 10.9, 12.6, 14.2, 16.6 };
        static readonly Key[] wasd = { Key.W, Key.A, Key.S, Key.D };
        static bool spaceDown, escDone, escUp;

        static OpeningPlayTest()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s != PlayModeStateChange.EnteredPlayMode || SessionState.GetInt(SKey, 0) == 0) return;
                mode = SessionState.GetInt(SKey, 0);
                sb.Clear(); shotIdx = keyIdx = 0; t0 = EditorApplication.timeSinceStartup; lastSample = -1; spaceDown = escDone = escUp = false;
                dir = null; prompt = null; player = null;
                Application.logMessageReceived += OnLog; Application.runInBackground = true;
                EditorApplication.update += Tick;
            };
        }

        [MenuItem("Tools/Out of Scale/Test/Opening Play Test")] static void Full() => Begin(1);
        [MenuItem("Tools/Out of Scale/Test/Opening Skip Test")] static void SkipTest() => Begin(2);

        static void Begin(int m)
        {
            Directory.CreateDirectory("Temp/Playtest"); Directory.CreateDirectory("Temp/Captures");
            SessionState.SetInt(SKey, m);
            EditorApplication.EnterPlaymode();
        }

        static void OnLog(string m, string st, LogType t)
        {
            if (t != LogType.Log) sb.AppendLine($"[{Now():0.00}] {t}: {m.Split('\n')[0]}");
        }

        static double Now() => EditorApplication.timeSinceStartup - t0;

        static void Press(Key k, bool down)
        {
            if (Keyboard.current == null) return;
            var st = new KeyboardState();
            if (down) st.Press(k);
            if (spaceDown && k != Key.Space) st.Press(Key.Space);
            InputSystem.QueueStateEvent(Keyboard.current, st);
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { Done(); return; }
            double t = Now();
            if (dir == null)
            {
                dir = Object.FindAnyObjectByType<OpeningDirector>(FindObjectsInactive.Include);
                prompt = Object.FindAnyObjectByType<MovePrompt>(FindObjectsInactive.Include);
                player = Object.FindAnyObjectByType<FPSController>();
                if (player != null)
                {
                    var cc = player.GetComponent<CapsuleCollider>();
                    var b = cc.bounds; float r = cc.radius * player.transform.lossyScale.x;
                    var hits = Physics.OverlapCapsule(new Vector3(b.center.x, b.min.y + r, b.center.z), new Vector3(b.center.x, b.max.y - r, b.center.z), r, ~0, QueryTriggerInteraction.Ignore)
                        .Where(c => !c.transform.IsChildOf(player.transform)).Select(c => c.name + (c.attachedRigidbody != null ? "(rb)" : "") + " L" + LayerMask.LayerToName(c.gameObject.layer));
                    sb.AppendLine($"capsule centre {b.center:F2} r {r:0.00} h {b.size.y:0.00}; overlaps: {string.Join(", ", hits)}");
                    var near = Physics.OverlapCapsule(new Vector3(b.center.x, b.min.y + r, b.center.z), new Vector3(b.center.x, b.max.y - r, b.center.z), r + 0.4f, ~0, QueryTriggerInteraction.Collide)
                        .Where(c => !c.transform.IsChildOf(player.transform))
                        .Select(c => $"{c.name}[{c.GetType().Name}{(c.isTrigger ? ",trig" : "")}{(c is MeshCollider mc ? (mc.convex ? ",convex" : ",concave") : "")}] closest {Vector3.Distance(c.ClosestPoint(b.center), b.center):0.00} bounds {c.bounds.center:F2}/{c.bounds.size:F2}");
                    sb.AppendLine("near: " + string.Join(" | ", near));
                    sb.AppendLine("own colliders: " + string.Join(", ", player.GetComponentsInChildren<Collider>(true).Select(c => c.name + "[" + c.GetType().Name + (c.isTrigger ? ",trig" : "") + (c.enabled ? "" : ",off") + "]")));
                }
                if (dir != null)
                    sb.AppendLine($"found director: running={dir.Running} enabled={dir.enabled} asset={(dir.director != null ? dir.director.playableAsset?.name : "none")}");
            }

            if ((t - lastSample >= 0.25 || (t > 12.0 && t < 13.2)) && dir != null)
            {
                lastSample = t;
                var cam = player != null ? player.cameraHolder : null;
                string camS = cam != null ? $"cam {cam.position:F2} rot {cam.eulerAngles:F1} local {cam.localPosition:F2} body {player.transform.position:F2} rb {player.GetComponent<Rigidbody>().position:F2} kin {player.GetComponent<Rigidbody>().isKinematic} vel {player.GetComponent<Rigidbody>().linearVelocity:F2} f{Time.frameCount}" : "no cam";
                sb.AppendLine($"t={t:0.00} dirT={(dir.director != null ? dir.director.time : -1):0.00} running={dir.Running} eye={dir.eyeOpen:0.00} blur={dir.blur:0.00} " +
                              $"cut={PauseMenu.InCutscene} fps={(player != null && player.enabled)} {camS} " +
                              $"prompt={(prompt != null ? (prompt.gameObject.activeInHierarchy ? (prompt.GetComponent<Canvas>().enabled ? "shown a=" + prompt.GetComponent<CanvasGroup>().alpha.ToString("0.00") : "hidden") : "gone") : "none")}");
            }

            if (shotIdx < shots.Length && t >= shots[shotIdx])
            {
                ScreenCapture.CaptureScreenshot($"Temp/Captures/opening{(mode == 2 ? "_skip" : "")}_{shots[shotIdx]:0.0}s.png");
                shotIdx++;
            }

            if (mode == 1)
            {
                // W A S D, one every 0.5 s from 14.6 s, each held 0.2 s
                double k0 = 14.6 + keyIdx / 2 * 0.5;
                if (keyIdx < 8 && t >= k0 + (keyIdx % 2) * 0.2)
                {
                    Press(wasd[keyIdx / 2], keyIdx % 2 == 0);
                    if (keyIdx % 2 == 0) sb.AppendLine($"[{t:0.00}] pressed {wasd[keyIdx / 2]}");
                    keyIdx++;
                }
                if (!escDone && t >= 17.0) { escDone = true; Press(Key.Escape, true); sb.AppendLine($"[{t:0.00}] pressed Esc (paused={PauseMenu.IsPaused} ts={Time.timeScale})"); }
                if (escDone && !escUp && t >= 17.15) { escUp = true; Press(Key.Escape, false); }
                if (t >= 18.8) Finish();
            }
            else
            {
                if (!spaceDown && t >= 2.0 && t < 3.0) { spaceDown = true; Press(Key.Space, true); sb.AppendLine($"[{t:0.00}] Space down"); }
                if (spaceDown && t >= 3.6) { spaceDown = false; Press(Key.Space, false); sb.AppendLine($"[{t:0.00}] Space up"); }
                if (t >= 5.5) Finish();
            }
        }

        static void Finish()
        {
            sb.AppendLine($"end: running={dir?.Running} cut={PauseMenu.InCutscene} fps={(player != null && player.enabled)} " +
                          $"playerPos={(player != null ? player.transform.position.ToString("F2") : "-")} prompt={(prompt != null ? prompt.gameObject.activeInHierarchy.ToString() : "none")}");
            Done();
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        }

        static void Done()
        {
            Application.logMessageReceived -= OnLog;
            EditorApplication.update -= Tick;
            if (SessionState.GetInt(SKey, 0) != 0)
                File.WriteAllText($"Temp/Playtest/OpeningPlayTest_{mode}.txt", sb.ToString());
            SessionState.SetInt(SKey, 0);
        }
    }
}
