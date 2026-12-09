using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OutOfScale
{
    // Places every lamp of the working scene exactly where it is in the reference scene "OutOfScale Final Lit".
    //   Compare With Final Lit (Dry Run)   changes nothing; writes Temp/ClaudeCommands/LampPlacement.report
    //   Apply Final Lit Placement          backs up, moves matched lamps, creates MISSING ones, parks EXTRA ones in
    //                                      "== LAMPS ==/_Not in Final Lit" (disabled, nothing deleted), verifies, saves.
    //                                      Report: Temp/ClaudeCommands/LampPlacement.apply.report
    // Final Lit is only read (opened additively, closed without saving). Its file size and mtime are checked afterwards.
    // Lamps are found by prefab source and name, never by hierarchy path.
    public static class LampPlacementFromFinalLit
    {
        const string DryReportPath = "Temp/ClaudeCommands/LampPlacement.report";
        const string ApplyReportPath = "Temp/ClaudeCommands/LampPlacement.apply.report";
        const string WorkingScene = "Assets/Out of Scale/OutOfScale Final.unity";
        const string ReferenceScene = "Assets/Out of Scale/OutOfScale Final Lit.unity";
        const string LampsRootName = "== LAMPS ==";
        const string LightingRootName = "== LIGHTING ==";
        const string ExtraFolderName = "_Not in Final Lit";
        const string LightFolder = "Assets/Out of Scale/3D Assets/Light/";
        const string LmapPrefab = "Assets/Out of Scale/3D Assets/Lmap.prefab";
        const string HandLampFbx = "Assets/Out of Scale/3D Assets/HandLamp.fbx";
        const float PosTolerance = 0.001f;
        const float RotTolerance = 0.5f;      // degrees, hard limit in Apply (position is the real check)
        const float ScaleWarn = 0.01f;
        const float FarMeters = 5f;           // matched pairs further apart than this are flagged FAR

        // Lamp type per source file: old prefab/model in Final Lit and its working-scene equivalent.
        // The new prefabs are the ones LampPrefabSwap.cs swaps to (its Swaps dictionary).
        static readonly Dictionary<string, string> TypeOfFile = new Dictionary<string, string>
        {
            { "Chandelier.fbx", "Chandelier" }, { "Chandelier.prefab", "Chandelier" },
            { "WallLight.fbx", "WallLight" }, { "WallLight.prefab", "WallLight" },
            { "WallLightHang.fbx", "WallLightHang" }, { "WallLightHang (2).prefab", "WallLightHang" },
            { "BegLamp.fbx", "BegLamp" }, { "BegLamp.prefab", "BegLamp" },
            { "StandLmap.fbx", "StandLmap" }, { "StandLmap.prefab", "StandLmap" },
            { "Lmap.prefab", "Lmap" }, { "HandLamp.fbx", "Lmap" },
        };
        // Working-scene prefab for a type when the working scene has no lamp of that type to copy the source from
        static readonly Dictionary<string, string> NewPrefabOfType = new Dictionary<string, string>
        {
            { "Chandelier", LightFolder + "Chandelier.prefab" },
            { "WallLight", LightFolder + "WallLight.prefab" },
            { "WallLightHang", LightFolder + "WallLightHang (2).prefab" },
        };
        static readonly string[] DeskTypes = { "BegLamp", "StandLmap", "Lmap" };

        // ---------------------------------------------------------------- data

        class LightRec
        {
            public string relPath, name;
            public Matrix4x4 rel;                       // light relative to its lamp root
            public LightType type;
            public LightmapBakeType bake;
            public float intensity, range, spot, inner, bounce, shadowStrength, shadowBias, shadowNormalBias, shadowNear, colorTemp;
            public Color color;
            public LightShadows shadows;
            public int cullingMask, tier = -9;
            public bool useColorTemp, enabled, activeSelf;
            public LightRenderMode renderMode;
        }

        class LampRec
        {
            public GameObject go;                       // working scene only
            public string name, path, srcPath, srcFile, type, parentPath;
            public Matrix4x4 world;
            public Vector3 pos, scale;
            public Quaternion rot;
            public bool desk, interactive, active;
            public StaticEditorFlags flags;
            public List<LightRec> lights = new List<LightRec>();
            public List<string> childFlags = new List<string>();
        }

        class Pair { public LampRec lit, work; public float dist, angle, scaleDelta; }

        class Result
        {
            public List<LampRec> lit, work;
            public List<string> skipped = new List<string>();
            public List<Pair> pairs = new List<Pair>();
            public List<LampRec> missing = new List<LampRec>(), extra = new List<LampRec>();
            public List<string> errors = new List<string>();
            public string litFileCheck;
            public bool litFileUnchanged = true;
        }

        // ---------------------------------------------------------------- menus

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Placement/Compare With Final Lit (Dry Run)")]
        static void DryRunMenu()
        {
            var sb = new StringBuilder();
            try
            {
                var r = Analyze(sb, out string fail);
                if (fail != null) sb.AppendLine("failed: " + fail);
                else
                {
                    ReportResult(sb, r, false);
                    sb.AppendLine(r.errors.Count > 0 ? "failed: see errors, Apply would refuse" : "done");
                }
            }
            catch (Exception e) { sb.AppendLine("exception: " + e); sb.AppendLine("failed: " + e.Message); }
            Write(DryReportPath, sb.ToString());
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Placement/Apply Final Lit Placement")]
        static void ApplyMenu()
        {
            var sb = new StringBuilder();
            try { sb.AppendLine(DoApply(sb)); }
            catch (Exception e) { sb.AppendLine("exception: " + e); sb.AppendLine("failed: " + e.Message); }
            Write(ApplyReportPath, sb.ToString());
        }

        // ---------------------------------------------------------------- analysis

        static Result Analyze(StringBuilder sb, out string fail)
        {
            fail = null;
            var r = new Result();
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) { fail = "the editor is in play mode"; return r; }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) { fail = "the editor is compiling or importing, try again in a moment"; return r; }
            if (PrefabStageUtility.GetCurrentPrefabStage() != null) { fail = "a prefab stage is open, close it first"; return r; }
            Scene working = SceneManager.GetActiveScene();
            if (working.path != WorkingScene) { fail = $"active scene is '{working.path}', expected '{WorkingScene}'"; return r; }
            if (!File.Exists(ReferenceScene)) { fail = $"missing {ReferenceScene}"; return r; }

            sb.AppendLine($"Working scene: {working.path}  dirty={working.isDirty}");
            sb.AppendLine($"Reference scene: {ReferenceScene}");

            r.lit = ReadReferenceScene(r, out string litFail);
            if (litFail != null) { fail = litFail; return r; }
            r.work = ReadLamps(working, true, r.skipped, "working");

            Match(r);
            return r;
        }

        // Opens Final Lit additively, reads it, closes it without saving, checks the file did not change.
        static List<LampRec> ReadReferenceScene(Result r, out string fail)
        {
            fail = null;
            var info = new FileInfo(ReferenceScene);
            long size0 = info.Length;
            DateTime time0 = info.LastWriteTimeUtc;

            Scene lit = SceneManager.GetSceneByPath(ReferenceScene);
            bool wasOpen = lit.IsValid() && lit.isLoaded;
            List<LampRec> list = null;
            try
            {
                if (!wasOpen) lit = EditorSceneManager.OpenScene(ReferenceScene, OpenSceneMode.Additive);
                if (!lit.IsValid() || !lit.isLoaded) { fail = "could not load Final Lit"; return null; }
                list = ReadLamps(lit, false, r.skipped, "Final Lit");
            }
            finally
            {
                if (!wasOpen && lit.IsValid()) EditorSceneManager.CloseScene(lit, true);
            }

            info.Refresh();
            var after = new FileInfo(ReferenceScene);
            r.litFileUnchanged = after.Length == size0 && after.LastWriteTimeUtc == time0;
            r.litFileCheck = $"Final Lit file before: {size0} bytes, {time0:O}; after: {after.Length} bytes, {after.LastWriteTimeUtc:O}; scene was {(wasOpen ? "already open (left open)" : "opened additively and closed without saving")}";
            if (!r.litFileUnchanged) r.errors.Add("FINAL LIT FILE CHANGED ON DISK (size or mtime differ)");
            return list;
        }

        static bool IsLampSource(string p) =>
            !string.IsNullOrEmpty(p) && (p.StartsWith(LightFolder) || p == LmapPrefab || p == HandLampFbx);

        static string TypeOf(string srcPath)
        {
            string file = Path.GetFileName(srcPath);
            return TypeOfFile.TryGetValue(file, out string t) ? t : Path.GetFileNameWithoutExtension(file);
        }

        static List<LampRec> ReadLamps(Scene scene, bool keepObjects, List<string> skipped, string label)
        {
            var list = new List<LampRec>();
            foreach (Transform t in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)))
            {
                GameObject go = t.gameObject;
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                string src = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                if (!IsLampSource(src)) continue;
                if (PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go)
                {
                    GameObject outer = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
                    string outerSrc = outer ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(outer) : "";
                    if (!IsLampSource(outerSrc))
                        skipped.Add($"{label}: {PathOf(t)} ({Path.GetFileName(src)}) is nested inside another prefab ({Path.GetFileName(outerSrc)}), not treated as a lamp");
                    continue;
                }

                var rec = new LampRec
                {
                    go = keepObjects ? go : null,
                    name = go.name,
                    path = PathOf(t),
                    srcPath = src,
                    srcFile = Path.GetFileName(src),
                    type = TypeOf(src),
                    world = t.localToWorldMatrix,
                    pos = t.position,
                    rot = t.rotation,
                    scale = t.lossyScale,
                    active = go.activeSelf,
                    flags = GameObjectUtility.GetStaticEditorFlags(go),
                    parentPath = t.parent ? PathOf(t.parent) : "",
                };
                rec.desk = DeskTypes.Contains(rec.type);
                bool interactiveFolder = false;
                for (Transform p = t.parent; p != null; p = p.parent)
                    if (p.name.IndexOf("Interactive", StringComparison.OrdinalIgnoreCase) >= 0) interactiveFolder = true;
                foreach (var c in t.GetComponentsInChildren<Transform>(true))
                    rec.childFlags.Add($"{RelPath(t, c)}|{(int)GameObjectUtility.GetStaticEditorFlags(c.gameObject)}");

                Matrix4x4 toLamp = t.worldToLocalMatrix;
                foreach (var l in t.GetComponentsInChildren<Light>(true))
                    rec.lights.Add(ReadLight(l, t, toLamp));
                rec.interactive = rec.desk || interactiveFolder || (keepObjects && rec.lights.Count > 0);
                list.Add(rec);
            }
            return list;
        }

        static LightRec ReadLight(Light l, Transform lamp, Matrix4x4 lampWorldToLocal)
        {
            var data = l.GetComponent<UniversalAdditionalLightData>();
            int tier = -9;
            if (data != null)
            {
                var p = new SerializedObject(data).FindProperty("m_AdditionalLightsShadowResolutionTier");
                if (p != null) tier = p.intValue;
            }
            return new LightRec
            {
                relPath = RelPath(lamp, l.transform),
                name = l.name,
                rel = lampWorldToLocal * l.transform.localToWorldMatrix,
                type = l.type,
                bake = l.lightmapBakeType,
                intensity = l.intensity,
                range = l.range,
                spot = l.spotAngle,
                inner = l.innerSpotAngle,
                bounce = l.bounceIntensity,
                shadowStrength = l.shadowStrength,
                shadowBias = l.shadowBias,
                shadowNormalBias = l.shadowNormalBias,
                shadowNear = l.shadowNearPlane,
                colorTemp = l.colorTemperature,
                color = l.color,
                shadows = l.shadows,
                cullingMask = l.cullingMask,
                useColorTemp = l.useColorTemperature,
                enabled = l.enabled,
                activeSelf = l.gameObject.activeSelf,
                renderMode = l.renderMode,
                tier = tier,
            };
        }

        // ---------------------------------------------------------------- matching

        static void Match(Result r)
        {
            foreach (string type in r.lit.Select(l => l.type).Concat(r.work.Select(l => l.type)).Distinct().OrderBy(s => s))
            {
                var L = r.lit.Where(l => l.type == type).ToList();
                var W = r.work.Where(l => l.type == type).ToList();
                var usedL = new HashSet<LampRec>();
                var usedW = new HashSet<LampRec>();
                if (L.Count > 0 && W.Count > 0)
                {
                    // cost = distance plus a tiny penalty for a different name (tie-breaker for lamps sharing a spot)
                    var cost = new double[L.Count, W.Count];
                    for (int i = 0; i < L.Count; i++)
                        for (int j = 0; j < W.Count; j++)
                            cost[i, j] = Vector3.Distance(L[i].pos, W[j].pos) + 0.0005 * NameMismatch(L[i].name, W[j].name);
                    foreach (var (i, j) in Assign(cost, L.Count, W.Count))
                    {
                        usedL.Add(L[i]);
                        usedW.Add(W[j]);
                        var ds = L[i].scale - W[j].scale;
                        r.pairs.Add(new Pair
                        {
                            lit = L[i],
                            work = W[j],
                            dist = Vector3.Distance(L[i].pos, W[j].pos),
                            angle = Quaternion.Angle(L[i].rot, W[j].rot),
                            scaleDelta = Mathf.Max(Mathf.Abs(ds.x), Mathf.Abs(ds.y), Mathf.Abs(ds.z)),
                        });
                    }
                }
                r.missing.AddRange(L.Where(l => !usedL.Contains(l)));
                r.extra.AddRange(W.Where(l => !usedW.Contains(l)));
            }
        }

        static int NameMismatch(string a, string b)
        {
            if (a == b) return 0;
            return Strip(a) == Strip(b) ? 1 : 2;
        }

        static string Strip(string s)
        {
            int i = s.LastIndexOf(" (", StringComparison.Ordinal);
            if (i > 0 && s.EndsWith(")") && int.TryParse(s.Substring(i + 2, s.Length - i - 3), out _)) return s.Substring(0, i);
            return s;
        }

        // Minimum total cost one-to-one assignment (Hungarian). Returns min(n, m) pairs.
        static List<(int, int)> Assign(double[,] cost, int n, int m)
        {
            bool transpose = n > m;
            int rows = transpose ? m : n, cols = transpose ? n : m;
            double C(int i, int j) => transpose ? cost[j, i] : cost[i, j];

            var u = new double[rows + 1];
            var v = new double[cols + 1];
            var p = new int[cols + 1];
            var way = new int[cols + 1];
            for (int i = 1; i <= rows; i++)
            {
                p[0] = i;
                int j0 = 0;
                var minv = Enumerable.Repeat(double.MaxValue, cols + 1).ToArray();
                var used = new bool[cols + 1];
                do
                {
                    used[j0] = true;
                    int i0 = p[j0], j1 = 0;
                    double delta = double.MaxValue;
                    for (int j = 1; j <= cols; j++)
                    {
                        if (used[j]) continue;
                        double cur = C(i0 - 1, j - 1) - u[i0] - v[j];
                        if (cur < minv[j]) { minv[j] = cur; way[j] = j0; }
                        if (minv[j] < delta) { delta = minv[j]; j1 = j; }
                    }
                    for (int j = 0; j <= cols; j++)
                    {
                        if (used[j]) { u[p[j]] += delta; v[j] -= delta; }
                        else minv[j] -= delta;
                    }
                    j0 = j1;
                } while (p[j0] != 0);
                do { int j1 = way[j0]; p[j0] = p[j1]; j0 = j1; } while (j0 != 0);
            }
            var result = new List<(int, int)>();
            for (int j = 1; j <= cols; j++)
                if (p[j] != 0) result.Add(transpose ? (j - 1, p[j] - 1) : (p[j] - 1, j - 1));
            return result;
        }

        // ---------------------------------------------------------------- light comparison

        // null when the lights are the same
        static string CompareLights(List<LightRec> lit, List<LightRec> work)
        {
            if (lit.Count != work.Count) return $"light count {lit.Count} (Final Lit) vs {work.Count} (working)";
            var a = lit.OrderBy(x => x.relPath).ThenBy(x => x.rel.GetColumn(3).x).ToList();
            var b = work.OrderBy(x => x.relPath).ThenBy(x => x.rel.GetColumn(3).x).ToList();
            var diffs = new List<string>();
            for (int i = 0; i < a.Count; i++)
            {
                var x = a[i]; var y = b[i];
                string tag = a.Count > 1 ? $"[{i}] " : "";
                if (x.type != y.type) diffs.Add($"{tag}type {x.type} vs {y.type}");
                if (x.bake != y.bake) diffs.Add($"{tag}bake {x.bake} vs {y.bake}");
                if (Mathf.Abs(x.intensity - y.intensity) > 0.001f) diffs.Add($"{tag}intensity {x.intensity:0.###} vs {y.intensity:0.###}");
                if (Mathf.Abs(x.range - y.range) > 0.001f) diffs.Add($"{tag}range {x.range:0.###} vs {y.range:0.###}");
                if (Mathf.Abs(x.color.r - y.color.r) + Mathf.Abs(x.color.g - y.color.g) + Mathf.Abs(x.color.b - y.color.b) > 0.004f)
                    diffs.Add($"{tag}color {x.color} vs {y.color}");
                if (Vector3.Distance(x.rel.GetColumn(3), y.rel.GetColumn(3)) > 0.002f)
                    diffs.Add($"{tag}offset {(Vector3)x.rel.GetColumn(3):F3} vs {(Vector3)y.rel.GetColumn(3):F3}");
                if (x.shadows != y.shadows) diffs.Add($"{tag}shadows {x.shadows} vs {y.shadows}");
            }
            return diffs.Count == 0 ? null : string.Join("; ", diffs);
        }

        // ---------------------------------------------------------------- report

        static void ReportResult(StringBuilder sb, Result r, bool applying)
        {
            sb.AppendLine(r.litFileCheck);
            sb.AppendLine(r.litFileUnchanged ? "Final Lit file unchanged: YES (size and mtime equal)" : "Final Lit file unchanged: NO !!!");
            foreach (string s in r.skipped) sb.AppendLine("NOTE: " + s);

            sb.AppendLine("\nCOUNTS PER TYPE (lamps / of those with lights, lights total)");
            sb.AppendLine("  type             FinalLit        working");
            foreach (string type in r.lit.Select(l => l.type).Concat(r.work.Select(l => l.type)).Distinct().OrderBy(s => s))
            {
                var L = r.lit.Where(l => l.type == type).ToList();
                var W = r.work.Where(l => l.type == type).ToList();
                sb.AppendLine($"  {type,-15}  {L.Count,3} / {L.Count(l => l.lights.Count > 0),3}, {L.Sum(l => l.lights.Count),3}   {W.Count,3} / {W.Count(l => l.lights.Count > 0),3}, {W.Sum(l => l.lights.Count),3}");
            }
            sb.AppendLine($"  TOTAL            {r.lit.Count,3}              {r.work.Count,3}");

            sb.AppendLine("\nMATCHED PAIRS (Final Lit name -> working name | position delta m | rotation delta deg | scale delta)");
            int far = 0, moved = 0;
            foreach (var p in r.pairs.OrderBy(p => p.lit.type).ThenByDescending(p => p.dist))
            {
                bool isFar = p.dist > FarMeters;
                if (isFar) far++;
                if (p.dist > PosTolerance || p.angle > 0.01f || p.scaleDelta > 0.0005f) moved++;
                sb.AppendLine($"- [{p.lit.type}] {p.lit.name} -> {p.work.name} | {p.dist:F4} | {p.angle:F3} | {p.scaleDelta:F4}{(isFar ? " | FAR" : "")}{(p.work.name != p.lit.name ? " | name differs" : "")}  work: {p.work.path}");
            }
            if (r.pairs.Count == 0) sb.AppendLine("  (none)");

            sb.AppendLine("\nMISSING in working scene (in Final Lit only)");
            foreach (var l in r.missing)
                sb.AppendLine($"- [{l.type}] {l.name} at {l.pos:F3} src {l.srcFile}{(l.desk || l.interactive ? $"  interactive/desk, {l.lights.Count} light(s) to copy" : "")}  lit: {l.path}");
            if (r.missing.Count == 0) sb.AppendLine("  (none)");

            sb.AppendLine("\nEXTRA in working scene (not in Final Lit)");
            foreach (var l in r.extra)
                sb.AppendLine($"- [{l.type}] {l.name} at {l.pos:F3} src {l.srcFile}  work: {l.path}");
            if (r.extra.Count == 0) sb.AppendLine("  (none)");

            sb.AppendLine("\nDESK / INTERACTIVE LAMP LIGHTS (Final Lit vs working)");
            int lightDiffs = 0, lightPairs = 0;
            foreach (var p in r.pairs.Where(p => p.lit.interactive || p.work.interactive || p.work.lights.Count > 0))
            {
                lightPairs++;
                string d = CompareLights(p.lit.lights, p.work.lights);
                if (d != null) lightDiffs++;
                sb.AppendLine($"- [{p.lit.type}] {p.lit.name} -> {p.work.name}: {(d == null ? "same" : "DIFFER: " + d)}");
            }
            if (lightPairs == 0) sb.AppendLine("  (none)");
            int removedByDesign = r.pairs.Where(p => !(p.lit.interactive || p.work.interactive || p.work.lights.Count > 0)).Sum(p => p.lit.lights.Count);
            sb.AppendLine($"  (non-interactive matched lamps carry {removedByDesign} light(s) in Final Lit and none in the working scene: expected, the new prefabs are light-less)");

            sb.AppendLine("\nERRORS");
            foreach (string s in r.errors) sb.AppendLine("- " + s);
            if (r.errors.Count == 0) sb.AppendLine("  (none)");

            sb.AppendLine($"\nSUMMARY: Final Lit {r.lit.Count} lamps, working {r.work.Count} lamps, matched {r.pairs.Count} ({moved} differ from Final Lit, {far} FAR > {FarMeters:0} m), MISSING {r.missing.Count}, EXTRA {r.extra.Count}, desk/interactive light differences {lightDiffs}/{lightPairs}, Final Lit file unchanged: {(r.litFileUnchanged ? "yes" : "NO")}");
        }

        // ---------------------------------------------------------------- apply

        class NewLamp { public LampRec lit; public string prefabPath; public Transform parent; public LampRec template; public bool copyLights; }

        static string DoApply(StringBuilder sb)
        {
            sb.AppendLine("MODE: APPLY FINAL LIT PLACEMENT");
            var r = Analyze(sb, out string fail);
            if (fail != null) return "failed: " + fail;
            Scene scene = SceneManager.GetActiveScene();

            // plan the MISSING lamps before touching anything
            var newLamps = new List<NewLamp>();
            Transform lampsRoot = FindAnywhere(scene, LampsRootName);
            if (lampsRoot == null)
            {
                Transform lighting = FindAnywhere(scene, LightingRootName);
                lampsRoot = lighting ? lighting.Cast<Transform>().FirstOrDefault(c => c.name == "Lamps") : null;
            }
            foreach (var m in r.missing)
            {
                var nl = new NewLamp { lit = m, copyLights = m.desk || m.interactive };
                var sameType = r.pairs.Where(p => p.work.type == m.type && p.work.go != null && !IsUnder(p.work.go.transform, ExtraFolderName)).Select(p => p.work).ToList();
                var sameClass = sameType.Where(w => w.interactive == m.interactive).ToList();
                if (sameClass.Count == 0) sameClass = sameType;
                if (sameClass.Count == 0) sameClass = r.work.Where(w => w.type == m.type && !r.extra.Contains(w)).ToList();
                nl.template = sameClass.FirstOrDefault();
                string src = sameClass.GroupBy(w => w.srcPath).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
                if (src == null && NewPrefabOfType.TryGetValue(m.type, out string np)) src = np;
                if (src == null) src = m.srcPath;
                nl.prefabPath = src;
                if (AssetDatabase.LoadAssetAtPath<GameObject>(src) == null) { r.errors.Add($"MISSING {m.name}: prefab/model '{src}' not found"); continue; }
                var parentGroup = sameClass.Where(w => w.go != null && w.go.transform.parent != null).GroupBy(w => w.go.transform.parent).OrderByDescending(g => g.Count()).FirstOrDefault();
                nl.parent = parentGroup != null ? parentGroup.Key : lampsRoot;
                if (nl.parent == null) { r.errors.Add($"MISSING {m.name}: no folder found to put it in"); continue; }
                newLamps.Add(nl);
            }
            if (r.extra.Count > 0 && lampsRoot == null) r.errors.Add($"EXTRA lamps exist but no '{LampsRootName}' (or '{LightingRootName}/Lamps') found for the '{ExtraFolderName}' folder");
            if (r.work.Count == 0) r.errors.Add("no lamps found in the working scene");
            if (r.lit.Count == 0) r.errors.Add("no lamps found in Final Lit");

            ReportResult(sb, r, true);
            if (r.errors.Count > 0) return $"failed: {r.errors.Count} error(s), nothing changed";

            // backup including unsaved edits
            string backupFail = MakeBackup(scene, sb, out string backupFile);
            if (backupFail != null) return "failed: " + backupFail;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Lamp Placement From Final Lit");

            var errors = new List<string>();
            var warnings = new List<string>();
            var allLightsBefore = AllLights(scene);
            int lightsBefore = allLightsBefore.Count;
            var lampLightSet = new HashSet<Light>(r.work.SelectMany(w => w.go.GetComponentsInChildren<Light>(true)));
            var protectedLights = allLightsBefore.Where(l => !lampLightSet.Contains(l))
                .Select(l => (l, pos: l.transform.position, intensity: l.intensity, enabled: l.enabled)).ToList();
            int moved = 0, parked = 0, created = 0, lightsAdded = 0, expectedAdded = 0;

            try
            {
                // 1. matched lamps
                foreach (var p in r.pairs)
                {
                    Transform t = p.work.go.transform;
                    if (!NeedsMove(t, p.lit.world)) continue;
                    Undo.RecordObject(t, "Lamp Placement");
                    SetWorldMatrix(t, p.lit.world);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                    moved++;
                }

                // 2. EXTRA lamps go into a disabled folder, world transform kept
                if (r.extra.Count > 0)
                {
                    Transform folder = lampsRoot.Cast<Transform>().FirstOrDefault(c => c.name == ExtraFolderName);
                    if (folder == null)
                    {
                        var fg = new GameObject(ExtraFolderName);
                        Undo.RegisterCreatedObjectUndo(fg, "Lamp Placement");
                        Undo.SetTransformParent(fg.transform, lampsRoot, "Lamp Placement");
                        fg.transform.localPosition = Vector3.zero;
                        fg.transform.localRotation = Quaternion.identity;
                        fg.transform.localScale = Vector3.one;
                        folder = fg.transform;
                    }
                    if (folder.gameObject.activeSelf)
                    {
                        Undo.RecordObject(folder.gameObject, "Lamp Placement");
                        folder.gameObject.SetActive(false);
                    }
                    foreach (var e in r.extra)
                    {
                        Transform t = e.go.transform;
                        if (t.parent == folder) continue;
                        Matrix4x4 world = t.localToWorldMatrix;
                        Undo.SetTransformParent(t, folder, "Lamp Placement");
                        Undo.RecordObject(t, "Lamp Placement");
                        SetWorldMatrix(t, world);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                        parked++;
                    }
                }

                // 3. MISSING lamps
                var createdObjects = new List<(NewLamp nl, GameObject go)>();
                foreach (var nl in newLamps)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(nl.prefabPath);
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                    Undo.RegisterCreatedObjectUndo(go, "Lamp Placement");
                    go.name = nl.lit.name;
                    Undo.SetTransformParent(go.transform, nl.parent, "Lamp Placement");
                    SetWorldMatrix(go.transform, nl.lit.world);
                    if (!nl.lit.active) go.SetActive(false);

                    if (!nl.copyLights && nl.template != null) CopyStaticFlags(nl.template, go);
                    if (nl.copyLights)
                    {
                        int before = go.GetComponentsInChildren<Light>(true).Length;
                        CopyLights(nl.lit, go);
                        int after = go.GetComponentsInChildren<Light>(true).Length;
                        lightsAdded += after;      // all lights now in the new lamp
                        expectedAdded += nl.lit.lights.Count;
                        if (after != nl.lit.lights.Count) errors.Add($"new lamp {go.name}: has {after} lights, Final Lit has {nl.lit.lights.Count} (prefab already had {before})");
                    }
                    else
                    {
                        int after = go.GetComponentsInChildren<Light>(true).Length;
                        lightsAdded += after;
                        if (after != 0) errors.Add($"new lamp {go.name}: light-less prefab '{nl.prefabPath}' contains {after} light(s)");
                    }
                    createdObjects.Add((nl, go));
                    created++;
                }

                // 4. verify
                Physics.SyncTransforms();
                foreach (var p in r.pairs)
                    VerifyWorld(p.work.go, p.lit, errors, warnings);
                foreach (var (nl, go) in createdObjects)
                    VerifyWorld(go, nl.lit, errors, warnings);
                foreach (var e in r.extra)
                {
                    Vector3 d = e.go.transform.position - e.pos;
                    if (d.magnitude > PosTolerance) errors.Add($"EXTRA {e.name}: world position changed by {d.magnitude:F4} m while parking");
                }
                int lightsAfter = AllLights(scene).Count;
                if (lightsAfter != lightsBefore + expectedAdded)
                    errors.Add($"light count {lightsAfter}, expected {lightsBefore} + {expectedAdded} = {lightsBefore + expectedAdded}");
                foreach (var (l, pos, intensity, enabled) in protectedLights)
                {
                    if (l == null) { errors.Add("a light outside the lamps was destroyed"); continue; }
                    if (Vector3.Distance(l.transform.position, pos) > 1e-4f || !Mathf.Approximately(l.intensity, intensity) || l.enabled != enabled)
                        errors.Add($"light outside the lamps changed: {PathOf(l.transform)}");
                }
            }
            catch (Exception e) { errors.Add("exception: " + e); }

            sb.AppendLine();
            sb.AppendLine($"APPLY RESULT: moved {moved} lamps, parked {parked} EXTRA lamps, created {created} MISSING lamps, lights in new lamps {lightsAdded}");
            foreach (string w in warnings) sb.AppendLine("WARN: " + w);

            if (errors.Count > 0)
            {
                Undo.RevertAllDownToGroup(group);
                sb.AppendLine("\nERRORS (everything undone via Undo, scene NOT saved):");
                foreach (string e in errors) sb.AppendLine("  " + e);
                return $"failed: {errors.Count} error(s), changes undone, scene not saved (backup: {backupFile})";
            }

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine(saved ? $"{scene.name}: marked dirty and saved" : $"{scene.name}: SaveScene returned false");
            sb.AppendLine($"Verified: every lamp's world position within {PosTolerance} m of Final Lit, light count {lightsBefore} -> {lightsBefore + expectedAdded}, lights outside the lamps untouched.");
            sb.AppendLine($"One Undo group \"Lamp Placement From Final Lit\" (backup: {backupFile}).");
            return saved ? "done: saved" : "failed: scene save returned false";
        }

        static bool NeedsMove(Transform t, Matrix4x4 world)
        {
            Matrix4x4 now = t.localToWorldMatrix;
            for (int i = 0; i < 16; i++)
                if (Mathf.Abs(now[i] - world[i]) > 1e-5f) return true;
            return false;
        }

        // Sets the transform so its world matrix equals `world`. The local transform comes from the parent's
        // worldToLocalMatrix, so a parent with non-uniform scale is handled (position and orientation exact).
        static void SetWorldMatrix(Transform t, Matrix4x4 world)
        {
            Matrix4x4 local = t.parent ? t.parent.worldToLocalMatrix * world : world;
            Vector3 c0 = local.GetColumn(0), c1 = local.GetColumn(1), c2 = local.GetColumn(2);
            float sx = c0.magnitude, sy = c1.magnitude, sz = c2.magnitude;
            if (local.determinant < 0) sx = -sx;
            t.localPosition = local.GetColumn(3);
            if (sy > 1e-8f && sz > 1e-8f) t.localRotation = Quaternion.LookRotation(c2 / sz, c1 / sy);
            t.localScale = new Vector3(sx, sy, sz);
        }

        static void VerifyWorld(GameObject go, LampRec lit, List<string> errors, List<string> warnings)
        {
            if (go == null) { errors.Add($"{lit.name}: object is gone"); return; }
            Transform t = go.transform;
            float dp = Vector3.Distance(t.position, lit.pos);
            float da = Quaternion.Angle(t.rotation, lit.rot);
            Vector3 ds = t.lossyScale - lit.scale;
            float dsm = Mathf.Max(Mathf.Abs(ds.x), Mathf.Abs(ds.y), Mathf.Abs(ds.z));
            if (dp > PosTolerance) errors.Add($"{go.name}: position off by {dp:F5} m (want {lit.pos:F4}, got {t.position:F4})");
            if (da > RotTolerance) errors.Add($"{go.name}: rotation off by {da:F3} deg");
            if (dsm > ScaleWarn) warnings.Add($"{go.name}: lossy scale differs from Final Lit by {dsm:F4} (parent scale/skew can make this unreachable)");
        }

        static void CopyStaticFlags(LampRec template, GameObject target)
        {
            foreach (string entry in template.childFlags)
            {
                int bar = entry.LastIndexOf('|');
                string rel = entry.Substring(0, bar);
                var flags = (StaticEditorFlags)int.Parse(entry.Substring(bar + 1));
                Transform t = rel.Length == 0 ? target.transform : target.transform.Find(rel);
                if (t == null || GameObjectUtility.GetStaticEditorFlags(t.gameObject) == flags) continue;
                Undo.RecordObject(t.gameObject, "Lamp Placement");
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags);
            }
        }

        static void CopyLights(LampRec lit, GameObject lamp)
        {
            var existing = lamp.GetComponentsInChildren<Light>(true).ToList();
            foreach (var rec in lit.lights)
            {
                Light l = existing.FirstOrDefault(x => RelPath(lamp.transform, x.transform) == rec.relPath);
                if (l != null) existing.Remove(l);
                else
                {
                    string parentPath = rec.relPath.Contains("/") ? rec.relPath.Substring(0, rec.relPath.LastIndexOf('/')) : "";
                    Transform parent = parentPath.Length == 0 ? lamp.transform : lamp.transform.Find(parentPath);
                    if (parent == null) parent = lamp.transform;
                    var go = new GameObject(rec.name);
                    Undo.RegisterCreatedObjectUndo(go, "Lamp Placement");
                    Undo.SetTransformParent(go.transform, parent, "Lamp Placement");
                    l = Undo.AddComponent<Light>(go);
                }
                Undo.RecordObject(l.gameObject, "Lamp Placement");
                Undo.RecordObject(l.transform, "Lamp Placement");
                Undo.RecordObject(l, "Lamp Placement");
                SetWorldMatrix(l.transform, lamp.transform.localToWorldMatrix * rec.rel);
                l.type = rec.type;
                l.lightmapBakeType = rec.bake;
                l.color = rec.color;
                l.intensity = rec.intensity;
                l.range = rec.range;
                l.spotAngle = rec.spot;
                l.innerSpotAngle = rec.inner;
                l.bounceIntensity = rec.bounce;
                l.shadows = rec.shadows;
                l.shadowStrength = rec.shadowStrength;
                l.shadowBias = rec.shadowBias;
                l.shadowNormalBias = rec.shadowNormalBias;
                l.shadowNearPlane = rec.shadowNear;
                l.cullingMask = rec.cullingMask;
                l.useColorTemperature = rec.useColorTemp;
                l.colorTemperature = rec.colorTemp;
                l.renderMode = rec.renderMode;
                l.enabled = rec.enabled;
                if (l.gameObject.activeSelf != rec.activeSelf) l.gameObject.SetActive(rec.activeSelf);
                if (rec.tier >= 0)
                {
                    var data = l.GetComponent<UniversalAdditionalLightData>() ?? Undo.AddComponent<UniversalAdditionalLightData>(l.gameObject);
                    var so = new SerializedObject(data);
                    var prop = so.FindProperty("m_AdditionalLightsShadowResolutionTier");
                    if (prop != null && prop.intValue != rec.tier) { prop.intValue = rec.tier; so.ApplyModifiedProperties(); }
                }
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
            }
        }

        // ---------------------------------------------------------------- helpers

        static List<Light> AllLights(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToList();

        static Transform FindAnywhere(Scene scene, string name)
        {
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t;
            return null;
        }

        static bool IsUnder(Transform t, string ancestorName)
        {
            for (Transform p = t.parent; p != null; p = p.parent) if (p.name == ancestorName) return true;
            return false;
        }

        static string RelPath(Transform root, Transform t)
        {
            if (t == root) return "";
            var names = new List<string>();
            for (; t != null && t != root; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static string MakeBackup(Scene scene, StringBuilder sb, out string backupFile)
        {
            const string tempAsset = "Assets/__lampplace_temp.unity";
            backupFile = $"Backups/OutOfScale Final before lamp placement {DateTime.Now:yyyyMMdd-HHmmss}.unity";
            Directory.CreateDirectory("Backups");
            try
            {
                if (!EditorSceneManager.SaveScene(scene, tempAsset, true) || !File.Exists(tempAsset))
                    return $"SaveScene(saveAsCopy) to '{tempAsset}' failed, nothing changed";
                File.Copy(tempAsset, backupFile, true);
            }
            catch (Exception e) { return $"backup failed: {e.Message}, nothing changed"; }
            finally
            {
                AssetDatabase.DeleteAsset(tempAsset);
                if (File.Exists(tempAsset)) File.Delete(tempAsset);
                if (File.Exists(tempAsset + ".meta")) File.Delete(tempAsset + ".meta");
            }
            long size = File.Exists(backupFile) ? new FileInfo(backupFile).Length : 0;
            if (size <= 0) return $"backup file '{backupFile}' is empty or missing, nothing changed";
            sb.AppendLine($"Backup (with unsaved edits): {backupFile}  {size / (1024 * 1024)} MB");
            return null;
        }

        static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            Debug.Log($"[LampPlacement] full report: {Path.GetFullPath(path)}\n{string.Join("\n", text.Split('\n').Take(8))}");
        }
    }
}
