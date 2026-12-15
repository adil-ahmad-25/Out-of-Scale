using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.LowLevel;

namespace OutOfScale
{
    // Play-mode check that the controls panel over an object stays steady: puts the player's camera at several
    // distances from a few objects, turns it very slightly left-right, and records how far the panel jumps between
    // frames. Writes Temp/ClaudeCommands/ControlPromptTest.report. Changes nothing in the scene.
    [InitializeOnLoad]
    public static class ControlPromptTest
    {
        const string Key = "OutOfScale.ControlPromptTest.Running";
        const string ReportPath = "Temp/ClaudeCommands/ControlPromptTest.report";
        static readonly string[] names = { "Cube_SteamPunkCenterPivot (1)", "Container (2)", "Pipe_cross (1)", "Magnet", "Case" };
        static readonly float[] gaps = { 0.4f, 0.8f, 1.5f, 3f };
        static readonly StringBuilder sb = new StringBuilder();
        static double stepAt;
        static bool ready;
        static int index, frame;
        static Camera cam;
        static SizeGun gun;
        static RectTransform panel;
        static CanvasGroup fade;
        static Vector2 last, min, max;
        static float worst, total;
        static int seen, flips;
        static Vector3 pos;
        static Quaternion look;

        static ControlPromptTest()
        {
            if (!SessionState.GetBool(Key, false)) return;
            EditorApplication.playModeStateChanged += s =>
            {
                if (s != PlayModeStateChange.EnteredPlayMode) return;
                stepAt = EditorApplication.timeSinceStartup + 4.0;
                // run first in the game's own Update, so the gun sees the camera where this puts it
                var loop = PlayerLoop.GetCurrentPlayerLoop();
                for (int i = 0; i < loop.subSystemList.Length; i++)
                {
                    if (loop.subSystemList[i].type != typeof(UnityEngine.PlayerLoop.Update)) continue;
                    var list = loop.subSystemList[i].subSystemList.ToList();
                    list.Insert(0, new PlayerLoopSystem { type = typeof(ControlPromptTest), updateDelegate = Tick });
                    loop.subSystemList[i].subSystemList = list.ToArray();
                }
                PlayerLoop.SetPlayerLoop(loop);
            };
        }

        [MenuItem("Tools/Out of Scale/Debug/Control Prompt Test")]
        static void Run()
        {
            SessionState.SetBool(Key, true);
            File.WriteAllText(ReportPath, "running");
            EditorApplication.EnterPlaymode();
        }

        static bool done;

        static void Tick()
        {
            if (done) return;
            if (!EditorApplication.isPlaying) { Finish(); return; }
            if (EditorApplication.timeSinceStartup < stepAt) return;
            try { Step(); }
            catch (System.Exception e) { sb.AppendLine("TEST FAILED: " + e); Finish(); EditorApplication.ExitPlaymode(); }
        }

        static int lastFrame = -1;

