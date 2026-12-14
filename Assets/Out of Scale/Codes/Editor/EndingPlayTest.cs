using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Temporary play test: ending cutscene (mode 1 full run, mode 2 Esc at 12 s) and main menu Credits page (mode 3).
    // Writes Temp/Playtest/EndingPlayTest_<mode>.txt and screenshots Temp/Captures/ending_*.png. Changes no scene.
    [InitializeOnLoad]
    public static class EndingPlayTest
    {
        const string SKey = "OutOfScale.EndingPlayTest.Mode";
        static int mode; static double t0; static int frames; static int next;
        static StringBuilder sb = new StringBuilder();
        static EndingDirector dir; static Transform litf, doors, cam, look; static GameObject player; static Volume vig;
        static float camBefore, doorBefore, litfBefore; static Quaternion camQ0, doorQ0;
        static double lastSample; static bool esc4Done, esc12Done, esc16Done; static double escRelease;
        static readonly double[] shots = { 0.5, 1.5, 2.5, 5.5, 7.5, 11.5, 16 };
        static int shotIdx;
        // menu
        static int mstep; static double mAt;

        static EndingPlayTest()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.EnteredPlayMode && SessionState.GetInt(SKey, 0) != 0)
                {
                    mode = SessionState.GetInt(SKey, 0); frames = 0; sb.Clear(); shotIdx = 0; next = 0; mstep = 0;
                    esc4Done = esc12Done = esc16Done = false; t0 = 0;
                    Application.logMessageReceived += OnLog; Application.runInBackground = true;
                    EditorApplication.update += Tick;
                }
                if (s == PlayModeStateChange.EnteredEditMode && SessionState.GetInt(SKey, 0) == 0 && SessionState.GetString(SKey + "Restore", "") != "")
                {
                    string p = SessionState.GetString(SKey + "Restore", ""); SessionState.SetString(SKey + "Restore", "");
                    EditorSceneManager.OpenScene(p, OpenSceneMode.Single);
                }
            };
        }

        static void OnLog(string m, string st, LogType t)
        {
            if (t == LogType.Log) { if (m.Contains("Esc") || m.Contains("Ending")) sb.AppendLine($"[{Now():0.00}] LOG {m.Split('\n')[0]}"); return; }
            sb.AppendLine($"[{Now():0.00}] {t}: {m.Split('\n')[0]}");
        }
        static double Now() => t0 > 0 ? EditorApplication.timeSinceStartup - t0 : -1;

        [MenuItem("Tools/Out of Scale/Test/Ending Play Test Full")] static void Full() => Start(1, null);
        [MenuItem("Tools/Out of Scale/Test/Ending Play Test Esc12")] static void Esc12() => Start(2, null);
        [MenuItem("Tools/Out of Scale/Test/Menu Credits Play Test")] static void Menu() => Start(3, "Assets/Out of Scale/MainMenuV2.unity");

        static void Start(int m, string openScene)
        {
            Directory.CreateDirectory("Temp/Playtest"); Directory.CreateDirectory("Temp/Captures");
            if (openScene != null)
            {
                string cur = SceneManager.GetActiveScene().path;
                if (SceneManager.GetActiveScene().isDirty) { File.WriteAllText("Temp/Playtest/EndingPlayTest_3.txt", "aborted: scene dirty"); return; }
                SessionState.SetString(SKey + "Restore", cur);
                EditorSceneManager.OpenScene(openScene, OpenSceneMode.Single);
            }
            SessionState.SetInt(SKey, m);
            EditorApplication.EnterPlaymode();
        }

        static T F<T>(object o, string n) => (T)o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);

        static void Finish()
        {
            Application.logMessageReceived -= OnLog;
            EditorApplication.update -= Tick;
            File.WriteAllText($"Temp/Playtest/EndingPlayTest_{mode}.txt", sb.ToString());
            SessionState.SetInt(SKey, 0);
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        }

        static void Press(Key k)
        {
            if (Keyboard.current == null) { sb.AppendLine("no keyboard"); return; }
            var st = new KeyboardState(); st.Press(k);
            InputSystem.QueueStateEvent(Keyboard.current, st);
            escRelease = EditorApplication.timeSinceStartup + 0.15;
        }

        static void Shot(string n) { ScreenCapture.CaptureScreenshot($"Temp/Captures/{n}.png"); }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { Finish(); return; }
            frames++;
            if (escRelease > 0 && EditorApplication.timeSinceStartup > escRelease && Keyboard.current != null)
            { InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState()); escRelease = 0; }
            if (mode == 3) { MenuTick(); return; }
            if (frames < 90) return;
            if (frames == 90)
            {
                dir = Object.FindFirstObjectByType<EndingDirector>();
                var trig = Object.FindFirstObjectByType<EndingTrigger>();
                player = GameObject.FindGameObjectWithTag("Player");
                litf = trig.transform;
                doors = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(t => t.name == "Lift_Doors");
                look = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(t => t.name == "EndingLookTarget");
                cam = Camera.main.transform;
                vig = Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(v => v.name.Contains("Ending Vignette"));
                camQ0 = cam.rotation; doorQ0 = doors.rotation; litfBefore = litf.position.y;
                sb.AppendLine($"before: litf {litf.position} (name {litf.name}) doors {doors.name} rot {doors.eulerAngles} pos {doors.position}; cam rot {cam.eulerAngles} fwd {cam.forward}; look {look.position}; vignette {(vig ? vig.name + " w=" + vig.weight : "NOT FOUND")}; inCutscene {PauseMenu.InCutscene}; player {player.transform.position} parent {player.transform.parent?.name}");
                var col = trig.GetComponents<Collider>().FirstOrDefault(c => c.isTrigger);
                sb.AppendLine($"trigger collider {(col ? col.GetType().Name + " bounds " + col.bounds : "none")}");
                Vector3 to = col ? col.bounds.center : litf.position;
                var cc = player.GetComponent<CharacterController>(); if (cc) cc.enabled = false;
                var rb = player.GetComponent<Rigidbody>();
                player.transform.position = to; if (rb) { rb.position = to; rb.linearVelocity = Vector3.zero; }
                if (cc) cc.enabled = true;
                sb.AppendLine($"teleported player to {to}");
                t0 = EditorApplication.timeSinceStartup; lastSample = -1;
                return;
            }
            double t = Now();
            if (t - lastSample >= 0.5)
            {
                lastSample = t;
                var ov = dir.blackOverlay; var eh = dir.escHint;
                var pl = player.transform;
                sb.AppendLine($"t={t:0.0} dirState={dir.director.state} dirTime={dir.director.time:0.00} started={F<bool>(dir,"started")} cutscene={PauseMenu.InCutscene} paused={PauseMenu.IsPaused} fps={(player.GetComponent<FPSController>().enabled)} parent={pl.parent?.name} pPos={pl.position} litfY={litf.position.y:0.000} doorsRotY={doors.eulerAngles.y:0.0} doorsY={doors.position.y:0.00} camRot={cam.eulerAngles} angToLook={Vector3.Angle(cam.forward,(look.position-cam.position)):0.0} vig={(vig?vig.weight:-1):0.00} overlay={(ov?ov.alpha:-1):0.00} hint={(eh?eh.alpha:-1):0.00} credits={(dir.credits&&dir.credits.IsRunning)} scene={SceneManager.GetActiveScene().name} ts={Time.timeScale} fr={Time.frameCount} ut={Time.unscaledTime:0.0} focus={UnityEditorInternal.InternalEditorUtility.isApplicationActive} editorPaused={EditorApplication.isPaused}");
            }
            if (mode == 1)
            {
                if (shotIdx < shots.Length && t >= shots[shotIdx]) { Shot($"ending_{shots[shotIdx]:0.0}s"); sb.AppendLine($"shot at t={t:0.00}"); shotIdx++; }
                if (!esc4Done && t >= 4) { esc4Done = true; Press(Key.Escape); sb.AppendLine($"Esc pressed at t={t:0.0}"); }
                if (esc4Done && !esc12Done && t >= 4.5) { esc12Done = true; sb.AppendLine($"after Esc@4: paused={PauseMenu.IsPaused} timeScale={Time.timeScale} returning={F<bool>(dir,"returning")} scene={SceneManager.GetActiveScene().name}"); }
                if (t >= 16.6 && !esc16Done) { esc16Done = true; Press(Key.Escape); sb.AppendLine($"Esc pressed at t={t:0.0} (after credits started)"); }
                if (t >= 18.5) { sb.AppendLine($"end: returning={F<bool>(dir,"returning")} scene={SceneManager.GetActiveScene().name}"); Finish(); }
            }
            else
            {
                if (!esc12Done && t >= 12) { esc12Done = true; Press(Key.Escape); sb.AppendLine($"Esc pressed at t={t:0.0}"); }
                if (t >= 15) { sb.AppendLine($"end: returning={F<bool>(dir,"returning")} scene={SceneManager.GetActiveScene().name}"); Finish(); }
            }
        }

        static void MenuTick()
        {
            if (frames < 150) return;
            var mm = Object.FindFirstObjectByType<MainMenu>();
            var roll = Object.FindFirstObjectByType<CreditsRoll>(FindObjectsInactive.Include);
            if (mstep == 0)
            {
                sb.AppendLine($"menu {(mm ? "found" : "NOT FOUND")}, roll {(roll ? "found" : "none")}");
                Shot("menu_home"); mAt = EditorApplication.timeSinceStartup + 1; mstep = 1; return;
            }
            if (EditorApplication.timeSinceStartup < mAt) return;
            if (mstep == 1) { mm.OpenCredits(); sb.AppendLine("OpenCredits invoked"); mAt = EditorApplication.timeSinceStartup + 1.0; mstep = 2; return; }
            if (mstep == 2) { sb.AppendLine($"1s: roll running={roll.IsRunning} scrollY={roll.scroll.anchoredPosition.y:0.0}"); mAt = EditorApplication.timeSinceStartup + 2; mstep = 3; return; }
            if (mstep == 3) { sb.AppendLine($"3s: roll running={roll.IsRunning} scrollY={roll.scroll.anchoredPosition.y:0.0}"); Shot("menu_credits"); mAt = EditorApplication.timeSinceStartup + 1.5; mstep = 4; return; }
            if (mstep == 4) { sb.AppendLine($"4.5s: scrollY={roll.scroll.anchoredPosition.y:0.0}"); mm.Back(); sb.AppendLine("Back invoked"); mAt = EditorApplication.timeSinceStartup + 1.2; mstep = 5; return; }
            if (mstep == 5) { Shot("menu_home_after"); sb.AppendLine($"after back: roll running={roll.IsRunning} scrollY={roll.scroll.anchoredPosition.y:0.0}"); mAt = EditorApplication.timeSinceStartup + 0.5; mstep = 6; return; }
            if (mstep == 6) Finish();
        }
    }
}
