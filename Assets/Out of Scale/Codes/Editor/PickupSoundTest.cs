using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace OutOfScale
{
    // Play test for taking the Size Gun and the Ultra Glove: skips the opening, stands the player at each podium,
    // presses E, and records which pick-up clip starts and how the tutorial pop-up fades in.
    // Writes Temp/Playtest/PickupSoundTest.txt. Changes no scene.
    [InitializeOnLoad]
    public static class PickupSoundTest
    {
        const string SKey = "OutOfScale.PickupSoundTest";
        const string Report = "Temp/Playtest/PickupSoundTest.txt";
        static readonly string[] podiums = { "Podium", "Podium (1)" };
        static readonly string[] clips = { "gun_equip", "glove_equip" };
        static readonly StringBuilder sb = new StringBuilder();
        static readonly HashSet<string> heard = new HashSet<string>();
        static readonly HashSet<string> logged = new HashSet<string>();   // one line per kind of warning
        static int step, item, lastFrame, sampled, tries;
        static double next;
        static string lastState;
        static InputSettings.EditorInputBehaviorInPlayMode oldEditorInput;
        static InputSettings.BackgroundBehavior oldBackground;
        static GameObject player;
        static TriggerPressEEnabler podium;

        static PickupSoundTest()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(SKey, false)) return;
                sb.Clear(); heard.Clear(); logged.Clear(); step = item = sampled = tries = 0; lastFrame = -1; player = null;
                next = EditorApplication.timeSinceStartup + 2.0;
                Application.runInBackground = true;
                // Simulated keys must reach the game even when Unity is not the focused window (put back in Done)
                oldEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
                oldBackground = InputSystem.settings.backgroundBehavior;
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                lastState = null;
                Application.logMessageReceived += OnLog;
                EditorApplication.update += Tick;
            };
        }

        [MenuItem("Tools/Out of Scale/Test/Pickup Sound Test")]
        static void Run()
        {
            Directory.CreateDirectory("Temp/Playtest");
            if (File.Exists(Report)) File.Delete(Report);
            SessionState.SetBool(SKey, true);
            EditorApplication.EnterPlaymode();
        }

        static void OnLog(string m, string st, LogType t)
        {
            if (t != LogType.Log && logged.Add(m.Split('\'')[0])) sb.AppendLine($"  {t}: {m.Split('\n')[0]}");
        }

        static void Press(params Key[] keys)
        {
            if (Keyboard.current != null) InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(keys));
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { Done(); return; }

            foreach (var a in Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (a.isPlaying && a.clip != null && clips.Contains(a.clip.name) && heard.Add(a.clip.name + step))
                    sb.AppendLine($"  PLAYING {a.clip.name} volume {a.volume:0.00} listenerPaused {AudioListener.pause} frame {Time.frameCount}");

            // The pop-up's opacity on the first frames it is visible
            if (sampled < 12 && step % 10 >= 5 && Time.frameCount != lastFrame)
            {
                lastFrame = Time.frameCount;
                foreach (var c in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (c.enabled && c.name.StartsWith("ControlPrompt") && c.TryGetComponent(out CanvasGroup g))
                    { sb.AppendLine($"  popup {c.name} alpha {g.alpha:0.00} (frame {Time.frameCount}, dt {Time.unscaledDeltaTime * 1000:0} ms)"); sampled++; }
            }

            string state = $"paused {PauseMenu.IsPaused} prompt {PauseMenu.PromptOpen} dead {PauseMenu.IsDead} y {(player ? player.transform.position.y : 0):0.0}";
            string key = $"{PauseMenu.IsPaused}{PauseMenu.PromptOpen}{PauseMenu.IsDead}";
            if (key != lastState) { lastState = key; sb.AppendLine($"  [step {item}.{step % 10} frame {Time.frameCount}] {state}"); }

            if (EditorApplication.timeSinceStartup < next) return;
            double wait = 0.3;
            switch (step % 10)
            {
                case 0: if (item == 0) Press(Key.Space); wait = item == 0 ? 2.5 : 0.1; break;   // hold Space = skip the opening
                case 1:
                    if (PauseMenu.InCutscene) { next = EditorApplication.timeSinceStartup + 0.25; return; }   // until the opening is over
                    Press(); wait = item == 0 ? 3.0 : 0.1; break;
                case 2: if (PauseMenu.PromptOpen) Press(Key.Escape); break;                                               // close the Move pop-up
                case 3: Press(); wait = 1.0; break;
                case 4: Stand(); wait = 1.0; break;
                case 5:
                    if (PauseMenu.IsPaused && tries++ < 6)
                    {
                        // Another pop-up froze the game on the way here: close it and wait for physics to run again
                        sb.AppendLine($"  closing first: {string.Join(", ", Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(c => c.enabled && c.name.StartsWith("ControlPrompt")).Select(c => c.name))} (prompt open {PauseMenu.PromptOpen})");
                        Press(tries % 2 == 1 ? new[] { Key.Escape } : new Key[0]);
                        next = EditorApplication.timeSinceStartup + 1.0;
                        return;
                    }
                    Press(); sampled = 0;
                    sb.AppendLine($"{podiums[item]}: prompt \"{(player ? TriggerPressEEnabler.CurrentPrompt(player.transform.position) : "no player")}\", cutscene {PauseMenu.InCutscene}, paused {PauseMenu.IsPaused}; pressing E");
                    Press(Key.E); wait = 0.15; break;
                case 6: Press(); wait = 1.5; break;
                case 7: sb.AppendLine($"  picked up: {(podium ? podium.Activated : false)}"); Press(Key.Escape); break;
                case 8: Press(); wait = 1.0; break;
                case 9:
                    item++; sampled = tries = 0;
                    if (item >= podiums.Length) { Done(); EditorApplication.ExitPlaymode(); return; }
                    break;
            }
            step++;
            next = EditorApplication.timeSinceStartup + wait;
        }

        static void Stand()
        {
            player = GameObject.FindGameObjectWithTag("Player");
            podium = Object.FindObjectsByType<TriggerPressEEnabler>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                           .FirstOrDefault(p => p.name == podiums[item] && p.transform.position.y < 20f);
            if (player == null || podium == null) { sb.AppendLine($"{podiums[item]}: player {player}, podium {podium}"); return; }
            var rb = player.GetComponentInParent<Rigidbody>();
            var body = rb != null ? rb.gameObject : player;
            var trig = podium.GetComponents<Collider>().First(c => c.isTrigger);
            Vector3 to = trig.bounds.center + podium.transform.right * 0.6f - Vector3.up;
            body.transform.position = to;
            if (rb != null) { rb.position = to; rb.linearVelocity = Vector3.zero; }
        }

        static void Done()
        {
            EditorApplication.update -= Tick;
            InputSystem.settings.editorInputBehaviorInPlayMode = oldEditorInput;
            InputSystem.settings.backgroundBehavior = oldBackground;
            Application.logMessageReceived -= OnLog;
            if (!SessionState.GetBool(SKey, false)) return;
            SessionState.SetBool(SKey, false);
            File.WriteAllText(Report, sb.ToString());
        }
    }
}