        static void Step()
        {
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            if (!ready) { Prepare(); return; }
            if (PauseMenu.PromptOpen) PauseMenu.ReleasePrompt(); // tutorial pop-ups freeze the game
            if (index >= names.Length * gaps.Length) { if (!walked) Walk(); else Carry(); return; }

            var t = Object.FindObjectsByType<OutlineTarget>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(o => o.name == names[index / gaps.Length]);
            if (t == null) { index++; return; }
            if (panel == null)
            {
                var prompt = Object.FindAnyObjectByType<ObjectControlPrompt>();
                var f = BindingFlags.NonPublic | BindingFlags.Instance;
                if (prompt != null)
                {
                    panel = (RectTransform)typeof(ObjectControlPrompt).GetField("root", f).GetValue(prompt);
                    fade = (CanvasGroup)typeof(ObjectControlPrompt).GetField("fade", f).GetValue(prompt);
                }
                if (panel == null && frame++ > 200) throw new System.Exception("no panel");
                if (panel == null) return;
                frame = 0;
            }

            if (frame == 0)
            {
                var b = t.GetComponentsInChildren<Collider>().First(c => !c.isTrigger).bounds;
                Vector3 best = Vector3.forward; float far = -1;
                for (int i = 0; i < 16; i++)
                {
                    Vector3 d = Quaternion.Euler(0, i * 22.5f + 10f, 0) * Vector3.forward;
                    float open = 20f;
                    foreach (var h in Physics.RaycastAll(b.center, d, 20f, ~0, QueryTriggerInteraction.Ignore))
                        if (h.collider.GetComponentInParent<OutlineTarget>() != t) open = Mathf.Min(open, h.distance);
                    if (open > far) { far = open; best = d; }
                }
                // in front of the face, looking at a point off to one side of it, as a player would
                Vector3 eye = b.center + best * 30f;
                float surface = b.IntersectRay(new Ray(eye, -best), out float hit) ? 30f - hit : b.extents.magnitude;
                pos = b.center + best * (surface + gaps[index % gaps.Length]) + Vector3.up * b.extents.y * 0.3f;
                look = Quaternion.LookRotation(-best) * Quaternion.Euler(4f, 8f, 0f);
                worst = total = 0f; seen = flips = 0;
                min = Vector2.one * 99999f; max = -min;
            }
            else if (frame > 30 && fade.alpha > 0.5f)
            {
                Vector2 p = panel.anchoredPosition;
                if (seen > 0)
                {
                    float jump = (p - last).magnitude;
                    worst = Mathf.Max(worst, jump); total += jump;
                    if (jump > 20f) flips++;
                }
                min = Vector2.Min(min, p); max = Vector2.Max(max, p);
                last = p; seen++;
            }

            // a hand resting on the mouse: a quarter of a degree either way
            cam.transform.SetPositionAndRotation(pos, look * Quaternion.Euler(Mathf.Sin(frame * 0.23f) * 0.25f, Mathf.Sin(frame * 0.31f) * 0.25f, 0f));
            if (++frame < 150) return;
            sb.AppendLine($"{t.name} from {gaps[index % gaps.Length]} m: frames {seen}, biggest jump {worst:0.0}, average {(seen > 1 ? total / (seen - 1) : 0):0.0}, jumps over 20: {flips}, range x {min.x:0}..{max.x:0} y {min.y:0}..{max.y:0}, target {(gun.CurrentTarget ? gun.CurrentTarget.name : "none")}" +
                (seen > 0 ? "" : $" | paused={PauseMenu.IsPaused} cutscene={PauseMenu.InCutscene} gunOn={gun.isActiveAndEnabled} timeScale={Time.timeScale} cam={cam.name} {cam.transform.position} wanted {pos} ahead={(Physics.Raycast(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)), out var ahead, 100f, ~LayerMask.GetMask("ObjectBarrier", "Glass")) ? ahead.collider.name + " " + ahead.distance.ToString("0.00") + (ahead.collider.GetComponent<ResizableObject>() ? " resizable" : "") : "nothing")}"));
            frame = 0; index++;
        }

        static bool oldBobOn;
        static Transform camParent;
        static Vector3 camLocal;
        static int walkFrame;
        static FPSController player;
        static Collider walkTarget;
        static Vector2 lastOffset;
        static float walkWorst, walkTotal;
        static int walkSeen;

        // The player really walks (W held) towards a box. As each frame is drawn, compare the panel with the box's
        // position on screen: the gap between them should change smoothly, not shake.
        static void Walk()
        {
            if (walkFrame == 0)
            {
                player = Object.FindObjectsByType<FPSController>(FindObjectsInactive.Include, FindObjectsSortMode.None).First();
                walkTarget = Object.FindObjectsByType<OutlineTarget>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).First(o => o.name == names[0]).GetComponent<Collider>();
                cam.transform.SetParent(camParent, false);
                cam.transform.localPosition = camLocal;
                foreach (var h in Object.FindObjectsByType<HeadBob>(FindObjectsInactive.Include, FindObjectsSortMode.None)) h.enabled = oldBobOn;
                foreach (var h in Object.FindObjectsByType<PlayerHeadBob>(FindObjectsInactive.Include, FindObjectsSortMode.None)) h.enabled = true;
                player.enabled = true;
                Vector3 dir = new Vector3(0.82f, 0f, 0.57f);
                var rb = player.GetComponent<Rigidbody>();
                rb.isKinematic = false;
                Vector3 at = walkTarget.bounds.center + dir * (walkTarget.bounds.extents.magnitude + 4f);
                at.y = walkTarget.bounds.min.y + 1.2f;
                rb.position = at; player.transform.position = at; rb.linearVelocity = Vector3.zero;
                player.SetLookRotation(Quaternion.LookRotation(-dir));
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += Drawn;
            }
            walkFrame++;
            if (walkFrame > 60) UnityEngine.InputSystem.InputSystem.QueueStateEvent(UnityEngine.InputSystem.Keyboard.current, new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.W));
            if (walkFrame < 400) return;
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(UnityEngine.InputSystem.Keyboard.current, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= Drawn;
            sb.AppendLine($"walking (old head bob on: {oldBobOn}): frames {walkSeen}, biggest shake {walkWorst:0.0} px, average {(walkSeen > 0 ? walkTotal / walkSeen : 0):0.00} px, ended {Vector3.Distance(cam.transform.position, walkTarget.ClosestPoint(cam.transform.position)):0.0} m away, screen {Screen.width}x{Screen.height}");
            walked = true;
        }

