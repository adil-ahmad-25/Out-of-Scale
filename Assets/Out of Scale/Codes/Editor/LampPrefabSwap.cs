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
    // Swaps the lamp models inside "== LIGHTING ==" for the emissive prefab variants and strips the real-time lights
    // they carried (the fill-compensation tool re-creates that light from RemovedLampLights.json).
    //   Lamp Swap/Dry Run                 changes nothing; writes the report (and RemovedLampLights.dryrun.json).
    //   Lamp Swap/Swap And Strip Lights   backs the scene up, swaps, reverts material overrides, removes lights, saves.
    // Report: Temp/ClaudeCommands/LampPrefabSwap.report. One Undo group.
    public static class LampPrefabSwap
    {
        const string ReportPath = "Temp/ClaudeCommands/LampPrefabSwap.report";
        const string JsonPath = "Temp/ClaudeCommands/RemovedLampLights.json";
        const string JsonTrialPath = "Temp/ClaudeCommands/RemovedLampLights.trial.json";
        const string JsonDryPath = "Temp/ClaudeCommands/RemovedLampLights.dryrun.json";
        const string RequiredScene = "Assets/Out of Scale/OutOfScale Final.unity";
        const string LightingRoot = "== LIGHTING ==";
        const string InteractiveName = "Interactive Lamps";
        const float Tolerance = 0.001f;

        const string Folder = "Assets/Out of Scale/3D Assets/Light/";
        static readonly Dictionary<string, string> Swaps = new Dictionary<string, string>
        {
            { Folder + "Chandelier.fbx", Folder + "Chandelier.prefab" },
            { Folder + "WallLight.fbx", Folder + "WallLight.prefab" },
            { Folder + "WallLightHang.fbx", Folder + "WallLightHang (2).prefab" },
        };

        // Lamps (by asset file name) whose lights always stay
        static readonly string[] KeepLampNames = { "Lmap", "BegLamp", "StandLmap" };
        // Groups whose lights always stay
        static readonly string[] KeepGroups = { "Room Fill Lights", "Moonlight Through Windows", "Moonlight (sky world only)", "Sky Town Glow" };

        // ---------------------------------------------------------------- json

        [Serializable]
        public class RemovedLightEntry
        {
            public string path;
            public string lampPath;
            public string lampSource;
            public int type;
            public Vector3 position;
            public Vector3 rotation;
            public Color color;
            public float intensity;
            public float range;
            public float spotAngle;
            public float innerSpotAngle;
            public float bounceIntensity;
            public int lightmapBakeType;
        }

        [Serializable]
        public class RemovedLightFile
        {
            public string scene;
            public List<RemovedLightEntry> lights = new List<RemovedLightEntry>();
        }

        // ---------------------------------------------------------------- plan

        class LampPlan
        {
            public GameObject go;
            public string path, srcPath, srcName, newPath;
            public Vector3 pos, scale;
            public Quaternion rot;
            public bool interactive;
            public int materialOverrides;
            public string name, sig;
            public Transform parent;
            public int sibling, plannedLights;
            public bool active;
        }

        class LightPlan
        {
            public Light light;
            public GameObject go;
            public string path, lampPath, lampSource;
            public GameObject lampGo;   // lamp root (paths can repeat: several lamps share a name)
            public bool deleteGo;
            public bool loose;
            public RemovedLightEntry entry;
        }

        class Plan
        {
            public Scene scene;
            public Transform root;
            public List<LampPlan> lamps = new List<LampPlan>();
            public List<LightPlan> removals = new List<LightPlan>();
            public List<string> keptInLamps = new List<string>();
            public List<string> keptElsewhere = new List<string>();   // directional lights not removed, etc.
            public Dictionary<string, int> keepReasons = new Dictionary<string, int>();
            public List<string> errors = new List<string>();
            public RemovedLightFile json = new RemovedLightFile();
            public List<string> dangling = new List<string>();
        }

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Swap/Dry Run")]
        static void DryRunMenu() => Run(Mode.DryRun);

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Swap/Swap And Strip Lights")]
        static void SwapMenu() => Run(Mode.Full);

        [MenuItem("Tools/Out of Scale/Lighting/Lamp Swap/Swap One Lamp (Trial)")]
        static void TrialMenu() => Run(Mode.Trial);

        enum Mode { DryRun, Full, Trial }

        static void Run(Mode mode)
        {
            var sb = new StringBuilder();
            try
            {
                string result = mode == Mode.DryRun ? DoDryRun(sb) : DoSwap(sb, mode == Mode.Trial);
                sb.AppendLine(result);
            }
            catch (Exception e)
            {
                sb.AppendLine($"exception: {e}");
                sb.AppendLine($"failed: {e.Message}");
            }
            Write(ReportPath, sb.ToString());
        }

        static string DoDryRun(StringBuilder sb)
        {
            sb.AppendLine("MODE: DRY RUN (nothing changed)");
            Plan plan = BuildPlan(sb, out string fail);
            if (fail != null) return "failed: " + fail;
            WriteJson(plan.json, JsonDryPath);
            ReportPlan(sb, plan, false);
            return plan.errors.Count > 0 ? $"failed: {plan.errors.Count} error(s) in plan, Swap would refuse" : "done";
        }

        static string DoSwap(StringBuilder sb, bool trial)
        {
            sb.AppendLine(trial ? "MODE: TRIAL (first planned lamp only)" : "MODE: SWAP AND STRIP LIGHTS");
            Plan plan = BuildPlan(sb, out string fail);
            if (fail != null) return "failed: " + fail;
            ReportPlan(sb, plan, true);
            if (plan.errors.Count > 0) return $"failed: {plan.errors.Count} error(s) in plan, nothing changed";
            if (plan.lamps.Count == 0) return "failed: no lamps found, nothing changed";

            var work = trial ? plan.lamps.Take(1).ToList() : plan.lamps;
            var looseRemovals = trial ? new List<LightPlan>() : plan.removals.Where(r => r.loose).ToList();
            string jsonPath = trial ? JsonTrialPath : JsonPath;

            // the json for this run
            var json = new RemovedLightFile { scene = plan.scene.path };
            if (trial && File.Exists(JsonTrialPath))
                json.lights.AddRange(JsonUtility.FromJson<RemovedLightFile>(File.ReadAllText(JsonTrialPath)).lights);
            if (!trial && File.Exists(JsonTrialPath))
            {
                var earlier = JsonUtility.FromJson<RemovedLightFile>(File.ReadAllText(JsonTrialPath));
                json.lights.AddRange(earlier.lights);
                sb.AppendLine($"Merged {earlier.lights.Count} lights from {JsonTrialPath}");
            }
            foreach (var l in work)
                json.lights.AddRange(plan.removals.Where(r => !r.loose && r.lampGo == l.go).Select(r => r.entry));
            json.lights.AddRange(looseRemovals.Select(r => r.entry));

            // 1. backup including unsaved edits
            string backupFail = MakeBackup(plan.scene, sb, out string backupFile);
            if (backupFail != null) return "failed: " + backupFail;

            // 2. json before anything is deleted
            WriteJson(json, jsonPath);
            sb.AppendLine($"Wrote {jsonPath} ({json.lights.Count} lights)");
            try { File.Copy(jsonPath, Path.ChangeExtension(backupFile, null) + "." + Path.GetFileName(jsonPath), true); }
            catch (Exception e) { sb.AppendLine($"  could not copy the json next to the backup: {e.Message}"); }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Lamp Prefab Swap");

            var errors = new List<string>();
            int reverted = 0, lightsRemoved = 0, lightsKept = 0, objectsDeleted = 0, componentsRemoved = 0;
            var perLamp = new List<string>();

            try
            {
                // 3. swap, materials, lights, lamp by lamp. Light references are re-found after each replace.
                var settings = new PrefabReplacingSettings
                {
                    changeRootNameToAssetName = false,
                    objectMatchMode = ObjectMatchMode.ByHierarchy,
                    prefabOverridesOptions = PrefabOverridesOptions.KeepAllPossibleOverrides,
                };
                foreach (var lamp in work)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(lamp.newPath);
                    PrefabUtility.ReplacePrefabAssetOfPrefabInstance(lamp.go, asset, settings, InteractionMode.UserAction);
                    if (lamp.go == null) { errors.Add($"{lamp.path}: lamp object was destroyed by the swap"); continue; }

                    string nowSrc = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(lamp.go);
                    if (nowSrc != lamp.newPath) errors.Add($"{lamp.path}: source is {nowSrc} after swap, expected {lamp.newPath}");

                    int r = RevertMaterialOverrides(lamp.go, lamp.path, errors);
                    reverted += r;

                    int removedHere = 0, keptHere = 0;
                    foreach (var l in lamp.go.GetComponentsInChildren<Light>(true).ToList())
                    {
                        string keep = KeepReason(l.transform, plan.root);
                        if (lamp.interactive || keep != null && keep != "outside " + LightingRoot) { keptHere++; continue; }
                        if (PrefabUtility.GetCorrespondingObjectFromSource(l) != null)
                        {
                            errors.Add($"{PathOf(l.transform)}: Light comes from a prefab asset, can't remove it");
                            continue;
                        }
                        if (RemoveLight(l)) objectsDeleted++; else componentsRemoved++;
                        removedHere++;
                    }
                    lightsRemoved += removedHere;
                    lightsKept += keptHere;
                    if (removedHere != lamp.plannedLights && !lamp.interactive)
                        errors.Add($"{lamp.path}: removed {removedHere} lights, plan said {lamp.plannedLights}");
                    perLamp.Add($"{lamp.path}: material overrides reverted {r}, lights removed {removedHere}, kept {keptHere}");
                }

                // loose lights outside the lamps (their references are not affected by the swap)
                foreach (var lp in looseRemovals)
                {
                    if (lp.light == null) { errors.Add($"{lp.path}: light already gone"); continue; }
                    if (RemoveLight(lp.light)) objectsDeleted++; else componentsRemoved++;
                    lightsRemoved++;
                }

                // verify nothing else about the lamps changed
                Physics.SyncTransforms();
                foreach (var lamp in work)
                {
                    if (lamp.go == null) continue;
                    Transform t = lamp.go.transform;
                    float dp = Vector3.Distance(t.position, lamp.pos);
                    float da = Quaternion.Angle(t.rotation, lamp.rot);
                    Vector3 ds = t.lossyScale - lamp.scale;
                    float dsm = Mathf.Max(Mathf.Abs(ds.x), Mathf.Abs(ds.y), Mathf.Abs(ds.z));
                    if (dp > Tolerance || da > Tolerance || dsm > Tolerance)
                        errors.Add($"{lamp.path}: MOVED pos {lamp.pos:F4} -> {t.position:F4} (d={dp:F5}), rot delta {da:F4} deg, scale delta {dsm:F5}");
                    if (lamp.go.name != lamp.name) errors.Add($"{lamp.path}: name changed to '{lamp.go.name}'");
                    if (t.parent != lamp.parent) errors.Add($"{lamp.path}: parent changed");
                    if (t.GetSiblingIndex() != lamp.sibling) errors.Add($"{lamp.path}: sibling index {lamp.sibling} -> {t.GetSiblingIndex()}");
                    if (lamp.go.activeSelf != lamp.active) errors.Add($"{lamp.path}: activeSelf {lamp.active} -> {lamp.go.activeSelf}");
                    string sig = Signature(lamp.go, null);
                    if (sig != lamp.sig) errors.Add($"{lamp.path}: hierarchy/components/static flags changed:\n{SigDiff(lamp.sig, sig)}");
                }
            }
            catch (Exception e)
            {
                errors.Add($"exception: {e}");
            }

            sb.AppendLine();
            sb.AppendLine("SWAP RESULT");
            foreach (string s in perLamp) sb.AppendLine("  " + s);
            sb.AppendLine($"Lamps swapped: {work.Count(l => l.go != null)} / {work.Count}");
            sb.AppendLine($"Material overrides reverted (renderers): {reverted}");
            sb.AppendLine($"Lights removed: {lightsRemoved} ({objectsDeleted} GameObjects deleted, {componentsRemoved} Light components removed from objects that stay), kept in lamps: {lightsKept}");

            if (errors.Count > 0)
            {
                Undo.RevertAllDownToGroup(group);
                try { File.Delete(jsonPath); } catch { }
                sb.AppendLine("\nERRORS (everything undone, json deleted, scene NOT saved):");
                foreach (string e in errors) sb.AppendLine("  " + e);
                return $"failed: {errors.Count} error(s), changes undone, scene not saved";
            }

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(plan.scene);
            bool saved = EditorSceneManager.SaveScene(plan.scene);
            sb.AppendLine(saved ? $"{plan.scene.name}: marked dirty and SAVED" : $"{plan.scene.name}: SaveScene returned false");
            sb.AppendLine("Verified per lamp: world position/rotation/scale (0.001), name, parent, sibling index, active state, hierarchy + components + static flags, materials equal the new prefab's.");
            sb.AppendLine($"One Undo group: \"Lamp Prefab Swap\" (Ctrl+Z reverts it; backup: {backupFile}).");
            return saved ? "done" : "failed: scene save returned false";
        }

        // true if the whole GameObject was deleted, false if only the Light component went
        static bool RemoveLight(Light l)
        {
            GameObject go = l.gameObject;
            bool onlyLight = go.transform.childCount == 0 && go.GetComponents<Component>()
                .All(c => c != null && (c is Transform || c is Light || c is UniversalAdditionalLightData));
            if (onlyLight && PrefabUtility.GetCorrespondingObjectFromSource(go) == null)
            {
                Undo.DestroyObjectImmediate(go);
                return true;
            }
            var data = go.GetComponent<UniversalAdditionalLightData>();
            if (data) Undo.DestroyObjectImmediate(data);
            Undo.DestroyObjectImmediate(l);
            return false;
        }

        // Child paths, static flags and component types (lights excluded), in hierarchy order
        static string Signature(GameObject lamp, HashSet<GameObject> skip)
        {
            var sb = new StringBuilder();
            foreach (var t in lamp.GetComponentsInChildren<Transform>(true))
            {
                if (skip != null && skip.Contains(t.gameObject)) continue;
                string rel = t == lamp.transform ? "." : PathOf(t).Substring(PathOf(lamp.transform).Length + 1);
                var types = t.GetComponents<Component>().Select(c => c == null ? "MISSING" : c.GetType().Name)
                    .Where(n => n != "Light" && n != "UniversalAdditionalLightData").OrderBy(n => n);
                sb.AppendLine($"{rel} | {(int)GameObjectUtility.GetStaticEditorFlags(t.gameObject)} | {string.Join(",", types)}");
            }
            return sb.ToString();
        }

        static string SigDiff(string before, string after)
        {
            var a = new HashSet<string>(before.Split('\n'));
            var b = new HashSet<string>(after.Split('\n'));
            return string.Join("\n", a.Except(b).Select(s => "    - " + s.Trim()).Concat(b.Except(a).Select(s => "    + " + s.Trim())).Take(12));
        }

        // ---------------------------------------------------------------- plan building

        static Plan BuildPlan(StringBuilder sb, out string fail)
        {
            fail = null;
            var plan = new Plan { scene = SceneManager.GetActiveScene() };
            Scene scene = plan.scene;
            sb.AppendLine($"Scene: {scene.path}  dirty={scene.isDirty}");
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) { fail = "the editor is in play mode"; return plan; }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) { fail = "the editor is compiling or importing, try again in a moment"; return plan; }
            if (PrefabStageUtility.GetCurrentPrefabStage() != null) { fail = "a prefab stage is open, close it first"; return plan; }
            if (!scene.IsValid() || !scene.isLoaded) { fail = "the active scene is not loaded"; return plan; }
            if (scene.path != RequiredScene) { fail = $"active scene is '{scene.path}', expected '{RequiredScene}'"; return plan; }

            foreach (var kv in Swaps)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(kv.Key) == null) { fail = $"missing source model {kv.Key}"; return plan; }
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(kv.Value);
                if (prefab == null) { fail = $"missing prefab {kv.Value}"; return plan; }
                if (prefab.GetComponentsInChildren<Light>(true).Length > 0)
                    plan.errors.Add($"{kv.Value} contains a Light component, it should have none");
            }

            plan.root = scene.GetRootGameObjects().Select(g => g.transform).FirstOrDefault(t => t.name == LightingRoot);
            if (plan.root == null) { fail = $"no root GameObject '{LightingRoot}'"; return plan; }

            // lamps: outermost swap-source instance roots under the lighting root
            var all = plan.root.GetComponentsInChildren<Transform>(true);
            foreach (var t in all)
            {
                if (!IsTarget(t.gameObject)) continue;
                bool nested = false;
                for (Transform p = t.parent; p != null && !nested; p = p.parent) nested = IsTarget(p.gameObject);
                if (nested) continue;
                string srcPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
                var lamp = new LampPlan
                {
                    go = t.gameObject,
                    path = PathOf(t),
                    srcPath = srcPath,
                    srcName = Path.GetFileName(srcPath),
                    newPath = Swaps[srcPath],
                    pos = t.position,
                    rot = t.rotation,
                    scale = t.lossyScale,
                    interactive = HasAncestorNamed(t, InteractiveName),
                };
                if (PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject) != t.gameObject)
                    plan.errors.Add($"{lamp.path}: lamp is nested inside another prefab instance, cannot swap it on its own");
                foreach (var rd in t.GetComponentsInChildren<Renderer>(true))
                    if (HasMaterialOverride(rd)) lamp.materialOverrides++;
                plan.lamps.Add(lamp);
            }
            var lampSet = new HashSet<GameObject>(plan.lamps.Select(l => l.go));

            // lights
            var lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToList();
            foreach (var l in lights)
            {
                string keep = KeepReason(l.transform, plan.root);
                LampPlan lamp = null;
                for (Transform p = l.transform; p != null; p = p.parent)
                    if (lampSet.Contains(p.gameObject)) { lamp = plan.lamps.First(x => x.go == p.gameObject); break; }

                if (lamp != null)
                {
                    if (lamp.interactive || keep != null && keep != "outside " + LightingRoot)
                    {
                        plan.keptInLamps.Add($"{PathOf(l.transform)}  (lamp {lamp.srcName}, {(lamp.interactive ? "interactive lamp" : keep)})");
                        Count(plan, lamp.interactive ? "interactive lamp" : keep);
                        continue;
                    }
                    AddRemoval(plan, l, lamp.path, lamp.srcName, false, lamp.go);
                }
                else if (keep != null)
                {
                    Count(plan, keep);
                }
                else if (l.type == LightType.Directional)
                {
                    plan.keptElsewhere.Add($"{PathOf(l.transform)}  directional, not removed (outside the spec's removal rules, check by hand)");
                    Count(plan, "directional (not removed)");
                }
                else
                {
                    AddRemoval(plan, l, "", "", true, null);
                }
            }

            foreach (var lp in plan.removals)
            {
                var l = lp.light;
                // a Light that belongs to the prefab asset itself can't be removed from an instance
                if (PrefabUtility.GetCorrespondingObjectFromSource(l) != null)
                    plan.errors.Add($"{lp.path}: Light comes from a prefab asset, it can't be removed from the instance");
                lp.entry = new RemovedLightEntry
                {
                    path = lp.path,
                    lampPath = lp.lampPath,
                    lampSource = lp.lampSource,
                    type = (int)l.type,
                    position = l.transform.position,
                    rotation = l.transform.eulerAngles,
                    color = l.color,
                    intensity = l.intensity,
                    range = l.range,
                    spotAngle = l.spotAngle,
                    innerSpotAngle = l.innerSpotAngle,
                    bounceIntensity = l.bounceIntensity,
                    lightmapBakeType = (int)l.lightmapBakeType,
                };
                plan.json.lights.Add(lp.entry);
            }
            plan.json.scene = scene.path;

            // snapshot of each lamp before the swap (everything except the lights that will go)
            foreach (var lamp in plan.lamps)
            {
                var skip = new HashSet<GameObject>(plan.removals.Where(r => r.deleteGo && r.lampGo == lamp.go).Select(r => r.go));
                lamp.plannedLights = plan.removals.Count(r => !r.loose && r.lampGo == lamp.go);
                lamp.name = lamp.go.name;
                lamp.parent = lamp.go.transform.parent;
                lamp.sibling = lamp.go.transform.GetSiblingIndex();
                lamp.active = lamp.go.activeSelf;
                lamp.sig = Signature(lamp.go, skip);
            }

            plan.dangling = FindDanglingReferences(plan);
            return plan;
        }

        static void AddRemoval(Plan plan, Light l, string lampPath, string lampSource, bool loose, GameObject lampGo)
        {
            GameObject go = l.gameObject;
            bool onlyLight = go.transform.childCount == 0 && go.GetComponents<Component>()
                .All(c => c != null && (c is Transform || c is Light || c is UniversalAdditionalLightData));
            bool added = PrefabUtility.GetCorrespondingObjectFromSource(go) == null;
            plan.removals.Add(new LightPlan
            {
                light = l,
                go = go,
                path = PathOf(go.transform),
                lampPath = lampPath,
                lampSource = lampSource,
                lampGo = lampGo,
                deleteGo = onlyLight && added,
                loose = loose,
            });
        }

        static void Count(Plan plan, string reason)
        {
            plan.keepReasons.TryGetValue(reason, out int n);
            plan.keepReasons[reason] = n + 1;
        }

        // Why a light stays regardless of lamp swapping, or null
        static string KeepReason(Transform t, Transform lightingRoot)
        {
            Transform top = t;
            while (top.parent != null) top = top.parent;
            if (top != lightingRoot) return "outside " + LightingRoot;
            for (Transform p = t; p != null; p = p.parent)
            {
                if (KeepGroups.Contains(p.name)) return "group " + p.name;
                if (p.name == InteractiveName) return "interactive lamp";
                if (PrefabUtility.IsAnyPrefabInstanceRoot(p.gameObject))
                {
                    string n = Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(p.gameObject));
                    if (KeepLampNames.Contains(n)) return "lamp " + n;
                }
            }
            return null;
        }

        static bool IsTarget(GameObject go) =>
            PrefabUtility.IsAnyPrefabInstanceRoot(go) && Swaps.ContainsKey(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go));

        static bool HasAncestorNamed(Transform t, string name)
        {
            for (Transform p = t.parent; p != null; p = p.parent) if (p.name == name) return true;
            return false;
        }

        static bool HasMaterialOverride(Renderer r)
        {
            var so = new SerializedObject(r);
            var arr = so.FindProperty("m_Materials");
            return arr != null && arr.prefabOverride;
        }

        // Reverts every overridden material slot, then checks each renderer's materials equal its source object's.
        // Returns the number of renderers that had an override reverted.
        static int RevertMaterialOverrides(GameObject lamp, string lampPath, List<string> errors)
        {
            int count = 0;
            foreach (var r in lamp.GetComponentsInChildren<Renderer>(true))
            {
                bool any = false;
                var so = new SerializedObject(r);
                var arr = so.FindProperty("m_Materials");
                if (arr != null)
                {
                    for (int i = 0; i < arr.arraySize; i++)
                    {
                        var el = so.FindProperty("m_Materials").GetArrayElementAtIndex(i);
                        if (!el.prefabOverride) continue;
                        PrefabUtility.RevertPropertyOverride(el, InteractionMode.UserAction);
                        so = new SerializedObject(r);
                        any = true;
                    }
                    if (so.FindProperty("m_Materials").prefabOverride)
                    {
                        PrefabUtility.RevertPropertyOverride(so.FindProperty("m_Materials"), InteractionMode.UserAction);
                        any = true;
                    }
                }
                if (any) count++;

                var src = PrefabUtility.GetCorrespondingObjectFromSource(r);
                if (src == null) continue;   // renderer added to the instance, nothing to compare with
                var mine = r.sharedMaterials;
                var theirs = src.sharedMaterials;
                bool same = mine.Length == theirs.Length;
                for (int i = 0; same && i < mine.Length; i++) same = mine[i] == theirs[i];
                if (!same) errors.Add($"{lampPath}: renderer {PathOf(r.transform)} materials differ from the prefab's after revert");
            }
            return count;
        }

        // Scene scripts holding a reference to something this tool removes
        static List<string> FindDanglingReferences(Plan plan)
        {
            var result = new List<string>();
            var lightSet = new HashSet<Light>(plan.removals.Select(r => r.light));
            var goSet = new HashSet<GameObject>(plan.removals.Where(r => r.deleteGo).Select(r => r.go));
            if (lightSet.Count == 0) return result;
            if (RenderSettings.sun != null && lightSet.Contains(RenderSettings.sun))
                result.Add($"RenderSettings.sun -> {PathOf(RenderSettings.sun.transform)}");

            foreach (var mb in plan.scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)))
            {
                if (mb == null || mb is UniversalAdditionalLightData) continue;
                if (goSet.Contains(mb.gameObject)) continue;
                var so = new SerializedObject(mb);
                var it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.propertyPath == "m_Script") continue;
                    Object o = it.objectReferenceValue;
                    if (o == null) continue;
                    bool hit = o is Light l ? lightSet.Contains(l)
                        : o is GameObject g ? goSet.Contains(g)
                        : o is Component c && goSet.Contains(c.gameObject);
                    if (hit)
                        result.Add($"{PathOf(mb.transform)} : {mb.GetType().Name}.{it.propertyPath} -> {PathOf(o is Component cc ? cc.transform : ((GameObject)o).transform)} ({o.GetType().Name})");
                }
            }
            return result;
        }

        // ---------------------------------------------------------------- backup

        static string MakeBackup(Scene scene, StringBuilder sb, out string backupFile)
        {
            const string tempAsset = "Assets/__LampSwapBackupTemp.unity";
            backupFile = $"Backups/OutOfScale Final before lamp swap {DateTime.Now:yyyyMMdd-HHmmss}.unity";
            Directory.CreateDirectory("Backups");
            try
            {
                if (!EditorSceneManager.SaveScene(scene, tempAsset, true) || !File.Exists(tempAsset))
                    return $"SaveScene(saveAsCopy) to '{tempAsset}' failed, nothing changed";
                File.Copy(tempAsset, backupFile, true);
            }
            catch (Exception e) { return $"backup failed: {e.Message}, nothing changed"; }
            finally { AssetDatabase.DeleteAsset(tempAsset); }

            long size = File.Exists(backupFile) ? new FileInfo(backupFile).Length : 0;
            if (size <= 0) return $"backup file '{backupFile}' is empty or missing, nothing changed";
            sb.AppendLine($"Backup (with unsaved edits): {backupFile}  {size / (1024 * 1024)} MB");
            sb.AppendLine(IsIgnored("Backups") ? "  Backups/ is listed in .gitignore" : "  NOTE: Backups/ is NOT in .gitignore");
            return null;
        }

        static bool IsIgnored(string folder)
        {
            if (!File.Exists(".gitignore")) return false;
            return File.ReadAllLines(".gitignore").Select(s => s.Trim()).Any(s => s.TrimStart('/').TrimEnd('/').Equals(folder, StringComparison.OrdinalIgnoreCase));
        }

        // ---------------------------------------------------------------- report

        static void ReportPlan(StringBuilder sb, Plan plan, bool applying)
        {
            string verb = applying ? "" : "would be ";
            sb.AppendLine($"Lighting root: {PathOf(plan.root)}");

            sb.AppendLine("\nCOUNTS PER SOURCE");
            foreach (string src in Swaps.Keys)
            {
                string name = Path.GetFileName(src);
                var ls = plan.lamps.Where(l => l.srcPath == src).ToList();
                int removed = plan.removals.Count(r => !r.loose && r.lampSource == name);
                int kept = plan.keptInLamps.Count(k => k.Contains($"(lamp {name},"));
                sb.AppendLine($"  {name}: found {ls.Count}, {verb}swapped {ls.Count}, lights {verb}removed {removed}, lights kept {kept}");
            }
            sb.AppendLine($"  Total lamps {plan.lamps.Count}; lights {verb}removed: {plan.removals.Count} ({plan.removals.Count(r => !r.loose)} in lamps, {plan.removals.Count(r => r.loose)} loose)");
            sb.AppendLine($"  Material overrides on lamp renderers right now (Swap reverts them after replacing): {plan.lamps.Sum(l => l.materialOverrides)}");

            sb.AppendLine("\nLAMPS");
            foreach (var l in plan.lamps)
            {
                int removed = plan.removals.Count(r => !r.loose && r.lampGo == l.go);
                sb.AppendLine($"- {l.path}  {l.srcName} -> {Path.GetFileName(l.newPath)}  world {l.pos:F3}  lights {verb}removed {removed}{(l.interactive ? ", INTERACTIVE (lights kept)" : "")}");
            }

            sb.AppendLine("\nKEPT LIGHTS INSIDE SWAPPED LAMPS");
            foreach (string s in plan.keptInLamps) sb.AppendLine("- " + s);
            if (plan.keptInLamps.Count == 0) sb.AppendLine("  (none)");

            sb.AppendLine("\nKEPT LIGHTS SCENE-WIDE, BY REASON");
            foreach (var kv in plan.keepReasons.OrderBy(k => k.Key)) sb.AppendLine($"  {kv.Key}: {kv.Value}");
            foreach (string s in plan.keptElsewhere) sb.AppendLine("  " + s);

            sb.AppendLine("\nLOOSE LIGHTS " + (applying ? "REMOVED" : "TO REMOVE"));
            foreach (var r in plan.removals.Where(r => r.loose))
                sb.AppendLine($"- {r.path}  {(r.deleteGo ? "GameObject deleted" : "Light component only")}");
            if (!plan.removals.Any(r => r.loose)) sb.AppendLine("  (none)");

            sb.AppendLine("\nLAMP LIGHTS " + (applying ? "REMOVED" : "TO REMOVE"));
            foreach (var r in plan.removals.Where(r => !r.loose))
                sb.AppendLine($"- {r.path}  {(r.deleteGo ? "GameObject deleted" : "Light component only")}");

            sb.AppendLine("\nDANGLING REFERENCES (scene scripts pointing at removed lights/objects, not fixed)");
            foreach (string s in plan.dangling) sb.AppendLine("- " + s);
            if (plan.dangling.Count == 0) sb.AppendLine("  (none)");

            sb.AppendLine("\nPLAN ERRORS");
            foreach (string s in plan.errors) sb.AppendLine("- " + s);
            if (plan.errors.Count == 0) sb.AppendLine("  (none)");
        }

        static void WriteJson(RemovedLightFile json, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(json, true));
        }

        static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            Debug.Log($"[LampPrefabSwap] full report: {Path.GetFullPath(path)}\n{string.Join("\n", text.Split('\n').Take(10))}");
        }
    }
}
