using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Play-mode check of the podium prompts: enters Play, stands the player beside each gun / glove podium and
    // reads the on-screen prompt; then hands the player the gun and glove (as picking them up would) and checks
    // the put-back podiums. Also checks the pause menu is there, and records console errors. Leaves Play mode
    // and writes Temp/ClaudeCommands/PodiumPromptTest.report. Changes nothing in the scene.
    [InitializeOnLoad]
    public static class PodiumPromptTest
    {
        const string Key = "OutOfScale.PodiumPromptTest.Running";
        const string ReportPath = "Temp/ClaudeCommands/PodiumPromptTest.report";
        static double stepAt;
        static int step;
        static readonly StringBuilder sb = new StringBuilder();
        static readonly List<string> errors = new List<string>();
        static GameObject player;

        static PodiumPromptTest()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key, false))
                {
                    step = 0; stepAt = EditorApplication.timeSinceStartup + 4.0; sb.Clear(); errors.Clear();
                    Application.logMessageReceived += OnLog;
                    EditorApplication.update += Tick;
                }
            };
        }

        [MenuItem("Tools/Out of Scale/Debug/Podium Prompt Test")]
        static void Run()
        {
            SessionState.SetBool(Key, true);
            File.WriteAllText(ReportPath, "running");
            EditorApplication.EnterPlaymode();
        }

        static void OnLog(string msg, string stack, LogType type)
        {
            if ((type == LogType.Error || type == LogType.Exception) && errors.Count < 20) errors.Add(msg.Split('\n')[0]);
        }

        static readonly (string podium, string parent, string expect)[] stops =
        {
            ("Podium", "Props", "Pick up the Size Gun"),
            ("Podium (1)", "Props", "Pick up the Ultra Glove"),
            ("GunPodium", "Props", "(nothing: not holding the gun yet)"),
            ("GlovePodium", "Props", "(nothing: not holding the glove yet)"),
            ("GunPodium", "Props", "Put back the Size Gun"),
            ("GlovePodium", "Props", "Put back the Ultra Glove"),
        };

        static void Tick()
        {
            if (!EditorApplication.isPlaying) { Finish(); return; }
            if (EditorApplication.timeSinceStartup < stepAt) return;

            // a tutorial prompt freezes the game (and hides the context prompt) until Esc: close it, as the player would
            if (PauseMenu.PromptOpen) { PauseMenu.ReleasePrompt(); sb.AppendLine("(closed a tutorial prompt)"); }
            if (player == null) player = GameObject.FindGameObjectWithTag("Player");
            int stop = step / 2;
            if (stop >= stops.Length) { CheckPause(); Finish(); EditorApplication.ExitPlaymode(); return; }

            var (name, parent, expect) = stops[stop];
            var podium = Object.FindObjectsByType<TriggerPressEEnabler>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                               .FirstOrDefault(p => p.name == name && (stop < 2 ? p.transform.position.y < 20f : p.transform.position.y > 30f));
            if (step % 2 == 0)
            {
                if (stop == 4) GiveTools();
                if (podium != null && player != null)
                {
                    var cc = player.GetComponent<CharacterController>();
                    if (cc) cc.enabled = false;
                    var rb = player.GetComponent<Rigidbody>();
                    // stand inside the podium's trigger: beside its centre, feet about a metre below it
                    var trig = podium.GetComponents<Collider>().FirstOrDefault(c => c.isTrigger);
                    Vector3 to = trig != null
                        ? trig.bounds.center + podium.transform.right * 0.6f - Vector3.up * 1.0f
                        : podium.transform.position + podium.transform.right * 1.0f + Vector3.up * 0.2f;
                    player.transform.position = to;
                    if (rb) { rb.position = to; rb.linearVelocity = Vector3.zero; }
                    if (cc) cc.enabled = true;
                }
                stepAt = EditorApplication.timeSinceStartup + 1.5;
            }
            else
            {
                var prompt = Object.FindAnyObjectByType<ContextPrompt>();
                var label = prompt ? prompt.GetComponent<TextMeshProUGUI>() : null;
                var group = prompt ? prompt.GetComponent<CanvasGroup>() : null;
                if (podium != null && player != null)
                {
                    var trig = podium.GetComponents<Collider>().FirstOrDefault(c => c.isTrigger);
                    var pcs = player.GetComponentsInChildren<Collider>().Where(c => c.enabled && c.CompareTag("Player")).ToArray();
                    sb.AppendLine($"   player at {player.transform.position}, player colliders {string.Join(", ", pcs.Select(c => $"{c.GetType().Name} {c.bounds.min}..{c.bounds.max}"))}; " +
                                  $"trigger {(trig ? $"{trig.bounds.min}..{trig.bounds.max}" : "none")}; overlapping {(trig ? pcs.Count(c => c.bounds.Intersects(trig.bounds)) : 0)}");
                }
                string shown = label == null ? "(no ContextPrompt in play)" : PauseMenu.IsPaused ? "(game paused)" : (group != null && group.alpha < 0.05f ? "(hidden)" : StripTags(label.text));
                sb.AppendLine($"[timeScale {Time.timeScale}] at {name} (y {(podium ? podium.transform.position.y : 0):0}): prompt \"{shown}\" | expected {expect}{(podium ? "" : " | podium not found")}");
                stepAt = EditorApplication.timeSinceStartup + 0.2;
            }
            step++;
        }

        // what picking both up does: the player's gun and glove objects switch on
        static void GiveTools()
        {
            foreach (var g in Object.FindObjectsByType<SizeGun>(FindObjectsInactive.Include, FindObjectsSortMode.None)) g.gameObject.SetActive(true);
            foreach (var g in Object.FindObjectsByType<UltraGlove>(FindObjectsInactive.Include, FindObjectsSortMode.None)) g.gameObject.SetActive(true);
            sb.AppendLine("(player now holds the gun and the glove)");
        }

        static void CheckPause()
        {
            var pause = Object.FindAnyObjectByType<PauseMenu>();
            sb.AppendLine(pause != null ? $"pause menu: present and active on {pause.name}; Esc opens it" : "pause menu: NOT FOUND in play");
        }

        static string StripTags(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]+>", "");

        static void Finish()
        {
            if (!SessionState.GetBool(Key, false)) return;
            SessionState.SetBool(Key, false);
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            sb.AppendLine($"console errors during the test: {errors.Count}");
            foreach (var e in errors.Distinct()) sb.AppendLine("  " + e);
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
