using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Builds the world around the floating island: other floating islands with dense steampunk towns, and airships,
    // balloons, sky galleons and flying trams on slow loops, all far outside the level.
    //   Build Sky World   replaces the "Sky World" object: generates island rock and town meshes (saved under
    //                     Sky/World/Generated), the craft, steam on the smokestacks, a moonlight that lights only the
    //                     sky world (its own layer), and thins the fog so the far islands show. Saves the scene.
    //                     Refuses to run on a scene with unsaved edits.
    public static class SkyWorldBuilder
    {
        const string RootName = "Sky World";
        const string WorldFolder = "Assets/Out of Scale/Sky/World";
        const string GenFolder = WorldFolder + "/Generated";
        const string ReportPath = "Temp/ClaudeCommands/SkyWorld.report";
        const string LayerName = "SkyWorld";
        const float FogDensity = 0.0022f;   // exp² fog: ~70% visible at 300 m, ~25% at 600 m
        const int Seed = 4127;

        // islands: how many, how far, how big
        const int IslandCount = 12;
        const float IslandMinDist = 260f, IslandMaxDist = 780f;

        static Dictionary<string, Material> mats;
        static readonly List<Light> townLights = new List<Light>();
        static Mesh cube, cyl, sphere, quad, cone;
        static System.Random rnd;
        static float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
        static bool Chance(float p) => rnd.NextDouble() < p;

        [MenuItem("Tools/Out of Scale/Sky/Build Sky World")]
        static void BuildMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty) { Write($"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again."); return; }
            rnd = new System.Random(Seed);
            int layer = EnsureLayer(sb);

            foreach (var old in SceneOrganizer.FindAllAnywhere(scene, RootName)) Undo.DestroyObjectImmediate(old);
            ClearGenerated();
            LoadPrimitives();
            BuildMaterials();

            Bounds level = LevelBounds(scene);
            Vector3 centre = level.center;
            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Build Sky World");
            SceneOrganizer.PlaceInSection(root, SceneOrganizer.Sky);

            // moonlight for the sky world only
            var skyMat = RenderSettings.skybox;
            Vector3 moonDir = skyMat != null && skyMat.HasProperty("_MoonDir") ? ((Vector3)skyMat.GetVector("_MoonDir")).normalized : new Vector3(-1, 0.25f, 0).normalized;
            var moonGo = new GameObject("Moonlight (sky world only)");
            moonGo.transform.SetParent(root.transform, false);
            moonGo.transform.rotation = Quaternion.LookRotation(-moonDir, Vector3.up);
            var moon = moonGo.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.color = new Color(0.62f, 0.72f, 0.92f);
            moon.intensity = 0.8f;
            moon.shadows = LightShadows.None;
            moon.cullingMask = 1 << layer;
            moon.lightmapBakeType = LightmapBakeType.Realtime;

            // islands, spread round the level, a few more on the side most windows face (toward the moon)
            var islands = new GameObject("Islands");
            islands.transform.SetParent(root.transform, false);
            float moonYaw = Mathf.Atan2(moonDir.x, moonDir.z) * Mathf.Rad2Deg;
            int houses = 0;
            for (int i = 0; i < IslandCount; i++)
            {
                float yaw = i < 4 ? moonYaw + R(-55f, 55f) : (i * 360f / IslandCount) + R(-12f, 12f);
                float dist = Mathf.Lerp(IslandMinDist, IslandMaxDist, (float)i / IslandCount * 0.6f + R(0f, 0.4f));
                float radius = Mathf.Lerp(28f, 75f, Mathf.InverseLerp(IslandMinDist, IslandMaxDist, dist)) * R(0.8f, 1.2f);
                Vector3 pos = centre + Quaternion.Euler(0, yaw, 0) * Vector3.forward * dist;
                pos.y = centre.y + R(-70f, 80f);
                houses += BuildIsland(islands.transform, $"Island {i + 1:00}", pos, radius, centre, i);
            }
            sb.AppendLine($"{IslandCount} islands, {houses} buildings");

            // craft on slow loops round the level
            var craft = new GameObject("Airships");
            craft.transform.SetParent(root.transform, false);
            int n = 0;
            for (int i = 0; i < 6; i++) n += AddCraft(craft.transform, "Zeppelin", i, centre, R(220f, 650f), R(25f, 140f), R(5f, 9f) * (Chance(0.5f) ? 1 : -1), BuildZeppelin(R(70f, 120f)));
            for (int i = 0; i < 7; i++) n += AddCraft(craft.transform, "Balloon", i, centre, R(160f, 520f), R(-10f, 110f), R(1.2f, 2.5f), BuildBalloon(R(16f, 26f)), climb: R(10f, 30f));
            for (int i = 0; i < 3; i++) n += AddCraft(craft.transform, "Sky Galleon", i, centre, R(200f, 500f), R(10f, 90f), R(4f, 7f) * (Chance(0.5f) ? 1 : -1), BuildGalleon(R(45f, 70f)));
            for (int i = 0; i < 2; i++) n += AddCraft(craft.transform, "Sky Tram", i, centre, R(150f, 350f), R(-5f, 40f), R(8f, 12f), BuildTram(R(30f, 40f)));
            sb.AppendLine($"{n} craft");

            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            foreach (var l in townLights) if (l) l.cullingMask = 1 << layer;
            townLights.Clear();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; }

            RenderSettings.fogDensity = FogDensity;
            sb.AppendLine($"fog density -> {FogDensity}");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            sb.AppendLine($"{scene.name}: saved");
            Write(sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Sky/Report Sky World")]
        static void ReportMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            var root = SceneOrganizer.FindAnywhere(scene, RootName);
            if (root == null) { Write("no Sky World"); return; }
            Vector3 c = LevelBounds(scene).center;
            var sky = RenderSettings.skybox;
            Vector3 md = sky != null && sky.HasProperty("_MoonDir") ? (Vector3)sky.GetVector("_MoonDir") : Vector3.forward;
            float moonYaw = Mathf.Atan2(md.x, md.z) * Mathf.Rad2Deg;
            sb.AppendLine($"level centre {c:F0}, moon yaw {moonYaw:F0}, fog {RenderSettings.fogMode} {RenderSettings.fogDensity}");
            foreach (Transform t in root.transform.Find("Islands"))
            {
                Vector3 d = t.position - c;
                var rs = t.GetComponentsInChildren<Renderer>();
                Bounds b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                sb.AppendLine($"{t.name}: dist {new Vector2(d.x, d.z).magnitude:F0} yaw {Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg:F0} dy {d.y:F0} size {b.size:F0} parts {rs.Length}");
            }
            foreach (Transform t in root.transform.Find("Airships"))
            {
                Vector3 d = t.position - c;
                sb.AppendLine($"{t.name}: dist {new Vector2(d.x, d.z).magnitude:F0} yaw {Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg:F0} dy {d.y:F0}");
            }
            Write(sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Sky/Capture Island Close-up")]
        static void CloseupMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var root = SceneOrganizer.FindAnywhere(scene, RootName);
            if (root == null) { Write("no Sky World"); return; }
            Vector3 c = LevelBounds(scene).center;
            var sb = new StringBuilder();
            var go = new GameObject("Closeup Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.clearFlags = CameraClearFlags.Skybox; cam.fieldOfView = 50; cam.nearClipPlane = 0.5f; cam.farClipPlane = 3000;
            UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam).renderPostProcessing = true;
            var rt = new RenderTexture(1280, 720, 24);
            try
            {
                int i = 0;
                foreach (Transform t in root.transform.Find("Islands"))
                {
                    if (i >= 2) break;
                    var rs = t.GetComponentsInChildren<MeshRenderer>();
                    Bounds b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                    Vector3 toLevel = (c - b.center); toLevel.y = 0; toLevel.Normalize();
                    cam.transform.position = b.center + toLevel * b.extents.magnitude * 1.6f + Vector3.up * b.extents.y * 0.3f;
                    cam.transform.LookAt(b.center + Vector3.up * b.extents.y * 0.2f);
                    cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                    var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                    File.WriteAllBytes($"Temp/Captures/island_{i}.png", tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    var win = rs.FirstOrDefault(r => r.sharedMaterial != null && r.sharedMaterial.name == "Sky_window");
                    sb.AppendLine($"island_{i}.png: {t.name}; window part {(win ? $"{win.GetComponent<MeshFilter>().sharedMesh.vertexCount} verts, keyword {win.sharedMaterial.IsKeywordEnabled("_EMISSION")}, emission {win.sharedMaterial.GetColor("_EmissionColor")}" : "missing")}; layer {t.gameObject.layer}; cam mask {cam.cullingMask}");
                    i++;
                }
            }
            finally { RenderTexture.active = null; cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(go); }
            Write(sb.ToString());
        }

        // ---------------------------------------------------------------- islands

        static int BuildIsland(Transform parent, string name, Vector3 pos, float radius, Vector3 levelCentre, int index)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0, R(0, 360), 0);
            var bag = new MeshBag();
            float depth = radius * R(1.1f, 1.6f);
            bag.Add(RockMesh(radius, depth, index), Matrix4x4.identity, mats["rock"]);
            bag.Add(TopMesh(radius, index), Matrix4x4.identity, mats["grass"]);
            // hanging rock spurs under the island
            for (int k = 0; k < 6; k++)
            {
                float a = R(0, Mathf.PI * 2), rr = R(0.2f, 0.55f) * radius, sz = R(0.12f, 0.25f) * radius;
                Vector3 p = new Vector3(Mathf.Cos(a) * rr, -depth * R(0.25f, 0.5f), Mathf.Sin(a) * rr);
                bag.Add(cone, Matrix4x4.TRS(p, Quaternion.Euler(180, 0, 0), new Vector3(sz, sz * R(1.5f, 2.6f), sz)), mats["rock"]);
            }

            // town: denser and taller toward the middle
            Vector3 towardLevel = go.transform.InverseTransformDirection((levelCentre - pos).normalized);
            towardLevel.y = 0; towardLevel.Normalize();
            var placed = new List<(Vector2 p, float r)>();
            int count = Mathf.RoundToInt(radius * 1.1f);
            int built = 0;
            // landmarks first: a clock tower facing the level, a domed hall, smokestacks
            if (radius > 35f) { var p = new Vector2(towardLevel.x, towardLevel.z) * radius * 0.25f; ClockTower(bag, go.transform, p, radius); placed.Add((p, 6)); built++; }
            for (int tries = 0; tries < count * 6 && built < count; tries++)
            {
                float a = R(0, Mathf.PI * 2), rr = Mathf.Sqrt(R(0, 1)) * radius * 0.78f;
                var p = new Vector2(Mathf.Cos(a) * rr, Mathf.Sin(a) * rr);
                float centrality = 1 - rr / (radius * 0.78f);
                float kind = R(0, 1);
                float foot = kind < 0.55f ? R(5, 10) : (kind < 0.7f ? R(4, 7) : (kind < 0.85f ? 3 : 4));
                if (placed.Any(q => (q.p - p).magnitude < q.r + foot * 0.55f)) continue;
                placed.Add((p, foot * 0.55f));
                float hScale = 0.5f + centrality * 1.2f;
                if (kind < 0.55f) House(bag, p, foot, R(7, 14) * hScale);
                else if (kind < 0.7f) DomeHall(bag, p, foot, R(8, 14) * hScale);
                else if (kind < 0.85f) Tower(bag, p, R(18, 34) * hScale);
                else Smokestack(bag, go.transform, p, R(20, 36) * hScale);
                built++;
            }
            // a few dark trees round the edge
            for (int k = 0; k < radius * 0.4f; k++)
            {
                float a = R(0, Mathf.PI * 2), rr = radius * R(0.8f, 0.92f), s = R(3, 6);
                bag.Add(sphere, Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * rr, s * 0.5f, Mathf.Sin(a) * rr), Quaternion.identity, new Vector3(s, s * 1.2f, s)), mats["tree"]);
            }
            bag.Build(go.transform, name);
            // the town's own warm glow lighting its streets and walls (sky world layer only, set by the caller)
            var glowGo = new GameObject("Town Glow");
            glowGo.transform.SetParent(go.transform, false);
            glowGo.transform.localPosition = new Vector3(0, radius * 0.25f, 0);
            var glow = glowGo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.62f, 0.32f);
            glow.range = radius * 1.4f;
            glow.intensity = radius * 14f;
            glow.shadows = LightShadows.None;
            glow.lightmapBakeType = LightmapBakeType.Realtime;
            townLights.Add(glow);
            return built;
        }

        static void House(MeshBag bag, Vector2 p, float w, float h)
        {
            float d = w * R(0.7f, 1.3f), yaw = R(0, 360);
            var rot = Quaternion.Euler(0, yaw, 0);
            Vector3 c = new Vector3(p.x, h / 2 - 0.5f, p.y);
            var wall = Chance(0.6f) ? mats["brick"] : mats["stone"];
            bag.Add(cube, Matrix4x4.TRS(c, rot, new Vector3(w, h, d)), wall);
            // pitched roof: a cube turned 45° along the ridge
            float rs = w * 0.72f;
            bag.Add(cube, Matrix4x4.TRS(c + Vector3.up * h / 2, rot * Quaternion.Euler(0, 0, 45), new Vector3(rs, rs, d * 1.04f)), Chance(0.7f) ? mats["slate"] : mats["copper"]);
            if (Chance(0.5f)) bag.Add(cyl, Matrix4x4.TRS(c + rot * new Vector3(w * 0.3f, h / 2 + rs * 0.5f, 0), Quaternion.identity, new Vector3(1.2f, 2.5f, 1.2f)), mats["brick"]); // chimney
            Windows(bag, c, rot, new Vector3(w, h, d), 0.55f);
        }

        static void DomeHall(MeshBag bag, Vector2 p, float r, float h)
        {
            Vector3 c = new Vector3(p.x, h / 2 - 0.5f, p.y);
            bag.Add(cyl, Matrix4x4.TRS(c, Quaternion.identity, new Vector3(r * 2, h / 2, r * 2)), mats["stone"]);
            bag.Add(sphere, Matrix4x4.TRS(c + Vector3.up * h / 2, Quaternion.identity, new Vector3(r * 1.5f, r * 1.2f, r * 1.5f)), Chance(0.6f) ? mats["copper"] : mats["brass"]);
            bag.Add(cyl, Matrix4x4.TRS(c + Vector3.up * (h / 2 + r * 0.9f), Quaternion.identity, new Vector3(0.6f, 3, 0.6f)), mats["brass"]);
            // ring of tall arched windows
            for (int k = 0; k < 10; k++)
            {
                if (!Chance(0.7f)) continue;
                float a = k * 36f;
                var rot = Quaternion.Euler(0, a, 0);
                Vector3 n = rot * Vector3.forward;
                bag.Add(cube, Matrix4x4.TRS(c + n * r, Quaternion.LookRotation(n), new Vector3(2.4f, h * 0.45f, 0.35f)), mats["window"]);
            }
        }

        static void Tower(MeshBag bag, Vector2 p, float h)
        {
            float w = R(4, 6);
            Vector3 c = new Vector3(p.x, h / 2 - 0.5f, p.y);
            var rot = Quaternion.Euler(0, R(0, 90), 0);
            bool round = Chance(0.5f);
            if (round) bag.Add(cyl, Matrix4x4.TRS(c, rot, new Vector3(w, h / 2, w)), mats["stone"]);
            else bag.Add(cube, Matrix4x4.TRS(c, rot, new Vector3(w, h, w)), mats["brick"]);
            bag.Add(cone, Matrix4x4.TRS(c + Vector3.up * h / 2, rot, new Vector3(w * 1.25f, w * R(1.5f, 2.6f), w * 1.25f)), Chance(0.5f) ? mats["slate"] : mats["copper"]);
            Windows(bag, c, rot, new Vector3(w, h, w), 0.4f);
        }

        static void Smokestack(MeshBag bag, Transform island, Vector2 p, float h)
        {
            float r = R(1.6f, 2.6f);
            Vector3 c = new Vector3(p.x, h / 2 - 0.5f, p.y);
            bag.Add(cube, Matrix4x4.TRS(new Vector3(p.x, 3, p.y), Quaternion.identity, new Vector3(r * 4, 7, r * 4)), mats["brick"]); // boiler house
            bag.Add(cyl, Matrix4x4.TRS(c, Quaternion.identity, new Vector3(r * 2, h / 2, r * 2)), mats["iron"]);
            bag.Add(cyl, Matrix4x4.TRS(c + Vector3.up * (h / 2 - 0.5f), Quaternion.identity, new Vector3(r * 2.4f, 0.6f, r * 2.4f)), mats["brass"]);
            Steam(island, island.TransformPoint(new Vector3(p.x, h, p.y)), r);
        }

        static void ClockTower(MeshBag bag, Transform island, Vector2 p, float radius)
        {
            float w = 9, h = Mathf.Min(60, radius * 1.1f);
            Vector3 c = new Vector3(p.x, h / 2 - 0.5f, p.y);
            bag.Add(cube, Matrix4x4.TRS(c, Quaternion.identity, new Vector3(w, h, w)), mats["stone"]);
            bag.Add(cube, Matrix4x4.TRS(c + Vector3.up * (h / 2 - 2), Quaternion.identity, new Vector3(w + 1.2f, 1.2f, w + 1.2f)), mats["brass"]);
            bag.Add(cone, Matrix4x4.TRS(c + Vector3.up * h / 2, Quaternion.Euler(0, 45, 0), new Vector3(w * 1.5f, w * 2.2f, w * 1.5f)), mats["copper"]);
            // a lit clock face on all four sides
            for (int k = 0; k < 4; k++)
            {
                var rot = Quaternion.Euler(0, k * 90, 0);
                Vector3 n = rot * Vector3.forward;
                bag.Add(cyl, Matrix4x4.TRS(c + Vector3.up * (h * 0.32f) + n * (w / 2 + 0.1f), rot * Quaternion.Euler(90, 0, 0), new Vector3(w * 0.7f, 0.15f, w * 0.7f)), mats["clock"]);
            }
            Windows(bag, c + Vector3.down * h * 0.15f, Quaternion.identity, new Vector3(w, h * 0.6f, w), 0.35f);
        }

        // lit windows on the four faces of a box building: rows and columns, some dark
        static void Windows(MeshBag bag, Vector3 c, Quaternion rot, Vector3 size, float lit)
        {
            for (int face = 0; face < 4; face++)
            {
                var frot = rot * Quaternion.Euler(0, face * 90, 0);
                Vector3 n = frot * Vector3.forward;
                float faceW = face % 2 == 0 ? size.x : size.z, half = face % 2 == 0 ? size.z / 2 : size.x / 2;
                int cols = Mathf.Max(1, Mathf.FloorToInt(faceW / 4.5f)), rows = Mathf.Max(1, Mathf.FloorToInt((size.y - 2) / 4.5f));
                for (int r = 0; r < rows; r++)
                    for (int k = 0; k < cols; k++)
                    {
                        if (!Chance(lit)) continue;
                        float x = (k + 0.5f) / cols * faceW - faceW / 2;
                        float y = -size.y / 2 + 2.5f + r * 4.5f + 1;
                        Vector3 pos = c + frot * new Vector3(x, 0, 0) + Vector3.up * y + n * half;
                        // windows big enough to read from 300-700 m away; a thin box so they show from any side
                        bag.Add(cube, Matrix4x4.TRS(pos, Quaternion.LookRotation(n), new Vector3(2.2f, 3f, 0.35f)), Chance(0.85f) ? mats["window"] : mats["windowDim"]);
                    }
            }
        }

        static void Steam(Transform parent, Vector3 worldPos, float r)
        {
            var go = new GameObject("Steam");
            go.transform.SetParent(parent, true);
            go.transform.position = worldPos;
            go.transform.rotation = Quaternion.Euler(-90, 0, 0);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 10; main.loop = true; main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(14, 20);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 4f);
            main.startSize = new ParticleSystem.MinMaxCurve(r * 2.5f, r * 4f);
            main.startColor = new Color(0.75f, 0.78f, 0.85f, 0.32f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 60;
            var em = ps.emission; em.rateOverTime = 2.2f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 6; sh.radius = r * 0.6f;
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(1.5f); vel.y = new ParticleSystem.MinMaxCurve(0); vel.z = new ParticleSystem.MinMaxCurve(0.4f);
            var size = ps.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0, 0.6f, 1, 4f));
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(new Color(0.7f, 0.75f, 0.85f), 1) },
                      new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.12f), new GradientAlphaKey(0.5f, 0.6f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mats["steam"];
            pr.shadowCastingMode = ShadowCastingMode.Off;
        }

        // ---------------------------------------------------------------- craft

        static int AddCraft(Transform parent, string kind, int i, Vector3 centre, float radius, float height, float speed, GameObject model, float climb = 0)
        {
            model.name = $"{kind} {i + 1}";
            model.transform.SetParent(parent, false);
            var drift = model.AddComponent<SkyDrift>();
            drift.centre = centre;
            drift.radius = radius;
            drift.speed = speed;
            drift.startAngle = R(0, 360);
            drift.height = centre.y + height;
            drift.bobAmount = R(0.8f, 2.5f);
            drift.bobSpeed = R(0.15f, 0.35f);
            drift.climb = climb;
            // place it where it starts, so the scene shows it at rest too
            float a = drift.startAngle * Mathf.Deg2Rad;
            Vector3 pos = centre + new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * radius;
            pos.y = drift.height;
            Vector3 tangent = new Vector3(Mathf.Cos(a), 0, -Mathf.Sin(a)) * Mathf.Sign(speed);
            model.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(tangent));
            return 1;
        }

        static GameObject Part(GameObject parent, Mesh mesh, Material mat, Vector3 pos, Quaternion rot, Vector3 scale, string name = "Part")
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.SetLocalPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        static void NavLights(GameObject ship, float halfSpan, float y, float z)
        {
            var red = Part(ship, sphere, mats["nav"], new Vector3(-halfSpan, y, z), Quaternion.identity, Vector3.one * 1.2f, "Nav Red");
            var b1 = red.AddComponent<SkyBlink>(); b1.colour = new Color(1, 0.1f, 0.08f); b1.phase = R(0, 2);
            var green = Part(ship, sphere, mats["nav"], new Vector3(halfSpan, y, z), Quaternion.identity, Vector3.one * 1.2f, "Nav Green");
            var b2 = green.AddComponent<SkyBlink>(); b2.colour = new Color(0.1f, 1, 0.3f); b2.phase = b1.phase + 0.3f;
        }

        static GameObject BuildZeppelin(float L)
        {
            var ship = new GameObject("Zeppelin");
            float D = L * 0.22f;
            var env = Chance(0.7f) ? mats["canvas"] : mats["canvasDark"];
            Part(ship, sphere, env, Vector3.zero, Quaternion.identity, new Vector3(D, D, L), "Envelope");
            // girder bands round the envelope
            for (int k = -3; k <= 3; k++)
            {
                float z = k * L * 0.12f, s = D * Mathf.Sqrt(Mathf.Max(0.05f, 1 - (2 * z / L) * (2 * z / L)));
                Part(ship, cyl, mats["iron"], new Vector3(0, 0, z), Quaternion.Euler(90, 0, 0), new Vector3(s * 1.01f, 0.25f, s * 1.01f), "Band");
            }
            // tail fins
            for (int k = 0; k < 4; k++)
                Part(ship, cube, env, Quaternion.Euler(0, 0, k * 90) * new Vector3(0, D * 0.45f, 0) + new Vector3(0, 0, -L * 0.4f), Quaternion.Euler(0, 0, k * 90), new Vector3(0.6f, D * 0.6f, L * 0.16f), "Fin");
            // gondola with a lit window strip, engine pods with propellers
            float gy = -D * 0.62f;
            Part(ship, cube, mats["wood"], new Vector3(0, gy, L * 0.05f), Quaternion.identity, new Vector3(D * 0.35f, D * 0.18f, L * 0.28f), "Gondola");
            for (int s = -1; s <= 1; s += 2)
                Part(ship, cube, mats["window"], new Vector3(s * D * 0.176f, gy + D * 0.02f, L * 0.05f), Quaternion.identity, new Vector3(0.1f, D * 0.06f, L * 0.24f), "Windows");
            for (int s = -1; s <= 1; s += 2)
            {
                Part(ship, cyl, mats["brass"], new Vector3(s * D * 0.55f, gy * 0.6f, -L * 0.15f), Quaternion.Euler(90, 0, 0), new Vector3(D * 0.14f, D * 0.16f, D * 0.14f), "Engine");
                Part(ship, cube, mats["iron"], new Vector3(s * D * 0.55f, gy * 0.6f, -L * 0.15f - D * 0.18f), Quaternion.Euler(0, 0, R(0, 90)), new Vector3(D * 0.5f, D * 0.05f, 0.2f), "Propeller");
            }
            for (int k = -1; k <= 1; k += 2) Part(ship, cube, mats["iron"], new Vector3(0, gy * 0.5f, k * L * 0.08f), Quaternion.identity, new Vector3(0.3f, -gy * 0.6f, 0.3f), "Strut");
            NavLights(ship, D * 0.5f, 0, -L * 0.1f);
            return ship;
        }

        static GameObject BuildBalloon(float d)
        {
            var ship = new GameObject("Balloon");
            string[] cols = { "balloonRed", "balloonCream", "balloonAmber", "balloonDark" };
            var a = mats[cols[rnd.Next(cols.Length)]];
            var b = mats[cols[rnd.Next(cols.Length)]];
            Part(ship, sphere, a, new Vector3(0, d * 0.62f, 0), Quaternion.identity, new Vector3(d, d * 1.2f, d), "Envelope");
            // a band round the middle and a skirt
            Part(ship, cyl, b, new Vector3(0, d * 0.62f, 0), Quaternion.identity, new Vector3(d * 1.01f, d * 0.12f, d * 1.01f), "Band");
            Part(ship, cone, b, new Vector3(0, d * 0.05f, 0), Quaternion.identity, new Vector3(d * 0.45f, d * 0.12f, d * 0.45f), "Skirt");
            Part(ship, cube, mats["wood"], new Vector3(0, -d * 0.25f, 0), Quaternion.identity, new Vector3(d * 0.16f, d * 0.12f, d * 0.16f), "Basket");
            for (int k = 0; k < 4; k++)
            {
                Vector3 off = Quaternion.Euler(0, k * 90 + 45, 0) * Vector3.forward * d * 0.1f;
                Part(ship, cube, mats["iron"], off + new Vector3(0, -d * 0.1f, 0), Quaternion.identity, new Vector3(0.12f, d * 0.3f, 0.12f), "Rope");
            }
            var burner = Part(ship, sphere, mats["nav"], new Vector3(0, -d * 0.12f, 0), Quaternion.identity, Vector3.one * d * 0.06f, "Burner");
            var fl = burner.AddComponent<SkyBlink>(); fl.colour = new Color(1, 0.55f, 0.2f); fl.intensity = 6; fl.flicker = true; fl.phase = R(0, 10);
            return ship;
        }

        static GameObject BuildGalleon(float L)
        {
            var ship = new GameObject("Sky Galleon");
            float W = L * 0.22f;
            Part(ship, sphere, mats["wood"], new Vector3(0, 0, 0), Quaternion.identity, new Vector3(W, W * 0.7f, L), "Hull");
            Part(ship, cube, mats["wood"], new Vector3(0, W * 0.25f, -L * 0.05f), Quaternion.identity, new Vector3(W * 0.9f, W * 0.2f, L * 0.78f), "Deck");
            Part(ship, cube, mats["brass"], new Vector3(0, W * 0.36f, -L * 0.05f), Quaternion.identity, new Vector3(W * 0.92f, 0.3f, L * 0.8f), "Rail");
            Part(ship, cube, mats["wood"], new Vector3(0, W * 0.55f, -L * 0.36f), Quaternion.identity, new Vector3(W * 0.8f, W * 0.5f, L * 0.16f), "Stern Cabin");
            for (int s = -1; s <= 1; s += 2)
            {
                Part(ship, cube, mats["window"], new Vector3(s * W * 0.41f, W * 0.55f, -L * 0.36f), Quaternion.identity, new Vector3(0.1f, W * 0.15f, L * 0.12f), "Cabin Windows");
                for (int k = 0; k < 5; k++)
                    if (Chance(0.75f)) Part(ship, cube, mats["window"], new Vector3(s * W * 0.47f, 0, -L * 0.25f + k * L * 0.12f), Quaternion.identity, new Vector3(0.1f, W * 0.08f, W * 0.1f), "Porthole");
                Part(ship, cyl, mats["brass"], new Vector3(s * W * 0.55f, 0, L * 0.05f), Quaternion.Euler(0, 0, 90), new Vector3(W * 0.5f, 0.6f, W * 0.5f), "Paddle Wheel");
            }
            for (int k = 0; k < 2; k++)
            {
                float z = L * (0.15f - k * 0.3f), h = W * 1.6f;
                Part(ship, cyl, mats["wood"], new Vector3(0, W * 0.3f + h / 2, z), Quaternion.identity, new Vector3(0.8f, h / 2, 0.8f), "Mast");
                Part(ship, cube, mats["sail"], new Vector3(0, W * 0.3f + h * 0.6f, z), Quaternion.identity, new Vector3(W * 1.2f, h * 0.55f, 0.3f), "Sail");
            }
            // lift envelope above the masts
            Part(ship, sphere, mats["canvas"], new Vector3(0, W * 2.4f, 0), Quaternion.identity, new Vector3(W * 0.9f, W * 0.8f, L * 0.8f), "Lift Envelope");
            NavLights(ship, W * 0.5f, W * 0.3f, L * 0.4f);
            var stern = Part(ship, sphere, mats["nav"], new Vector3(0, W * 0.9f, -L * 0.45f), Quaternion.identity, Vector3.one * 1.1f, "Stern Lantern");
            var sl = stern.AddComponent<SkyBlink>(); sl.colour = new Color(1, 0.7f, 0.35f); sl.intensity = 5; sl.flicker = true;
            return ship;
        }

        static GameObject BuildTram(float L)
        {
            var ship = new GameObject("Sky Tram");
            float W = L * 0.18f;
            Part(ship, cube, mats["cream"], new Vector3(0, 0, 0), Quaternion.identity, new Vector3(W, W * 0.9f, L), "Carriage");
            Part(ship, cube, mats["red"], new Vector3(0, W * 0.52f, 0), Quaternion.identity, new Vector3(W * 1.06f, W * 0.18f, L * 1.02f), "Roof");
            for (int s = -1; s <= 1; s += 2)
                Part(ship, cube, mats["window"], new Vector3(s * W * 0.51f, W * 0.1f, 0), Quaternion.identity, new Vector3(0.1f, W * 0.3f, L * 0.86f), "Windows");
            for (int k = -1; k <= 1; k++)
                Part(ship, cyl, mats["iron"], new Vector3(0, -W * 0.75f, k * L * 0.3f), Quaternion.Euler(90, 0, 0), new Vector3(W * 0.6f, L * 0.13f, W * 0.6f), "Gas Tank");
            NavLights(ship, W * 0.55f, -W * 0.2f, L * 0.5f);
            return ship;
        }

        // ---------------------------------------------------------------- meshes

        // island underside: rings narrowing to a ragged point, displaced with noise
        static Mesh RockMesh(float R0, float depth, int seed)
        {
            const int rings = 12, segs = 56;
            var v = new List<Vector3>();
            var tri = new List<int>();
            float off = seed * 13.7f;
            for (int i = 0; i <= rings; i++)
            {
                float t = i / (float)rings;
                for (int j = 0; j < segs; j++)
                {
                    float a = j / (float)segs * Mathf.PI * 2;
                    float n = Mathf.PerlinNoise(Mathf.Cos(a) * 2 + off, Mathf.Sin(a) * 2 + t * 3 + off);
                    float r = R0 * Mathf.Pow(1 - t, 0.6f) * (0.78f + 0.4f * n) * (i == 0 ? 1.02f : 1);
                    float y = -depth * Mathf.Pow(t, 1.15f) * (0.85f + 0.3f * Mathf.PerlinNoise(a * 3 + off, t * 5));
                    v.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
                }
            }
            int tip = v.Count; v.Add(new Vector3(R0 * 0.05f, -depth * 1.08f, 0));
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < segs; j++)
                {
                    int a = i * segs + j, b = i * segs + (j + 1) % segs, c = a + segs, d = b + segs;
                    tri.AddRange(new[] { a, c, b, b, c, d });
                }
            for (int j = 0; j < segs; j++) tri.AddRange(new[] { rings * segs + j, tip, rings * segs + (j + 1) % segs });
            return MakeMesh(v, tri, $"rock_{seed}");
        }

        // island top: a gently domed disc matching the rock's top ring
        static Mesh TopMesh(float R0, int seed)
        {
            const int segs = 56;
            var v = new List<Vector3> { new Vector3(0, R0 * 0.03f, 0) };
            var tri = new List<int>();
            float off = seed * 13.7f;
            for (int j = 0; j < segs; j++)
            {
                float a = j / (float)segs * Mathf.PI * 2;
                float n = Mathf.PerlinNoise(Mathf.Cos(a) * 2 + off, Mathf.Sin(a) * 2 + off);
                float r = R0 * (0.78f + 0.4f * n) * 1.02f;
                v.Add(new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r));
            }
            for (int j = 0; j < segs; j++) tri.AddRange(new[] { 0, 1 + (j + 1) % segs, 1 + j });
            return MakeMesh(v, tri, $"top_{seed}");
        }

        static Mesh ConeMesh()
        {
            const int segs = 16;
            var v = new List<Vector3> { new Vector3(0, 1, 0), Vector3.zero };
            var tri = new List<int>();
            for (int j = 0; j < segs; j++) { float a = j / (float)segs * Mathf.PI * 2; v.Add(new Vector3(Mathf.Cos(a) * 0.5f, 0, Mathf.Sin(a) * 0.5f)); }
            for (int j = 0; j < segs; j++) { int a = 2 + j, b = 2 + (j + 1) % segs; tri.AddRange(new[] { 0, b, a, 1, a, b }); }
            return MakeMesh(v, tri, "cone");
        }

        static Mesh MakeMesh(List<Vector3> v, List<int> tri, string name)
        {
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v);
            m.SetTriangles(tri, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        class MeshBag
        {
            readonly Dictionary<Material, List<CombineInstance>> parts = new Dictionary<Material, List<CombineInstance>>();
            public void Add(Mesh m, Matrix4x4 trs, Material mat)
            {
                if (!parts.TryGetValue(mat, out var list)) parts[mat] = list = new List<CombineInstance>();
                list.Add(new CombineInstance { mesh = m, transform = trs });
            }
            public void Build(Transform parent, string name)
            {
                foreach (var kv in parts)
                {
                    var mesh = new Mesh { indexFormat = IndexFormat.UInt32, name = $"{name} {kv.Key.name}" };
                    mesh.CombineMeshes(kv.Value.ToArray(), true, true);
                    mesh.RecalculateBounds();
                    string path = AssetDatabase.GenerateUniqueAssetPath($"{GenFolder}/{name} {kv.Key.name}.asset");
                    AssetDatabase.CreateAsset(mesh, path);
                    var go = new GameObject(kv.Key.name);
                    go.transform.SetParent(parent, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterial = kv.Key;
                }
            }
        }

        // ---------------------------------------------------------------- setup

        static void LoadPrimitives()
        {
            cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            cyl = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            cone = ConeMesh();
        }

        static void BuildMaterials()
        {
            Directory.CreateDirectory(WorldFolder);
            mats = new Dictionary<string, Material>();
            Lit("rock", new Color(0.17f, 0.15f, 0.14f), 0.08f);
            Lit("grass", new Color(0.1f, 0.14f, 0.09f), 0.05f);
            Lit("tree", new Color(0.05f, 0.08f, 0.05f), 0.05f);
            Lit("brick", new Color(0.34f, 0.18f, 0.13f), 0.1f);
            Lit("stone", new Color(0.4f, 0.38f, 0.35f), 0.12f);
            Lit("slate", new Color(0.13f, 0.14f, 0.17f), 0.25f);
            Lit("copper", new Color(0.26f, 0.44f, 0.4f), 0.35f, 0.3f);
            Lit("brass", new Color(0.56f, 0.41f, 0.18f), 0.5f, 0.8f);
            Lit("iron", new Color(0.12f, 0.12f, 0.13f), 0.35f, 0.6f);
            Lit("wood", new Color(0.28f, 0.17f, 0.1f), 0.2f);
            Lit("canvas", new Color(0.62f, 0.6f, 0.55f), 0.2f);
            Lit("canvasDark", new Color(0.34f, 0.27f, 0.24f), 0.2f);
            Lit("sail", new Color(0.74f, 0.69f, 0.58f), 0.1f);
            Lit("red", new Color(0.5f, 0.13f, 0.1f), 0.2f);
            Lit("cream", new Color(0.72f, 0.64f, 0.5f), 0.2f);
            Lit("teal", new Color(0.16f, 0.34f, 0.36f), 0.2f);
            // lit parts: Unlit with an over-bright colour, so they always glow and catch the bloom
            Glow("window", new Color(1f, 0.52f, 0.2f) * 2.2f);
            Glow("windowDim", new Color(1f, 0.45f, 0.16f) * 0.9f);
            Glow("clock", new Color(1f, 0.74f, 0.42f) * 1.3f);
            // balloon envelopes lit from inside by the burner, like paper lanterns
            Glow("balloonRed", new Color(0.62f, 0.2f, 0.08f) * 0.75f);
            Glow("balloonCream", new Color(0.8f, 0.55f, 0.28f) * 0.6f);
            Glow("balloonAmber", new Color(0.85f, 0.42f, 0.12f) * 0.6f);
            Glow("balloonDark", new Color(0.3f, 0.12f, 0.06f) * 0.8f);
            Glow("nav", Color.black);                       // SkyBlink sets the colour in Play mode
            mats["steam"] = SteamMaterial();
        }

        static void Lit(string name, Color baseColour, float smooth, float metal = 0, Color? emission = null)
        {
            string path = $"{WorldFolder}/Sky_{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", baseColour);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", metal);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            EditorUtility.SetDirty(m);
            mats[name] = m;
        }

        static void Glow(string name, Color colour)
        {
            string path = $"{WorldFolder}/Sky_{name}.mat";
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(unlit); AssetDatabase.CreateAsset(m, path); }
            m.shader = unlit;
            m.SetColor("_BaseColor", colour);
            EditorUtility.SetDirty(m);
            mats[name] = m;
        }

        static Material SteamMaterial()
        {
            string texPath = $"{WorldFolder}/SoftPuff.png";
            if (!File.Exists(texPath))
            {
                const int S = 128;
                var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        float dx = (x + 0.5f) / S * 2 - 1, dy = (y + 0.5f) / S * 2 - 1, r = Mathf.Sqrt(dx * dx + dy * dy);
                        float n = Mathf.PerlinNoise(x * 0.06f, y * 0.06f) * 0.35f + 0.65f;
                        float a = Mathf.Clamp01(1 - r) ; a = a * a * (3 - 2 * a) * n;
                        tex.SetPixel(x, y, new Color(1, 1, 1, a));
                    }
                File.WriteAllBytes(texPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(texPath);
                if (AssetImporter.GetAtPath(texPath) is TextureImporter ti) { ti.alphaIsTransparency = true; ti.wrapMode = TextureWrapMode.Clamp; ti.SaveAndReimport(); }
            }
            string path = $"{WorldFolder}/Sky_steam.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")); AssetDatabase.CreateAsset(m, path); }
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
            m.SetColor("_BaseColor", new Color(0.55f, 0.6f, 0.7f, 1));
            m.SetFloat("_Surface", 1);
            m.SetFloat("_Blend", 0);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        static void ClearGenerated()
        {
            if (AssetDatabase.IsValidFolder(GenFolder))
                foreach (string guid in AssetDatabase.FindAssets("", new[] { GenFolder }))
                    AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
            else
            {
                if (!AssetDatabase.IsValidFolder(WorldFolder)) AssetDatabase.CreateFolder("Assets/Out of Scale/Sky", "World");
                AssetDatabase.CreateFolder(WorldFolder, "Generated");
            }
        }

        static Bounds LevelBounds(Scene scene)
        {
            var rs = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(false)).Where(r => r is MeshRenderer && !SceneOrganizer.IsUnder(r.transform, RootName) && !SceneOrganizer.IsUnder(r.transform, MoonWindowLight.GroupName)).ToList();
            Bounds b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        // A named layer for the sky world, so the moonlight touches only it. Uses the first free user layer.
        static int EnsureLayer(StringBuilder sb)
        {
            int existing = LayerMask.NameToLayer(LayerName);
            if (existing >= 0) return existing;
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            for (int i = 31; i >= 8; i--)
            {
                var p = layers.GetArrayElementAtIndex(i);
                if (!string.IsNullOrEmpty(p.stringValue)) continue;
                p.stringValue = LayerName;
                tagManager.ApplyModifiedProperties();
                sb.AppendLine($"added layer {LayerName} at {i}");
                return i;
            }
            sb.AppendLine("no free layer: the moonlight lights everything");
            return 0;
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
            Debug.Log("[SkyWorld]\n" + text);
        }
    }
}
