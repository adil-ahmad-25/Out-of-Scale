using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Opens MainMenuV2 and renders it (edit mode, post-processing on) to Temp/Captures/menu_*.png:
    // the Menu Camera's view plus an overview from above the hall. Writes the hall's bounds, the camera and
    // the moonlight objects to Temp/ClaudeCommands/MenuSceneCapture.report, for framing the title shot.
    public static class MenuSceneCapture
    {
        const string ScenePath = "Assets/Out of Scale/MainMenuV2.unity";
        const string Folder = "Temp/Captures";
        const string ReportPath = "Temp/ClaudeCommands/MenuSceneCapture.report";
        const int Width = 1600, Height = 900;

        [MenuItem("Tools/Out of Scale/Capture/Main Menu V2 Views")]
        static void Run()
        {
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            var report = new StringBuilder();

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                    if (SceneManager.GetSceneAt(i).isDirty)
                    {
                        File.WriteAllText(ReportPath, "failed: unsaved changes in " + SceneManager.GetSceneAt(i).path);
                        return;
                    }
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            var roots = scene.GetRootGameObjects();
            var hero = roots.FirstOrDefault(r => r.name == "FinalHeroShot");
            var camGo = roots.FirstOrDefault(r => r.name == "Menu Camera");
            var moon = roots.FirstOrDefault(r => r.name == "Moonlight");

            if (hero != null)
            {
                var rs = hero.GetComponentsInChildren<Renderer>(true);
                Bounds b = rs[0].bounds;
                foreach (var r in rs) b.Encapsulate(r.bounds);
                report.AppendLine($"hall bounds: center {b.center} size {b.size} min {b.min} max {b.max}");
                foreach (var r in rs.OrderByDescending(r => r.bounds.size.sqrMagnitude).Take(25))
                    report.AppendLine($"  mesh {r.name}: center {r.bounds.center} size {r.bounds.size}");
            }
            if (moon != null)
                foreach (Transform t in moon.GetComponentsInChildren<Transform>(true).Skip(1))
                {
                    var l = t.GetComponent<Light>();
                    var r = t.GetComponent<Renderer>();
                    report.AppendLine($"  moon {t.name}: pos {t.position} rot {t.eulerAngles} scale {t.lossyScale}"
                        + (l ? $" light {l.type} {l.intensity:0.##} range {l.range:0.#}" : "")
                        + (r ? $" renderer {r.sharedMaterial?.name} bounds {r.bounds.size}" : ""));
                }

            Camera src = camGo != null ? camGo.GetComponent<Camera>() : null;
            if (src == null) { File.WriteAllText(ReportPath, "failed: no Menu Camera\n" + report); return; }
            report.AppendLine($"camera: pos {src.transform.position} rot {src.transform.eulerAngles} fov {src.fieldOfView}");

            var go = new GameObject("Menu Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(src);
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            try
            {
                Render(cam, src.transform.position, src.transform.rotation, "menu_00_camera");
                if (hero != null)
                {
                    var rs = hero.GetComponentsInChildren<Renderer>(true);
                    Bounds b = rs[0].bounds;
                    foreach (var r in rs) b.Encapsulate(r.bounds);
                    cam.farClipPlane = 1000f;
                    cam.fieldOfView = 60f;
                    Vector3 top = b.center + Vector3.up * (b.extents.y + Mathf.Max(b.extents.x, b.extents.z) * 1.6f);
                    Render(cam, top, Quaternion.Euler(90f, 0f, 0f), "menu_01_top");
                    // Inside the hall at head height, looking along its longest axis both ways
                    bool alongZ = b.size.z >= b.size.x;
                    Vector3 eye = new Vector3(b.center.x, b.min.y + 1.7f, b.center.z);
                    float yaw = alongZ ? 0f : 90f;
                    cam.fieldOfView = 55f;
                    Render(cam, eye, Quaternion.Euler(-5f, yaw, 0f), "menu_02_inside_a");
                    Render(cam, eye, Quaternion.Euler(-5f, yaw + 180f, 0f), "menu_03_inside_b");
                }
            }
            finally { Object.DestroyImmediate(go); }

            File.WriteAllText(ReportPath, "done\n" + report);
        }

        [System.Serializable]
        class Shot
        {
            public Vector3 position;
            public Vector3 euler;
            public float fov = 55f;
            public bool save = true;
            // Grade (applied to the scene's volume profile when grade is true)
            public bool grade;
            public float postExposure = 0.4f, contrast = 14f, saturation = -6f, chromatic = 0f;
            public float bloomIntensity = 0.55f, vignette = 0.34f;
            // Camera motion (MenuCameraDrift)
            public bool drift;
            public Vector3 moveAmount = new Vector3(0.25f, 0.12f, 0.2f), turnAmount = new Vector3(0.6f, 1.2f, 0.3f);
            public float speed = 0.08f, pushDistance, pushDuration = 40f;
        }

        static void ApplyGrade(Scene scene, Shot shot)
        {
            var volume = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UnityEngine.Rendering.Volume>(true)).FirstOrDefault();
            var profile = volume != null ? volume.sharedProfile : null;
            if (profile == null) return;
            if (profile.TryGet(out ColorAdjustments ca))
            {
                ca.postExposure.Override(shot.postExposure);
                ca.contrast.Override(shot.contrast);
                ca.saturation.Override(shot.saturation);
            }
            if (profile.TryGet(out Bloom bloom)) bloom.intensity.Override(shot.bloomIntensity);
            if (profile.TryGet(out Vignette vig)) vig.intensity.Override(shot.vignette);
            if (!profile.TryGet(out ChromaticAberration chroma)) chroma = profile.Add<ChromaticAberration>(false);
            if (chroma != null)
            {
                chroma.active = shot.chromatic > 0f;
                chroma.intensity.Override(shot.chromatic);
                if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(chroma)) && AssetDatabase.Contains(profile))
                {
                    chroma.name = nameof(ChromaticAberration);
                    chroma.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                    AssetDatabase.AddObjectToAsset(chroma, profile);
                }
            }
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
        }

        // Applies the pose in Temp/ClaudeCommands/menu_shot.json to the Menu Camera (and makes it draw every layer
        // except UI), saves MainMenuV2 when "save" is true, then renders Temp/Captures/menu_shot.png.
        [MenuItem("Tools/Out of Scale/Capture/Main Menu V2 Shot")]
        static void ApplyShot()
        {
            const string shotPath = "Temp/ClaudeCommands/menu_shot.json";
            Directory.CreateDirectory(Folder);
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                File.WriteAllText(ReportPath, "failed: open MainMenuV2 first (run Main Menu V2 Views)");
                return;
            }
            var camGo = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "Menu Camera");
            var src = camGo != null ? camGo.GetComponent<Camera>() : null;
            if (src == null) { File.WriteAllText(ReportPath, "failed: no Menu Camera"); return; }

            Undo.RecordObjects(new Object[] { src, src.transform }, "Apply Menu Shot");
            src.cullingMask = ~(1 << LayerMask.NameToLayer("UI"));
            if (File.Exists(shotPath))
            {
                var shot = JsonUtility.FromJson<Shot>(File.ReadAllText(shotPath));
                src.transform.SetPositionAndRotation(shot.position, Quaternion.Euler(shot.euler));
                src.fieldOfView = shot.fov;
                if (shot.grade) ApplyGrade(scene, shot);
                var drift = camGo.GetComponent<MenuCameraDrift>();
                if (shot.drift && drift != null)
                {
                    Undo.RecordObject(drift, "Apply Menu Shot");
                    drift.moveAmount = shot.moveAmount;
                    drift.turnAmount = shot.turnAmount;
                    drift.speed = shot.speed;
                    drift.pushDistance = shot.pushDistance;
                    drift.pushDuration = shot.pushDuration;
                }
                if (shot.save)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                }
            }

            var go = new GameObject("Menu Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(src);
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            try { Render(cam, src.transform.position, src.transform.rotation, "menu_shot"); }
            finally { Object.DestroyImmediate(go); }
            File.WriteAllText(ReportPath, $"done\ncamera: pos {src.transform.position} rot {src.transform.eulerAngles} fov {src.fieldOfView} mask {src.cullingMask}");
        }

        // Renders the Menu Camera view with the home page of the menu drawn on top (title and buttons fully shown,
        // fade cleared) to Temp/Captures/menu_with_ui.png. Every UI change is put back afterwards.
        [MenuItem("Tools/Out of Scale/Capture/Main Menu V2 With UI")]
        static void CaptureWithUI()
        {
            Directory.CreateDirectory(Folder);
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) { File.WriteAllText(ReportPath, "failed: open MainMenuV2 first"); return; }
            var roots = scene.GetRootGameObjects();
            var src = roots.FirstOrDefault(r => r.name == "Menu Camera")?.GetComponent<Camera>();
            var menu = roots.Select(r => r.GetComponentInChildren<MainMenu>(true)).FirstOrDefault(m => m != null);
            if (src == null || menu == null) { File.WriteAllText(ReportPath, "failed: no Menu Camera or MainMenu"); return; }
            var canvas = menu.GetComponent<Canvas>();

            // Remember everything we touch
            var panels = canvas.GetComponentsInChildren<UIPanel>(true);
            var active = panels.Select(p => p.gameObject.activeSelf).ToArray();
            var groups = canvas.GetComponentsInChildren<CanvasGroup>(true);
            var alphas = groups.Select(g => g.alpha).ToArray();
            var fadeColor = menu.fade != null ? menu.fade.color : Color.clear;
            var mode = canvas.renderMode;
            var worldCam = canvas.worldCamera;
            float plane = canvas.planeDistance;

            var go = new GameObject("Menu UI Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(src);
            cam.cullingMask = ~0;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            try
            {
                foreach (var p in panels) p.gameObject.SetActive(p == menu.home);
                foreach (var g in groups) g.alpha = 1f;
                if (menu.fade != null) menu.fade.color = Color.clear;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1f;
                cam.targetTexture = rt;
                for (int i = 0; i < 3; i++)
                {
                    Canvas.ForceUpdateCanvases();
                    foreach (var t in canvas.GetComponentsInChildren<TMPro.TMP_Text>(true)) t.ForceMeshUpdate();
                    cam.Render();
                }
                var previous = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply();
                File.WriteAllBytes($"{Folder}/menu_with_ui.png", tex.EncodeToPNG());
                RenderTexture.active = previous;
                Object.DestroyImmediate(tex);
            }
            finally
            {
                canvas.renderMode = mode;
                canvas.worldCamera = worldCam;
                canvas.planeDistance = plane;
                for (int i = 0; i < panels.Length; i++) panels[i].gameObject.SetActive(active[i]);
                for (int i = 0; i < groups.Length; i++) groups[i].alpha = alphas[i];
                if (menu.fade != null) menu.fade.color = fadeColor;
                cam.targetTexture = null;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(go);
            }
            File.WriteAllText(ReportPath, "done\nmenu_with_ui.png");
        }

        static void Render(Camera cam, Vector3 position, Quaternion rotation, string name)
        {
            cam.transform.SetPositionAndRotation(position, rotation);
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            for (int i = 0; i < 3; i++) cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            File.WriteAllBytes($"{Folder}/{name}.png", tex.EncodeToPNG());
            RenderTexture.active = previous;
            cam.targetTexture = null;
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
        }
    }
}