        // ---- carrying: grab an object with the glove, then stand, strafe, turn and spin it ----

        static readonly string[] carryNames = { "Cube_SteamPunkCenterPivot", "Magnet", "Book" };
        // each object is carried twice: as the game has it, then with the other physics smoothing, to compare
        static bool compare;
        static readonly string[] phases = { "standing", "strafing", "turning", "spinning it" };
        const float PhaseSeconds = 2f;
        static bool walked;
        static int carry, phase = -1;
        static double phaseEnd;
        static UltraGlove glove;
        static Rigidbody carried;
        static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        static RectTransform left, right;

        class Shake
        {
            Vector2 last, lastStep; int n; float lastDt;
            public float worst, total; public int seen;
            readonly List<float> all = new List<float>();
            // how much the on-screen speed changes from one frame to the next, as px per 60 fps frame
            public void Add(Vector2 p, float dt)
            {
                Vector2 step = (p - last) / Mathf.Max(dt, 0.0001f) / 60f;
                if (n >= 2) { float d = (step - lastStep).magnitude; worst = Mathf.Max(worst, d); total += d; seen++; all.Add(d); }
                last = p; lastStep = step; n++;
            }
            public override string ToString() => $"typical {(seen > 0 ? all.OrderBy(v => v).ElementAt(seen / 2) : 0):0.00} avg {(seen > 0 ? total / seen : 0):0.00} worst {worst:0.0}";
        }
        static Shake panelToObject, panelOnScreen, objectOnScreen;
        static int carryFrames, carryShown;
        static Vector3 phaseStart;
        static float moved;

        static void Keys(params UnityEngine.InputSystem.Key[] keys) =>
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(UnityEngine.InputSystem.Keyboard.current, new UnityEngine.InputSystem.LowLevel.KeyboardState(keys));

        static void Look(float yaw, float pitch)
        {
            typeof(FPSController).GetField("yRotation", Private).SetValue(player, yaw);
            typeof(FPSController).GetField("xRotation", Private).SetValue(player, pitch);
        }

