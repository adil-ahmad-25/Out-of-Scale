using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Tools > More of You > Test Stairs
// Runs the real FPSController (and MovingPlatform) in an isolated physics scene with simulated input:
// low and tall staircases up and down, a wall, a step that's too tall, a jump, and riding a moving platform.
// Never touches the open scenes. Results: Console + Temp/StairsTest/report.txt.
public static class StairsTest
{
    const float Dt = 0.02f;
    const string Dir = "Temp/StairsTest";

    struct Sample
    {
        public float t, z, x, feet, vz, vy;
    }

    static Scene scene;
    static PhysicsScene physics;
    static readonly List<string> report = new List<string>();
    static int passed, failed;

    [MenuItem("Tools/More of You/Test Stairs")]
    public static void Run()
    {
        report.Clear();
        passed = failed = 0;
        scene = EditorSceneManager.NewPreviewScene();
        try
        {
            physics = scene.GetPhysicsScene();
            if (!physics.IsValid() || physics == Physics.defaultPhysicsScene)
            {
                Fail("setup", "no separate physics scene available; test not run");
                return;
            }

            Box("Floor", new Vector3(0f, -0.5f, 30f), new Vector3(200f, 1f, 120f));

            StairsCourse("stairs 0.20 x 0.30 (typical)", 0f, rise: 0.2f, run: 0.3f, steps: 10);
            StairsCourse("stairs 0.35 x 0.35 (steep)", 10f, rise: 0.35f, run: 0.35f, steps: 6);
            StairsCourse("stairs 0.15 x 0.50 (shallow)", 20f, rise: 0.15f, run: 0.5f, steps: 8);
            WallCourse(30f);
            TooTallStep(40f);
            Jump(50f);
            PlatformRide(60f);
            PlatformModes(70f);
        }
        catch (System.Exception e)
        {
            Fail("exception", e.ToString());
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            report.Insert(0, $"Stairs test: {passed} passed, {failed} failed");
            Directory.CreateDirectory(Dir);
            File.WriteAllLines($"{Dir}/report.txt", report);
            string summary = string.Join("\n", report);
            if (failed == 0)
                Debug.Log(summary);
            else
                Debug.LogWarning(summary);
        }
    }

    // ---------------------------------------------------------------- courses

    static void StairsCourse(string name, float x, float rise, int steps, float run)
    {
        const float z0 = 6f, landing = 3f;
        float height = steps * rise;
        for (int i = 0; i < steps; i++)
        {
            float top = (i + 1) * rise;
            Box("Up", new Vector3(x, top * 0.5f, z0 + i * run + run * 0.5f), new Vector3(3f, top, run));
        }
        float zLanding = z0 + steps * run;
        Box("Landing", new Vector3(x, height * 0.5f, zLanding + landing * 0.5f), new Vector3(3f, height, landing));
        float zDown = zLanding + landing;
        for (int i = 0; i < steps - 1; i++)
        {
            float top = height - (i + 1) * rise;
            Box("Down", new Vector3(x, top * 0.5f, zDown + i * run + run * 0.5f), new Vector3(3f, top, run));
        }
        float zEnd = zDown + (steps - 1) * run;

        var fps = Player(new Vector3(x, 0f, 0f));
        var samples = Walk(fps, s => s.z > zEnd + 3f, 30f);

        bool finished = samples.Last().z > zEnd + 3f;
        // Reference: the speed the controller is asked to walk at (flat-ground speed is reported too)
        float flat = fps.moveSpeed;
        float measuredFlat = MeanSpeed(samples, 2f, z0 - 0.7f);
        float up = MeanSpeed(samples, z0 + 0.3f, zLanding - 0.3f);
        float down = MeanSpeed(samples, zDown + 0.3f, zEnd - 0.3f);
        float highest = samples.Max(s => s.feet);
        float end = samples.Last().feet;
        int upFlips = Flips(samples, z0, zLanding);
        int downFlips = Flips(samples, zDown, zEnd + 0.5f);
        float upJerk = MaxJerk(samples, z0, zLanding);
        float downJerk = MaxJerk(samples, zDown, zEnd + 0.5f);

        Check($"{name}: walked the whole course", finished, $"reached z={samples.Last().z:0.0} of {zEnd + 3f:0.0} in {samples.Last().t:0.0}s");
        Check($"{name}: reached the top", Mathf.Abs(highest - height) < 0.06f, $"highest feet {highest:0.00} m, landing {height:0.00} m");
        Check($"{name}: walking up keeps speed", up >= 0.85f * flat, $"up {up:0.00} m/s vs Move Speed {flat:0.00} m/s ({up / flat:P0}); flat ground measured {measuredFlat:0.00} m/s");
        Check($"{name}: walking down at Stairs Down Speed", down > 0.55f * flat && down < 0.85f * flat, $"down {down:0.00} m/s vs Move Speed {flat:0.00} m/s ({down / flat:P0}, setting {fps.stairsDownSpeed:P0})");
        Check($"{name}: smooth going up", upFlips <= 2 && upJerk <= 1.5f, $"vertical direction changes {upFlips}, biggest vertical speed change per step {upJerk:0.00} m/s");
        Check($"{name}: smooth going down", downFlips <= 2 && downJerk <= 1.5f, $"vertical direction changes {downFlips}, biggest vertical speed change per step {downJerk:0.00} m/s");
        Check($"{name}: feet back on the floor", Mathf.Abs(end) < 0.05f, $"feet {end:0.000} m above the floor at the end");
    }

