using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Realistic night sky for the open level (concept A: the view from the windows).
    //   Apply Realistic Night Sky   sets up the photo sky and moon textures, builds/updates the sky material, turns
    //                               the moon toward the side most windows look out of, makes it the level's sky,
    //                               tints the fog to the night haze, refreshes ambient light, and saves the scene.
    //                               Refuses to run on a scene with unsaved edits.
    //   Capture Window Views        renders the view out of a spread of windows (and one rooftop, if any) to
    //                               Temp/Captures/sky_*.png.
    public static class SkySetup
    {
        const string Folder = "Assets/Out of Scale/Sky";
        const string HdriPath = Folder + "/qwantani_moonrise_puresky_4k.hdr";
        // where the real moon sits in the photo (measured from the HDR): it is turned to sit right behind the big moon,
        // so the photo's own moonglow becomes the big moon's halo
        const float PhotoMoonAzimuth = 36.2f, PhotoMoonElevation = 13.8f;
        internal const float PhotoMoonAzimuthDeg = PhotoMoonAzimuth;
        const string MoonPath = Folder + "/MoonColor_LROC_2k.tif";
        const string ShaderName = "OutOfScale/RealisticNightSky";
        const string MaterialPath = Folder + "/RealisticNightSky.mat";
        const string ReportPath = "Temp/ClaudeCommands/SkySetup.report";
        const string CaptureFolder = "Temp/Captures";
        const float MoonElevation = PhotoMoonElevation; // degrees: low enough to fill the windows
        static readonly string[] WindowWords = { "window" };

        [MenuItem("Tools/Out of Scale/Sky/Apply Realistic Night Sky")]
        static void ApplyMenu()
        {
            var sb = new StringBuilder();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.isDirty) { Write($"{scene.name} has unsaved edits. Save it (Ctrl+S) and run this again."); return; }

            ImportSettings(sb);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var shader = Shader.Find(ShaderName);
            if (shader == null) { Write($"Shader {ShaderName} not found (compile error?)."); return; }
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, MaterialPath);
                sb.AppendLine($"created {MaterialPath}");
            }
            mat.shader = shader;
            mat.SetTexture("_SkyTex", AssetDatabase.LoadAssetAtPath<Texture2D>(HdriPath));
            mat.SetTexture("_MoonTex", AssetDatabase.LoadAssetAtPath<Texture2D>(MoonPath));

            // moon toward the side most windows look out of
            // the compass direction that sends the most moonlight in through the windows (same rule as Moonlight Through Windows)
            float bestYaw = MoonWindowLight.BestYaw(scene, sb);
            Vector3 moonDir = MoonWindowLight.MoonDirection(bestYaw);
            mat.SetVector("_MoonDir", new Vector4(moonDir.x, moonDir.y, moonDir.z, 0));
            float moonYaw = Mathf.Atan2(moonDir.x, moonDir.z) * Mathf.Rad2Deg;
            mat.SetFloat("_SkyRotation", Mathf.Repeat(PhotoMoonAzimuth - moonYaw, 360f));
            Tune(mat);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);

            sb.AppendLine($"before: skybox={(RenderSettings.skybox ? RenderSettings.skybox.name : "none")} ambient={RenderSettings.ambientMode} x{RenderSettings.ambientIntensity} fog={RenderSettings.fogColor}");
            RenderSettings.skybox = mat;
            Color haze = mat.GetColor("_HazeColor");
            RenderSettings.fogColor = haze;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            DynamicGI.UpdateEnvironment();
            sb.AppendLine($"after: skybox={mat.name} fog={haze} ambient from sky, refreshed");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"{scene.name}: saved");
            Write(sb.ToString());
        }

        // The look: values tuned against window captures. Re-applying resets them, so edit them here, not on the material.
        static void Tune(Material m)
        {
            m.SetFloat("_SkyExposure", 0.1f);                                 // photo sky median ~0.24 -> deep blue night
            m.SetColor("_SkyTint", new Color(0.95f, 1f, 1.05f));
            m.SetFloat("_MoonSize", 4f);                                      // ~8x the real moon: big, as asked
            m.SetFloat("_MoonBrightness", 4f);
            m.SetVector("_MoonPhase", new Vector4(0.3f, 0.12f, 0, 0));        // a little past full: slight shading on one edge
            m.SetColor("_MoonGlowColor", new Color(0.5f, 0.62f, 0.85f));
            m.SetFloat("_MoonGlow", 0.25f);
            m.SetFloat("_MoonGlowSize", 10f);
            m.SetColor("_HazeColor", new Color(0.045f, 0.075f, 0.13f));       // the photo's horizon colour at this exposure
            m.SetFloat("_HazeHeight", 0.08f);
            m.SetColor("_SeaLit", new Color(0.5f, 0.58f, 0.75f));
            m.SetColor("_SeaShadow", new Color(0.03f, 0.045f, 0.08f));
            m.SetFloat("_SeaCover", 0.6f);
            m.SetFloat("_SeaScale", 0.35f);
            m.SetFloat("_SeaSoftness", 0.14f);
            m.SetFloat("_SeaBrightness", 0.55f);
            m.SetColor("_CityColor", new Color(1f, 0.62f, 0.32f));
            m.SetFloat("_CityIntensity", 1.4f);
            m.SetFloat("_CityDensity", 0.5f);
            m.SetFloat("_CityGlowOnClouds", 0.5f);
            m.SetColor("_IslandColor", new Color(0.01f, 0.013f, 0.025f));
            m.SetFloat("_IslandCount", 9f);                                   // the far layer; nearer islands are 3D (Build Sky World)
            m.SetFloat("_ShipCount", 6f);
            m.SetFloat("_ShipSpeed", 1f);
            m.SetFloat("_WispCover", 0.45f);
            m.SetFloat("_WispBrightness", 1f);
            m.SetFloat("_WispSpeed", 0.004f);
            m.SetFloat("_SeaSpeed", 0.006f);                                  // clouds below visibly drift
        }

        static void ImportSettings(StringBuilder sb)
        {
            if (AssetImporter.GetAtPath(HdriPath) is TextureImporter hdri)
            {
                bool changed = hdri.textureShape != TextureImporterShape.Texture2D || hdri.maxTextureSize != 4096 || !hdri.mipmapEnabled || hdri.wrapModeU != TextureWrapMode.Repeat;
                hdri.textureShape = TextureImporterShape.Texture2D;
                hdri.maxTextureSize = 4096;
                hdri.mipmapEnabled = true;
                hdri.wrapModeU = TextureWrapMode.Repeat;
                hdri.wrapModeV = TextureWrapMode.Clamp;
                hdri.textureCompression = TextureImporterCompression.CompressedHQ;
                hdri.filterMode = FilterMode.Bilinear;
                if (changed) { hdri.SaveAndReimport(); sb.AppendLine("night sky photo: 2D, 4096, repeat U"); }
            }
            else sb.AppendLine($"missing {HdriPath}");
            if (AssetImporter.GetAtPath(MoonPath) is TextureImporter moon)
            {
                bool changed = moon.wrapModeU != TextureWrapMode.Repeat || moon.wrapModeV != TextureWrapMode.Clamp || moon.maxTextureSize != 2048;
                moon.textureShape = TextureImporterShape.Texture2D;
                moon.sRGBTexture = true;
                moon.maxTextureSize = 2048;
                moon.mipmapEnabled = true;
                moon.wrapModeU = TextureWrapMode.Repeat;
                moon.wrapModeV = TextureWrapMode.Clamp;
                moon.textureCompression = TextureImporterCompression.CompressedHQ;
                if (changed) { moon.SaveAndReimport(); sb.AppendLine("moon map: 2048, repeat U"); }
            }
            else sb.AppendLine($"missing {MoonPath}");
        }

        // Each window's centre and the horizontal direction that leads outside (the side with open air)
        internal static List<(Vector3 pos, Vector3 dir, string name)> WindowOutwardDirections(Scene scene)
        {
            Physics.SyncTransforms();
            var list = new List<(Vector3, Vector3, string)>();
            foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(false)).Where(t => !SceneOrganizer.IsUnder(t, "Sky World") && !SceneOrganizer.IsUnder(t, MoonWindowLight.GroupName)))
            {
                if (SceneOrganizer.IsOrganizerGroup(t)) continue;
                string n = t.name.ToLowerInvariant();
                if (!WindowWords.Any(n.Contains) || n.Contains("under")) continue;
                if (t.parent != null && !SceneOrganizer.IsOrganizerGroup(t.parent) && WindowWords.Any(w => t.parent.name.ToLowerInvariant().Contains(w))) continue; // count each window once
                var rs = t.GetComponentsInChildren<Renderer>(false);
                if (rs.Length == 0) continue;
                Bounds b = rs[0].bounds;
                foreach (var r in rs) b.Encapsulate(r.bounds);
                Vector3 c = b.center;
                // the window's thin axis is the one it looks along
                Vector3 axis = b.size.x < b.size.z ? Vector3.right : Vector3.forward;
                float open1 = Open(c, axis), open2 = Open(c, -axis);
                if (Mathf.Max(open1, open2) < 25f) continue; // not an outside window
                list.Add((c, open1 >= open2 ? axis : -axis, t.name));
            }
            return list;
        }

        static float Open(Vector3 from, Vector3 dir)
        {
            Vector3 start = from + dir * 0.6f;
            return Physics.Raycast(start, dir, out RaycastHit h, 60f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 60f;
        }

        [MenuItem("Tools/Out of Scale/Sky/Capture Window Views")]
        static void CaptureMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var outs = WindowOutwardDirections(scene);
            // a spread of windows: farthest-point sampling, up to 8
            var pick = new List<(Vector3 pos, Vector3 dir, string name)>();
            while (pick.Count < 8 && pick.Count < outs.Count)
                pick.Add(pick.Count == 0 ? outs[0] : outs.Where(o => !pick.Contains(o)).OrderByDescending(o => pick.Min(p => (p.pos - o.pos).sqrMagnitude)).First());

            Directory.CreateDirectory(CaptureFolder);
            foreach (string old in Directory.GetFiles(CaptureFolder, "sky_*.png")) File.Delete(old);
            var go = new GameObject("Sky Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (Camera.main != null) cam.CopyFrom(Camera.main);
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 2000f;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            var sb = new StringBuilder();
            try
            {
                int i = 0;
                foreach (var w in pick)
                {
                    // stand inside, 2.5 m back from the window, eye a little below its centre, looking out and slightly up
                    Vector3 eye = w.pos - w.dir * 2.5f + Vector3.down * 0.4f;
                    cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(w.dir + Vector3.up * 0.12f));
                    Render(cam, rt, $"{CaptureFolder}/sky_{i:00}.png");
                    sb.AppendLine($"sky_{i:00}.png: {w.name} at {w.pos:F1} looking {w.dir:F1}");
                    i++;
                }
                // straight at the moon from outside the level, to judge the sky itself
                var mat = RenderSettings.skybox;
                if (mat != null && mat.HasProperty("_MoonDir"))
                {
                    Vector3 md = mat.GetVector("_MoonDir");
                    Bounds lb = new Bounds(Vector3.zero, Vector3.zero);
                    bool first = true;
                    foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(false)).Where(r => !SceneOrganizer.IsUnder(r.transform, "Sky World")))
                    { if (first) { lb = r.bounds; first = false; } else lb.Encapsulate(r.bounds); }
                    Vector3 flat = new Vector3(md.x, 0, md.z).normalized;
                    Vector3 eye = lb.center + flat * (Vector3.Scale(lb.extents, new Vector3(Mathf.Abs(flat.x), 0, Mathf.Abs(flat.z))).magnitude + 15f);
                    cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(flat + Vector3.up * 0.15f));
                    Render(cam, rt, $"{CaptureFolder}/sky_moon.png");
                    cam.transform.rotation = Quaternion.LookRotation(flat + Vector3.down * 0.35f);
                    Render(cam, rt, $"{CaptureFolder}/sky_below.png");
                    cam.transform.rotation = Quaternion.LookRotation(Quaternion.Euler(0, 120, 0) * flat + Vector3.up * 0.05f);
                    Render(cam, rt, $"{CaptureFolder}/sky_side.png");
                    sb.AppendLine("sky_moon.png / sky_below.png / sky_side.png: from outside the level");
                }
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(go);
            }
            Write(sb.ToString());
        }

        static void Render(Camera cam, RenderTexture rt, string file)
        {
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
            Debug.Log("[SkySetup]\n" + text);
        }
    }
}
