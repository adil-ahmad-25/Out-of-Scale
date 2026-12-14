using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
    // Builds the opening in OutOfScale Final.unity. Safe to re-run: everything is found and refreshed, never duplicated.
    //   Tools > Out of Scale > Opening > Build Opening
    // Creates / refreshes:
    //   "Opening" root: PlayableDirector, SignalReceiver, Animator, OpeningDirector; children "Pose" (animated) and
    //     "Pose Markers" (Head On Desk, Seated, Clock Glance, Lean, Standing). Move a marker by hand to change a pose;
    //     rebuilds keep hand-moved markers and re-place the rest.
    //   "Opening Canvas": eyelids and the hold-Space-to-skip hint. "Opening Blur" volume (blur, darker, vignette).
    //   UI/ControlPrompts/ControlPrompt_Move.prefab (a copy of ControlPrompt_Jump showing W A S D) and its instance.
    //   Opening/OpeningTimeline.playable with its pose clip and the ReturnControl signal.
    //   PlayerHeadBob on the player.
    // Report: Temp/ClaudeCommands/OpeningBuilder.report
    public static class OpeningBuilder
    {
        const string FinalScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string Folder = "Assets/Out of Scale/Opening";
        const string TimelinePath = Folder + "/OpeningTimeline.playable";
        const string ClipPath = Folder + "/OpeningTimeline_Pose.anim";
        const string ProfilePath = Folder + "/OpeningBlur.asset";
        const string JumpPrompt = "Assets/Out of Scale/UI/ControlPrompts/ControlPrompt_Jump.prefab";
        const string MovePromptPath = "Assets/Out of Scale/UI/ControlPrompts/ControlPrompt_Move.prefab";
        const float Duration = 12f;
        const float ReturnAt = 11.98f;

        static readonly string[] MarkerNames = { "Head On Desk", "Seated", "Clock Glance", "Lean", "Standing" };

        [MenuItem("Tools/Out of Scale/Opening/Build Opening")]
        public static void BuildOpening()
        {
            var log = new StringBuilder();
            try { Run(log); }
            catch (System.Exception e)
            {
                log.AppendLine("FAILED: " + e);
                Debug.LogError("[OpeningBuilder] " + e);
            }
            EndingEditorTools.Report("OpeningBuilder", log);
        }

        class Parts
        {
            public Scene scene;
            public GameObject root;
            public PlayableDirector director;
            public SignalReceiver receiver;
            public Animator animator;
            public OpeningDirector opening;
            public Transform pose;
            public FPSController player;
        }

        static void Run(StringBuilder log)
        {
            Scene scene = EndingEditorTools.OpenScene(FinalScenePath, log);
            if (!scene.IsValid()) return;
            EndingEditorTools.EnsureFolder(Folder);

            var p = new Parts { scene = scene };
            p.player = EndingEditorTools.Components<FPSController>(scene).FirstOrDefault();
            if (p.player == null || p.player.cameraHolder == null) { log.AppendLine("No FPSController with a cameraHolder in the scene."); return; }
            log.AppendLine("Player: " + EndingEditorTools.PathOf(p.player.transform) + ", camera " + EndingEditorTools.PathOf(p.player.cameraHolder));

            // ---- root
            p.root = EndingEditorTools.FindRoot(scene, "Opening") ?? EndingEditorTools.NewRoot(scene, "Opening");
            // Pose keys are written in the root's space: keep it at the origin
            p.root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            p.root.transform.localScale = Vector3.one;
            p.director = EndingEditorTools.GetOrAdd<PlayableDirector>(p.root);
            p.director.playOnAwake = false;
            p.director.extrapolationMode = DirectorWrapMode.Hold;
            p.director.timeUpdateMode = DirectorUpdateMode.GameTime;
            p.receiver = EndingEditorTools.GetOrAdd<SignalReceiver>(p.root);
            p.animator = EndingEditorTools.GetOrAdd<Animator>(p.root);
            p.animator.applyRootMotion = false;
            p.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            p.opening = EndingEditorTools.GetOrAdd<OpeningDirector>(p.root);
            p.pose = Child(p.root.transform, "Pose");

            // ---- poses
            var poses = PlacePoses(p, log);
            if (poses == null) return;

            // ---- overlay, blur, pop-up, head bob
            SetUpCanvas(p, log);
            SetUpBlur(p, log);
            SetUpPrompt(p, log);
            var bob = EndingEditorTools.GetOrAdd<PlayerHeadBob>(p.player.gameObject);
            bob.player = p.player;
            EditorUtility.SetDirty(bob);
            log.AppendLine("PlayerHeadBob on " + EndingEditorTools.PathOf(p.player.transform));

            // ---- timeline
            BuildTimeline(p, poses, log);

            p.opening.director = p.director;
            p.opening.pose = p.pose;
            p.opening.endPose = poses["Standing"];
            EditorUtility.SetDirty(p.opening);
            EditorUtility.SetDirty(p.director);
            EditorUtility.SetDirty(p.receiver);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            log.AppendLine("Saved " + FinalScenePath);
        }

        // ================================================================ poses

        static Dictionary<string, Transform> PlacePoses(Parts p, StringBuilder log)
        {
            Physics.SyncTransforms();
            var cam = p.player.cameraHolder;
            var playerCol = p.player.GetComponent<CapsuleCollider>();
            float feet = playerCol != null ? playerCol.bounds.min.y : p.player.transform.position.y;
            float standEye = cam.position.y - feet;
            float s = standEye / 1.7f;   // 1 = a 1.7 m tall eye height
            log.AppendLine($"Standing eye height {standEye:0.00} (scale {s:0.00}); camera near clip {cam.GetComponent<Camera>()?.nearClipPlane:0.000}");

            var desk = NearestMesh(p.scene, "Half Circle desk", p.player.transform.position);
            if (desk == null) { log.AppendLine("No 'Half Circle desk' mesh in the scene."); return null; }
            Transform deskRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(desk.gameObject)?.transform ?? desk.transform;
            Bounds deskB = BoundsOf(deskRoot);
            log.AppendLine($"Desk: {EndingEditorTools.PathOf(deskRoot)} centre {deskB.center:F2}, {Vector3.Distance(deskB.center, p.player.transform.position):0.0} m from the player's start");

            var chair = NearestMesh(p.scene, "Chair", deskB.center, m => Path.GetFileNameWithoutExtension(m) == "Chair");
            Bounds chairB = chair != null ? BoundsOf(PrefabUtility.GetOutermostPrefabInstanceRoot(chair.gameObject)?.transform ?? chair.transform) : default;
            if (chair == null || Vector3.Distance(chairB.center, deskB.center) > 6f * s)
            {
                log.AppendLine("WARNING: no chair near the desk; using the desk's centre as the seat.");
                chairB = new Bounds(new Vector3(deskB.center.x, deskB.min.y + 0.5f * s, deskB.center.z), Vector3.one * 0.5f * s);
            }
            else log.AppendLine($"Chair: {EndingEditorTools.PathOf(chair.transform)} centre {chairB.center:F2}");

            Vector3 seat = new Vector3(chairB.center.x, 0f, chairB.center.z);
            Vector3 facing = Flat(deskB.center - chairB.center);
            if (facing.sqrMagnitude < 1e-4f) facing = Flat(chair != null ? chair.transform.forward : Vector3.forward);
            facing.Normalize();
            float floor = chairB.min.y;

            // The desktop band in front of the chair: look straight down along the line from the chair. The desk mesh
            // may have no collider, so give it temporary ones for the measurement.
            var temp = new List<MeshCollider>();
            foreach (var mf in deskRoot.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null && mf.GetComponent<Collider>() == null)
                {
                    var mc = mf.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    temp.Add(mc);
                }
            Physics.SyncTransforms();
            float deskTop = deskB.max.y;
            Vector3 edge = seat + facing * Vector3.Distance(Flat(deskB.center), Flat(chairB.center)) * 0.5f;
            Vector3 far = edge + facing * 0.5f * s;
            bool found = false, past = false;
            try
            {
                for (float d = 0f; d < 4f * s && !past; d += 0.02f * s)
                {
                    Vector3 from = seat + facing * d + Vector3.up * (deskB.max.y + 1f * s);
                    bool onDesk = false;
                    foreach (var hit in Physics.RaycastAll(from, Vector3.down, 3f * s + deskB.size.y, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                    {
                        if (!hit.transform.IsChildOf(deskRoot)) continue;
                        // The top surface only: a hit near the highest point found so far
                        if (found && hit.point.y < deskTop - 0.05f * s) break;
                        if (!found) { edge = Flat(hit.point); deskTop = hit.point.y; found = true; }
                        deskTop = Mathf.Max(deskTop, hit.point.y);
                        far = Flat(hit.point);
                        onDesk = true;
                        break;
                    }
                    if (found && !onDesk) past = true;
                }
            }
            finally { foreach (var mc in temp) Object.DestroyImmediate(mc); Physics.SyncTransforms(); }
            log.AppendLine(found ? $"Desktop band from {edge.x:0.00},{edge.z:0.00} to {far.x:0.00},{far.z:0.00}, top y {deskTop:0.00}" : "WARNING: nothing of the desk under the line from the chair; edge and top estimated from its bounds");
            log.AppendLine($"Facing (chair to desk) {facing:F2}; floor y {floor:0.00}");


            // Clock
            var clock = NearestMesh(p.scene, "Clock", deskB.center, m => m.Contains("Clock"));
            Vector3? clockAt = clock != null && Vector3.Distance(BoundsOf(clock.transform).center, deskB.center) < 12f * s ? BoundsOf(clock.transform).center : (Vector3?)null;
            log.AppendLine(clockAt != null ? $"Clock: {EndingEditorTools.PathOf(clock.transform)} at {clockAt.Value:F2}" : "No clock near the desk; the glance looks 55 degrees right.");

            Quaternion look = Quaternion.LookRotation(facing);
            float seatedY = deskTop + 0.5f * s;
            // Sitting at the desk: the chair's spot, or closer when the chair stands well back from the desk
            Vector3 seatXZ = seat + facing * 0.1f * s;
            if (Vector3.Dot(edge - seatXZ, facing) > 0.6f * s) seatXZ = edge - facing * 0.6f * s;
            Vector3 seated = seatXZ + Vector3.up * seatedY;
            // Standing: straight up from the seat when the player's capsule fits there, else the nearest free spot
            Vector3 stand = FreeSpot(p, seatXZ, facing, floor, s, deskRoot, log);
            // Head in the middle of the desktop band, cheek on the wood
            // Cheek on the desktop a little left of centre, looking along the desk to the right, over the things on it
            Vector3 bandMid = Vector3.Lerp(edge, far, 0.35f);
            Vector3 sideways = Vector3.Cross(Vector3.up, facing);
            Vector3 head = bandMid - sideways * 0.45f * s + Vector3.up * (deskTop + 0.1f * s);
            Vector3 lookAt = bandMid + sideways * 0.5f * s + facing * 0.1f * s + Vector3.up * (deskTop + 0.04f * s);
            Quaternion headRot = Quaternion.LookRotation(lookAt - head, Vector3.up) * Quaternion.Euler(0f, 0f, 74f);
            Vector3 lean = seated + facing * 0.2f * s - Vector3.up * 0.08f * s;
            Vector3 standEyePos = stand + Vector3.up * (floor + standEye);

            Quaternion clockRot;
            if (clockAt != null)
            {
                Vector3 to = clockAt.Value - seated;
                float yaw = Mathf.Clamp(Vector3.SignedAngle(facing, Flat(to), Vector3.up), -85f, 85f);
                float pitch = -Mathf.Atan2(to.y, Flat(to).magnitude) * Mathf.Rad2Deg;
                clockRot = Quaternion.Euler(0f, yaw, 0f) * look * Quaternion.Euler(Mathf.Clamp(pitch, -25f, 20f), 0f, -1.5f);
            }
            else clockRot = Quaternion.Euler(0f, 55f, 0f) * look;

            var autos = new Dictionary<string, (Vector3, Quaternion)>
            {
                // Cheek on the desk, head turned along the desktop
                ["Head On Desk"] = (head, headRot),
                ["Seated"] = (seated, look * Quaternion.Euler(14f, 0f, 0f)),
                ["Clock Glance"] = (seated, clockRot),
                ["Lean"] = (lean, look * Quaternion.Euler(28f, 0f, 0.9f)),
                // Level at the end: the player takes over with no pitch
                ["Standing"] = (standEyePos, look),
            };

            var markers = Child(p.root.transform, "Pose Markers");
            var result = new Dictionary<string, Transform>();
            foreach (var name in MarkerNames)
            {
                var m = Child(markers, name);
                var (pos, rot) = autos[name];
                string key = $"OutOfScale.OpeningMarker.{p.scene.path}.{name}";
                bool hand = EditorPrefs.HasKey(key) && TryParse(EditorPrefs.GetString(key), out var was, out var wasRot)
                            && (Vector3.Distance(was, m.position) > 0.01f || Quaternion.Angle(wasRot, m.rotation) > 0.5f);
                if (hand) log.AppendLine($"  {name}: kept (moved by hand) at {m.position:F2}");
                else
                {
                    m.SetPositionAndRotation(pos, rot);
                    EditorPrefs.SetString(key, Format(m.position, m.rotation));
                    log.AppendLine($"  {name}: placed at {pos:F2}, rotation {rot.eulerAngles:F0}");
                }
                result[name] = m;
            }
            return result;
        }

        static Vector3 FreeSpot(Parts p, Vector3 seat, Vector3 facing, float floor, float s, Transform deskRoot, StringBuilder log)
        {
            var cap = p.player.GetComponent<CapsuleCollider>();
            float r = cap != null ? cap.radius * Mathf.Max(p.player.transform.lossyScale.x, p.player.transform.lossyScale.z) : 0.35f * s;
            float h = cap != null ? cap.height * p.player.transform.lossyScale.y : 1.8f * s;
            Vector3 right = Vector3.Cross(Vector3.up, facing);
            var tries = new List<Vector3>();
            foreach (float back in new[] { 0f, -0.2f, -0.4f, 0.15f, -0.7f, -1.0f, -1.4f })
                foreach (float side in new[] { 0f, 0.3f, -0.3f, 0.6f, -0.6f, 0.9f, -0.9f })
                    tries.Add(seat + (facing * back + right * side) * s);
            // The camera is not over the body's centre: test the capsule where the body will be when the camera is at t
            Transform pt = p.player.transform;
            Vector3 camOnBody = Quaternion.Inverse(pt.rotation) * (p.player.cameraHolder.position - pt.position);
            Vector3 capOnBody = cap != null ? Vector3.Scale(cap.center, pt.lossyScale) : Vector3.zero;
            Vector3 toCapsule = Quaternion.LookRotation(facing) * Flat(capOnBody - camOnBody);
            foreach (var t in tries)
            {
                Vector3 c = t + toCapsule;
                Vector3 a = new Vector3(c.x, floor + r + 0.05f * s, c.z), b = new Vector3(c.x, floor + h - r, c.z);
                bool blocked = Physics.OverlapCapsule(a, b, r * 0.95f, ~0, QueryTriggerInteraction.Ignore)
                    .Any(c => !c.transform.IsChildOf(p.player.transform));
                if (!blocked)
                {
                    log.AppendLine($"Standing spot {t.x:0.00},{t.z:0.00} (capsule r {r:0.00}, h {h:0.00} is clear there)");
                    return new Vector3(t.x, 0f, t.z);
                }
            }
            log.AppendLine("WARNING: no clear spot for the player's capsule near the chair; standing where the chair is.");
            return seat;
        }

        static MeshFilter NearestMesh(Scene scene, string label, Vector3 near, System.Func<string, bool> match = null)
        {
            match ??= m => Path.GetFileNameWithoutExtension(m) == label;
            return EndingEditorTools.Components<MeshFilter>(scene)
                .Where(f => f.sharedMesh != null && f.gameObject.activeInHierarchy)
                .Where(f => match(AssetDatabase.GetAssetPath(f.sharedMesh)))
                .OrderBy(f => Vector3.Distance(f.transform.position, near))
                .FirstOrDefault();
        }

        static Bounds BoundsOf(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(t.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs.Skip(1)) b.Encapsulate(r.bounds);
            return b;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        static string Format(Vector3 v, Quaternion q)
        {
            var c = CultureInfo.InvariantCulture;
            return string.Join(",", new[] { v.x, v.y, v.z, q.x, q.y, q.z, q.w }.Select(f => f.ToString("R", c)));
        }

        static bool TryParse(string s, out Vector3 v, out Quaternion q)
        {
            v = default; q = Quaternion.identity;
            var f = s.Split(',');
            if (f.Length != 7) return false;
            var n = new float[7];
            for (int i = 0; i < 7; i++)
                if (!float.TryParse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i])) return false;
            v = new Vector3(n[0], n[1], n[2]);
            q = new Quaternion(n[3], n[4], n[5], n[6]);
            return true;
        }

        static Transform Child(Transform parent, string name)
        {
            var t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        // ================================================================ timeline

        struct Key
        {
            public float t; public Vector3 pos; public Quaternion rot; public char ease;
            public Key(float t, Vector3 pos, Quaternion rot, char ease) { this.t = t; this.pos = pos; this.rot = rot; this.ease = ease; }
        }

        static float EaseOf(char e, float x)
        {
            x = Mathf.Clamp01(x);
            switch (e)
            {
                case 'o': { float u = 1f - x; return 1f - u * u * u * (1f + 0.6f * x); }                     // quick start, long settle
                case 'b': { x = Mathf.Pow(x, 1.35f); float u = x - 1f; return 1f + 2.3f * u * u * u + 1.3f * u * u; } // ~5% overshoot
                default: return x * x * (3f - 2f * x);
            }
        }

        static void BuildTimeline(Parts p, Dictionary<string, Transform> m, StringBuilder log)
        {
            Transform head = m["Head On Desk"], seated = m["Seated"], clock = m["Clock Glance"], lean = m["Lean"], stand = m["Standing"];
            Key K(float t, Vector3 pos, Quaternion rot, char e) => new Key(t, pos, rot, e);
            Vector3 HS(float k) => Vector3.LerpUnclamped(head.position, seated.position, k);
            Quaternion HSr(float k) => Quaternion.SlerpUnclamped(head.rotation, seated.rotation, k);
            Quaternion Roll(Quaternion q, float z) => q * Quaternion.Euler(0f, 0f, z);

            // The same beats as the approved prototype (Docs/Prototypes/opening-wake-up.html)
            var keys = new List<Key>
            {
                K(0f,    head.position, head.rotation, 's'),
                K(5.8f,  head.position, head.rotation, 's'),
                K(6.25f, HS(0.08f), HSr(0.10f), 's'),                    // first stir
                K(6.6f,  HS(0.03f), HSr(0.04f), 's'),                    // sinks back, still heavy
                K(7.4f,  HS(0.78f), HSr(0.82f), 'o'),                    // pushes up off the desk
                K(7.95f, seated.position, Roll(seated.rotation, -2.2f), 'b'),   // head comes level, overshoots the roll
                K(8.35f, seated.position, seated.rotation, 's'),
                K(8.95f, clock.position, clock.rotation, 'b'),          // glance at the clock
                K(9.8f,  clock.position, clock.rotation * Quaternion.Euler(-0.6f, 1.2f, 0.8f), 's'),
                K(10.45f, seated.position, Roll(seated.rotation, 0.4f), 'b'),    // back to the desk
                K(10.95f, lean.position, lean.rotation, 's'),            // leans forward, hands on the desk
                K(11.65f, stand.position + Vector3.up * 0.03f, Roll(stand.rotation, -1.6f), 'o'),   // pushes up to standing
                K(Duration, stand.position, stand.rotation, 's'),
            };

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
            if (clip == null)
            {
                clip = new AnimationClip { name = "OpeningTimeline_Pose", frameRate = 60f };
                AssetDatabase.CreateAsset(clip, ClipPath);
            }
            else clip.ClearCurves();

            // Sampled at 30 per second so the overshoot eases survive exactly as designed
            var ch = new AnimationCurve[7];
            for (int i = 0; i < 7; i++) ch[i] = new AnimationCurve();
            Quaternion prev = keys[0].rot;
            for (int f = 0; f <= Duration * 30f + 0.01f; f++)
            {
                float t = f / 30f;
                Sample(keys, t, out Vector3 pos, out Quaternion rot);
                if (Quaternion.Dot(prev, rot) < 0f) rot = new Quaternion(-rot.x, -rot.y, -rot.z, -rot.w);
                prev = rot;
                float[] v = { pos.x, pos.y, pos.z, rot.x, rot.y, rot.z, rot.w };
                for (int i = 0; i < 7; i++) ch[i].AddKey(new Keyframe(t, v[i]));
            }
            string[] props = { "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z", "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w" };
            for (int i = 0; i < 7; i++)
            {
                for (int k = 0; k < ch[i].length; k++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(ch[i], k, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(ch[i], k, AnimationUtility.TangentMode.Linear);
                }
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Pose", typeof(Transform), props[i]), ch[i]);
            }

            // Eyes: two flutters, then open. Blur and darkening clear as they focus.
            var eyes = Flat(new[] { (0f, 0f), (1.5f, 0f), (1.85f, 0.24f), (2.1f, 0.2f), (2.4f, 0f), (2.9f, 0f), (3.3f, 0.52f), (3.6f, 0.46f), (3.78f, 0f), (4.2f, 0f), (5.0f, 1f), (Duration, 1f) });
            var blur = Flat(new[] { (0f, 1f), (4.2f, 1f), (6.4f, 0f), (Duration, 0f) });
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(OpeningDirector), "eyeOpen"), eyes);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(OpeningDirector), "blur"), blur);
            EditorUtility.SetDirty(clip);

            var timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(TimelinePath);
            if (timeline == null)
            {
                timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                timeline.name = "OpeningTimeline";
                AssetDatabase.CreateAsset(timeline, TimelinePath);
            }
            foreach (var t in timeline.GetRootTracks().ToList()) timeline.DeleteTrack(t);
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = Duration;
            p.director.playableAsset = timeline;

            var signals = timeline.CreateTrack<SignalTrack>("Signals");
            p.director.SetGenericBinding(signals, p.receiver);
            foreach (var old in p.receiver.GetRegisteredSignals().ToList()) p.receiver.Remove(old);
            AddSignal(signals, p.receiver, "ReturnControl", ReturnAt, p.opening.ReturnControl);

            var anim = timeline.CreateTrack<AnimationTrack>("Head pose and eyes");
            p.director.SetGenericBinding(anim, p.animator);
            var tc = anim.CreateClip(clip);
            tc.start = 0.0;
            tc.duration = Duration;

            EditorUtility.SetDirty(timeline);
            log.AppendLine($"Timeline {TimelinePath}: {timeline.GetRootTracks().Count()} tracks, {Duration} s; pose clip {ClipPath} ({ch[0].length} samples)");
        }

        static void Sample(List<Key> keys, float t, out Vector3 pos, out Quaternion rot)
        {
            if (t <= keys[0].t) { pos = keys[0].pos; rot = keys[0].rot; return; }
            for (int i = 1; i < keys.Count; i++)
            {
                var a = keys[i - 1]; var b = keys[i];
                if (t > b.t) continue;
                float u = EaseOf(b.ease, (t - a.t) / (b.t - a.t));
                pos = Vector3.LerpUnclamped(a.pos, b.pos, u);
                rot = Quaternion.SlerpUnclamped(a.rot, b.rot, u);
                return;
            }
            var last = keys[keys.Count - 1]; pos = last.pos; rot = last.rot;
        }

        static AnimationCurve Flat((float t, float v)[] pts)
        {
            var c = new AnimationCurve(pts.Select(q => new Keyframe(q.t, q.v, 0f, 0f)).ToArray());
            return c;
        }

        static void AddSignal(SignalTrack track, SignalReceiver receiver, string name, float time, UnityAction action)
        {
            string path = $"{Folder}/Opening_{name}.signal";
            var asset = AssetDatabase.LoadAssetAtPath<SignalAsset>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<SignalAsset>();
                asset.name = "Opening_" + name;
                AssetDatabase.CreateAsset(asset, path);
            }
            var reaction = new UnityEvent();
            UnityEventTools.AddPersistentListener(reaction, action);
            receiver.AddReaction(asset, reaction);
            var emitter = track.CreateMarker<SignalEmitter>(time);
            emitter.asset = asset;
            emitter.name = name;
        }

        // ================================================================ overlay: eyelids + skip hint

        static void SetUpCanvas(Parts p, StringBuilder log)
        {
            var old = EndingEditorTools.FindRoot(p.scene, "Opening Canvas");
            if (old != null) Object.DestroyImmediate(old);
            var go = EndingEditorTools.NewRoot(p.scene, "Opening Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 95;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var group = go.GetComponent<CanvasGroup>();
            group.alpha = 0f; group.interactable = false; group.blocksRaycasts = false;

            // Eyelids: one full-screen Image whose shader draws soft, curved lids
            var lids = Img(go.transform, "Eyelids", null, Color.black);
            lids.rectTransform.anchorMin = Vector2.zero; lids.rectTransform.anchorMax = Vector2.one;
            lids.rectTransform.offsetMin = lids.rectTransform.offsetMax = Vector2.zero;
            lids.material = EyelidMaterial(log);

            // Hold SPACE to skip, bottom right
            TMP_FontAsset font = PromptFont();
            var hint = new GameObject("Skip Hint", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
            hint.SetParent(go.transform, false);
            hint.anchorMin = hint.anchorMax = hint.pivot = new Vector2(1f, 0f);
            hint.anchoredPosition = new Vector2(-48f, 40f);
            hint.sizeDelta = new Vector2(420f, 56f);
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(hint, false);
            label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = Vector2.zero; label.rectTransform.offsetMax = new Vector2(-64f, 0f);
            label.font = font;
            label.fontSize = 26;
            label.alignment = TextAlignmentOptions.MidlineRight;
            label.color = new Color(0.91f, 0.89f, 0.84f, 0.85f);
            label.text = "Hold <b>SPACE</b> to skip";
            label.raycastTarget = false;
            var knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            var ringBack = Img(hint, "Ring Back", knob, new Color(1f, 1f, 1f, 0.18f));
            var ring = Img(hint, "Ring", knob, new Color(0.82f, 0.65f, 0.31f, 1f));
            foreach (var r in new[] { ringBack, ring })
            {
                r.rectTransform.anchorMin = r.rectTransform.anchorMax = r.rectTransform.pivot = new Vector2(1f, 0.5f);
                r.rectTransform.sizeDelta = new Vector2(40f, 40f);
                r.rectTransform.anchoredPosition = Vector2.zero;
            }
            ring.type = Image.Type.Filled;
            ring.fillMethod = Image.FillMethod.Radial360;
            ring.fillOrigin = (int)Image.Origin360.Top;
            ring.fillClockwise = true;
            ring.fillAmount = 0f;

            p.opening.overlay = group;
            p.opening.eyelids = lids;
            p.opening.skipHint = hint.GetComponent<CanvasGroup>();
            p.opening.skipRing = ring;
            log.AppendLine("Opening Canvas: shader eyelids, skip hint, sort order 95");
        }

        static Material EyelidMaterial(StringBuilder log)
        {
            const string path = Folder + "/Eyelids.mat";
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(Folder + "/Eyelids.shader");
            if (shader == null) { log.AppendLine("WARNING: Opening/Eyelids.shader missing; no eyelids."); return null; }
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = shader;
            mat.SetColor("_Color", Color.black);
            mat.SetFloat("_Open", 1f);
            mat.SetFloat("_Feather", 0.35f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static RectTransform Lid(Transform parent, string name, Sprite sprite, Vector2 min, Vector2 max, Vector2 pivot)
        {
            var img = Img(parent, name, sprite, Color.black);
            var rt = img.rectTransform;
            rt.anchorMin = min; rt.anchorMax = max; rt.pivot = pivot;
            return rt;
        }

        static Image Img(Transform parent, string name, Sprite sprite, Color color)
        {
            var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            img.rectTransform.SetParent(parent, false);
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        // A tall strip: solid black, fading out over the last quarter (toward the middle of the screen)
        static Sprite LidSprite(bool top)
        {
            string path = $"{Folder}/Eyelid_{(top ? "Top" : "Bottom")}.png";
            if (!File.Exists(path))
            {
                const int h = 256;
                var tex = new Texture2D(4, h, TextureFormat.RGBA32, false);
                for (int y = 0; y < h; y++)
                {
                    float fromMiddle = top ? y / (float)(h - 1) : 1f - y / (float)(h - 1);   // 0 at the screen-middle end
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(fromMiddle / 0.26f));
                    for (int x = 0; x < 4; x++) tex.SetPixel(x, y, new Color(0f, 0f, 0f, a));
                }
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.textureType = TextureImporterType.Sprite;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = false;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        static TMP_FontAsset PromptFont()
        {
            var jump = AssetDatabase.LoadAssetAtPath<GameObject>(JumpPrompt);
            var t = jump != null ? jump.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(x => x.name == "Press") : null;
            return t != null ? t.font : TMP_Settings.defaultFontAsset;
        }

        // ================================================================ blur volume

        static void SetUpBlur(Parts p, StringBuilder log)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name = "OpeningBlur";
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            var dof = Get<DepthOfField>(profile);
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(0f);
            dof.gaussianEnd.Override(0.35f);
            dof.gaussianMaxRadius.Override(1.5f);
            dof.highQualitySampling.Override(true);
            var color = Get<ColorAdjustments>(profile);
            color.postExposure.Override(-1.6f);
            color.saturation.Override(-35f);
            var vig = Get<Vignette>(profile);
            vig.intensity.Override(0.45f);
            vig.smoothness.Override(0.5f);
            vig.color.Override(Color.black);
            foreach (var c in profile.components) EditorUtility.SetDirty(c);
            EditorUtility.SetDirty(profile);

            var go = Child(p.root.transform, "Opening Blur").gameObject;
            var vol = EndingEditorTools.GetOrAdd<Volume>(go);
            float top = EndingEditorTools.Components<Volume>(p.scene).Where(v => v != vol).Select(v => v.priority).DefaultIfEmpty(0f).Max();
            vol.isGlobal = true;
            vol.priority = top + 5f;
            vol.weight = 0f;
            vol.sharedProfile = profile;
            EditorUtility.SetDirty(vol);
            p.opening.blurVolume = vol;
            log.AppendLine($"Opening Blur volume: global, priority {vol.priority}, weight 0 (the Timeline raises it)");
        }

        static T Get<T>(VolumeProfile profile) where T : VolumeComponent
        {
            if (profile.TryGet(out T c)) { c.active = true; return c; }
            c = profile.Add<T>(false);
            c.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(c, profile);
            return c;
        }

        // ================================================================ W A S D pop-up

        static void SetUpPrompt(Parts p, StringBuilder log)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(JumpPrompt) == null) { log.AppendLine("WARNING: " + JumpPrompt + " missing; no W A S D pop-up."); return; }
            // Rebuilt from the Jump pop-up each time so it keeps matching the others
            AssetDatabase.DeleteAsset(MovePromptPath);
            AssetDatabase.CopyAsset(JumpPrompt, MovePromptPath);

            var root = PrefabUtility.LoadPrefabContents(MovePromptPath);
            try
            {
                root.name = "ControlPrompt_Move";
                var panel = root.transform.Find("Panel Border/Panel");
                SetText(panel, "Title", "Move");
                var item = panel.Find("Controls/Jump Item");
                item.name = "Move Item";
                SetText(item, "Label", "Walk");

                var space = item.Find("SPACE Key");
                var keysGo = new GameObject("Keys", typeof(RectTransform), typeof(VerticalLayoutGroup));
                keysGo.transform.SetParent(item, false);
                keysGo.transform.SetSiblingIndex(space.GetSiblingIndex());
                Layout(keysGo.GetComponent<VerticalLayoutGroup>());
                var row1 = Row(keysGo.transform, "Row 1");
                var row2 = Row(keysGo.transform, "Row 2");

                var spaceLe = space.GetComponent<LayoutElement>();
                float size = spaceLe != null && spaceLe.preferredHeight > 0 ? spaceLe.preferredHeight : ((RectTransform)space).rect.height;
                if (size <= 1f) size = 56f;
                var keys = new Image[4];
                string[] letters = { "W", "A", "S", "D" };
                for (int i = 0; i < 4; i++)
                {
                    var k = Object.Instantiate(space.gameObject, i == 0 ? row1 : row2);
                    k.name = letters[i] + " Key";
                    var le = k.GetComponent<LayoutElement>() ?? k.AddComponent<LayoutElement>();
                    le.minWidth = le.preferredWidth = size;
                    le.minHeight = le.preferredHeight = size;
                    le.flexibleWidth = le.flexibleHeight = 0f;
                    var label = k.GetComponentInChildren<TMP_Text>(true);
                    if (label != null) label.text = letters[i];
                    keys[i] = k.GetComponent<Image>();
                }
                Object.DestroyImmediate(space.gameObject);

                // "Press ESC to continue" stays exactly as on the other pop-ups

                EndingEditorTools.GetOrAdd<MovePrompt>(root);
                log.AppendLine($"ControlPrompt_Move.prefab: copy of ControlPrompt_Jump; keys {size:0} units square; Panel Border at {((RectTransform)root.transform.Find("Panel Border")).anchoredPosition} like the other pop-ups");
                PrefabUtility.SaveAsPrefabAsset(root, MovePromptPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }

            var existing = p.root.transform.Find("ControlPrompt_Move");
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MovePromptPath);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, p.scene);
            inst.transform.SetParent(p.root.transform, false);
            p.opening.movePrompt = inst.GetComponent<MovePrompt>();
            // The same blur the other pop-ups fade in behind them
            var tut = EndingEditorTools.Components<TutCheckpoint>(p.scene).FirstOrDefault(c => c.blurVolume != null);
            p.opening.movePrompt.blurVolume = tut != null ? tut.blurVolume : null;
            EditorUtility.SetDirty(p.opening.movePrompt);
            log.AppendLine(tut != null ? "Move pop-up blur: " + EndingEditorTools.PathOf(tut.blurVolume.transform) : "WARNING: no TutCheckpoint blur volume found; the Move pop-up shows without blur");
        }

        static void SetText(Transform parent, string child, string text)
        {
            var t = parent.Find(child);
            var tmp = t != null ? t.GetComponent<TMP_Text>() : null;
            if (tmp != null) tmp.text = text;
        }

        static Transform Row(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
            go.transform.SetParent(parent, false);
            Layout(go.GetComponent<HorizontalLayoutGroup>());
            return go.transform;
        }

        static void Layout(HorizontalOrVerticalLayoutGroup g)
        {
            g.spacing = 8f;
            g.childAlignment = TextAnchor.MiddleCenter;
            g.childControlWidth = g.childControlHeight = true;
            g.childForceExpandWidth = g.childForceExpandHeight = false;
        }
    }
}
