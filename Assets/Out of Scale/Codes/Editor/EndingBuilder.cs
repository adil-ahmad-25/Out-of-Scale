using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;
using UnityEngine.UI;

namespace OutOfScale
{
    // Builds the ending in OutOfScale Final.unity. Safe to re-run (everything is found and refreshed, never duplicated).
    //   Tools > Out of Scale > Ending > Build Ending
    // Creates / refreshes: "Ending" root (PlayableDirector + SignalReceiver + EndingDirector + music AudioSource),
    // "EndingLookTarget", "Ending Canvas" (black fade, title + credits roll, Esc hint), "Ending Vignette" volume,
    // Ending/EndingTimeline.playable with its signals and animation clips, and an EndingTrigger on the lift's trigger.
    // The lift's LiftController is switched off; the Timeline does its job.
    // Report: Temp/ClaudeCommands/EndingBuilder.report
    public static class EndingBuilder
    {
        const string FinalScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string EndingFolder = "Assets/Out of Scale/Ending";
        const string TimelinePath = EndingFolder + "/EndingTimeline.playable";
        const string ProfilePath = EndingFolder + "/EndingVignette.asset";
        const string CreditsPath = "Assets/Out of Scale/UI/Credits.txt";
        const string UIFolder = "Assets/Out of Scale/UI";
        const string FontFolder = UIFolder + "/Fonts";
        const float LookTargetDistance = 8f;

        // Timeline, in seconds
        const float LookStart = 0.2f, LookEnd = 2.3f;
        const float DoorStart = 0.6f, DoorEnd = 2.2f;
        const float LiftStart = 2.4f, LiftEnd = 8f;
        const float AudioFadeAt = 5f;
        const float VignetteStart = 5f, VignetteEnd = 6.5f;
        const float BlackStart = 6f, BlackEnd = 9f;
        const float TitleStart = 10f, TitleEnd = 11.2f;
        const float HintAt = 10f;
        const float CreditsAt = 13f;
        const double Duration = 14.0;

        static readonly Color Brass = Hex("E3B26A");
        static readonly Color Muted = Hex("B9AE9C");
        static readonly Color Bronze = Hex("3E3021");
        static readonly Color GunBrass = Hex("78781E");
        static readonly Color GunBrassDark = Hex("5E5E18");
        static readonly Color Iron = Hex("474747");
        static readonly Color IronDark = Hex("363636");
        static readonly Color IronDeep = Hex("1E1E1E");

        static TMP_FontAsset titleFont, bodyFont;
        static Material titleFaceMat, titleShadowMat;

        // What Run() works out in the scene, handed to the timeline builder
        class Parts
        {
            public LiftController lift;
            public Transform liftRoot;
            public Transform camera;
            public Transform lookTarget;
            public GameObject ending;
            public PlayableDirector director;
            public SignalReceiver receiver;
            public EndingDirector endingDirector;
            public Volume volume;
            public CanvasGroup black;
            public CanvasGroup title;
            public CanvasGroup hint;
            public CreditsRoll roll;
            public AudioSource music;
        }

        [MenuItem("Tools/Out of Scale/Ending/Build Ending")]
        public static void BuildEnding()
        {
            var log = new StringBuilder();
            try { Run(log); }
            catch (System.Exception e)
            {
                log.AppendLine("FAILED: " + e);
                Debug.LogError("[EndingBuilder] " + e);
            }
            EndingEditorTools.Report("EndingBuilder", log);
        }

