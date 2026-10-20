using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Makes the bulb on the gun read as a real light bulb: clear glass shell, glowing filament coil inside,
    // and a small warm point light so it actually lights its surroundings.
    public static class GunBulbSetup
    {
        const string GlassPath = "Assets/Out of Scale/Level/Materials/LightGlass.mat";
        const string FilamentPath = "Assets/Out of Scale/Level/Materials/Filament Glow.mat";
        const string GlassName = "LightBulb";
        const string FilamentName = "pHelix1";
        const string LightName = "Bulb Light";

        [MenuItem("Tools/Out of Scale/Setup Gun Light Bulb")]
        static void Setup()
        {
            var glass = AssetDatabase.LoadAssetAtPath<Material>(GlassPath);
            var filament = AssetDatabase.LoadAssetAtPath<Material>(FilamentPath);
            var report = new StringBuilder();

            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded)
                    continue;

                // Only save when the scene had no other unsaved edits, so we never commit someone's work in progress
                bool wasDirty = scene.isDirty;

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Transform bulb in root.GetComponentsInChildren<Transform>(true))
                    {
                        if (bulb.name != GlassName)
                            continue;

                        // The bulb node holds the coil, the glass shells (Cube, Cube.001) and the metal base.
                        foreach (Renderer renderer in bulb.GetComponentsInChildren<Renderer>(true))
                        {
                            Material current = renderer.sharedMaterial;
                            if (renderer.name == FilamentName)
                            {
                                Assign(renderer, filament);
                                report.AppendLine($"{Path(renderer.transform)} -> filament");
                            }
                            else if (renderer.name.StartsWith("Cube"))
                            {
                                Assign(renderer, glass);
                                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                                AddLight(bulb, renderer);
                                report.AppendLine($"{Path(renderer.transform)} -> glass + light (was {(current != null ? current.name : "none")}, size {renderer.bounds.size})");
                            }
                            else
                            {
                                report.AppendLine($"{Path(renderer.transform)} left as {(current != null ? current.name : "none")}");
                            }
                        }
                    }
                }

                // Emission only blooms when it can exceed 1.0, which needs an HDR camera
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Camera cam in root.GetComponentsInChildren<Camera>(true))
                    {
                        if (cam.CompareTag("MainCamera") && !cam.allowHDR)
                        {
                            Undo.RecordObject(cam, "Setup Gun Light Bulb");
                            cam.allowHDR = true;
                            report.AppendLine($"{Path(cam.transform)} -> HDR on");
                        }
                    }
                }
                EditorSceneManager.MarkSceneDirty(scene);
                if (!wasDirty)
                    EditorSceneManager.SaveScene(scene);
            }

            if (report.Length == 0)
                report.AppendLine($"No '{GlassName}' or '{FilamentName}' renderers found in open scenes.");

            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/GunBulbSetup.report", report.ToString());
            Debug.Log("[GunBulbSetup]\n" + report);
        }

        [MenuItem("Tools/Out of Scale/Save Open Scenes")]
        static void SaveOpenScenes()
        {
            EditorSceneManager.SaveOpenScenes();
        }

        [MenuItem("Tools/Out of Scale/Report Gun Bulb")]
        static void Report()
        {
            var report = new StringBuilder();
            foreach (string path in new[] { GlassPath, FilamentPath })
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                report.AppendLine($"{m.name}: shader={m.shader.name} emission={m.GetColor("_EmissionColor")} " +
                    $"keyword={m.IsKeywordEnabled("_EMISSION")} queue={m.renderQueue} base={m.GetColor("_BaseColor")}");
            }
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include))
            {
                string p = Path(r.transform);
                if (!p.Contains("Right Hand Target") || p.Contains("/Screws/") || p.Contains("/Brass1/") || p.Contains("/Copper1/"))
                    continue;
                report.AppendLine($"{Path(r.transform)} active={r.gameObject.activeInHierarchy} enabled={r.enabled} " +
                    $"mat={(r.sharedMaterial != null ? r.sharedMaterial.name : "none")} center={r.bounds.center.ToString("F3")} size={r.bounds.size.ToString("F3")}");
            }
            // Close-up of the bulb through the real player camera (same HDR / post settings), restored afterwards
            Camera main = Camera.main;
            Renderer shell = null;
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                if (r.name == "Cube.001" && r.transform.parent != null && r.transform.parent.name == GlassName)
                    shell = r;
            if (main != null && shell != null)
            {
                // The gun is parented to the main camera, so render from a temporary copy instead of turning it
                var go = new GameObject("Bulb Closeup Camera");
                go.hideFlags = HideFlags.HideAndDontSave;
                Camera cam = go.AddComponent<Camera>();
                cam.CopyFrom(main);
                var data = go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                data.renderPostProcessing = true;
                go.transform.position = main.transform.position;
                go.transform.LookAt(shell.bounds.center);
                cam.fieldOfView = 8f;
                cam.nearClipPlane = 0.01f;

                var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                for (int i = 0; i < 8; i++)
                    cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(512, 512, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                File.WriteAllBytes("Temp/ClaudeCommands/bulb_closeup.png", tex.EncodeToPNG());
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(tex);
                rt.Release();

                var stack = UnityEngine.Rendering.VolumeManager.instance.stack;
                var bloom = stack.GetComponent<UnityEngine.Rendering.Universal.Bloom>();
                var tone = stack.GetComponent<UnityEngine.Rendering.Universal.Tonemapping>();
                var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                report.Insert(0, $"bloom active={bloom.active} isActive={bloom.IsActive()} intensity={bloom.intensity.value} threshold={bloom.threshold.value} " +
                    $"tonemap={tone.mode.value} pipeline={(urp != null ? urp.name : "none")} " +
                    $"defaultProfile={(UnityEngine.Rendering.VolumeManager.instance.globalDefaultProfile != null ? UnityEngine.Rendering.VolumeManager.instance.globalDefaultProfile.name : "none")}\n");
                report.Insert(0, $"camera hdr={main.allowHDR} post={main.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>()?.renderPostProcessing}\n");
                Object.DestroyImmediate(go);
            }

            File.WriteAllText("Temp/ClaudeCommands/GunBulbReport.report", report.ToString());
        }

        static void Assign(Renderer renderer, Material material)
        {
            Undo.RecordObject(renderer, "Setup Gun Light Bulb");
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
                materials[i] = material;
            renderer.sharedMaterials = materials;
        }

        static void AddLight(Transform parent, Renderer bulb)
        {
            Transform existing = parent.Find(LightName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(LightName);
            if (existing == null)
            {
                Undo.RegisterCreatedObjectUndo(go, "Setup Gun Light Bulb");
                go.transform.SetParent(parent, false);
            }
            go.transform.position = bulb.bounds.center;

            Light light = go.GetComponent<Light>();
            if (light == null)
                light = Undo.AddComponent<Light>(go);

            float size = Mathf.Max(bulb.bounds.extents.x, bulb.bounds.extents.y, bulb.bounds.extents.z);
            light.type = LightType.Point;
            light.color = new Color(1f, 0.72f, 0.4f);
            light.intensity = 3f;
            light.range = Mathf.Max(2f, size * 20f);
            light.shadows = LightShadows.None;
        }

        static string Path(Transform t)
        {
            return t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
        }
    }
}