        static void Carry()
        {
            if (glove == null)
            {
                glove = Object.FindObjectsByType<UltraGlove>(FindObjectsInactive.Include, FindObjectsSortMode.None).First();
                sb.AppendLine($"glove was {(glove.isActiveAndEnabled ? "already on" : "off until now, as when it is picked up after the gun")}");
                glove.gameObject.SetActive(true);
                var prompt = Object.FindAnyObjectByType<ObjectControlPrompt>();
                left = (RectTransform)typeof(ObjectControlPrompt).GetField("holdLeft", Private).GetValue(prompt);
                right = (RectTransform)typeof(ObjectControlPrompt).GetField("holdRight", Private).GetValue(prompt);
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += CarryDrawn;
                stepAt = EditorApplication.timeSinceStartup + 1.5;
                return;
            }
            if (carry >= carryNames.Length)
            {
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= CarryDrawn;
                Finish(); EditorApplication.ExitPlaymode(); return;
            }
            if (phase == -1) // stand in front of it
            {
                var m = Object.FindObjectsByType<MoveableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(o => o.name == carryNames[carry] && o.canBeMoved);
                if (m == null) { sb.AppendLine($"carry {carryNames[carry]}: not found or not movable"); carry++; return; }
                carried = m.GetComponent<Rigidbody>();
                var b = m.GetComponentsInChildren<Collider>().First(c => !c.isTrigger).bounds;
                Vector3 best = Vector3.forward; float far = -1;
                for (int i = 0; i < 16; i++)
                {
                    Vector3 d = Quaternion.Euler(0, i * 22.5f, 0) * Vector3.forward; float open = 6f;
                    foreach (var h in Physics.RaycastAll(b.center, d, 6f, ~0, QueryTriggerInteraction.Ignore))
                        if (h.collider.attachedRigidbody != carried) open = Mathf.Min(open, h.distance);
                    if (open > far) { far = open; best = d; }
                }
                Vector3 at = b.center + best * Mathf.Min(far - 0.6f, b.extents.magnitude + 1.8f);
                if (Physics.Raycast(at + Vector3.up * 0.2f, Vector3.down, out var floor, 6f, ~0, QueryTriggerInteraction.Ignore))
                    at.y = floor.point.y + (player.transform.position.y - player.GetComponent<Collider>().bounds.min.y) + 0.05f;
                var rb = player.GetComponent<Rigidbody>();
                rb.position = at; player.transform.position = at; rb.linearVelocity = Vector3.zero;
                Aim(b.center);
                phase = 0; phaseEnd = 0; stepAt = EditorApplication.timeSinceStartup + 0.6;
                return;
            }
            if (phaseEnd == 0)
            {
                if (!glove.IsHolding)
                {
                    Aim(carried.GetComponentsInChildren<Collider>().First(c => !c.isTrigger).bounds.center);
                    cam.transform.rotation = Quaternion.Euler((float)typeof(FPSController).GetField("xRotation", Private).GetValue(player), (float)typeof(FPSController).GetField("yRotation", Private).GetValue(player), 0f);
                    typeof(UltraGlove).GetMethod("GrabObject", Private).Invoke(glove, null);
                    if (!glove.IsHolding)
                    {
                        Physics.Raycast(cam.transform.position, cam.transform.forward, out var hit, 50f);
                        sb.AppendLine($"carry {carryNames[carry]}: could not grab (looking at {(hit.collider ? hit.collider.name : "nothing")} {hit.distance:0.0} m)");
                        carry++; phase = -1; return;
                    }
                    Look((float)typeof(FPSController).GetField("yRotation", Private).GetValue(player), 0f); // look level, object floats ahead
                    if (compare) carried.interpolation = carried.interpolation == RigidbodyInterpolation.Interpolate ? RigidbodyInterpolation.Extrapolate : RigidbodyInterpolation.Interpolate;
                    sb.AppendLine($"carry {carryNames[carry]}: physics interpolation {carried.interpolation}");
                    stepAt = EditorApplication.timeSinceStartup + 1.5;
                    return;
                }
                phaseEnd = Time.timeAsDouble + PhaseSeconds;
                panelToObject = new Shake(); panelOnScreen = new Shake(); objectOnScreen = new Shake(); carryFrames = carryShown = 0;
                phaseStart = player.transform.position; moved = 0f;
            }
            moved = Mathf.Max(moved, Vector3.Distance(phaseStart, player.transform.position));
            double t = phaseEnd - Time.timeAsDouble;
            if (phase == 1) Keys((t % 1.0) > 0.5 ? UnityEngine.InputSystem.Key.A : UnityEngine.InputSystem.Key.D);
            if (phase == 2) Look((float)typeof(FPSController).GetField("yRotation", Private).GetValue(player) + (t > PhaseSeconds / 2 ? 60f : -60f) * Time.deltaTime, 0f);
            if (phase == 3) { if ((t % 0.5) > 0.4) Keys(UnityEngine.InputSystem.Key.Q); else Keys(); }
            if (t > 0) return;

            Keys();
            sb.AppendLine($"   {phases[phase]}: frames {carryFrames}, panels visible {carryShown}, still held {glove.IsHolding}, player moved {moved:0.0} m | panel against object {panelToObject} | panel on screen {panelOnScreen} | object on screen {objectOnScreen}");
            phaseEnd = 0; phase++;
            stepAt = EditorApplication.timeSinceStartup + 0.5;
            if (phase < phases.Length && glove.IsHolding) return;
            glove.ForceRelease();
            phase = -1;
            if (compare) carry++;
            compare = !compare;
        }

        static void Aim(Vector3 at)
        {
            Vector3 e = Quaternion.LookRotation(at - cam.transform.position).eulerAngles;
            Look(e.y, e.x > 180f ? e.x - 360f : e.x);
        }