        static void Run(StringBuilder log)
        {
            Scene scene = EndingEditorTools.OpenScene(FinalScenePath, log);
            if (!scene.IsValid()) return;

            var p = new Parts();

            // ---- the lift
            var lifts = EndingEditorTools.Components<LiftController>(scene).ToList();
            p.lift = lifts.FirstOrDefault(c => EndingEditorTools.PathOf(c.transform).Contains("LastLevel")) ?? lifts.FirstOrDefault();
            if (p.lift == null) { log.AppendLine("No LiftController in the scene."); return; }
            if (lifts.Count > 1) log.AppendLine($"WARNING: {lifts.Count} LiftControllers found; using {EndingEditorTools.PathOf(p.lift.transform)}");
            if (p.lift.lift == null) { log.AppendLine("LiftController.lift is empty; nothing to move."); return; }
            p.liftRoot = p.lift.lift;
            log.AppendLine("LiftController: " + EndingEditorTools.PathOf(p.lift.transform));
            log.AppendLine("Lift root (moved by the Timeline, parent of the player): " + EndingEditorTools.PathOf(p.liftRoot));
            log.AppendLine("Door: " + (p.lift.door != null ? EndingEditorTools.PathOf(p.lift.door) : "(none)"));

            // ---- the player camera
            var player = EndingEditorTools.Components<FPSController>(scene).FirstOrDefault();
            p.camera = player != null && player.cameraHolder != null ? player.cameraHolder : (Camera.main != null ? Camera.main.transform : null);
            if (p.camera == null) { log.AppendLine("No player camera found (FPSController.cameraHolder / Main Camera)."); return; }
            log.AppendLine("Camera track bound to: " + EndingEditorTools.PathOf(p.camera) + " (FPSController.cameraHolder)");
            CheckPostProcessing(p.camera, log);

            LoadUiAssets(log);
            EndingEditorTools.EnsureFolder(EndingFolder);

            // ---- Ending root
            p.ending = EndingEditorTools.FindRoot(scene, "Ending") ?? EndingEditorTools.NewRoot(scene, "Ending");
            p.director = EndingEditorTools.GetOrAdd<PlayableDirector>(p.ending);
            p.director.playOnAwake = false;
            p.director.extrapolationMode = DirectorWrapMode.Hold;
            p.director.timeUpdateMode = DirectorUpdateMode.GameTime;
            p.receiver = EndingEditorTools.GetOrAdd<SignalReceiver>(p.ending);
            p.endingDirector = EndingEditorTools.GetOrAdd<EndingDirector>(p.ending);

            var musicTr = p.ending.transform.Find("Ending Music");
            var musicGo = musicTr != null ? musicTr.gameObject : new GameObject("Ending Music");
            musicGo.transform.SetParent(p.ending.transform, false);
            p.music = EndingEditorTools.GetOrAdd<AudioSource>(musicGo);
            p.music.playOnAwake = false;
            p.music.loop = false;
            p.music.spatialBlend = 0f;

            // ---- trigger + disable the lift script
            SetUpTrigger(p, log);

            // ---- look target, canvas, vignette
            p.lookTarget = SetUpLookTarget(scene, p, player, log);
            SetUpCanvas(scene, p, log);
            SetUpVignette(scene, p, log);

            // ---- director fields
            p.endingDirector.director = p.director;
            p.endingDirector.liftRoot = p.liftRoot;
            p.endingDirector.blackOverlay = p.black;
            p.endingDirector.escHint = p.hint;
            p.endingDirector.credits = p.roll;
            EditorUtility.SetDirty(p.endingDirector);

            // ---- timeline
            BuildTimeline(p, log);
            EditorUtility.SetDirty(p.director);
            EditorUtility.SetDirty(p.receiver);

            AddToBuildSettings(log);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            log.AppendLine("Saved " + FinalScenePath);
        }

        // ---------------------------------------------------------------- scene pieces

        static void SetUpTrigger(Parts p, StringBuilder log)
        {
            var lc = p.lift;
            Undo.RecordObject(lc, "Build Ending");
            lc.enabled = false;
            EditorUtility.SetDirty(lc);

            // The trigger collider that starts the lift today: on the LiftController's object, else below it
            Collider trigger = lc.GetComponents<Collider>().FirstOrDefault(c => c.isTrigger)
                ?? lc.GetComponentsInChildren<Collider>(true).FirstOrDefault(c => c.isTrigger);
            GameObject host = trigger != null ? trigger.gameObject : lc.gameObject;
            if (trigger == null) log.AppendLine("WARNING: no trigger collider found on the lift; EndingTrigger put on the LiftController object.");

            var et = EndingEditorTools.GetOrAdd<EndingTrigger>(host);
            et.playerTag = lc.playerTag;
            et.director = p.endingDirector;
            EditorUtility.SetDirty(et);
            log.AppendLine($"LiftController disabled; EndingTrigger on {EndingEditorTools.PathOf(host.transform)} (trigger collider: {(trigger != null ? trigger.GetType().Name : "none")})");
        }