    static void WallCourse(float x)
    {
        Box("Wall", new Vector3(x, 0.5f, 6f), new Vector3(3f, 1f, 1f));
        var fps = Player(new Vector3(x, 0f, 0f));
        var samples = Walk(fps, s => false, 4f);
        Check("wall 1.0 m: blocks the player", samples.Max(s => s.feet) < 0.1f && samples.Last().z < 5.6f,
            $"stopped at z={samples.Last().z:0.00} (wall face 5.5), highest feet {samples.Max(s => s.feet):0.00} m");
    }

    static void TooTallStep(float x)
    {
        Box("Tall Step", new Vector3(x, 0.25f, 6f), new Vector3(3f, 0.5f, 1f));
        var fps = Player(new Vector3(x, 0f, 0f));
        var samples = Walk(fps, s => false, 4f);
        Check($"step 0.50 m (above Step Height {fps.stepHeight:0.00}): needs a jump", samples.Max(s => s.feet) < 0.1f,
            $"highest feet {samples.Max(s => s.feet):0.00} m, stopped at z={samples.Last().z:0.00}");
    }

    static void Jump(float x)
    {
        var fps = Player(new Vector3(x, 0f, 0f));
        Walk(fps, s => false, 0.5f, move: Vector3.zero);
        var samples = Walk(fps, s => false, 1.5f, move: Vector3.zero, jumpAt: 0.02f);
        float peak = samples.Max(s => s.feet);
        Check("jump: leaves the ground and lands", peak > 0.9f && Mathf.Abs(samples.Last().feet) < 0.05f,
            $"peak {peak:0.00} m, feet {samples.Last().feet:0.000} m after landing");
    }

    static void PlatformRide(float x)
    {
        var platform = Box("Platform", new Vector3(x, 0.15f, 6f), new Vector3(3f, 0.3f, 3f));
        var mover = platform.AddComponent<MovingPlatform>();
        mover.moveOffset = new Vector3(6f, 0f, 0f);
        mover.travelTime = 2f;
        mover.smooth = false;
        mover.Init();

        var fps = Player(new Vector3(x, 0f, 0f));
        Walk(fps, s => s.z >= 6f, 5f, platform: mover);
        Walk(fps, s => false, 0.6f, move: Vector3.zero, platform: mover);
        Vector3 before = fps.transform.position;
        mover.Activate();
        var samples = Walk(fps, s => false, 2.6f, move: Vector3.zero, platform: mover);
        float moved = fps.transform.position.x - before.x;
        float feet = samples.Last().feet;
        Check("moving platform: carries the player", Mathf.Abs(moved - 6f) < 0.4f && Mathf.Abs(feet - 0.3f) < 0.06f,
            $"player moved {moved:0.00} m with the platform's 6 m, feet {feet:0.00} m (platform top 0.30)");
    }

    // Timing of the three modes, without a player: where is the platform at each moment?
    static void PlatformModes(float x)
    {
        MovingPlatform Make(MovingPlatform.Mode mode, float z)
        {
            var go = Box($"{mode} Platform", new Vector3(x, 5f, z), new Vector3(1f, 0.2f, 1f));
            var m = go.AddComponent<MovingPlatform>();
            m.mode = mode;
            m.moveOffset = new Vector3(4f, 0f, 0f);
            m.travelTime = 1f;
            m.returnDelay = 0.5f;
            m.pauseAtEnds = 0.5f;
            m.Init();
            return m;
        }
        // 0 = at start, 1 = at destination, in between = moving
        float Where(MovingPlatform m, float startX) => (m.transform.position.x - startX) / 4f;
        void Run(MovingPlatform m, float seconds)
        {
            for (float t = 0f; t < seconds - Dt * 0.5f; t += Dt)
            {
                m.Tick(Dt);
                physics.Simulate(Dt);
            }
        }

        var toggle = Make(MovingPlatform.Mode.Toggle, 0f);
        toggle.Activate();
        Run(toggle, 1.1f);
        float afterFirst = Where(toggle, x);
        toggle.Activate();
        Run(toggle, 1.1f);
        float afterSecond = Where(toggle, x);
        Check("platform Toggle: press goes over, press again comes back", afterFirst > 0.99f && afterSecond < 0.01f,
            $"after 1st press {afterFirst:0.00}, after 2nd press {afterSecond:0.00} (1 = destination)");

        var back = Make(MovingPlatform.Mode.ReturnAfterDelay, 4f);
        back.Activate();
        Run(back, 1.1f);
        float arrived = Where(back, x);
        Run(back, 0.3f);   // 1.4 s: still waiting (delay 0.5)
        float waiting = Where(back, x);
        Run(back, 1.3f);   // 2.7 s: travelled back
        float home = Where(back, x);
        Check("platform Return After Delay: waits, then comes back", arrived > 0.99f && waiting > 0.99f && home < 0.01f,
            $"at 1.1s {arrived:0.00}, at 1.4s {waiting:0.00} (waiting), at 2.7s {home:0.00}");

        var loop = Make(MovingPlatform.Mode.Loop, 8f);
        loop.Activate();
        Run(loop, 1.1f);
        float end1 = Where(loop, x);
        Run(loop, 0.3f);   // 1.4 s: pausing at the far end
        float pause1 = Where(loop, x);
        Run(loop, 1.3f);   // 2.7 s: back at the start, pausing
        float start2 = Where(loop, x);
        Run(loop, 1.5f);   // 4.2 s: at the far end again
        float end2 = Where(loop, x);
        loop.Activate();   // stop
        Run(loop, 3f);
        float stopped = Where(loop, x);
        Run(loop, 2f);
        float stillStopped = Where(loop, x);
        Check("platform Loop: back and forth with pauses, press stops it",
            end1 > 0.99f && pause1 > 0.99f && start2 < 0.01f && end2 > 0.99f && Mathf.Abs(stopped - stillStopped) < 0.001f,
            $"1.1s {end1:0.00}, 1.4s {pause1:0.00}, 2.7s {start2:0.00}, 4.2s {end2:0.00}; after stop {stopped:0.00} then {stillStopped:0.00}");
    }