        static void CarryDrawn(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera c)
        {
            if (c != cam || phaseEnd == 0 || panelToObject == null || Time.frameCount == lastDrawn) return;
            lastDrawn = Time.frameCount; carryFrames++;
            if (fade.alpha < 0.5f || !left.gameObject.activeInHierarchy) return;
            carryShown++;
            Vector2 obj = cam.WorldToScreenPoint(carried.transform.position);
            // the two panels' midpoint, so the object turning (and its width changing) does not count as shaking
            Vector2 mid = ((Vector2)left.position + (Vector2)right.position) * 0.5f;
            float dt = Time.deltaTime;
            panelToObject.Add(mid - obj, dt); panelOnScreen.Add(mid, dt); objectOnScreen.Add(obj, dt);
            if (carryShown == 20) ScreenCapture.CaptureScreenshot($"Temp/Captures/carry_{carry}_{phase}.png");
        }

        static int samples, lastDrawn = -1;
        static Vector2 lastStep;

        static void Drawn(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera c)
        {
            if (c != cam || walkFrame < 75 || fade.alpha < 0.5f || Time.frameCount == lastDrawn) return;
            lastDrawn = Time.frameCount;
            var b = walkTarget.bounds;
            Vector3 world = new Vector3(b.center.x, b.max.y, b.center.z);
            Vector3 on = cam.WorldToScreenPoint(world);
            if (on.z < 1.6f + b.extents.x || on.y > Screen.height * 0.8f) return; // close up the panel is pinned to the top edge
            Vector2 offset = (Vector2)panel.position - (Vector2)on;
            samples++;
            Vector2 step = offset - lastOffset;
            if (samples > 2)
            {
                float shake = (step - lastStep).magnitude; // a smooth drift leaves this near zero
                walkWorst = Mathf.Max(walkWorst, shake); walkTotal += shake; walkSeen++;
            }
            lastStep = step; lastOffset = offset;
        }

        static void Prepare()
        {
            ready = true;
            EditorApplication.ExecuteMenuItem("Window/General/Game"); // key presses only reach a focused Game view
            oldBobOn = Object.FindObjectsByType<HeadBob>(FindObjectsInactive.Include, FindObjectsSortMode.None).Any(h => h.enabled);
            if (PauseMenu.PromptOpen) PauseMenu.ReleasePrompt();
            foreach (var d in Object.FindObjectsByType<UnityEngine.Playables.PlayableDirector>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) { d.Stop(); d.enabled = false; }
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (mb.GetType().Name.Contains("Opening") || mb is FPSController || mb is PlayerHeadBob || mb is HeadBob || mb is TutorialPopupTrigger) { mb.StopAllCoroutines(); mb.enabled = false; }
            // ending the opening switches the player back on, so this comes after it
            foreach (var pl in Object.FindObjectsByType<FPSController>(FindObjectsInactive.Include, FindObjectsSortMode.None)) pl.enabled = false;
            foreach (var hb in Object.FindObjectsByType<PlayerHeadBob>(FindObjectsInactive.Include, FindObjectsSortMode.None)) hb.enabled = false;
            // the opening was cut short: hand control back
            typeof(PauseMenu).GetProperty("InCutscene", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, false);
            typeof(PauseMenu).GetField("InCutscene", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, false);
            gun = Object.FindObjectsByType<SizeGun>(FindObjectsInactive.Include, FindObjectsSortMode.None).First();
            gun.gameObject.SetActive(true);
            cam = gun.playerCamera != null ? gun.playerCamera : Camera.main;
            camParent = cam.transform.parent; camLocal = cam.transform.localPosition;
            cam.transform.SetParent(null, true); // the body must not carry it
            foreach (var a in cam.GetComponentsInParent<Animator>()) a.enabled = false;
            sb.AppendLine("guns: " + string.Join(", ", Object.FindObjectsByType<SizeGun>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(g => $"{g.transform.root.name}/{g.name} on={g.isActiveAndEnabled} cam={(g.playerCamera ? g.playerCamera.name : "none")} range={g.range}")));
            sb.AppendLine($"paused={PauseMenu.IsPaused} cutscene={PauseMenu.InCutscene} gun active={gun.gameObject.activeInHierarchy} fov={cam.fieldOfView} panels={Object.FindObjectsByType<ObjectControlPrompt>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length}");
            stepAt = EditorApplication.timeSinceStartup + 1.0;
        }

        static void Finish()
        {
            SessionState.SetBool(Key, false);
            done = true;
            PlayerLoop.SetPlayerLoop(PlayerLoop.GetDefaultPlayerLoop());
            File.WriteAllText(ReportPath, sb.ToString());
        }
    }
}