        static Transform SetUpLookTarget(Scene scene, Parts p, FPSController player, StringBuilder log)
        {
            // Keep a target someone moved by hand; re-place one that is still where the builder last put it (or that
            // an older build placed before this was remembered)
            var existing = EndingEditorTools.Components<Transform>(scene).FirstOrDefault(t => t.name == "EndingLookTarget");
            string autoKey = "OutOfScale.EndingLookTarget.Auto." + scene.path;
            string stored = EditorPrefs.GetString(autoKey, "");
            if (existing != null && stored != "" && TryParseVector(stored, out Vector3 auto) && Vector3.Distance(existing.position, auto) > 0.01f)
            {
                log.AppendLine($"EndingLookTarget kept at {existing.position} (moved by hand)");
                return existing;
            }

            // Cage = a child of the lift called ...cage..., else the whole lift model
            Transform top = p.liftRoot;
            for (var t = p.liftRoot; t != null; t = t.parent)
                if (t.name.ToLowerInvariant() == "lift") { top = t; break; }
            var cage = top.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t.name.ToLowerInvariant().Contains("cage"));
            var rends = (cage != null ? cage : top).GetComponentsInChildren<Renderer>();
            if (rends.Length == 0) rends = top.GetComponentsInChildren<Renderer>();
            Bounds b = rends.Length > 0 ? rends[0].bounds : new Bounds(top.position, Vector3.one * 2f);
            foreach (var r in rends) b.Encapsulate(r.bounds);
            Vector3 centre = b.center;

            // Outward = from the cage centre through the entrance, which is where the door sits once CLOSED. The scene
            // holds it open (swung round the cage), so turn its centre about its pivot by the closing swing.
            Vector3 doorPos = p.lift.door != null ? p.lift.door.position : top.position;
            if (p.lift.door != null)
            {
                var door = p.lift.door;
                var dr = door.GetComponentsInChildren<Renderer>();
                if (dr.Length > 0)
                {
                    Bounds db = dr[0].bounds;
                    foreach (var r in dr) db.Encapsulate(r.bounds);
                    Quaternion parent = door.parent != null ? door.parent.rotation : Quaternion.identity;
                    Quaternion swing = parent * Quaternion.Euler(p.lift.closedRotation) * Quaternion.Inverse(door.localRotation) * Quaternion.Inverse(parent);
                    doorPos = door.position + swing * (db.center - door.position);
                }
            }
            Vector3 dir = doorPos - centre;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = top.forward;
            dir.y = 0f;
            dir.Normalize();

            // Eye height: floor under the cage centre + how high the camera sits above the player's feet
            Physics.SyncTransforms();
            float floorY = b.min.y;
            if (Physics.Raycast(centre, Vector3.down, out RaycastHit hit, b.size.y + 2f, ~0, QueryTriggerInteraction.Ignore))
                floorY = hit.point.y;
            float eye = 1.7f;
            if (player != null && p.camera != null)
            {
                float feet = player.groundCheck != null ? player.groundCheck.position.y : player.transform.position.y - 1f;
                eye = p.camera.position.y - feet;
            }

            Vector3 pos = centre + dir * LookTargetDistance;
            pos.y = floorY + eye;

            var go = existing != null ? existing.gameObject : EndingEditorTools.NewRoot(scene, "EndingLookTarget");
            go.transform.position = pos;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            EditorPrefs.SetString(autoKey, pos.x.ToString("R", inv) + "," + pos.y.ToString("R", inv) + "," + pos.z.ToString("R", inv));
            log.AppendLine($"EndingLookTarget {(existing != null ? "RE-PLACED" : "CREATED")} at {pos}: cage centre {centre} + {LookTargetDistance} m " +
                $"toward the entrance (closed door centre {doorPos}); floor y {floorY:F2} + eye height {eye:F2}. " +
                "Move it by hand if the view is off; rebuilds keep a hand-placed target.");
            return go.transform;
        }