    // ---------------------------------------------------------------- simulation

    static List<Sample> Walk(FPSController fps, System.Func<Sample, bool> done, float maxSeconds,
        Vector3? move = null, float jumpAt = -1f, MovingPlatform platform = null)
    {
        var samples = new List<Sample>();
        var rb = fps.GetComponent<Rigidbody>();
        Vector3 dir = move ?? Vector3.forward;
        for (float t = 0f; t < maxSeconds; t += Dt)
        {
            bool jump = jumpAt >= 0f && t >= jumpAt && t < jumpAt + Dt;
            if (platform != null)
                platform.Tick(Dt);
            fps.Step(dir, jump, Dt);
            physics.Simulate(Dt);

            var p = fps.transform.position;
            var s = new Sample { t = t, x = p.x, z = p.z, feet = p.y - fps.PivotAboveFeet, vz = rb.linearVelocity.z, vy = rb.linearVelocity.y };
            samples.Add(s);
            if (done(s))
                break;
        }
        return samples;
    }

    static FPSController Player(Vector3 feet)
    {
        var go = new GameObject("Test Player");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.transform.position = feet + Vector3.up;   // capsule 2 m tall, pivot at its centre

        var capsule = go.AddComponent<CapsuleCollider>();
        capsule.height = 2f;
        capsule.radius = 0.5f;
        var rb = go.AddComponent<Rigidbody>();
        rb.mass = 1f;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        var cam = new GameObject("Camera").transform;
        cam.SetParent(go.transform, false);
        cam.localPosition = new Vector3(0f, 0.54f, 0f);

        var fps = go.AddComponent<FPSController>();
        fps.cameraHolder = cam;
        fps.Init();
        return fps;
    }

    static GameObject Box(string name, Vector3 center, Vector3 size)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        SceneManager.MoveGameObjectToScene(go, scene);
        go.transform.position = center;
        go.transform.localScale = size;
        return go;
    }

    // ---------------------------------------------------------------- measurements

    static float MeanSpeed(List<Sample> samples, float fromZ, float toZ)
    {
        var inRange = samples.Where(s => s.z >= fromZ && s.z <= toZ).ToList();
        if (inRange.Count < 2)
            return 0f;
        return (inRange.Last().z - inRange.First().z) / (inRange.Last().t - inRange.First().t);
    }

    // How often the vertical motion reverses (up then down then up...) in a stretch: 0 = one smooth movement
    static int Flips(List<Sample> samples, float fromZ, float toZ)
    {
        int flips = 0, sign = 0;
        foreach (var s in samples.Where(s => s.z >= fromZ && s.z <= toZ))
        {
            if (Mathf.Abs(s.vy) < 0.15f)
                continue;
            int now = s.vy > 0f ? 1 : -1;
            if (sign != 0 && now != sign)
                flips++;
            sign = now;
        }
        return flips;
    }

    static float MaxJerk(List<Sample> samples, float fromZ, float toZ)
    {
        var inRange = samples.Where(s => s.z >= fromZ && s.z <= toZ).ToList();
        float max = 0f;
        for (int i = 1; i < inRange.Count; i++)
            max = Mathf.Max(max, Mathf.Abs(inRange[i].vy - inRange[i - 1].vy));
        return max;
    }

    static void Check(string what, bool ok, string detail)
    {
        if (ok)
            passed++;
        else
            failed++;
        report.Add($"{(ok ? "PASS" : "FAIL")}  {what}  ({detail})");
    }

    static void Fail(string what, string detail) => Check(what, false, detail);
}
