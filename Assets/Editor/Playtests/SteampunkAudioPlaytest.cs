using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using OutOfScale;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class SteampunkAudioPlaytest
{
    const string Pending = "SPT.Pending";       // "final", "menu", "menu2"
    const string Restore = "SPT.RestoreScene";
    const string FinalScene = "Assets/Out of Scale/OutOfScale Final.unity";
    const string MenuScene = "Assets/Out of Scale/MainMenuV2.unity";

    class Track { public AudioClip clip; public bool playing; public float time; }

    static readonly Dictionary<AudioSource, Track> tracks = new Dictionary<AudioSource, Track>();
    static readonly List<Ev> events = new List<Ev>();
    static readonly List<string> report = new List<string>();
    static readonly List<string> console = new List<string>();
    static readonly HashSet<string> seen = new HashSet<string>();
    static readonly Dictionary<string, List<string>> clipToIds = new Dictionary<string, List<string>>();
    static readonly List<IEnumerator> stack = new List<IEnumerator>();
    static double waitUntil, t0;
    static string mode;
    static bool running; static bool bgOld;
    static int settle;
    static readonly HashSet<Key> keys = new HashSet<Key>();
    static InputSettings.EditorInputBehaviorInPlayMode? oldBehavior;

    struct Ev { public double t; public string kind, src, clip, ids, extra; }

    static SteampunkAudioPlaytest()
    {
        Application.logMessageReceived += OnLog;
        EditorApplication.playModeStateChanged += OnState;
        EditorApplication.update += Tick;
    }

    [MenuItem("Tools/Out of Scale/Playtest/SteampunkAudio Final")]
    static void RunFinal() => Begin("final", FinalScene);
    [MenuItem("Tools/Out of Scale/Playtest/SteampunkAudio Menu")]
    static void RunMenu() => Begin("menu", MenuScene);
    [MenuItem("Tools/Out of Scale/Playtest/SteampunkAudio Menu ForceLoad")]
    static void RunMenu2() => Begin("menu2", MenuScene);

    static void Begin(string m, string scene)
    {
        var active = SceneManager.GetActiveScene();
        SessionState.SetString(Restore, active.path);
        if (active.path != scene)
        {
            if (active.isDirty) { File.WriteAllText("Temp/Playtest/abort.txt", "active scene dirty"); return; }
            EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
        }
        SessionState.SetString(Pending, m);
        Directory.CreateDirectory("Temp/Playtest");
        EditorApplication.EnterPlaymode();
    }

    static void OnLog(string msg, string stack_, LogType type)
    {
        if (string.IsNullOrEmpty(SessionState.GetString(Pending, ""))) return;
        if (type != LogType.Log || msg.Contains("heckpoint") || msg.Contains("[AudioManager]"))
            if (seen.Add(type + msg) && console.Count < 200) console.Add($"[{type}] {msg}" + (type == LogType.Exception || type == LogType.Error ? "\n    " + (stack_ ?? "").Split('\n')[0] : ""));
    }

    static void OnState(PlayModeStateChange s)
    {
        string p = SessionState.GetString(Pending, "");
        if (s == PlayModeStateChange.EnteredPlayMode && !string.IsNullOrEmpty(p))
        {
            mode = p; running = true; bgOld = Application.runInBackground; Application.runInBackground = true; settle = 0; t0 = EditorApplication.timeSinceStartup;
            seen.Clear(); console.Clear(); tracks.Clear(); events.Clear(); report.Clear(); stack.Clear(); keys.Clear(); clipToIds.Clear();
            waitUntil = 0;
        }
        if (s == PlayModeStateChange.EnteredEditMode && !string.IsNullOrEmpty(p))
        {
            SessionState.SetString(Pending, "");
            string r = SessionState.GetString(Restore, "");
            if (!string.IsNullOrEmpty(r) && SceneManager.GetActiveScene().path != r)
                EditorSceneManager.OpenScene(r, OpenSceneMode.Single);
        }
    }

    // ---------- runner ----------
    static void Tick()
    {
        if (!running || !Application.isPlaying) return;
        try { Sample(); } catch (Exception e) { report.Add("sample exception " + e.Message); }
        if (stack.Count == 0)
        {
            settle++;
            if (settle < 90) return;
            stack.Add(mode == "final" ? FinalRoutine() : MenuRoutine(mode == "menu2"));
        }
        if (EditorApplication.timeSinceStartup < waitUntil) return;
        try
        {
            while (stack.Count > 0)
            {
                var top = stack[stack.Count - 1];
                if (!top.MoveNext()) { stack.RemoveAt(stack.Count - 1); continue; }
                var c = top.Current;
                if (c is IEnumerator sub) { stack.Add(sub); continue; }
                if (c is float f) waitUntil = EditorApplication.timeSinceStartup + f;
                return;
            }
            Finish();
        }
        catch (Exception e) { Say("EXCEPTION in harness: " + e); Finish(); }
    }

    static void Finish()
    {
        running = false;
        ReleaseAll();
        Application.runInBackground = bgOld;
        if (oldBehavior.HasValue) { InputSystem.settings.editorInputBehaviorInPlayMode = oldBehavior.Value; oldBehavior = null; }
        var sb = new StringBuilder();
        sb.AppendLine("== REPORT (" + mode + ") ==");
        foreach (var l in report) sb.AppendLine(l);
        sb.AppendLine("\n== CONSOLE (warnings/errors/exceptions + checkpoint lines) ==");
        foreach (var l in console) sb.AppendLine(l);
        sb.AppendLine("\n== AUDIO EVENTS ==");
        foreach (var e in events)
            sb.AppendLine($"{e.t - t0:F2}s {e.kind} {e.src} clip={e.clip} ids=[{e.ids}] {e.extra}");
        File.WriteAllText("Temp/Playtest/SteampunkAudio_" + mode + ".txt", sb.ToString());
        EditorApplication.ExitPlaymode();
    }

    static void Say(string s) { report.Add($"{EditorApplication.timeSinceStartup - t0:F2}s [D={PauseMenu.IsDead} P={PauseMenu.IsPaused} L={AudioListener.pause} TS={Time.timeScale}] {s}"); }

    // ---------- audio sampling ----------
    static void BuildClipMap(AudioManager m)
    {
        clipToIds.Clear();
        var f = typeof(AudioManager).GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance);
        var list = f.GetValue(m) as List<AudioManager.Sound>;
        foreach (var s in list)
            if (s != null && s.clips != null)
                foreach (var c in s.clips)
                    if (c != null)
                    {
                        if (!clipToIds.TryGetValue(c.name, out var l)) clipToIds[c.name] = l = new List<string>();
                        if (!l.Contains(s.id)) l.Add(s.id);
                    }
    }

    static string Ids(AudioClip c) => c != null && clipToIds.TryGetValue(c.name, out var l) ? string.Join(",", l) : "?";

    static void Sample()
    {
        var m = AudioManager.Instance;
        if (m == null) return;
        if (clipToIds.Count == 0) BuildClipMap(m);
        foreach (var src in m.GetComponentsInChildren<AudioSource>(true))
        {
            if (!tracks.TryGetValue(src, out var tr)) tracks[src] = tr = new Track();
            bool playing = src.isPlaying;
            if (playing && (!tr.playing || src.clip != tr.clip || (src.clip != null && src.time + 0.02f < tr.time)))
                events.Add(new Ev
                {
                    t = EditorApplication.timeSinceStartup, kind = "START", src = src.name,
                    clip = src.clip != null ? src.clip.name : "null", ids = Ids(src.clip),
                    extra = $"loop={src.loop} vol={src.volume:F2} ignoreListenerPause={src.ignoreListenerPause} spatial={src.spatialBlend:F1}"
                });
            if (!playing && tr.playing)
                events.Add(new Ev { t = EditorApplication.timeSinceStartup, kind = "STOP ", src = src.name, clip = tr.clip != null ? tr.clip.name : "null", ids = Ids(tr.clip), extra = $"at time={tr.time:F2}" });
            tr.playing = playing; tr.clip = src.clip; tr.time = src.clip != null ? src.time : 0f;
        }
    }

    static int Mark() => events.Count;

    static List<Ev> Since(int mark, string id = null)
    {
        var r = new List<Ev>();
        for (int i = mark; i < events.Count; i++)
        {
            var e = events[i];
            if (e.kind != "START") continue;
            if (id == null || Array.IndexOf(e.ids.Split(','), id) >= 0) r.Add(e);
        }
        return r;
    }

    static string Summ(int mark, string prefix = null)
    {
        var sb = new StringBuilder();
        for (int i = mark; i < events.Count; i++)
        {
            var e = events[i];
            if (e.kind != "START") continue;
            if (prefix != null && !e.ids.StartsWith(prefix) && !e.ids.Contains("," + prefix)) continue;
            sb.Append($"{e.t - t0:F2}s:{e.ids}({e.clip}) ");
        }
        return sb.ToString();
    }

    static void Playing(string label)
    {
        var m = AudioManager.Instance;
        var sb = new StringBuilder();
        foreach (var src in m.GetComponentsInChildren<AudioSource>(true))
            if (src.isPlaying && (src.name.StartsWith("Music") || src.name.StartsWith("Ambience")))
                sb.Append($"{src.name}: clip={(src.clip ? src.clip.name : "null")} ids=[{Ids(src.clip)}] vol={src.volume:F2} t={src.time:F1}; ");
        Say(label + " playing bg sources: " + (sb.Length == 0 ? "NONE" : sb.ToString()));
    }

    // ---------- input injection ----------
    static void SendMouse(bool l, bool r, bool mid)
    {
        var s = new MouseState();
        if (l) s = s.WithButton(MouseButton.Left);
        if (r) s = s.WithButton(MouseButton.Right);
        if (mid) s = s.WithButton(MouseButton.Middle);
        InputSystem.QueueStateEvent(Mouse.current, s);
    }

    static void SendKeys()
    {
        var ks = new KeyboardState();
        foreach (var k in keys) ks.Set(k, true);
        InputSystem.QueueStateEvent(Keyboard.current, ks);
    }
    static void Key_(Key k, bool down) { if (down) keys.Add(k); else keys.Remove(k); SendKeys(); }
    static void ReleaseAll() { try { keys.Clear(); if (Keyboard.current != null) SendKeys(); if (Mouse.current != null) SendMouse(false, false, false); } catch { } }

    // ---------- scene helpers ----------
    static FPSController Fps => UnityEngine.Object.FindAnyObjectByType<FPSController>();

    static void Place(Vector3 pos)
    {
        var fps = Fps; var rb = fps.GetComponent<Rigidbody>();
        rb.position = pos; fps.transform.position = pos; rb.linearVelocity = Vector3.zero;
    }

    static void SetLook(float yaw, float pitchDown)
    {
        var fps = Fps; var t = typeof(FPSController);
        t.GetField("yRotation", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(fps, yaw);
        t.GetField("xRotation", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(fps, pitchDown);
    }

    static void AimAt(Vector3 target)
    {
        var fps = Fps; Vector3 d = target - fps.cameraHolder.position;
        SetLook(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, -Mathf.Asin(d.normalized.y) * Mathf.Rad2Deg);
    }

    // Finds a standing position with a clear line to a collider matching the predicate; returns true and the position
    static bool FindSpot(Collider c, Func<Collider, bool> hitOk, out Vector3 spot)
    {
        spot = default;
        Vector3 ctr = c.bounds.center;
        var fps = Fps;
        Vector3 camOff = fps.cameraHolder.position - fps.transform.position;
        foreach (float dist in new[] { 2.5f, 3.5f, 5f })
            for (int a = 0; a < 360; a += 30)
            {
                Vector3 dir = Quaternion.Euler(0, a, 0) * Vector3.forward;
                Vector3 p = ctr + dir * dist;
                if (!Physics.Raycast(new Vector3(p.x, ctr.y + 1f, p.z), Vector3.down, out var g, 6f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (g.collider == c) continue;
                Vector3 stand = g.point + Vector3.up * 0.1f;
                Vector3 cam = stand + camOff;
                Vector3 dd = (ctr - cam);
                if (Physics.Raycast(cam, dd.normalized, out var h, dd.magnitude + 1f, ~0, QueryTriggerInteraction.Ignore) && hitOk(h.collider))
                { spot = stand; return true; }
            }
        return false;
    }

    static void ActivateChain(Transform t)
    {
        for (var x = t; x != null; x = x.parent) if (!x.gameObject.activeSelf) { Say("   activating inactive object: " + x.name); x.gameObject.SetActive(true); }
    }

    static IEnumerator Wait(float s) { yield return s; }

    static string FootstepNow()
    {
        var pa = UnityEngine.Object.FindAnyObjectByType<PlayerAudio>();
        var mi = typeof(PlayerAudio).GetMethod("FootstepForFloor", BindingFlags.NonPublic | BindingFlags.Instance);
        return (string)mi.Invoke(pa, null);
    }

    static string Path(Transform t) { string p = t.name; while (t.parent != null) { t = t.parent; p = t.name + "/" + p; } return p; }

    static string FloorInfo()
    {
        var fps = Fps;
        var hits = Physics.RaycastAll(fps.transform.position + Vector3.up * 0.5f, Vector3.down, 2.5f, ~0, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var h in hits)
        {
            var c = h.collider;
            if (c.transform.IsChildOf(fps.transform)) continue;
            var r = c.GetComponent<Renderer>();
            return $"collider='{Path(c.transform)}' physic='{(c.sharedMaterial ? c.sharedMaterial.name : "-")}' render='{(r && r.sharedMaterial ? r.sharedMaterial.name : "-")}'";
        }
        return "no floor hit";
    }

    // ---------- FINAL SCENE ----------
    static IEnumerator FinalRoutine()
    {
        Say("scene=" + SceneManager.GetActiveScene().name + " IsPaused=" + PauseMenu.IsPaused + " PromptOpen=" + PauseMenu.PromptOpen + " timeScale=" + Time.timeScale);
        if (PauseMenu.PromptOpen) { PauseMenu.ReleasePrompt(); Say("released tutorial prompt"); }

        // input probe
        if (Mouse.current == null || Keyboard.current == null) Say("NO Mouse/Keyboard device");
        SendMouse(true, false, false); yield return 0.2f;
        bool ok = Mouse.current.leftButton.isPressed;
        SendMouse(false, false, false); yield return 0.2f;
        if (!ok)
        {
            oldBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Say("input injection initially blocked; switched editorInputBehaviorInPlayMode (restored at end)");
            SendMouse(true, false, false); yield return 0.2f;
            Say("input injection now works=" + Mouse.current.leftButton.isPressed);
            SendMouse(false, false, false); yield return 0.2f;
        }
        else Say("input injection works");

        yield return Sec1_Library();
        yield return Sec2_Walk();
        yield return Sec3_Pause();
        yield return Sec4_Gun();
        yield return Sec5_Glove();
        yield return Sec6_Misc();
    }

    static readonly string[] Required = ("footstep_wood footstep_metal footstep_stone jump land death respawn ui_hover ui_click ui_start ui_pause_open ui_pause_close level_complete gun_size_limit gun_dry_fire glove_carry_hum reset_rewind spike_stab prop_wake reveal_chime hide_chime drop_small door_open door_lock door_swing plate_press plate_release socket_snap ambience_room_tone pipe_air ambience_maze ambience_tutorial ambience_area1 ambience_menu_hall music_game music_menu " +
        "gun_grow_start_a gun_grow_start_b gun_grow_start_c gun_shrink_start_a gun_shrink_start_b gun_shrink_start_c gun_zoom_loop_a gun_zoom_loop_b gun_zoom_loop_c glove_pickup_a glove_pickup_b glove_pickup_c glove_drop_a glove_drop_b glove_drop_c glove_rotate_loop_a glove_rotate_loop_b glove_rotate_loop_c").Split(' ');

    static IEnumerator Sec1_Library()
    {
        var m = AudioManager.Instance;
        var f = typeof(AudioManager).GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance);
        var list = f.GetValue(m) as List<AudioManager.Sound>;
        var byId = new Dictionary<string, AudioManager.Sound>(StringComparer.OrdinalIgnoreCase);
        int badAll = 0;
        foreach (var s in list)
        {
            if (s == null) continue;
            byId[s.id ?? ""] = s;
            bool bad = s.clips == null || s.clips.Length == 0;
            if (!bad) foreach (var c in s.clips) if (c == null) bad = true;
            if (bad) { badAll++; Say("LIB BAD (null/empty clips): " + s.id); }
        }
        Say($"S1 library has {list.Count} entries; entries with null/empty clips: {badAll}");
        var missing = new List<string>();
        foreach (var id in Required) if (!AudioManager.Has(id)) missing.Add(id);
        Say("S1 required ids checked=" + Required.Length + " missing=[" + string.Join(",", missing) + "]");
        foreach (var id in Required)
            if (byId.TryGetValue(id, out var s))
            {
                var names = new List<string>(); foreach (var c in s.clips) names.Add(c ? c.name : "NULL");
                Say($"   {id}: vol={s.volume:F2} loop={s.loop} cd={s.cooldown:F2} ignorePause={s.ignorePause} clips=[{string.Join("|", names)}]");
            }
        yield break;
    }

    static IEnumerator Sec2_Walk()
    {
        double w0 = EditorApplication.timeSinceStartup;
        while (EditorApplication.timeSinceStartup - w0 < 25 && !(Fps.IsGrounded && events.Exists(e => e.kind == "START" && e.ids == "music_game"))) yield return null;
        Say("S2 waited " + (EditorApplication.timeSinceStartup - w0).ToString("F1") + "s for grounded + music_game; grounded=" + Fps.IsGrounded);
        yield return 1f;
        Playing("S2 at start");
        Playing("S2 +1s");
        var pa = UnityEngine.Object.FindAnyObjectByType<PlayerAudio>();
        var fps = Fps;
        Say($"S2 PlayerAudio found={pa != null} spawn pos={fps.transform.position} grounded={fps.IsGrounded}");
        Say("S2 floor under spawn: " + FloorInfo() + " -> FootstepForFloor=" + FootstepNow());

        int mk = Mark();
        Vector3 p0 = fps.transform.position;
        Key_(Key.W, true);
        yield return 0.3f;
        Say($"S2 W injected: Keyboard.current.wKey.isPressed={Keyboard.current.wKey.isPressed} speed={fps.PlanarVelocity.magnitude:F2}");
        yield return 2.7f;
        Say($"S2 speed while holding W={fps.PlanarVelocity.magnitude:F2} moved={(fps.transform.position - p0).magnitude:F2}m");
        Key_(Key.W, false);
        yield return 0.3f;
        Say("S2 walked W 3s; footsteps: " + Summ(mk, "footstep"));
        Say("S2 footstep count=" + (Since(mk, "footstep_wood").Count + Since(mk, "footstep_metal").Count + Since(mk, "footstep_stone").Count) +
            " other-ids-played: " + Summ(mk));

        // jump / land
        yield return 1f;
        mk = Mark();
        Key_(Key.Space, true); yield return 0.1f; Key_(Key.Space, false);
        yield return 2f;
        Say("S2 jump/land events: " + Summ(mk) + " grounded=" + fps.IsGrounded);

        // floors by name
        var metalWords = pa.metalWords; var stoneWords = pa.stoneWords;
        var matches = typeof(PlayerAudio).GetMethod("Matches", BindingFlags.NonPublic | BindingFlags.Static);
        var metal = new List<Collider>(); var stone = new List<Collider>(); int total = 0;
        foreach (var c in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude))
        {
            if (c.isTrigger || c.transform.IsChildOf(fps.transform)) continue;
            total++;
            if ((bool)matches.Invoke(null, new object[] { c, metalWords })) metal.Add(c);
            else if ((bool)matches.Invoke(null, new object[] { c, stoneWords })) stone.Add(c);
        }
        Say($"S2 colliders total={total}; matching metal words={metal.Count}; stone words={stone.Count}");
        yield return FloorProbe("metal", metal, "footstep_metal");
        yield return FloorProbe("stone", stone, "footstep_stone");
        // go back to spawn area
    }

    static IEnumerator FloorProbe(string label, List<Collider> cands, string expectId)
    {
        int tried = 0, shown = 0;
        foreach (var c in cands)
        {
            if (tried++ > 60 || shown >= 3) break;
            Vector3 top = new Vector3(c.bounds.center.x, c.bounds.max.y + 0.5f, c.bounds.center.z);
            if (!Physics.Raycast(top, Vector3.down, out var h, c.bounds.size.y + 1f, ~0, QueryTriggerInteraction.Ignore) || h.collider != c || h.normal.y < 0.7f) continue;
            // need open air above the spot
            if (Physics.Raycast(h.point + Vector3.up * 0.05f, Vector3.up, 2f, ~0, QueryTriggerInteraction.Ignore)) continue;
            shown++;
            Place(h.point + Vector3.up * 0.1f);
            yield return 0.6f;
            string choice = FootstepNow();
            int mk = Mark();
            Key_(Key.W, true); yield return 1.2f; Key_(Key.W, false); yield return 0.2f;
            if (PauseMenu.IsDead) { Say($"S2 {label} probe: player DIED on '{c.name}' at {Fps.transform.position}; reloading scene"); Time.timeScale = 1f; AudioListener.pause = false; SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex); yield return 3f; }
            Say($"S2 {label} floor '{c.name}' ({FloorInfo()}) -> FootstepForFloor={choice}; real walk footsteps: {Summ(mk, "footstep")}");
        }
        if (shown == 0) Say($"S2 {label}: no walkable top surface found among {cands.Count} candidates");
    }

    static string BgState()
    {
        var m = AudioManager.Instance; var sb = new StringBuilder();
        foreach (var src in m.GetComponentsInChildren<AudioSource>(true))
            if (src.name.StartsWith("Music") || src.name.StartsWith("Ambience"))
                if (src.clip != null) sb.Append($"{src.name}:{src.clip.name} playing={src.isPlaying} t={src.time:F1} vol={src.volume:F2}; ");
        return sb.ToString();
    }

    static string SrcState(string idPart)
    {
        foreach (var kv in tracks)
            if (kv.Key.clip != null && Ids(kv.Key.clip).Contains(idPart))
                return $"{kv.Key.name} playing={kv.Key.isPlaying} t={kv.Key.time:F3} samples={kv.Key.timeSamples}/{kv.Key.clip.samples} ignoreLP={kv.Key.ignoreListenerPause}";
        return "no source";
    }

    static IEnumerator Sec3_Pause()
    {
        var pm = UnityEngine.Object.FindAnyObjectByType<PauseMenu>();
        if (pm == null) { Say("S3 no PauseMenu in scene"); yield break; }
        if (PauseMenu.IsDead) { Say("S3 player is dead/paused already, reloading scene first"); SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex); Time.timeScale = 1f; AudioListener.pause = false; yield return 3f; pm = UnityEngine.Object.FindAnyObjectByType<PauseMenu>(); }
        yield return 0.5f;
        Say("S3 before pause: " + BgState());
        int mk = Mark();
        pm.Pause();
        yield return 0.05f;
        Say("S3 Pause() +0.05s: " + SrcState("ui_pause_open"));
        yield return 0.2f;
        Say("S3 Pause() +0.25s: " + SrcState("ui_pause_open"));
        yield return 0.4f;
        Say("S3 Pause() +0.65s: " + SrcState("ui_pause_open"));
        var open = Since(mk, "ui_pause_open");
        Say($"S3 ui_pause_open starts={open.Count} clip={(open.Count > 0 ? open[0].clip : "-")}; bg while paused: " + BgState());
        mk = Mark();
        pm.Resume();
        yield return 0.05f;
        Say("S3 Resume() +0.05s: " + SrcState("ui_pause_close"));
        yield return 0.25f;
        Say("S3 Resume() +0.3s: " + SrcState("ui_pause_close"));
        var close = Since(mk, "ui_pause_close");
        Say($"S3 ui_pause_close starts={close.Count} clip={(close.Count > 0 ? close[0].clip : "-")}");
        yield return 0.6f;
        Say("S3 after resume bg: " + BgState());
    }

    static ResizableObject FindResizable(out Vector3 spot, out Collider col)
    {
        spot = default; col = null;
        var fps = Fps;
        var all = UnityEngine.Object.FindObjectsByType<ResizableObject>(FindObjectsInactive.Exclude);
        Array.Sort(all, (a, b) => (a.transform.position - fps.transform.position).sqrMagnitude.CompareTo((b.transform.position - fps.transform.position).sqrMagnitude));
        foreach (var r in all)
        {
            var c = r.GetComponent<Collider>(); if (c == null) continue;
            if (FindSpot(c, x => x.GetComponent<ResizableObject>() != null, out spot)) { col = c; return r; }
        }
        return null;
    }

    static IEnumerator Sec4_Gun()
    {
        Say("S4 --- size gun ---");
        var pa = UnityEngine.Object.FindAnyObjectByType<PlayerAudio>();
        var gun = pa.gun != null ? pa.gun : UnityEngine.Object.FindAnyObjectByType<SizeGun>(FindObjectsInactive.Include);
        Say($"S4 gun active={gun.gameObject.activeInHierarchy} enabled={gun.enabled} path={Path(gun.transform)}");
        if (!gun.gameObject.activeInHierarchy) { ActivateChain(gun.transform); Say("S4 gun was inactive; enabled at runtime for the test, activeInHierarchy now=" + gun.gameObject.activeInHierarchy); yield return 0.3f; }
        Say($"S4 gun found={gun != null} playerAudio.gun==gun:{pa.gun == gun} gunSoundSet={pa.gunSoundSet}");
        var fps = Fps;

        // dry fire: look straight up at the ceiling/sky
        Vector3 here = fps.transform.position;
        SetLook(0, -70f); // xRotation negative = up
        yield return 0.3f;
        int mk = Mark();
        SendMouse(true, false, false); yield return 0.15f; SendMouse(false, false, false); yield return 0.5f;
        SendMouse(false, true, false); yield return 0.15f; SendMouse(false, false, false); yield return 0.5f;
        Say("S4 dry fire (looking up, left+right click): gun_dry_fire starts=" + Since(mk, "gun_dry_fire").Count + " other: " + Summ(mk));

        var ro = FindResizable(out var spot, out var col);
        if (ro == null) { Say("S4 no reachable ResizableObject found"); yield break; }
        Say($"S4 target ResizableObject '{ro.name}' scale={ro.transform.localScale} min={ro.minScale} max={ro.maxScale} limitReached={ro.ScaleLimitReached}");
        Place(spot); yield return 0.5f; AimAt(col.bounds.center); yield return 0.3f;

        // grow to limit
        mk = Mark();
        double start = EditorApplication.timeSinceStartup;
        SendMouse(true, false, false);
        double limitAt = -1; int diagN = 0;
        while (EditorApplication.timeSinceStartup - start < 15)
        {
            if (ro.ScaleLimitReached && limitAt < 0) { limitAt = EditorApplication.timeSinceStartup; Say($"S4 limit reached after {limitAt - start:F1}s scale={ro.ScaleMultiplier:F2}"); }
            if (limitAt > 0 && EditorApplication.timeSinceStartup - limitAt > 3.0) break;
            AimAt(col.bounds.center);
            if ((int)((EditorApplication.timeSinceStartup - start) * 2) % 8 == 0 && diagN++ < 3)
            {
                var ct = typeof(SizeGun).GetField("currentTarget", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(gun) as ResizableObject;
                Say($"S4 diag: leftPressed={Mouse.current.leftButton.isPressed} currentTarget={(ct ? ct.name : "null")} scaleMult={ro.ScaleMultiplier:F2} paused={PauseMenu.IsPaused}");
            }
            yield return null;
        }
        SendMouse(false, false, false);
        yield return 0.5f;
        var lim = Since(mk, "gun_size_limit");
        string times = ""; foreach (var e in lim) times += $"{e.t - t0:F2} ";
        Say($"S4 limit reached={limitAt > 0}; gun_size_limit starts={lim.Count} over 3s of holding at limit (times: {times}); grow-start sounds: {Summ(mk, "gun_")}");

        // sound sets
        foreach (var set in new[] { SoundSet.Original, SoundSet.A, SoundSet.B, SoundSet.C })
        {
            pa.gunSoundSet = set;
            foreach (var btn in new[] { "shrink(right)", "grow(left)" })
            {
                bool left = btn.StartsWith("grow");
                Place(spot); yield return 0.3f; AimAt(col.bounds.center); yield return 0.2f;
                mk = Mark();
                SendMouse(left, !left, false);
                double s0 = EditorApplication.timeSinceStartup;
                while (EditorApplication.timeSinceStartup - s0 < 4.5) { AimAt(col.bounds.center); yield return null; }
                SendMouse(false, false, false);
                yield return 0.4f;
                Say($"S4 set={set} {btn} 4.5s hold: {Summ(mk, "gun_")}");
            }
        }
        pa.gunSoundSet = SoundSet.Original;
    }

    static IEnumerator Sec5_Glove()
    {
        Say("S5 --- glove ---");
        var pa = UnityEngine.Object.FindAnyObjectByType<PlayerAudio>();
        var glove = pa.glove != null ? pa.glove : UnityEngine.Object.FindAnyObjectByType<UltraGlove>(FindObjectsInactive.Include);
        Say($"S5 glove active={glove.gameObject.activeInHierarchy} enabled={glove.enabled} path={Path(glove.transform)}");
        if (!glove.gameObject.activeInHierarchy) { ActivateChain(glove.transform); Say("S5 glove was inactive; enabled at runtime for the test"); yield return 0.3f; }
        Say($"S5 glove found={glove != null} playerAudio.glove==glove:{pa.glove == glove}");
        var fps = Fps;
        var cands = new List<MoveableObject>(UnityEngine.Object.FindObjectsByType<MoveableObject>(FindObjectsInactive.Exclude));
        cands.Sort((a, b) => (a.transform.position - fps.transform.position).sqrMagnitude.CompareTo((b.transform.position - fps.transform.position).sqrMagnitude));
        MoveableObject target = null; Vector3 spot = default; Collider col = null;
        foreach (var mo in cands)
        {
            var c = mo.GetComponentInChildren<Collider>(); if (c == null || c.isTrigger) continue;
            if (!FindSpot(c, x => x.GetComponentInParent<MoveableObject>() != null, out spot)) continue;
            Place(spot); yield return 0.4f; AimAt(c.bounds.center); yield return 0.2f;
            SendMouse(false, false, true); yield return 0.12f; SendMouse(false, false, false); yield return 0.5f;
            if (glove.IsHolding) { target = mo; col = c; glove.ForceRelease(); yield return 0.5f; break; }
            Say("S5 could not grab '" + mo.name + "'");
            if (cands.IndexOf(mo) > 12) break;
        }
        if (target == null) { Say("S5 no grabbable MoveableObject found"); yield break; }
        Say("S5 using '" + target.name + "'");

        foreach (var set in new[] { SoundSet.Original, SoundSet.A, SoundSet.B, SoundSet.C })
        {
            pa.gloveSoundSet = set;
            Place(spot); yield return 0.4f; AimAt(col.bounds.center); yield return 0.3f;
            int mk = Mark();
            SendMouse(false, false, true); yield return 0.12f; SendMouse(false, false, false);
            yield return 1.2f;
            bool held = glove.IsHolding;
            int mkRot = Mark();
            Key_(Key.Q, true); yield return 0.7f; Key_(Key.Q, false);
            yield return 0.8f;
            int mkHold = Mark();
            bool humPlayingBeforeDrop = false;
            foreach (var kv in tracks) if (kv.Value.playing && Ids(kv.Value.clip).Contains("glove_carry_hum")) humPlayingBeforeDrop = true;
            int mkDrop = Mark();
            SendMouse(false, false, true); yield return 0.12f; SendMouse(false, false, false);
            yield return 1.0f;
            bool humAfter = false;
            foreach (var kv in tracks) if (kv.Value.playing && Ids(kv.Value.clip).Contains("glove_carry_hum")) humAfter = true;
            Say($"S5 set={set} held={held} holdingAfterDrop={glove.IsHolding}; pickup phase: {Summ(mk, "glove_")}; hum playing while held={humPlayingBeforeDrop}, still playing 1s after drop={humAfter}; rotate: {Summ(mkRot, "glove_rotate")}; drop: {Summ(mkDrop, "glove_drop")}");
            if (glove.IsHolding) { glove.ForceRelease(); yield return 0.5f; }
        }
        pa.gloveSoundSet = SoundSet.Original;
    }

    static IEnumerator Sec6_Misc()
    {
        Say("S6 --- misc hooks ---");
        var fps = Fps;
        // prop_wake
        EnablePhysicsOnInteract prop = null;
        foreach (var p in UnityEngine.Object.FindObjectsByType<EnablePhysicsOnInteract>(FindObjectsInactive.Exclude))
            if (!p.HasBeenActivated) { prop = p; break; }
        if (prop == null) Say("S6 no inactive EnablePhysicsOnInteract");
        else
        {
            Place(prop.transform.position + Vector3.up * 3f + Vector3.back * 3f);
            int mk = Mark();
            prop.ActivatePhysics();
            yield return 0.4f;
            var ev = Since(mk, "prop_wake");
            Say($"S6 prop_wake via ActivatePhysics on '{prop.name}': starts={ev.Count} {(ev.Count > 0 ? ev[0].clip + " " + ev[0].extra : "")}");
            prop.ActivatePhysics();
            yield return 0.3f;
            Say("S6 prop_wake second ActivatePhysics call total starts=" + Since(mk, "prop_wake").Count + " (should stay 1)");
        }

        // reset switch via real collision
        var rs = UnityEngine.Object.FindAnyObjectByType<ResetSwitch>();
        if (rs == null) Say("S6 no ResetSwitch in scene");
        else
        {
            var c = rs.GetComponent<Collider>();
            if (c == null) c = rs.GetComponentInChildren<Collider>();
            Say($"S6 ResetSwitch '{rs.name}' collider={(c ? c.GetType().Name : "none")} isTrigger={(c ? c.isTrigger : false)} resetSound='{rs.resetSound}' has={AudioManager.Has(rs.resetSound)}");
            int mk = Mark();
            if (c != null)
            {
                Place(c.bounds.center + Vector3.up * (c.bounds.extents.y + 1.5f));
                yield return 2.0f;
            }
            var ev = Since(mk, "reset_rewind");
            Say($"S6 reset_rewind after player dropped onto switch: starts={ev.Count} {(ev.Count > 0 ? ev[0].clip + " " + ev[0].extra : "")} player pos={fps.transform.position} switch bounds={c.bounds} floorUnderPlayer={FloorInfo()}");
        }

        // checkpoint reload
        var cm = CheckpointManager.Instance;
        bool created = false;
        if (cm == null) { cm = new GameObject("TEST_CheckpointManager").AddComponent<CheckpointManager>(); created = true; }
        Say("S6 CheckpointManager from scene=" + !created);
        Vector3 cpPos = fps.transform.position;
        cm.SetCheckpoint(cpPos, fps.transform.rotation);
        yield return 0.3f;
        int mk2 = Mark();
        cm.ReloadFromCheckpoint();
        yield return 2.5f;
        var resp = Since(mk2, "respawn");
        var fps2 = Fps;
        Say($"S6 after checkpoint reload: scene={SceneManager.GetActiveScene().name} respawn starts={resp.Count} {(resp.Count > 0 ? resp[0].clip + " " + resp[0].extra : "")} player pos={(fps2 ? fps2.transform.position.ToString() : "none")} (checkpoint {cpPos}); all events: {Summ(mk2)}");
        Playing("S6 after reload");

        // win
        var pm = UnityEngine.Object.FindAnyObjectByType<PauseMenu>();
        if (pm == null) Say("S6 no PauseMenu after reload");
        else
        {
            Say("S6 PauseMenu.complete assigned=" + (pm.complete != null));
            int mk = Mark();
            PauseMenu.Win("");
            yield return 0.3f;
            var ev = Since(mk, "level_complete");
            Say($"S6 Win(\"\") level_complete starts={ev.Count} {(ev.Count > 0 ? ev[0].clip + " " + ev[0].extra : "")} AudioListener.pause={AudioListener.pause}");
            yield return 1.0f;
        }
        Time.timeScale = 1f; AudioListener.pause = false;
    }

    // ---------- MENU ----------
    static IEnumerator MenuRoutine(bool forceLoad)
    {
        Say("scene=" + SceneManager.GetActiveScene().name);
        yield return 1.5f;
        Playing("M menu after settle");
        var mm = UnityEngine.Object.FindAnyObjectByType<MainMenu>();
        Say("M MainMenu found=" + (mm != null) + " gameScene='" + (mm ? mm.gameScene : "-") + "' existsInBuild=" + (SceneUtility.GetBuildIndexByScenePath("Assets/Out of Scale/" + (mm ? mm.gameScene : "") + ".unity") >= 0));
        var btn = UnityEngine.Object.FindAnyObjectByType<UIButtonFx>();
        if (btn != null)
        {
            var ped = new PointerEventData(EventSystem.current);
            int mk = Mark();
            btn.OnPointerEnter(ped);
            yield return 0.4f;
            Say("M hover: " + Summ(mk));
            mk = Mark();
            btn.OnPointerClick(ped);
            yield return 0.4f;
            Say("M click: " + Summ(mk));
        }
        else Say("M no UIButtonFx found");

        int mkp = Mark();
        string loadedScene = null; double loadedAt = 0;
        UnityEngine.Events.UnityAction<Scene, LoadSceneMode> cb = (s, lm) => { loadedScene = s.name; loadedAt = EditorApplication.timeSinceStartup; };
        SceneManager.sceneLoaded += cb;
        double pressAt = EditorApplication.timeSinceStartup;
        mm.Play();
        yield return 0.15f;
        Say("M Play(): ui_start starts=" + Since(mkp, "ui_start").Count + " " + Summ(mkp));
        if (forceLoad)
        {
            Say("M forcing SceneManager.LoadScene('OutOfScale Final') 0.15s after Play() because gameScene is not in build");
            SceneManager.LoadScene("OutOfScale Final");
        }
        yield return 3.0f;
        SceneManager.sceneLoaded -= cb;
        Say($"M after Play(): loaded scene='{loadedScene}' at +{loadedAt - pressAt:F2}s; active scene={SceneManager.GetActiveScene().name}");
        AudioSource bell = null;
        foreach (var e in events) { }
        foreach (var kv in tracks) if (kv.Value.clip != null && Ids(kv.Value.clip).Contains("ui_start")) bell = kv.Key;
        Say("M ui_start source state now: " + (bell ? $"playing={bell.isPlaying} time={bell.time:F2} clipLen={(bell.clip ? bell.clip.length : 0):F2}" : "none"));
        foreach (var e in events) if (e.kind == "STOP " && e.ids.Contains("ui_start")) Say($"M ui_start STOP event at {e.t - t0:F2}s ({e.extra}); loaded at {loadedAt - t0:F2}s");
        Playing("M after load");
    }
}