        static bool TryParseVector(string s, out Vector3 v)
        {
            v = default;
            var parts = s.Split(',');
            return parts.Length == 3
                && float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v.x)
                && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v.y)
                && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v.z);
        }

        static void CheckPostProcessing(Transform cameraTransform, StringBuilder log)
        {
            var cam = cameraTransform.GetComponent<Camera>();
            var data = cameraTransform.GetComponent<UniversalAdditionalCameraData>();
            if (cam == null || data == null) return;
            if (!data.renderPostProcessing)
                log.AppendLine("WARNING: the player camera has Post Processing off; the vignette will not show.");
            if ((data.volumeLayerMask.value & 1) == 0)
                log.AppendLine("WARNING: the player camera's Volume Mask does not include Default; the vignette volume is on Default.");
        }

        static void SetUpVignette(Scene scene, Parts p, StringBuilder log)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name = "EndingVignette";
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            if (!profile.TryGet(out Vignette vignette))
            {
                vignette = profile.Add<Vignette>(false);
                vignette.name = "Vignette";
                AssetDatabase.AddObjectToAsset(vignette, profile);
            }
            vignette.active = true;
            vignette.intensity.Override(0.55f);
            vignette.smoothness.Override(0.45f);
            vignette.color.Override(Color.black);
            vignette.rounded.Override(false);
            EditorUtility.SetDirty(vignette);
            EditorUtility.SetDirty(profile);

            var tr = p.ending.transform.Find("Ending Vignette");
            var go = tr != null ? tr.gameObject : new GameObject("Ending Vignette");
            go.transform.SetParent(p.ending.transform, false);
            p.volume = EndingEditorTools.GetOrAdd<Volume>(go);
            float top = EndingEditorTools.Components<Volume>(scene).Where(v => v != p.volume).Select(v => v.priority).DefaultIfEmpty(0f).Max();
            p.volume.isGlobal = true;
            p.volume.priority = top + 10f;
            p.volume.weight = 0f;
            p.volume.sharedProfile = profile;
            EditorUtility.SetDirty(p.volume);
            log.AppendLine($"Vignette volume: global, priority {p.volume.priority}, weight 0, profile {ProfilePath}");
        }

        static void SetUpCanvas(Scene scene, Parts p, StringBuilder log)
        {
            var old = EndingEditorTools.FindRoot(scene, "Ending Canvas");
            if (old != null) Object.DestroyImmediate(old);

            int order = 100;
            foreach (var c in EndingEditorTools.Components<Canvas>(scene)) order = Mathf.Max(order, c.sortingOrder + 10);

            var go = EndingEditorTools.NewRoot(scene, "Ending Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            var t = go.transform;

            // Black fade
            var black = Img(t, "Black", Color.black);
            Stretch(black.rectTransform);
            p.black = black.gameObject.AddComponent<CanvasGroup>();
            p.black.alpha = 0f;
            p.black.interactable = false;
            p.black.blocksRaycasts = false;

            // Title and credits: the roll moves "Credits Scroll"; the title sits at its top
            var viewport = new GameObject("Credits Viewport", typeof(RectTransform)).GetComponent<RectTransform>();
            viewport.SetParent(t, false);
            Stretch(viewport);
            var scroll = new GameObject("Credits Scroll", typeof(RectTransform)).GetComponent<RectTransform>();
            scroll.SetParent(viewport, false);
            scroll.anchorMin = scroll.anchorMax = scroll.pivot = new Vector2(0.5f, 1f);
            scroll.sizeDelta = new Vector2(1200f, 100f);

            var title = Title(scroll, "OUT OF SCALE", 144f, new Vector2(1300f, 190f));
            p.title = title.gameObject.AddComponent<CanvasGroup>();
            p.title.alpha = 0f;
            p.title.interactable = false;
            p.title.blocksRaycasts = false;

            var text = Text(scroll, "Credits Text", "", bodyFont, 34f, Hex("F2EDE0"), TextAlignmentOptions.Top);
            text.textWrappingMode = TextWrappingModes.Normal;

            p.roll = viewport.gameObject.AddComponent<CreditsRoll>();
            p.roll.credits = AssetDatabase.LoadAssetAtPath<TextAsset>(CreditsPath);
            if (p.roll.credits == null) log.AppendLine("WARNING: " + CreditsPath + " not found; the roll will be empty.");
            p.roll.text = text;
            p.roll.title = title;
            p.roll.roleFont = titleFont;
            p.roll.scroll = scroll;
            p.roll.viewport = viewport;
            p.roll.width = 1200f;
            p.roll.speed = 80f;
            p.roll.startDelay = 0f;
            p.roll.loop = false;
            EditorUtility.SetDirty(p.roll);

            // Esc hint, bottom-right
            var hint = Text(t, "Esc Hint", "<color=#E3B26A><b>Esc</b></color>   Return to menu", bodyFont, 24f, Muted, TextAlignmentOptions.BottomRight);
            var hr = hint.rectTransform;
            hr.anchorMin = hr.anchorMax = hr.pivot = new Vector2(1f, 0f);
            hr.anchoredPosition = new Vector2(-60f, 42f);
            hr.sizeDelta = new Vector2(600f, 40f);
            p.hint = hint.gameObject.AddComponent<CanvasGroup>();
            p.hint.alpha = 0f;
            p.hint.interactable = false;
            p.hint.blocksRaycasts = false;

            log.AppendLine($"Ending Canvas: overlay, sorting order {order} (above every other canvas in the scene)");
        }

        // ---------------------------------------------------------------- timeline

        class Mover
        {
            public Transform target;
            public bool moves;
            public bool rotates;
        }

        static void BuildTimeline(Parts p, StringBuilder log)
        {
            var timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(TimelinePath);
            if (timeline == null)
            {
                timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                timeline.name = "EndingTimeline";
                AssetDatabase.CreateAsset(timeline, TimelinePath);
            }
            foreach (var old in timeline.GetRootTracks().ToList()) timeline.DeleteTrack(old);
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = Duration;
            p.director.playableAsset = timeline;

            // ---- signals
            var signals = timeline.CreateTrack<SignalTrack>("Signals");
            p.director.SetGenericBinding(signals, p.receiver);
            foreach (var old in p.receiver.GetRegisteredSignals().ToList()) p.receiver.Remove(old);
            var ending = p.endingDirector;
            AddSignal(signals, p.receiver, "LockControls", 0f, ending.LockControls);
            AddSignal(signals, p.receiver, "AttachToLift", 0f, ending.AttachToLift);
            AddSignal(signals, p.receiver, "FadeOutAudio", AudioFadeAt, ending.FadeOutAudio);
            AddSignal(signals, p.receiver, "ShowEscHint", HintAt, ending.ShowEscHint);
            AddSignal(signals, p.receiver, "StartCredits", CreditsAt, ending.StartCredits);

            // ---- camera turn
            var camTrack = timeline.CreateTrack<CameraLookTrack>("Camera Look");
            p.director.SetGenericBinding(camTrack, p.camera);
            var look = camTrack.CreateClip<CameraLookClip>();
            look.displayName = "Face the exit";
            look.start = LookStart;
            look.duration = LookEnd - LookStart;
            var lookAsset = (CameraLookClip)look.asset;
            string exposed = "EndingLookTarget_" + System.Guid.NewGuid().ToString("N");
            lookAsset.lookTarget.exposedName = exposed;
            p.director.SetReferenceValue(exposed, p.lookTarget);
            EditorUtility.SetDirty(lookAsset);

            // ---- door + lift
            var movers = new List<Mover>();
            var lc = p.lift;
            AddMover(movers, p.liftRoot, true, false);
            if (lc.objectsToMove != null)
                foreach (var extra in lc.objectsToMove)
                {
                    if (extra == null) continue;
                    if (extra.IsChildOf(p.liftRoot)) { log.AppendLine($"  skipped {EndingEditorTools.PathOf(extra)}: already a child of the lift root"); continue; }
                    AddMover(movers, extra, true, false);
                }
            if (lc.door != null) AddMover(movers, lc.door, false, true);

            // One Animator on a common parent drives every lift part through its child path. With the Animator on the
            // moved object itself, Timeline treats that object as the animation root and writes its keys in world
            // space, which snapped the door 90 degrees (its parent is rotated) when the Timeline started.
            Vector3 worldDelta = lc.moveDirection.normalized * lc.travelDistance;
            Transform animRoot = CommonParent(movers.Select(m => m.target));
            var liftClip = NewClip("Lift");
            foreach (var m in movers)
            {
                RemoveOwnAnimator(m.target.gameObject, log);
                string path = AnimationUtility.CalculateTransformPath(m.target, animRoot);
                if (m.rotates)
                {
                    Vector3 from = m.target.localEulerAngles;
                    for (int i = 0; i < 3; i++)
                    {
                        float to = from[i] + Mathf.DeltaAngle(from[i], lc.closedRotation[i]);
                        SetCurve(liftClip, path, typeof(Transform), "localEulerAnglesRaw." + "xyz"[i], Ease(DoorStart, from[i], DoorEnd, to));
                    }
                    log.AppendLine($"  swings {EndingEditorTools.PathOf(m.target)} from local {from} to {lc.closedRotation} over {DoorStart}-{DoorEnd} s");
                }
                if (m.moves)
                {
                    Vector3 local = m.target.parent != null ? m.target.parent.InverseTransformVector(worldDelta) : worldDelta;
                    Vector3 start = m.target.localPosition;
                    for (int i = 0; i < 3; i++)
                        SetCurve(liftClip, path, typeof(Transform), "localPosition." + "xyz"[i], Ease(LiftStart, start[i], LiftEnd, start[i] + local[i]));
                    log.AppendLine($"  moves {EndingEditorTools.PathOf(m.target)} by local {local} (world {worldDelta}) over {LiftStart}-{LiftEnd} s");
                }
            }
            AddAnimation(timeline, p.director, "Lift and door", EnsureAnimator(animRoot.gameObject), liftClip);
            log.AppendLine($"  lift animation driven from {EndingEditorTools.PathOf(animRoot)}");
            foreach (string old in new[] { "Litf", "LiftDoors" })
                if (AssetDatabase.LoadAssetAtPath<AnimationClip>($"{EndingFolder}/EndingTimeline_{old}.anim") != null)
                    AssetDatabase.DeleteAsset($"{EndingFolder}/EndingTimeline_{old}.anim");

            // ---- volume, black, title
            var vClip = NewClip("Vignette");
            SetCurve(vClip, typeof(Volume), "weight", Ease(VignetteStart, 0f, VignetteEnd, 1f));
            AddAnimation(timeline, p.director, "Vignette", EnsureAnimator(p.volume.gameObject), vClip);

            var bClip = NewClip("Fade To Black");
            SetCurve(bClip, typeof(CanvasGroup), "m_Alpha", Ease(BlackStart, 0f, BlackEnd, 1f));
            AddAnimation(timeline, p.director, "Fade To Black", EnsureAnimator(p.black.gameObject), bClip);

            var tClip = NewClip("Title");
            SetCurve(tClip, typeof(CanvasGroup), "m_Alpha", Ease(TitleStart, 0f, TitleEnd, 1f));
            AddAnimation(timeline, p.director, "Title", EnsureAnimator(p.title.gameObject), tClip);

            // ---- empty music track
            var music = timeline.CreateTrack<AudioTrack>("Ending Music");
            p.director.SetGenericBinding(music, p.music);

            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            log.AppendLine($"Timeline {TimelinePath}: {timeline.GetRootTracks().Count()} tracks, {Duration} s");
        }

        static void AddMover(List<Mover> list, Transform t, bool moves, bool rotates)
        {
            var m = list.FirstOrDefault(x => x.target == t);
            if (m == null) list.Add(m = new Mover { target = t });
            m.moves |= moves;
            m.rotates |= rotates;
        }

        static void AddSignal(SignalTrack track, SignalReceiver receiver, string name, float time, UnityAction action)
        {
            string path = $"{EndingFolder}/Ending_{name}.signal";
            var asset = AssetDatabase.LoadAssetAtPath<SignalAsset>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<SignalAsset>();
                asset.name = "Ending_" + name;
                AssetDatabase.CreateAsset(asset, path);
            }

            var reaction = new UnityEvent();
            UnityEventTools.AddPersistentListener(reaction, action);
            receiver.AddReaction(asset, reaction);

            var emitter = track.CreateMarker<SignalEmitter>(time);
            emitter.asset = asset;
            emitter.name = name;
        }

        static void AddAnimation(TimelineAsset timeline, PlayableDirector director, string trackName, Animator animator, AnimationClip clip)
        {
            var track = timeline.CreateTrack<AnimationTrack>(trackName);
            director.SetGenericBinding(track, animator);
            var tc = track.CreateClip(clip);
            tc.start = 0.0;
        }

        static Animator EnsureAnimator(GameObject go)
        {
            var animator = EndingEditorTools.GetOrAdd<Animator>(go);
            if (animator.runtimeAnimatorController != null)
                Debug.LogWarning($"[EndingBuilder] {EndingEditorTools.PathOf(go.transform)} already has an Animator Controller; the Timeline overrides what it animates.", go);
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            EditorUtility.SetDirty(animator);
            return animator;
        }

        static AnimationClip NewClip(string name)
        {
            string safe = new string(name.Where(char.IsLetterOrDigit).ToArray());
            string path = $"{EndingFolder}/EndingTimeline_{safe}.anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null)
            {
                clip = new AnimationClip { name = "EndingTimeline_" + safe, frameRate = 60f };
                AssetDatabase.CreateAsset(clip, path);
            }
            else clip.ClearCurves();
            EditorUtility.SetDirty(clip);
            return clip;
        }

        static void SetCurve(AnimationClip clip, System.Type type, string property, AnimationCurve curve)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", type, property), curve);
        }

        static void SetCurve(AnimationClip clip, string path, System.Type type, string property, AnimationCurve curve)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, property), curve);
        }

        // The nearest transform that has every target strictly below it
        static Transform CommonParent(IEnumerable<Transform> targets)
        {
            var list = targets.ToList();
            Transform c = list[0].parent;
            while (c != null && !list.All(t => t != c && t.IsChildOf(c)))
                c = c.parent;
            if (c == null) throw new System.InvalidOperationException("The lift parts share no parent to hold their Animator.");
            return c;
        }

        // An earlier build put an Animator (no controller) on each moved part; with the parent animating them it must go
        static void RemoveOwnAnimator(GameObject go, StringBuilder log)
        {
            var a = go.GetComponent<Animator>();
            if (a == null || a.runtimeAnimatorController != null || a.avatar != null) return;
            Object.DestroyImmediate(a, true);
            log.AppendLine($"  removed the Animator a previous build added on {EndingEditorTools.PathOf(go.transform)}");
        }

        // Holds v0 until t0, eases in and out to v1 at t1
        static AnimationCurve Ease(float t0, float v0, float t1, float v1)
        {
            var curve = new AnimationCurve(new Keyframe(t0, v0, 0f, 0f), new Keyframe(t1, v1, 0f, 0f));
            if (t0 > 0f) curve.AddKey(new Keyframe(0f, v0, 0f, 0f));
            return curve;
        }

        static void AddToBuildSettings(StringBuilder log)
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            int i = scenes.FindIndex(s => s.path == FinalScenePath);
            if (i < 0)
            {
                scenes.Add(new EditorBuildSettingsScene(FinalScenePath, true));
                log.AppendLine("Added " + FinalScenePath + " to Build Settings (enabled, at the end)");
            }
            else if (!scenes[i].enabled)
            {
                scenes[i].enabled = true;
                log.AppendLine("Enabled " + FinalScenePath + " in Build Settings");
            }
            else return;
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ---------------------------------------------------------------- UI helpers (same look as UIBuilder's)

        static void LoadUiAssets(StringBuilder log)
        {
            titleFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontFolder + "/Sancreek-Regular SDF.asset");
            bodyFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontFolder + "/Inter SDF.asset");
            titleFaceMat = AssetDatabase.LoadAssetAtPath<Material>(UIFolder + "/Title Face.mat");
            titleShadowMat = AssetDatabase.LoadAssetAtPath<Material>(UIFolder + "/Title Shadow.mat");
            if (titleFont == null || bodyFont == null || titleFaceMat == null || titleShadowMat == null)
                log.AppendLine("WARNING: UI fonts / title materials missing (run Tools/Out of Scale/Build UI?); the ending uses what exists.");
            if (titleFont == null) titleFont = TMP_Settings.defaultFontAsset;
            if (bodyFont == null) bodyFont = TMP_Settings.defaultFontAsset;
        }

        // Copper face, bronze outline, stepped bronze / brass / iron depth down-right (UIBuilder.Title)
        static RectTransform Title(Transform parent, string text, float size, Vector2 box)
        {
            var root = new GameObject("Title " + text, typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(parent, false);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.anchoredPosition = Vector2.zero;
            root.sizeDelta = box;

            float step = size / 64f;
            Color[] steps = { Bronze, GunBrass, GunBrassDark, Iron, IronDark, IronDeep, IronDeep };
            for (int i = steps.Length; i >= 1; i--)
            {
                var layer = Text(root, $"Step {i}", text, titleFont, size, steps[i - 1], TextAlignmentOptions.Center);
                if (i == steps.Length && titleShadowMat != null) layer.fontSharedMaterial = titleShadowMat;
                layer.characterSpacing = 4f;
                Stretch(layer.rectTransform);
                layer.rectTransform.anchoredPosition = new Vector2(step * i, -step * i);
            }
            var face = Text(root, "Face", text, titleFont, size, Color.white, TextAlignmentOptions.Center);
            if (titleFaceMat != null) face.fontSharedMaterial = titleFaceMat;
            face.characterSpacing = 4f;
            Stretch(face.rectTransform);
            return root;
        }

        static TextMeshProUGUI Text(Transform parent, string name, string text, TMP_FontAsset font, float size, Color color, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        static Image Img(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out var c);
            return c;
        }
    }
}
