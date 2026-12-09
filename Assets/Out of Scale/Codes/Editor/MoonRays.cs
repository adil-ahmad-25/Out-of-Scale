using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale.EditorTools
{
    // Moonlight rays for the main menu hero shot.
    public static class MoonRays
    {
        const string ReportPath = "Temp/ClaudeCommands/menu_scene_report.txt";

        [MenuItem("Tools/Out of Scale/Scene/Report Menu Scene")]
        public static void Report()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                sb.AppendLine($"scene {s.path} dirty={s.isDirty} active={s == SceneManager.GetActiveScene()}");
            }
            foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include))
                sb.AppendLine($"camera {cam.name} pos={cam.transform.position} euler={cam.transform.eulerAngles} fov={cam.fieldOfView} active={cam.isActiveAndEnabled}");
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
                sb.AppendLine($"light {l.name} {l.type} pos={l.transform.position} euler={l.transform.eulerAngles} color={l.color} int={l.intensity} active={l.isActiveAndEnabled}");
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                var rs = root.GetComponentsInChildren<Renderer>();
                if (rs.Length == 0) { sb.AppendLine($"root {root.name} (no renderers) active={root.activeSelf}"); continue; }
                var b = rs[0].bounds;
                foreach (var r in rs) b.Encapsulate(r.bounds);
                sb.AppendLine($"root {root.name} active={root.activeSelf} renderers={rs.Length} center={b.center} size={b.size}");
                if (root.name.Contains("HeroShot"))
                    foreach (var r in rs.OrderByDescending(r => r.bounds.size.magnitude).Take(40))
                        sb.AppendLine($"   part {r.name} center={r.bounds.center} size={r.bounds.size} mats={string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null"))}");
            }
            sb.AppendLine($"skybox={RenderSettings.skybox?.name} ambientMode={RenderSettings.ambientMode} fog={RenderSettings.fog}");
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, sb.ToString());
        }

        const string GroupName = "Moonlight";
        const string RayMaterialPath = "Assets/Out of Scale/Lighting/MoonRay.mat";
        const string DustMaterialPath = "Assets/Out of Scale/Lighting/MoonDust.mat";
        const string VolumePath = "Assets/Out of Scale/MainMenuV2/MainMenuV2 Volume.asset";
        static readonly Vector3 MoonEuler = new Vector3(62f, 35f, 0f);
        const float FloorY = 0.8f, SkyY = 26f;

        // Menu camera: just inside the entrance, looking up the hall toward the clock and the moon
        static readonly Vector3 CameraPos = new Vector3(-12.6f, 2.1f, -44.6f);
        static readonly Vector3 CameraLookAt = new Vector3(-16.2f, 7.8f, -66f);
        const float CameraFov = 55f;

        // Floor spots where shafts land: x, z, width across the hall, width along it, brightness.
        // Tops pass through the glass roof. The two wide dim ones are the general haze the narrow ones sit in.
        static readonly float[][] Shafts =
        {
            new[] { -14.5f, -52f,   2.0f, 1.7f, 0.85f },
            new[] { -10.8f, -55.5f, 1.2f, 1.9f, 0.6f },
            new[] { -16.8f, -58.5f, 1.6f, 1.1f, 0.7f },
            new[] { -12.2f, -47.8f, 0.8f, 1.4f, 0.45f },
            new[] { -8.2f,  -50.5f, 1.4f, 1.0f, 0.55f },
            new[] { -13.2f, -61.5f, 1.1f, 2.0f, 0.5f },
            new[] { -6.8f,  -57f,   0.6f, 1.2f, 0.4f },
            new[] { -18.5f, -53.5f, 0.7f, 1.3f, 0.35f },
            new[] { -9.8f,  -60f,   0.5f, 0.9f, 0.3f },
            new[] { -13f,   -54f,   7.5f, 9f,   0.16f },
            new[] { -11f,   -59f,   6f,   7f,   0.12f },
        };

        // Rebuilds the "Moonlight" group in the open scene and sets up the menu around it: moon light, light shafts
        // through the hero shot's glass roof, dust motes, haze, post-processing, the menu camera and the menu canvas.
        // Doesn't save the scene.
        [MenuItem("Tools/Out of Scale/Lighting/Add Moonlight Rays")]
        public static void Build()
        {
            var old = GameObject.Find(GroupName);
            if (old != null)
                Undo.DestroyObjectImmediate(old);

            var group = new GameObject(GroupName);
            Undo.RegisterCreatedObjectUndo(group, "Add Moonlight Rays");
            var moonRot = Quaternion.Euler(MoonEuler);
            var dir = moonRot * Vector3.forward;

            var moon = Child(group, "Moon Light").AddComponent<Light>();
            moon.transform.rotation = moonRot;
            moon.type = LightType.Directional;
            moon.color = new Color(0.6f, 0.71f, 1f);
            moon.intensity = 1.05f;
            moon.shadows = LightShadows.Soft;
            moon.shadowStrength = 0.9f;

            // The roof glass would otherwise block the moon completely
            foreach (var r in Object.FindObjectsByType<Renderer>())
                if (r.sharedMaterials.Any(m => m != null && m.name.ToLower().Contains("glass")))
                {
                    Undo.RecordObject(r, "Add Moonlight Rays");
                    r.shadowCastingMode = ShadowCastingMode.Off;
                }

            var rayMat = LoadOrCreate(RayMaterialPath, "Out of Scale/Moon Ray");
            rayMat.SetColor("_Color", new Color(0.42f, 0.53f, 0.82f));
            rayMat.SetFloat("_BottomFade", 0.5f);
            rayMat.SetFloat("_Scattering", 0.9f);
            var dustMat = LoadOrCreate(DustMaterialPath, "Out of Scale/Moon Dust");
            dustMat.SetVector("_MoonDir", -dir);
            EditorUtility.SetDirty(rayMat);
            EditorUtility.SetDirty(dustMat);

            float length = (SkyY - FloorY) / -dir.y;
            var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var shaftRot = Quaternion.LookRotation(Vector3.ProjectOnPlane(Vector3.forward, dir), -dir); // local Y up the beam
            for (int i = 0; i < Shafts.Length; i++)
            {
                var s = Shafts[i];
                var centre = new Vector3(s[0], FloorY, s[1]) - dir * (length * 0.5f);
                var shaft = Child(group, $"Moon Ray {i + 1}");
                shaft.transform.SetPositionAndRotation(centre, shaftRot);
                // Wider than the visible beam: the shader fades to nothing at the box sides
                shaft.transform.localScale = new Vector3(s[2] * 1.6f, length, s[3] * 1.6f);
                shaft.AddComponent<MeshFilter>().sharedMesh = cube;
                var mr = shaft.AddComponent<MeshRenderer>();
                mr.sharedMaterial = rayMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                var glow = shaft.AddComponent<MoonRayBrightness>();
                glow.brightness = s[4];
                glow.enabled = false; // re-enable so it applies the value set after AddComponent
                glow.enabled = true;

                // Motes only show where the light catches them, so most dust lives inside the bright shafts
                if (s[4] >= 0.3f)
                    Dust(group, $"Moon Dust {i + 1}", centre + dir * (length * 0.1f), shaftRot,
                        new Vector3(s[2] * 0.9f, length * 0.7f, s[3] * 0.9f), Mathf.RoundToInt(260 * s[4] * s[2] * s[3]), 0.9f * s[4] + 0.3f, dustMat);
            }
            // Faint dust everywhere in the hall
            Dust(group, "Hall Dust", new Vector3(-15.2f, 7f, -57.5f), Quaternion.identity, new Vector3(19f, 12f, 28f), 260, 0.045f, dustMat);

            // One warm lamp beyond the far arch: a point of colour against the moonlight that draws the eye down the hall
            var lamp = Child(group, "Arch Lamp").AddComponent<Light>();
            lamp.transform.position = new Vector3(-15.2f, 3f, -70.3f);
            lamp.type = LightType.Point;
            lamp.color = new Color(1f, 0.6f, 0.3f);
            lamp.intensity = 16f;
            lamp.range = 13f;
            lamp.shadows = LightShadows.Soft;

            SetUpAtmosphere(group);
            SetUpMenu();
            EditorSceneManager.MarkSceneDirty(group.scene);
            Debug.Log($"Add Moonlight Rays: moon, {Shafts.Length} shafts, dust, haze, volume, camera and menu set up (scene not saved).");
        }

        static GameObject Child(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        static Material LoadOrCreate(string path, string shader)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find(shader));
                AssetDatabase.CreateAsset(mat, path);
            }
            return mat;
        }

        internal static void Dust(GameObject parent, string name, Vector3 pos, Quaternion rot, Vector3 box, int count, float brightness, Material mat)
        {
            var go = Child(parent, name);
            go.transform.SetPositionAndRotation(pos, rot);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.duration = 10f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(9f, 16f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.02f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.065f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, brightness * 0.35f), new Color(0.85f, 0.92f, 1f, brightness));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(count, 10);
            main.gravityModifier = -0.0015f; // the finest dust barely sinks

            var emission = ps.emission;
            emission.rateOverTime = main.maxParticles / 12.5f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = box;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.08f;
            noise.frequency = 0.22f;
            noise.scrollSpeed = 0.04f;
            noise.damping = true;

            // Fade in and out so motes never pop
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            col.color = fade;

            // A slow twinkle as flakes turn in the light
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(0.55f, 0.7f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0.6f)));

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.renderMode = ParticleSystemRenderMode.Billboard;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            ps.Play();
        }

        static void SetUpAtmosphere(GameObject group)
        {
            // Thin cold haze gives the hall depth; the shafts read as light catching in it
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 0.008f;
            RenderSettings.fogColor = new Color(0.07f, 0.09f, 0.16f);

            AssetDatabase.DeleteAsset(VolumePath);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, VolumePath);

            var bloom = Add<Bloom>(profile);
            bloom.threshold.Override(0.9f);
            bloom.intensity.Override(0.55f);
            bloom.scatter.Override(0.78f);
            bloom.tint.Override(new Color(0.82f, 0.9f, 1f));

            Add<Tonemapping>(profile).mode.Override(TonemappingMode.Neutral);

            var grade = Add<ColorAdjustments>(profile);
            grade.postExposure.Override(0.4f);
            grade.contrast.Override(14f);
            grade.saturation.Override(-6f);

            // Cool shadows, faintly warm highlights: moonlight against old stone and brass
            var split = Add<SplitToning>(profile);
            split.shadows.Override(new Color(0.44f, 0.47f, 0.56f));
            split.highlights.Override(new Color(0.6f, 0.56f, 0.5f));
            split.balance.Override(0f);

            var vignette = Add<Vignette>(profile);
            vignette.intensity.Override(0.34f);
            vignette.smoothness.Override(0.5f);
            vignette.color.Override(new Color(0.01f, 0.015f, 0.04f));

            var grain = Add<FilmGrain>(profile);
            grain.type.Override(FilmGrainLookup.Thin1);
            grain.intensity.Override(0.16f);
            grain.response.Override(0.8f);

            AssetDatabase.SaveAssets();

            var volume = Child(group, "Menu Volume").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.sharedProfile = profile;
        }

        static T Add<T>(VolumeProfile profile) where T : VolumeComponent
        {
            var c = profile.Add<T>(true);
            c.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(c, profile);
            return c;
        }

        static void SetUpMenu()
        {
            var cam = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include).FirstOrDefault(c => c.name == "Menu Camera");
            if (cam != null)
            {
                Undo.RecordObject(cam.transform, "Add Moonlight Rays");
                Undo.RecordObject(cam, "Add Moonlight Rays");
                cam.transform.SetPositionAndRotation(CameraPos, Quaternion.LookRotation(CameraLookAt - CameraPos));
                cam.fieldOfView = CameraFov;
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.farClipPlane = 300f;
                var data = cam.GetComponent<UniversalAdditionalCameraData>();
                if (data == null)
                    data = Undo.AddComponent<UniversalAdditionalCameraData>(cam.gameObject);
                Undo.RecordObject(data, "Add Moonlight Rays");
                data.renderPostProcessing = true;
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                if (cam.GetComponent<MenuCameraDrift>() == null)
                    Undo.AddComponent<MenuCameraDrift>(cam.gameObject);
            }
            else
                Debug.LogWarning("Add Moonlight Rays: no 'Menu Camera' found.");

            // Both were switched off while dressing the hall; the menu needs them
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
                if ((t.name == "Main Menu" && t.parent == null) || (t.name == "Fade" && t.GetComponentInParent<Canvas>(true) != null))
                {
                    Undo.RecordObject(t.gameObject, "Add Moonlight Rays");
                    t.gameObject.SetActive(true);
                }
        }

        [MenuItem("Tools/Out of Scale/Lighting/Capture Moonlight Views")]
        public static void CaptureViews()
        {
            Directory.CreateDirectory("Temp/Captures");
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>())
                ps.Simulate(14f, true, true);

            var go = new GameObject("Moon Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var canvas = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include).FirstOrDefault(c => c.isRootCanvas && c.name == "Main Menu");
            var fade = canvas != null ? canvas.GetComponentsInChildren<UnityEngine.UI.Image>(true).FirstOrDefault(i => i.name == "Fade") : null;
            try
            {
                var cam = go.AddComponent<Camera>();
                go.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
                cam.fieldOfView = CameraFov;
                cam.farClipPlane = 300f;
                cam.clearFlags = CameraClearFlags.Skybox;
                Shot(cam, CameraPos, CameraLookAt, "Temp/Captures/moon_menu_view.png");
                Shot(cam, new Vector3(-6f, 3f, -70f), new Vector3(-16f, 6f, -50f), "Temp/Captures/moon_hall_back.png");
                Shot(cam, new Vector3(-12f, 1.6f, -49f), new Vector3(-14.5f, 3.5f, -55f), "Temp/Captures/moon_dust_close.png");

                // The menu over the hall: an overlay canvas doesn't render into a camera, so borrow this one briefly
                if (canvas != null)
                {
                    var mode = canvas.renderMode;
                    bool fadeOn = fade != null && fade.enabled;
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = cam;
                    canvas.planeDistance = 1f;
                    if (fade != null) fade.enabled = false;
                    Shot(cam, CameraPos, CameraLookAt, "Temp/Captures/moon_menu_ui.png");
                    canvas.renderMode = mode;
                    canvas.worldCamera = null;
                    if (fade != null) fade.enabled = fadeOn;
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        static void Shot(Camera cam, Vector3 from, Vector3 at, string path)
        {
            cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from));
            OutOfScaleBuilder.Capture(cam, path);
        }
    }
}
