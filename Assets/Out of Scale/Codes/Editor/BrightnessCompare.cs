using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Reference-brightness measurement between two scenes. Renders a fixed list of views (Docs/Lighting/brightness_views.txt,
    // one "name x y z dx dy dz" per line; generated from the active scene's reflection probe boxes when missing) through the
    // scene's main camera settings + Volume stack, writes Docs/Renders/brightness/<scene>/<view>.png and <scene>.csv
    // (scene settings as # header lines, then per-view mean luminance linear/sRGB, median, p10, p90).
    //   Capture Active Scene   the open scene
    //   Capture Both Scenes    the open scene, then Final Lit, then re-opens the first scene (aborts if either is dirty)
    // Read-only towards scene content: nothing is saved or baked.
    public static class BrightnessCompare
    {
        const string ViewsPath = "Docs/Lighting/brightness_views.txt";
        const string OutDir = "Docs/Renders/brightness";
        const string LitScene = "Assets/Out of Scale/OutOfScale Final Lit.unity";
        const string ReportPath = "Temp/ClaudeCommands/BrightnessCompare.report";
        const int Width = 960, Height = 540, ViewCount = 25;

        class View { public string name; public Vector3 pos, dir; }

        [MenuItem("Tools/Out of Scale/Lighting/Brightness Compare/Capture Active Scene")]
        static void CaptureActive() => Guard(() => CaptureScene(SceneManager.GetActiveScene()));

        [MenuItem("Tools/Out of Scale/Lighting/Brightness Compare/Capture Both Scenes")]
        static void CaptureBoth() => Guard(() =>
        {
            Scene first = SceneManager.GetActiveScene();
            string firstPath = first.path;
            if (first.isDirty) throw new Exception("active scene is dirty, aborting");
            CaptureScene(first);
            try
            {
                Scene lit = EditorSceneManager.OpenScene(LitScene, OpenSceneMode.Single);
                if (lit.isDirty) throw new Exception("Final Lit is dirty, aborting");
                CaptureScene(lit);
            }
            finally { EditorSceneManager.OpenScene(firstPath, OpenSceneMode.Single); }
        });

        static void Guard(Action a)
        {
            var log = new StringBuilder();
            try { a(); log.AppendLine("ok"); }
            catch (Exception e) { log.AppendLine("FAILED: " + e); }
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, log.ToString());
            Debug.Log("[BrightnessCompare] " + log);
        }

        static void CaptureScene(Scene scene)
        {
            var views = LoadViews(scene);
            string dir = $"{OutDir}/{scene.name}";
            Directory.CreateDirectory(dir);
            foreach (string old in Directory.GetFiles(dir, "*.png")) File.Delete(old);

            Camera source = FindMainCamera(scene);
            var go = new GameObject("Brightness Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            if (source != null) cam.CopyFrom(source);
            cam.fieldOfView = 75f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 500f;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            if (source != null)
            {
                var sd = source.GetUniversalAdditionalCameraData();
                data.volumeLayerMask = sd.volumeLayerMask;
                data.antialiasing = sd.antialiasing;
                data.renderShadows = sd.renderShadows;
            }

            var sb = new StringBuilder();
            sb.AppendLine("# scene," + scene.path);
            sb.AppendLine("# camera," + (source != null ? source.name : "none (defaults)"));
            AppendSettings(sb);
            sb.AppendLine("view,x,y,z,lum_linear_mean,lum_srgb_mean,srgb_median,srgb_p10,srgb_p90,lin_median");
            try
            {
                foreach (var v in views)
                {
                    var px = Render(cam, v.pos, Quaternion.LookRotation(v.dir, Vector3.up), $"{dir}/{v.name}.png");
                    var lin = new float[px.Length]; var srgb = new float[px.Length];
                    double sl = 0, ss = 0;
                    for (int i = 0; i < px.Length; i++)
                    {
                        Color32 c = px[i];
                        srgb[i] = (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) / 255f;
                        lin[i] = 0.2126f * ToLin(c.r) + 0.7152f * ToLin(c.g) + 0.0722f * ToLin(c.b);
                        sl += lin[i]; ss += srgb[i];
                    }
                    Array.Sort(lin); Array.Sort(srgb);
                    float P(float[] a, float q) => a[Mathf.Clamp((int)(q * (a.Length - 1)), 0, a.Length - 1)];
                    sb.AppendLine(string.Join(",", v.name, F(v.pos.x), F(v.pos.y), F(v.pos.z), F((float)(sl / px.Length)),
                        F((float)(ss / px.Length)), F(P(srgb, 0.5f)), F(P(srgb, 0.1f)), F(P(srgb, 0.9f)), F(P(lin, 0.5f))));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
            File.WriteAllText($"{OutDir}/{scene.name}.csv", sb.ToString());
        }

        static float ToLin(byte b) { float s = b / 255f; return s <= 0.04045f ? s / 12.92f : Mathf.Pow((s + 0.055f) / 1.055f, 2.4f); }
        static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

        static Camera FindMainCamera(Scene scene)
        {
            if (Camera.main != null) return Camera.main;
            return scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Camera>(true))
                .OrderByDescending(c => c.CompareTag("MainCamera")).FirstOrDefault();
        }

        static Color32[] Render(Camera cam, Vector3 pos, Quaternion rot, string path)
        {
            cam.transform.SetPositionAndRotation(pos, rot);
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            for (int i = 0; i < 4; i++) cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            var px = tex.GetPixels32();
            RenderTexture.active = previous;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release(); UnityEngine.Object.DestroyImmediate(rt);
            return px;
        }

        // ---- scene settings header ----
        static void AppendSettings(StringBuilder sb)
        {
            string C(Color c) => $"({F(c.r)} {F(c.g)} {F(c.b)})";
            sb.AppendLine($"# ambientMode,{RenderSettings.ambientMode},intensity,{F(RenderSettings.ambientIntensity)}");
            sb.AppendLine($"# ambientLight,{C(RenderSettings.ambientLight)},sky,{C(RenderSettings.ambientSkyColor)},equator,{C(RenderSettings.ambientEquatorColor)},ground,{C(RenderSettings.ambientGroundColor)}");
            sb.AppendLine($"# reflection,intensity,{F(RenderSettings.reflectionIntensity)},bounces,{RenderSettings.reflectionBounces},mode,{RenderSettings.defaultReflectionMode},custom,{(RenderSettings.customReflectionTexture != null ? RenderSettings.customReflectionTexture.name : "none")}");
            sb.AppendLine($"# skybox,{(RenderSettings.skybox != null ? RenderSettings.skybox.name : "none")},sun,{(RenderSettings.sun != null ? RenderSettings.sun.name + " " + F(RenderSettings.sun.intensity) : "none")}");
            sb.AppendLine($"# fog,{RenderSettings.fog},mode,{RenderSettings.fogMode},color,{C(RenderSettings.fogColor)},density,{F(RenderSettings.fogDensity)},start,{F(RenderSettings.fogStartDistance)},end,{F(RenderSettings.fogEndDistance)}");
            sb.AppendLine($"# lightmaps,{LightmapSettings.lightmaps.Length},mode,{LightmapSettings.lightmapsMode}");
            var lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            sb.AppendLine($"# lights,total,{lights.Length},realtime,{lights.Count(l => l.lightmapBakeType == LightmapBakeType.Realtime)},baked,{lights.Count(l => l.lightmapBakeType == LightmapBakeType.Baked)},mixed,{lights.Count(l => l.lightmapBakeType == LightmapBakeType.Mixed)}");
            var vm = VolumeManager.instance;
            DumpProfile(sb, "defaultVolume", vm.globalDefaultProfile);
            foreach (var v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                sb.AppendLine($"# volume,{v.name},global,{v.isGlobal},weight,{F(v.weight)},priority,{F(v.priority)},enabled,{v.enabled}");
                DumpProfile(sb, v.name, v.sharedProfile);
            }
        }

        static void DumpProfile(StringBuilder sb, string label, VolumeProfile p)
        {
            if (p == null) { sb.AppendLine($"# profile,{label},none"); return; }
            foreach (var comp in p.components)
            {
                if (comp == null) continue;
                var parts = new List<string>();
                foreach (var f in comp.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!typeof(VolumeParameter).IsAssignableFrom(f.FieldType)) continue;
                    var prm = (VolumeParameter)f.GetValue(comp);
                    if (prm == null || !prm.overrideState) continue;
                    object val = prm.GetType().GetProperty("value")?.GetValue(prm);
                    parts.Add($"{f.Name}={val}");
                }
                sb.AppendLine($"# profile,{label} ({p.name}),{comp.GetType().Name},active,{comp.active}," + string.Join(";", parts).Replace(',', ' '));
            }
        }

        // ---- views ----
        static List<View> LoadViews(Scene scene)
        {
            if (!File.Exists(ViewsPath)) GenerateViews();
            var list = new List<View>();
            foreach (string line in File.ReadAllLines(ViewsPath))
            {
                var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length < 7 || t[0].StartsWith("#")) continue;
                float N(int i) => float.Parse(t[i], CultureInfo.InvariantCulture);
                list.Add(new View { name = t[0], pos = new Vector3(N(1), N(2), N(3)), dir = new Vector3(N(4), N(5), N(6)) });
            }
            return list;
        }

        static void GenerateViews()
        {
            var probes = UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(p => p.size.x < 40f && p.size.z < 40f).OrderBy(p => p.name, StringComparer.Ordinal).ToList();
            if (probes.Count == 0) throw new Exception("no reflection probes to pick views from");
            Physics.SyncTransforms();
            // farthest-point sampling over probe centres (height weighted so every floor is hit)
            Vector3 W(Vector3 v) => new Vector3(v.x, v.y * 3f, v.z);
            var centres = probes.Select(p => p.transform.position + p.center).ToList();
            var picked = new List<int> { 0 };
            while (picked.Count < ViewCount && picked.Count < probes.Count)
            {
                int best = -1; float bd = -1;
                for (int i = 0; i < probes.Count; i++)
                {
                    if (picked.Contains(i)) continue;
                    float d = picked.Min(j => (W(centres[i]) - W(centres[j])).sqrMagnitude);
                    if (d > bd) { bd = d; best = i; }
                }
                picked.Add(best);
            }
            var sb = new StringBuilder("# name x y z dx dy dz  (eye position inside a room probe box, looking at a wall)\n");
            int n = 1;
            foreach (int i in picked.OrderBy(i => centres[i].y).ThenBy(i => centres[i].x))
            {
                var p = probes[i]; Bounds b = new Bounds(centres[i], p.size);
                Vector3 pos = centres[i];
                if (Physics.Raycast(pos, Vector3.down, out RaycastHit h, 6f, ~0, QueryTriggerInteraction.Ignore)) pos.y = h.point.y + 1.6f;
                else pos.y = b.min.y + 1.6f;
                pos.y = Mathf.Min(pos.y, b.max.y - 0.3f);
                float bestScore = -1; Vector3 bestDir = Vector3.forward;
                for (int k = 0; k < 16; k++)
                {
                    Vector3 d = Quaternion.Euler(0, k * 22.5f, 0) * Vector3.forward;
                    float dist = Physics.Raycast(pos, d, out RaycastHit hh, 12f, ~0, QueryTriggerInteraction.Ignore) ? hh.distance : 12f;
                    float score = Mathf.Min(dist, 5f) - (dist < 1.5f ? 10f : 0f);
                    if (score > bestScore) { bestScore = score; bestDir = d; }
                }
                bestDir = (bestDir + Vector3.down * 0.08f).normalized;
                sb.AppendLine($"v{n++:00}_{p.name.Replace(' ', '_')} {F(pos.x)} {F(pos.y)} {F(pos.z)} {F(bestDir.x)} {F(bestDir.y)} {F(bestDir.z)}");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ViewsPath));
            File.WriteAllText(ViewsPath, sb.ToString());
        }
    }
}
