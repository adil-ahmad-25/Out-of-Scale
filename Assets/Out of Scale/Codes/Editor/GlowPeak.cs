using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // How bright the gun and glove glow really gets in each state. Each feedback renderer is drawn, alone, with each
    // of its state materials into an HDR target (no post-processing) from 0.35 m away, at a side angle (where the
    // glow shader's fresnel is strongest) and from the front. Reports the brightest pixel and the average of the lit
    // pixels, in linear units: about 1 is "white", bloom starts near 1. Changes nothing (materials are put back).
    public static class GlowPeak
    {
        [MenuItem("Tools/Out of Scale/Debug/Glow Peak")]
        static void Run()
        {
            var sb = new StringBuilder("glow peak per state (linear HDR, no post): max pixel / mean of lit pixels, side view | front view\n");
            var sets = new List<(string owner, Renderer r, (string, Material)[] mats)>();
            foreach (var g in Object.FindObjectsByType<SizeGun>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var t in g.materialTargets ?? new SizeGun.GunMaterialTarget[0])
                    sets.Add(("Gun " + g.name, t.renderer, new[] { ("base", t.baseMaterial), ("target", t.targetMaterial), ("resizing", t.resizingMaterial), ("limit", t.limitReachedMaterial) }));
            foreach (var g in Object.FindObjectsByType<UltraGlove>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var t in g.materialTargets ?? new UltraGlove.GloveMaterialTarget[0])
                    sets.Add(("Glove " + g.name, t.renderer, new[] { ("base", t.baseMaterial), ("target", t.targetMaterial), ("holding", t.holdingMaterial), ("blocked", t.blockedMaterial) }));

            var go = new GameObject("Glow Peak Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.allowHDR = true;
            cam.fieldOfView = 40f; cam.nearClipPlane = 0.01f; cam.farClipPlane = 5f;
            UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam).renderPostProcessing = false;
            var rt = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var tex = new Texture2D(256, 256, TextureFormat.RGBAHalf, false, true);
            try
            {
                foreach (var (owner, r, mats) in sets)
                {
                    if (r == null) { sb.AppendLine($"{owner}: renderer missing"); continue; }
                    var keep = r.sharedMaterials;
                    int layer = r.gameObject.layer; cam.cullingMask = 1 << layer;
                    Vector3 c = r.bounds.center; float d = Mathf.Max(0.35f, r.bounds.size.magnitude * 1.5f);
                    sb.AppendLine($"{owner} / {r.name} (now showing {string.Join(",", keep.Select(m => m ? m.name : "-"))}):");
                    foreach (var (state, m) in mats)
                    {
                        if (m == null) { sb.AppendLine($"   {state}: (none)"); continue; }
                        r.sharedMaterials = Enumerable.Repeat(m, keep.Length).ToArray();
                        string side = Shot(cam, rt, tex, c, c + r.transform.right * d);
                        string front = Shot(cam, rt, tex, c, c - r.transform.forward * d);
                        float s = m.HasProperty("_GlowStrength") ? m.GetFloat("_GlowStrength") : 1f;
                        Color e = m.HasProperty("_EmissionColor") ? m.GetColor("_EmissionColor") : Color.black;
                        sb.AppendLine($"   {state} {m.name} [{m.shader.name}] strength {s:0.##} emission {e.r:0.##} {e.g:0.##} {e.b:0.##}: side {side} | front {front}");
                    }
                    r.sharedMaterials = keep;
                }
            }
            finally
            {
                RenderTexture.active = null; cam.targetTexture = null;
                Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
            }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/GlowPeak.report", sb.ToString());
        }

        //   Glow Fade Test   runs the real gun / glove state materials through quick state changes (aim, look away
        //   half-way, aim again) at 60 fps with the old and the new GlowFader, and reports the brightest glow on
        //   screen at any frame against the brightest of the states themselves. Glow on screen = emission (linear)
        //   x strength x 2 (the glow shader's own multiplier, fresnel at the rim = 1) or emission for the lit bulb.
        [MenuItem("Tools/Out of Scale/Debug/Glow Fade Test")]
        static void FadeTest()
        {
            var gun = Object.FindObjectsByType<SizeGun>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            var glove = Object.FindObjectsByType<UltraGlove>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            var cases = new List<(string, Material[], int[], float[])>();
            if (gun != null)
                foreach (var t in gun.materialTargets)
                {
                    var m = new[] { t.baseMaterial, Or(t.targetMaterial, t.resizingMaterial), Or(t.resizingMaterial, t.targetMaterial), Or(t.limitReachedMaterial, t.baseMaterial) };
                    if (m.Any(x => x == null)) continue;
                    cases.Add(($"gun {t.renderer?.name}: aim, hold, release", m, new[] { 0, 1, 0 }, new[] { 0.5f, 1.5f, 1.5f }));
                    cases.Add(($"gun {t.renderer?.name}: aim, look away half-way, aim again", m, new[] { 0, 1, 0, 1, 0 }, new[] { 0.5f, 0.12f, 0.1f, 1.5f, 1.5f }));
                    cases.Add(($"gun {t.renderer?.name}: resize, hit limit, back", m, new[] { 0, 2, 3, 2, 0 }, new[] { 0.5f, 0.6f, 0.4f, 0.4f, 1.5f }));
                }
            if (glove != null)
                foreach (var t in glove.materialTargets)
                {
                    var m = new[] { t.baseMaterial, Or(t.targetMaterial, t.holdingMaterial), Or(t.holdingMaterial, t.baseMaterial), Or(t.blockedMaterial, t.baseMaterial) };
                    if (m.Any(x => x == null)) continue;
                    cases.Add(($"glove {t.renderer?.name} ({t.baseMaterial.name}): aim, grab, blocked, release", m, new[] { 0, 1, 2, 3, 0 }, new[] { 0.5f, 0.8f, 0.8f, 0.5f, 1.5f }));
                    cases.Add(($"glove {t.renderer?.name} ({t.baseMaterial.name}): aim, look away half-way, aim again", m, new[] { 0, 1, 0, 1, 0 }, new[] { 0.5f, 0.12f, 0.1f, 1.5f, 1.5f }));
                }

            var sb = new StringBuilder("glow fade test: brightest glow on screen during the sequence (old fader | new fader) vs brightest state\n");
            var go = new GameObject("Glow Fade Test") { hideFlags = HideFlags.HideAndDontSave };
            var r = go.AddComponent<MeshRenderer>();
            try
            {
                foreach (var (label, mats, states, secs) in cases)
                {
                    float statePeak = states.Max(s => Screen(mats[s]));
                    float oldPeak = Simulate(r, mats, states, secs, true, out _);
                    float newPeak = Simulate(r, mats, states, secs, false, out string endNew);
                    sb.AppendLine($"  {label}: old {oldPeak:0.#} | new {newPeak:0.#} | states up to {statePeak:0.#}  {(newPeak <= statePeak * 1.02f ? "OK" : "OVERSHOOT")}{(oldPeak > statePeak * 1.5f ? $"  (old flashed {oldPeak / Mathf.Max(statePeak, 0.001f):0.#}x)" : "")}  ends {endNew}");
                }
            }
            finally { Object.DestroyImmediate(go); }
            File.WriteAllText("Temp/ClaudeCommands/GlowPeak.report", sb.ToString());
        }

        static float Simulate(MeshRenderer r, Material[] mats, int[] states, float[] secs, bool old, out string end)
        {
            r.sharedMaterial = new Material(mats[states[0]]);
            var start = r.sharedMaterial;
            var oldF = old ? new OldGlowFader(r) : null;
            var newF = old ? null : new GlowFader(r);
            float peak = 0f; const float dt = 1f / 60f;
            for (int i = 0; i < states.Length; i++)
                for (float t = 0; t < secs[i]; t += dt)
                {
                    if (old) oldF.MoveTowards(mats[states[i]], 8f, dt); else newF.MoveTowards(mats[states[i]], 8f, dt);
                    peak = Mathf.Max(peak, Screen(r.sharedMaterial));
                }
            var last = mats[states[states.Length - 1]];
            end = Mathf.Abs(Screen(r.sharedMaterial) - Screen(last)) <= 0.02f * Mathf.Max(1f, Screen(last)) && r.sharedMaterial.shader == last.shader ? "at target" : $"NOT at target ({Screen(r.sharedMaterial):0.##} vs {Screen(last):0.##})";
            if (old) oldF.Dispose(); else newF.Dispose();
            if (start != null) Object.DestroyImmediate(start);
            return peak;
        }

        static Material Or(Material a, Material b) => a != null ? a : b;

        static float Screen(Material m)
        {
            if (m == null || !m.HasProperty("_EmissionColor")) return 0f;
            Color e = m.GetColor("_EmissionColor").linear;
            bool glow = m.HasProperty("_GlowStrength");
            float s = glow ? m.GetFloat("_GlowStrength") * 2f : 1f;
            return Mathf.Max(e.r, Mathf.Max(e.g, e.b)) * s;
        }

        //   Tool State Renders   a copy of the held gun and glove, placed alone far below the level with a key and
        //   rim light, rendered in each feedback state through the game's post-processing (bloom included), as
        //   the player would see them. A state with no material for a part keeps that part's previous look, like
        //   the game does. Writes Temp/ClaudeCommands/toolshots/<tool>_<state>.png. The scene is left unchanged.
        [MenuItem("Tools/Out of Scale/Debug/Tool State Renders")]
        static void ToolRenders()
        {
            const string dir = "Temp/ClaudeCommands/toolshots";
            Directory.CreateDirectory(dir);
            var sb = new StringBuilder();
            var temp = new List<Object>();
            Vector3 stage = new Vector3(0f, -400f, 0f);
            try
            {
                var key = new GameObject("tmp key") { hideFlags = HideFlags.HideAndDontSave }; temp.Add(key);
                var kl = key.AddComponent<Light>(); kl.type = LightType.Point; kl.range = 6f; kl.intensity = 6f; kl.color = new Color(1f, 0.85f, 0.65f);
                key.transform.position = stage + new Vector3(-1.2f, 1.0f, -1.2f);
                var rim = new GameObject("tmp rim") { hideFlags = HideFlags.HideAndDontSave }; temp.Add(rim);
                var rl = rim.AddComponent<Light>(); rl.type = LightType.Point; rl.range = 6f; rl.intensity = 3f; rl.color = new Color(0.6f, 0.7f, 1f);
                rim.transform.position = stage + new Vector3(1.2f, 0.6f, 1.4f);

                var camGo = new GameObject("tmp cam") { hideFlags = HideFlags.HideAndDontSave }; temp.Add(camGo);
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.035f, 0.03f, 0.03f); cam.allowHDR = true;
                cam.fieldOfView = 30f; cam.nearClipPlane = 0.01f; cam.farClipPlane = 20f;
                var data = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam);
                data.renderPostProcessing = true; data.volumeLayerMask = ~0; data.volumeTrigger = null;
                var rt = new RenderTexture(900, 600, 24, RenderTextureFormat.DefaultHDR); temp.Add(rt);
                var tex = new Texture2D(900, 600, TextureFormat.RGB24, false); temp.Add(tex);

                var gun = Object.FindObjectsByType<SizeGun>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                var glove = Object.FindObjectsByType<UltraGlove>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                if (gun != null)
                    RenderTool("gun", gun.gameObject, gun.materialTargets.Select(t => (t.renderer, new[] { t.baseMaterial, t.targetMaterial, t.resizingMaterial, t.limitReachedMaterial })).ToList(),
                        new[] { "idle", "aiming", "resizing", "limit" }, cam, rt, tex, stage, dir, sb, temp);
                if (glove != null)
                    RenderTool("glove", glove.gameObject, glove.materialTargets.Select(t => (t.renderer, new[] { t.baseMaterial, t.targetMaterial, t.holdingMaterial, t.blockedMaterial })).ToList(),
                        new[] { "idle", "aiming", "holding", "blocked" }, cam, rt, tex, stage, dir, sb, temp);
            }
            finally
            {
                RenderTexture.active = null;
                foreach (var o in temp) if (o != null) Object.DestroyImmediate(o);
            }
            File.WriteAllText("Temp/ClaudeCommands/GlowPeak.report", sb.ToString());
        }

        static void RenderTool(string label, GameObject original, List<(Renderer r, Material[] mats)> targets, string[] states,
                               Camera cam, RenderTexture rt, Texture2D tex, Vector3 stage, string dir, StringBuilder sb, List<Object> temp)
        {
            var copy = Object.Instantiate(original); copy.hideFlags = HideFlags.HideAndDontSave; temp.Add(copy);
            foreach (var mb in copy.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
            foreach (var lr in copy.GetComponentsInChildren<LineRenderer>(true)) lr.enabled = false;
            foreach (var ps in copy.GetComponentsInChildren<ParticleSystemRenderer>(true)) ps.enabled = false;
            copy.SetActive(true);
            copy.transform.SetPositionAndRotation(stage, Quaternion.identity);
            copy.transform.localScale = original.transform.lossyScale;
            // the copy's renderer for each feedback target, by path under the tool
            var map = new List<(Renderer r, Material[] mats)>();
            var origAll = original.GetComponentsInChildren<Transform>(true);
            var copyAll = copy.GetComponentsInChildren<Transform>(true);
            foreach (var (r, mats) in targets)
            {
                if (r == null) continue;
                int idx = System.Array.IndexOf(origAll, r.transform);
                var cr = idx >= 0 && idx < copyAll.Length ? copyAll[idx].GetComponent<Renderer>() : null;
                if (cr != null) { map.Add((cr, mats)); sb.AppendLine($"   part {RelPath(original.transform, r.transform)} visible {cr.gameObject.activeInHierarchy && cr.enabled}"); }
            }
            var shown = new Material[map.Count];
            var bounds = new Bounds(stage, Vector3.zero); bool any = false;
            foreach (var r in copy.GetComponentsInChildren<Renderer>(false).Where(x => x.enabled && (x is MeshRenderer || x is SkinnedMeshRenderer))) { if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds); }
            float size = Mathf.Max(bounds.extents.magnitude, 0.05f);
            Vector3 eye = bounds.center + (new Vector3(-0.9f, 0.45f, -1f)).normalized * size / Mathf.Tan(15f * Mathf.Deg2Rad) * 1.15f;
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(bounds.center - eye));
            sb.AppendLine($"{label}: {map.Count} feedback parts, size {bounds.size:F2}");
            Transform openHand = copy.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "OpenHand");
            Transform closedHand = copy.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "ClosedHand");
            for (int s = 0; s < states.Length; s++)
            {
                // the glove shows its clenched fist while holding something
                if (openHand != null && closedHand != null)
                {
                    bool holding = states[s] == "holding";
                    openHand.gameObject.SetActive(!holding); closedHand.gameObject.SetActive(holding);
                }
                var parts = new List<string>();
                for (int i = 0; i < map.Count; i++)
                {
                    var m = map[i].mats[s] != null ? map[i].mats[s] : (shown[i] != null ? shown[i] : map[i].mats[0]);
                    shown[i] = m;
                    if (m != null) map[i].r.sharedMaterials = Enumerable.Repeat(m, map[i].r.sharedMaterials.Length).ToArray();
                    parts.Add($"{map[i].r.name}={(m ? m.name : "-")}");
                }
                cam.targetTexture = rt; cam.Render(); cam.Render(); RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
                File.WriteAllBytes($"{dir}/{label}_{s + 1}_{states[s]}.png", tex.EncodeToPNG());
                sb.AppendLine($"  {states[s]}: {string.Join(", ", parts)}");
            }
            cam.targetTexture = null;
            copy.SetActive(false);
        }

        //   Tool State Video   frames for a short clip of each tool going through its states, with the game's glow
        //   fader easing between them and a slow sway. Temp/ClaudeCommands/toolvideo.variant: "now" (current
        //   materials, current fader) or "before" (the original glow values and the original fader). Frames go to
        //   Temp/ClaudeCommands/toolvideo/<variant>_<tool>/f0000.png, the state timeline to timeline.txt beside them.
        [MenuItem("Tools/Out of Scale/Debug/Tool State Video")]
        static void ToolVideo()
        {
            string variant = File.Exists("Temp/ClaudeCommands/toolvideo.variant") ? File.ReadAllText("Temp/ClaudeCommands/toolvideo.variant").Trim() : "now";
            bool before = variant == "before";
            var temp = new List<Object>();
            var sb = new StringBuilder();
            Vector3 stage = new Vector3(0f, -400f, 0f);
            try
            {
                var key = new GameObject("tmp key") { hideFlags = HideFlags.HideAndDontSave }; temp.Add(key);
                var kl = key.AddComponent<Light>(); kl.type = LightType.Point; kl.range = 6f; kl.intensity = 6f; kl.color = new Color(1f, 0.85f, 0.65f);
                key.transform.position = stage + new Vector3(-1.2f, 1.0f, -1.2f);
                var rim = new GameObject("tmp rim") { hideFlags = HideFlags.HideAndDontSave }; temp.Add(rim);
                var rl = rim.AddComponent<Light>(); rl.type = LightType.Point; rl.range = 6f; rl.intensity = 3f; rl.color = new Color(0.6f, 0.7f, 1f);
                rim.transform.position = stage + new Vector3(1.2f, 0.6f, 1.4f);
                var camGo = new GameObject("tmp cam") { hideFlags = HideFlags.HideAndDontSave }; temp.Add(camGo);
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.035f, 0.03f, 0.03f); cam.allowHDR = true;
                cam.fieldOfView = 30f; cam.nearClipPlane = 0.01f; cam.farClipPlane = 20f;
                UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam).renderPostProcessing = true;
                var rt = new RenderTexture(720, 480, 24, RenderTextureFormat.DefaultHDR); temp.Add(rt);
                var tex = new Texture2D(720, 480, TextureFormat.RGB24, false); temp.Add(tex);

                var gun = Object.FindObjectsByType<SizeGun>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                var glove = Object.FindObjectsByType<UltraGlove>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                if (gun != null)
                    VideoTool("gun", gun.gameObject, gun.glowFadeSpeed, gun.materialTargets.Select(t => (t.renderer, new[] { t.baseMaterial, t.targetMaterial, t.resizingMaterial, t.limitReachedMaterial })).ToList(),
                        new[] { ("idle", 0, 1.2f), ("aiming", 1, 1.6f), ("resizing", 2, 1.6f), ("size limit", 3, 1.4f), ("resizing", 2, 0.9f), ("idle", 0, 1.5f) },
                        before, variant, cam, rt, tex, stage, temp, sb);
                if (glove != null)
                    VideoTool("glove", glove.gameObject, glove.glowFadeSpeed, glove.materialTargets.Select(t => (t.renderer, new[] { t.baseMaterial, t.targetMaterial, t.holdingMaterial, t.blockedMaterial })).ToList(),
                        new[] { ("idle", 0, 1.2f), ("aiming", 1, 1.6f), ("holding", 2, 1.6f), ("blocked", 3, 1.4f), ("idle", 0, 1.5f) },
                        before, variant, cam, rt, tex, stage, temp, sb);
            }
            finally
            {
                RenderTexture.active = null;
                foreach (var o in temp) if (o != null) Object.DestroyImmediate(o);
            }
            File.WriteAllText("Temp/ClaudeCommands/GlowPeak.report", sb.ToString());
        }

        // the original glow values, before they were made easier to read
        static readonly Dictionary<string, (float strength, Color neon)> Original = new Dictionary<string, (float, Color)>
        {
            { "GunGlow", (4500f, new Color(1f, 1f, 1f)) }, { "GunTarget", (4500f, new Color(0f, 1f, 0.1397f)) },
            { "GunBulb", (13000f, new Color(0.8936f, 1f, 0f)) }, { "GunMax", (5.59f, new Color(0.5698f, 0f, 0.0033f)) },
            { "GloveTarget", (6500f, new Color(1f, 1f, 1f)) }, { "GloveBlocked", (6000f, new Color(1f, 1f, 1f)) },
        };

        static void VideoTool(string label, GameObject original, float fadeSpeed, List<(Renderer r, Material[] mats)> targets, (string name, int idx, float secs)[] timeline,
                              bool before, string variant, Camera cam, RenderTexture rt, Texture2D tex, Vector3 stage, List<Object> temp, StringBuilder sb)
        {
            string dir = $"Temp/ClaudeCommands/toolvideo/{variant}_{label}";
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);

            var copy = Object.Instantiate(original); copy.hideFlags = HideFlags.HideAndDontSave; temp.Add(copy);
            foreach (var mb in copy.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
            foreach (var lr in copy.GetComponentsInChildren<LineRenderer>(true)) lr.enabled = false;
            foreach (var ps in copy.GetComponentsInChildren<ParticleSystemRenderer>(true)) ps.enabled = false;
            copy.SetActive(true);
            copy.transform.SetPositionAndRotation(stage, Quaternion.identity);
            copy.transform.localScale = original.transform.lossyScale;

            // state materials: the real ones, or in-memory copies with the original values
            var matCopies = new Dictionary<Material, Material>();
            Material Pick(Material m)
            {
                if (m == null || !before || !Original.TryGetValue(m.name, out var o)) return m;
                if (!matCopies.TryGetValue(m, out var c))
                {
                    c = new Material(m) { name = m.name }; c.SetFloat("_GlowStrength", o.strength); c.SetColor("_NeonColor", o.neon);
                    matCopies[m] = c; temp.Add(c);
                }
                return c;
            }

            var origAll = original.GetComponentsInChildren<Transform>(true);
            var copyAll = copy.GetComponentsInChildren<Transform>(true);
            var parts = new List<(Renderer r, Material[] mats)>();
            foreach (var (r, mats) in targets)
            {
                if (r == null) continue;
                int i = System.Array.IndexOf(origAll, r.transform);
                var cr = i >= 0 && i < copyAll.Length ? copyAll[i].GetComponent<Renderer>() : null;
                if (cr != null) parts.Add((cr, mats.Select(Pick).ToArray()));
            }
            Transform openHand = copyAll.FirstOrDefault(t => t.name == "OpenHand"), closedHand = copyAll.FirstOrDefault(t => t.name == "ClosedHand");

            // each part starts in its resting look; faders take over from there
            foreach (var p in parts) if (p.mats[0] != null) p.r.sharedMaterial = new Material(p.mats[0]);
            var newF = parts.Select(p => new GlowFader(p.r)).ToList();
            var oldF = parts.Select(p => new OldGlowFader(p.r)).ToList();
            var shown = parts.Select(p => p.mats[0]).ToArray();

            var bounds = new Bounds(stage, Vector3.zero); bool any = false;
            foreach (var r in copy.GetComponentsInChildren<Renderer>(false).Where(x => x.enabled && (x is MeshRenderer || x is SkinnedMeshRenderer))) { if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds); }
            float size = Mathf.Max(bounds.extents.magnitude, 0.05f);
            Vector3 pivot = bounds.center;

            const float dt = 1f / 30f;
            int frame = 0; float clock = 0f;
            var tl = new StringBuilder();
            foreach (var (name, idx, secs) in timeline)
            {
                tl.AppendLine($"{clock:0.###} {name}");
                bool holding = name == "holding";
                if (openHand != null && closedHand != null && closedHand.gameObject.activeSelf != holding)
                {
                    // as UltraGlove does: the hand that appears continues from the other hand's current glow
                    Transform from = holding ? openHand : closedHand, to = holding ? closedHand : openHand;
                    if (!before)
                        for (int i = 0; i < parts.Count; i++)
                        {
                            if (!parts[i].r.transform.IsChildOf(to)) continue;
                            var src = parts.FirstOrDefault(p => p.r.name == parts[i].r.name && p.r.transform.IsChildOf(from)).r;
                            if (src != null) newF[i].StartFrom(src);
                        }
                    openHand.gameObject.SetActive(!holding); closedHand.gameObject.SetActive(holding);
                }
                for (float t = 0; t < secs; t += dt, clock += dt, frame++)
                {
                    for (int i = 0; i < parts.Count; i++)
                    {
                        var want = parts[i].mats[idx] != null ? parts[i].mats[idx] : shown[i];
                        shown[i] = want;
                        if (want == null) continue;
                        if (before) oldF[i].MoveTowards(want, fadeSpeed, dt); else newF[i].MoveTowards(want, before ? fadeSpeed : 6f, dt);
                    }
                    foreach (var gl in copy.GetComponentsInChildren<GlowLight>(true))
                    {
                        if (before) { gl.GetComponent<Light>().enabled = false; continue; }  // the original tools had no glow lights
                        gl.Refresh();
                    }
                    float yaw = Mathf.Sin(clock * 0.6f) * 18f;
                    Vector3 dirv = Quaternion.Euler(0f, yaw, 0f) * new Vector3(-0.9f, 0.45f, -1f).normalized;
                    Vector3 eye = pivot + dirv * size / Mathf.Tan(15f * Mathf.Deg2Rad) * 1.0f;
                    cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(pivot - eye));
                    cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
                    File.WriteAllBytes($"{dir}/f{frame:0000}.png", tex.EncodeToPNG());
                }
            }
            tl.AppendLine($"{clock:0.###} end");
            File.WriteAllText($"{dir}/timeline.txt", tl.ToString());
            cam.targetTexture = null;
            copy.SetActive(false);
            sb.AppendLine($"{variant} {label}: {frame} frames, {clock:0.0} s -> {dir}");
        }

        static string RelPath(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (var p = t; p != null; p = p.parent) { if (p == root) { parts.Reverse(); return string.Join("/", parts); } parts.Add(p.name); }
            return null;
        }

        static string Shot(Camera cam, RenderTexture rt, Texture2D tex, Vector3 target, Vector3 eye)
        {
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye));
            cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 256, 256), 0, 0); tex.Apply();
            float max = 0f, sum = 0f; int lit = 0;
            foreach (var p in tex.GetPixels())
            {
                float l = 0.2126f * p.r + 0.7152f * p.g + 0.0722f * p.b;
                if (l > max) max = l;
                if (l > 0.02f) { sum += l; lit++; }
            }
            return $"{max:0.##} / {(lit > 0 ? sum / lit : 0):0.##}";
        }
    }
}
