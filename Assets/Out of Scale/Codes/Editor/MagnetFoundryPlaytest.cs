using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Plays each Foundry stage's intended solution in Play mode and checks the physics does what the design says.
    // "Carrying" is teleporting or sweeping the magnet; resizing goes through ResizableObject.Grow/Shrink like the Scale Gun.
    // It tests the numbers, not how it feels to play. Report: Temp/foundry_playtest.txt.
    //   Tools > Out of Scale > Playtest Magnet Foundry   (refuses if an open scene has unsaved changes; reopens it afterwards)
    [InitializeOnLoad]
    public static class MagnetFoundryPlaytest
    {
        const string ScenePath = "Assets/Out of Scale/Prototype_MagnetFoundry.unity";
        const string ReportPath = "Temp/foundry_playtest.txt";
        const string PendingKey = "OutOfScale.FoundryPlaytest.Pending";
        const string ReturnKey = "OutOfScale.FoundryPlaytest.ReturnTo";

        static readonly Stack<IEnumerator> stack = new();
        static float waitUntil;
        static StringBuilder report;
        static int passed, failed;

        static MagnetFoundryPlaytest()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
                    Start();
                else if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetString(ReturnKey, "") is { Length: > 0 } back)
                {
                    SessionState.EraseString(ReturnKey);
                    EditorSceneManager.OpenScene(back);
                }
            };
        }

        [MenuItem("Tools/Out of Scale/Playtest Magnet Foundry")]
        static void Run()
        {
            if (EditorApplication.isPlaying)
                return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isDirty)
                {
                    System.IO.File.WriteAllText(ReportPath, $"not run: '{SceneManager.GetSceneAt(i).name}' has unsaved changes");
                    return;
                }
            }

            System.IO.File.Delete(ReportPath);
            SessionState.SetString(ReturnKey, SceneManager.GetActiveScene().path);
            SessionState.SetBool(PendingKey, true);
            EditorSceneManager.OpenScene(ScenePath);
            EditorApplication.EnterPlaymode();
        }

        static void Start()
        {
            SessionState.SetBool(PendingKey, false);
            // Project has Run In Background off, which pauses Play mode while the editor is unfocused; runtime only, not saved
            Application.runInBackground = true;
            report = new StringBuilder();
            passed = failed = 0;
            baseScale.Clear();
            stack.Clear();
            stack.Push(All());
            waitUntil = 0f;
            EditorApplication.update += Tick;
        }

        // Tiny coroutine runner: yield a float to wait that many seconds, an IEnumerator to run it, null for a frame
        static void Tick()
        {
            if (!EditorApplication.isPlaying)
            {
                EditorApplication.update -= Tick;
                return;
            }
            if (Time.time < waitUntil)
                return;

            while (stack.Count > 0)
            {
                IEnumerator top = stack.Peek();
                bool more;
                try { more = top.MoveNext(); }
                catch (System.Exception e)
                {
                    Line($"EXCEPTION {e.Message}");
                    failed++;
                    stack.Clear();
                    break;
                }

                if (!more) { stack.Pop(); continue; }
                if (top.Current is IEnumerator nested) { stack.Push(nested); continue; }
                if (top.Current is float seconds) waitUntil = Time.time + seconds;
                return;
            }

            EditorApplication.update -= Tick;
            Line($"\n{passed} passed, {failed} failed");
            System.IO.File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[FoundryPlaytest]\n" + report);
            EditorApplication.ExitPlaymode();
        }

        static IEnumerator All()
        {
            yield return 1.5f;
            yield return Stage1();
            yield return Stage2();
            yield return Stage3();
            yield return Stage4();
            yield return Stage5();
            yield return Stage6();
        }

        static IEnumerator Stage1()
        {
            Line("Stage 1 Reach");
            var mag = Body("Stage 1 - Reach/Your Magnet");
            var crate = Body("Stage 1 - Reach/Ledge Crate (1 kg)");
            // Side-on (Q/E), so a full-size magnet stays thin and clear of the ledge
            Place(mag, new Vector3(-1.8f, 0.5f, 10f), 90f);
            yield return 1.5f;
            Check("crate stays on the ledge while the magnet is small", crate.position.x < -6f, $"x {crate.position.x:0.00}");

            yield return Resize(mag, 5f);
            yield return 3f;
            Check("full-size magnet drags the crate off the ledge (front edge x -3)", crate.position.x > -3f, $"crate {crate.position:F2} {Probe(mag, crate)}");

            yield return Resize(mag, 0.9f);
            yield return PlaceOnPlate(crate, "Stage 1 - Reach");
            CheckDoor("crate opens door 1", "Stage 1 - Reach", 1);
        }

        static IEnumerator Stage2()
        {
            Line("Stage 2 Weight");
            var mag = Body("Stage 1 - Reach/Your Magnet");
            var key = Body("Stage 2 - Weight/Heavy Key (20 kg)");
            Vector3 keyStart = key.position;

            Place(mag, new Vector3(-1.1f, 0.5f, keyStart.z), 90f);
            yield return 1f;
            yield return Resize(mag, 5f);
            yield return 3f;
            Check("full-size key doesn't move for a full-size magnet", Vector3.Distance(key.position, keyStart) < 0.3f, $"moved {Vector3.Distance(key.position, keyStart):0.00} m");

            yield return Resize(key, 0.3f);
            yield return 4f;
            Check("shrunk key is pulled out through the bars", key.position.x > -1.8f, $"x {key.position.x:0.00} {Probe(mag, key)}");

            yield return Resize(mag, 0.9f);
            Place(mag, new Vector3(-3f, 0.5f, 18f));
            yield return PlaceOnPlate(key, "Stage 2 - Weight");
            yield return Resize(key, 1f);
            yield return 2f;
            CheckDoor("regrown key opens door 2", "Stage 2 - Weight", 2);
        }

        static IEnumerator Stage3()
        {
            Line("Stage 3 Window");
            var ceiling = Body("Stage 3 - Window/Ceiling Magnet");
            var crate = Body("Stage 3 - Window/Crate (1 kg)");
            Vector3 aside = crate.position;

            yield return Resize(crate, 2f);
            yield return PlaceOnPlate(crate, "Stage 3 - Window");
            Check("ceiling magnet lifts a 4 kg crate off the plate", crate.position.y > 1.2f, $"y {crate.position.y:0.00}, mass {crate.mass:0.0}");

            Place(crate, aside);
            yield return 0.5f;
            yield return Resize(crate, 3f);
            yield return PlaceOnPlate(crate, "Stage 3 - Window");
            Check("a crate heavy enough to stay is over the window", crate.position.y < 1.2f && !DoorOpen(3), $"y {crate.position.y:0.00}, mass {crate.mass:0.0}, door open {DoorOpen(3)}");

            yield return Resize(ceiling, 0.9f);
            Place(crate, aside);
            yield return 0.5f;
            yield return Resize(crate, 2f);
            yield return PlaceOnPlate(crate, "Stage 3 - Window");
            CheckDoor("shrunk ceiling magnet lets the 4 kg crate open door 3", "Stage 3 - Window", 3);
        }

        static IEnumerator Stage4()
        {
            Line("Stage 4 Through");
            var mag = Body("Stage 1 - Reach/Your Magnet");
            var crate = Body("Stage 4 - Through/Sealed Crate (1 kg)");
            float z0 = 42f;

            Place(mag, new Vector3(-2f, 0.5f, z0 + 2.8f));
            yield return 1f;
            yield return Resize(mag, 2f);
            mag.isKinematic = true;
            // Walk it along the glass at a slow carry pace
            yield return Sweep(mag, new Vector3(0.45f, 0.6f, z0 + 2.8f), 2f);
            yield return 1f;
            yield return Sweep(mag, new Vector3(0.45f, 0.6f, z0 + 11.2f), 0.6f);
            yield return 1.5f;
            Check("crate followed the magnet down the corridor", crate.position.z > z0 + 10f, $"crate z {crate.position.z - z0:0.00} (plate at 11.2) {Probe(mag, crate)}");
            Place(mag, new Vector3(-3f, 0.5f, z0 + 11f));
            yield return 2f;
            CheckDoor("crate on the sealed plate opens door 4", "Stage 4 - Through", 4);
            mag.isKinematic = false;
        }

        static IEnumerator Stage5()
        {
            Line("Stage 5 Balance");
            var far = Body("Stage 5 - Balance/Far Magnet");
            var crate = Body("Stage 5 - Balance/Rail Crate (1 kg)");
            Check("bigger near magnet holds the crate away from the switch", crate.position.x > 1f, $"x {crate.position.x:0.00}");

            yield return Resize(far, 5f);
            yield return 4f;
            Check("bigger far magnet wins and the crate sits on the switch", crate.position.x < -1.1f, $"x {crate.position.x:0.00}");
            CheckDoor("door 5 is open while the crate is held there", "Stage 5 - Balance", 5);
        }

        static IEnumerator Stage6()
        {
            Line("Stage 6 Foundry");
            var mag = Body("Stage 1 - Reach/Your Magnet");
            var ceiling = Body("Stage 6 - Foundry/Ceiling Magnet");
            var c2 = Body("Stage 6 - Foundry/Crate (2 kg)");
            var c3 = Body("Stage 6 - Foundry/Crate (3 kg)");
            var c4 = Body("Stage 6 - Foundry/Crate (4 kg)");
            float plateZ = Find("Stage 6 - Foundry/Plate").position.z;
            Check("ceiling magnet doesn't reach the crates at the start", c2.position.y < 0.6f && c3.position.y < 0.6f && c4.position.y < 0.6f, "");

            yield return Resize(ceiling, 0.9f);
            yield return Resize(mag, 1.3f);
            mag.isKinematic = true;
            // Crates trail the magnet by about 1 m, so overshoot; push the first one to the plate's far side
            yield return Drag(mag, c4, plateZ + 1.6f);
            yield return Drag(mag, c3, plateZ + 0.8f);
            yield return 2f;
            float mass = Find("Stage 6 - Foundry/Plate").GetComponent<WeightPlate>().CurrentMass;
            Check("only the 3 and 4 kg crates ended on the plate", Mathf.Abs(mass - 7f) < 0.1f, $"plate {mass:0.0} kg, 2 kg crate z {c2.position.z:0.0}, 3 kg at {c3.position:F2}, 4 kg at {c4.position:F2}, plate z {plateZ:0.0}");
            CheckDoor("7 kg opens door 6", "Stage 6 - Foundry", 6);
            mag.isKinematic = false;
        }

        // Carry the magnet up to a crate behind the glass, walk it to the plate, then pull away so it drops
        static IEnumerator Drag(Rigidbody mag, Rigidbody crate, float toZ)
        {
            Place(mag, new Vector3(-0.3f, 0.4f, crate.position.z));
            yield return 1f;
            Line($"    pick up {crate.name}: {Probe(mag, crate)}");
            yield return Sweep(mag, new Vector3(-0.3f, 0.4f, toZ), 0.6f);
            yield return 1f;
            Place(mag, new Vector3(-3f, 0.4f, toZ));
            yield return 1.5f;
        }

        static IEnumerator Sweep(Rigidbody body, Vector3 to, float speed)
        {
            while (Vector3.Distance(body.position, to) > 0.01f)
            {
                body.MovePosition(Vector3.MoveTowards(body.position, to, speed * Time.deltaTime));
                yield return null;
            }
        }

        // Grow or shrink through the same calls the Scale Gun uses until Size reaches target (or a limit)
        static IEnumerator Resize(Rigidbody body, float target)
        {
            var r = body.GetComponent<ResizableObject>();
            float until = Time.time + 6f;
            while (Time.time < until && Mathf.Abs(Size(r) - target) > 0.05f)
            {
                if (Size(r) < target) r.Grow(); else r.Shrink();
                if (r.ScaleLimitReached)
                    break;
                yield return null;
            }
            yield return 0.3f;
        }

        // Magnets: size in prefab units (1 = prefab scale, range 0.9 - 5). Crates: multiplier of their scale when first touched.
        static readonly Dictionary<ResizableObject, float> baseScale = new();
        static float Size(ResizableObject r)
        {
            if (!baseScale.TryGetValue(r, out float b))
            {
                b = r.GetComponentInChildren<global::Magnet>() != null ? MagnetPrefabScale : r.transform.localScale.x;
                baseScale[r] = b;
            }
            return r.transform.localScale.x / b;
        }

        const float MagnetPrefabScale = 0.159342f;

        static IEnumerator PlaceOnPlate(Rigidbody body, string stage)
        {
            Transform plate = Find(stage + "/Plate");
            Place(body, plate.position + Vector3.up * (body.GetComponent<Collider>().bounds.extents.y + 0.05f));
            yield return 2f;
        }

        static void Place(Rigidbody body, Vector3 position, float? yaw = null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = position;
            body.transform.position = position;
            if (yaw.HasValue)
            {
                body.rotation = Quaternion.Euler(0f, yaw.Value, 0f);
                body.transform.rotation = body.rotation;
            }
        }

        static bool DoorOpen(int index) =>
            Quaternion.Angle(GameObject.Find($"Level/Door {index}").transform.rotation, Quaternion.identity) > 45f;

        static void CheckDoor(string what, string stage, int index)
        {
            var plate = GameObject.Find($"Level/{stage}/Plate")?.GetComponent<WeightPlate>();
            Check(what, DoorOpen(index), plate != null ? $"plate {plate.CurrentMass:0.0} kg" : "");
        }

        static System.Collections.IList NearbyList(Rigidbody magnet) =>
            (System.Collections.IList)typeof(global::Magnet)
                .GetField("nearbyObjects", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .GetValue(magnet.GetComponentInChildren<global::Magnet>());

        static int Nearby(Rigidbody magnet) => NearbyList(magnet).Count;

        // What the field sees: centre, reach, whether it holds the body, and how the body is moving
        static string Probe(Rigidbody magnet, Rigidbody body)
        {
            var field = magnet.GetComponentInChildren<global::Magnet>();
            var cap = field.GetComponent<CapsuleCollider>();
            Vector3 centre = cap.bounds.center;
            float reach = cap.radius * field.transform.lossyScale.x;
            return $"[magnet root {magnet.position:F2} field centre {centre:F2} reach {reach:0.00} enabled {field.isActiveAndEnabled} kinematic {magnet.isKinematic} | " +
                   $"body {body.position:F2} dist {Vector3.Distance(centre, body.position):0.00} held {NearbyList(magnet).Contains(body)} vel {body.linearVelocity.magnitude:0.00} asleep {body.IsSleeping()} kinematic {body.isKinematic}]";
        }

        static Transform Find(string path) => GameObject.Find("Level/" + path).transform;
        static Rigidbody Body(string path) => Find(path).GetComponent<Rigidbody>();

        static void Check(string what, bool ok, string detail)
        {
            if (ok) passed++; else failed++;
            Line($"  {(ok ? "PASS" : "FAIL")}  {what}  {detail}");
        }

        static void Line(string text) => report.AppendLine(text);
    }
}
