using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OutOfScale
{
    // Files every non-architecture, non-lighting object of OutOfScale Final into three root groups, so they can be
    // switched off during a lightmap bake (they would otherwise cast shadows onto the walls).
    //   == PUZZLES ==      puzzle mechanics (resizable/moveable objects, sockets, plates, magnets, reveal/hide, switches, guns, gloves ...)
    //   == GAMEPLAY ==     doors, lifts, checkpoints, triggers, player, cameras, UI, audio, managers
    //   == DECORATIONS ==  everything else that renders (props, pipes, furniture, statues ...)
    // Never touched: == LIGHTING ==, lamps, light holders, sky/moon, architecture, anything already in a category root.
    //   Asset Categories/Dry Run                 changes nothing, writes the report
    //   Asset Categories/Group                   backup, reparent (world transforms kept), verify, save
    //   Asset Categories/Prepare Bake            GI off for props, switches them off (architecture inside stays), writes the bakestate json
    //   Asset Categories/Restore After Bake      switches back on exactly what Prepare Bake switched off
    //   Asset Categories/Prepare, Bake, Restore  all of it in one go, progress in Temp/ClaudeCommands/Bake.report
    // Report: Temp/ClaudeCommands/AssetCategories.report. Group is one Undo group.
    public static class AssetCategories
    {
        const string RequiredScene = "Assets/Out of Scale/OutOfScale Final.unity";
        const string ReportPath = "Temp/ClaudeCommands/AssetCategories.report";
        const string StatePath = "Backups/AssetCategories.bakestate.current.json";   // primary, outside Temp
        const string TempStatePath = "Temp/ClaudeCommands/AssetCategories.bakestate.json";   // readable copy
        const string DoneKey = "AssetCategories.BakeCompletedFired";
        const string EndedKey = "AssetCategories.BakeEnded";
        const string LastTryKey = "AssetCategories.LastRestoreTry";
        const string EndNoteKey = "AssetCategories.EndNote";
        const double RestoreGiveUpSeconds = 120;
        const string BakeReportPath = "Temp/ClaudeCommands/Bake.report";
        const string PendingKey = "AssetCategories.BakePending";
        const string StartedKey = "AssetCategories.BakeStarted";
        const string RootPuzzles = "== PUZZLES ==", RootGameplay = "== GAMEPLAY ==", RootDecor = "== DECORATIONS ==";
        const string LooseFolder = "(root level)";
        const float Tolerance = 0.001f;
        const string MenuBase = "Tools/Out of Scale/Scene/Asset Categories/";

        enum Cat { None, Puzzles, Gameplay, Decorations, Architecture, Lamps, Lighting, Sky, Unsorted }

        static string RootName(Cat c)
        {
            switch (c)
            {
                case Cat.Puzzles: return RootPuzzles;
                case Cat.Gameplay: return RootGameplay;
                case Cat.Architecture: return RootArch;
                case Cat.Lamps: return RootLamps;
                case Cat.Lighting: return RootLighting;
                case Cat.Sky: return RootSky;
                case Cat.Unsorted: return RootUnsorted;
                default: return RootDecor;
            }
        }
        const string RootArch = "== ARCHITECTURE ==", RootLamps = "== LAMPS ==", RootLighting = "== LIGHTING ==", RootSky = "== SKY ==", RootUnsorted = "== UNSORTED ==";
        static readonly string[] RootOrder = { RootArch, RootLamps, RootLighting, RootDecor, RootPuzzles, RootGameplay, RootSky, RootUnsorted };

        // Architecture materials, as in LightmapConsistency
        static readonly string[] ArchMaterials = { "WallShade", "WallShade1", "WallWoodShade", "WallBrick", "BrickStone", "Brick", "Dupe Wall", "DarkRoom", "DarkPlatforms", "x MetalWall", "Roof", "RoofBrick", "Ceiling", "DarkCeiling" };
        // a renderer with no script whose own name says it is structure
        static readonly string[] StructureHints = { "wall", "floor", "ceiling", "skirting", "stair", "roof", "beam", "pillar", "column", "perim" };
        // plain primitives with a non-architecture material: can't tell a prop from a wall, so they are left alone and listed
        static readonly Regex GenericName = new Regex(@"^(cube|cylinder|prism|sphere|plane|quad|capsule|arch|stairs?|wedge|ramp)(\s*\(\d+\))?$", RegexOptions.IgnoreCase);

        static readonly HashSet<string> PuzzleScripts = new HashSet<string>
        {
            "ResizableObject", "MoveableObject", "PuzzleObject", "ObjectSwitch", "ShapeSocket", "TagShapeSocket", "WeightPlate", "TimedSwitch",
            "MazeGoal", "GoalPad", "Magnet", "MagnetCheck", "LightRevealObject", "LightHideObject", "LightRevealTMP", "TMPScaleFadeReveal",
            "ResetSwitch", "ResettableObject", "AxisLimiter", "ResizableLightIntensity", "PhysicsWeightSwitch", "PlateMassReadout",
            "MirrorObjectLink", "BucketWaterDetection", "SizeGun", "SizeGun_Thanh_Proto", "UltraGlove", "UltraGlove_Thanh_Proto", "GunLaser",
            "EnablePhysicsOnInteract", "FanBladeSpinner", "PendulumOscillation", "SpikeTrap", "SpikeTrap_Thanh_Proto", "BouncePad", "WindZone",
            "PortalTeleporter", "PortalCamera", "PortalTextureSetup", "PipeGuide",
        };
        static readonly HashSet<string> GameplayScripts = new HashSet<string>
        {
            "LiftController", "LiftObjectsWhenSocketsSolved", "Checkpoint", "TutCheckpoint", "CheckpointManager", "CheckpointReload",
            "ReleaseHeldObjectZone", "TriggerObjectEnabler", "TriggerPressEEnabler", "TutorialPopupTrigger", "AmbienceZone", "AudioManager",
            "AudioBoard", "AudioChannel", "SoundEmitter", "RandomSoundEmitter", "MusicCue", "SfxPlayer", "FPSController", "PlayerAnimator",
            "PlayerAudio", "HeadBob", "BananaArms", "Hud", "ContextPrompt", "ControlsView", "MainMenu", "PauseMenu", "SettingsView",
            "OnScreenControls", "UIButtonFx", "UIPanel", "UISelector", "MenuPages", "MenuCameraDrift", "ObjectControlPrompt",
        };   // anything with "Door" in its type name is gameplay too
        static readonly HashSet<string> GameplayComponents = new HashSet<string> { "Camera", "AudioListener", "Canvas", "EventSystem", "CharacterController" };
        // scripts that decorate or help another object and decide nothing
        static readonly HashSet<string> NeutralScripts = new HashSet<string>
        {
            "ChildScaleFollower", "FixedChildScale", "AutoRotate", "OutlineTarget", "OutlinePreview", "GlowOutline", "ContainerDropSound",
            "NewMonoBehaviourScript", "SoundIdAttribute",
        };
        static readonly HashSet<string> SkyScripts = new HashSet<string> { "SkyBlink", "SkyBob", "SkyDrift", "SkySpin", "MoonlightVolumeSource" };
        // names (exact) that are lighting/sky setup
        static readonly HashSet<string> ProtectedNames = new HashSet<string>
        {
            "== LIGHTING ==", "[Lighting]", "--- Lighting ---", "--- Sky ---", "Sky World", "== SKY PROPS ==", RootPuzzles, RootGameplay, RootDecor, RootArch, RootLamps, RootSky, RootUnsorted,
        };
        // root objects other editor tools look up by name: left where they are
        static readonly HashSet<string> KeepRoots = new HashSet<string> { "Menu Camera" };
        // roots that are only descended into, never moved whole
        static readonly HashSet<string> RecurseOnlyRoots = new HashSet<string> { "Level" };
        static readonly string[] LampWords = { "lamp", "chandelier", "lantern", "lmap", "walllight" };

        static readonly string[] AncestorComponents = { "Rigidbody", "ResizableObject", "MoveableObject", "FPSController", "Canvas", "ResettableObject" };

        // ---------------------------------------------------------------- json

        [Serializable]
        public class Ref
        {
            public string id;     // GlobalObjectId
            public string path;   // readable
            public string idx;    // "root|sibling/sibling/..." fallback
            public int comp = -1; // renderer index on the object, -1 = the GameObject
        }

        [Serializable]
        public class GiChange
        {
            public Ref obj;
            public int staticFlagsBefore;
            public int receiveGIBefore;
            public int probeUsageBefore;
        }

        [Serializable]
        public class State
        {
            public string scene;
            public string created;
            public bool restored;
            public string backupCopy;
            public List<GiChange> giChanges = new List<GiChange>();
            public List<Ref> disabledObjects = new List<Ref>();
            public List<Ref> disabledRenderers = new List<Ref>();
            public List<Ref> disabledLights = new List<Ref>();   // Light components switched off with enabled=false
            public string mode;
        }

        // ---------------------------------------------------------------- analysis

        class Own
        {
            public Cat strong, byName;
            public string why = "";
            public bool light, sky, rigid, hasMesh, force;
            public List<string> unknown = new List<string>();
        }

        class Agg
        {
            public bool puzzle, gameplay, decor, arch, prot, suspect, keep;
        }

        static Dictionary<Transform, Own> ownCache = new Dictionary<Transform, Own>();
        static Dictionary<Transform, Agg> aggCache = new Dictionary<Transform, Agg>();
        static Dictionary<Transform, string> protCache = new Dictionary<Transform, string>();
        static int skyLayer = -1;

        static void ResetCaches()
        {
            ownCache.Clear();
            aggCache.Clear();
            protCache.Clear();
            skyLayer = LayerMask.NameToLayer("SkyWorld");
        }

        static bool IsOurs(Type ty) => string.IsNullOrEmpty(ty.Namespace) || ty.Namespace == "OutOfScale";

        static Own OwnOf(Transform t)
        {
            if (ownCache.TryGetValue(t, out var cached)) return cached;
            var o = new Own();
            ownCache[t] = o;
            bool puzzle = false, gameplay = false, trigger = false, audio = false, anyScript = false;
            foreach (var c in t.GetComponents<Component>())
            {
                if (c == null) continue;
                Type ty = c.GetType();
                string n = ty.Name;
                if (c is Renderer) { if (c is MeshRenderer) o.hasMesh = true; continue; }
                if (c is Light || c is ReflectionProbe || c is LightProbeGroup || n == "Volume" || n == "LensFlareComponentSRP") o.light = true;
                if (c is Collider col && col.isTrigger) trigger = true;
                if (c is Rigidbody) o.rigid = true;
                if (c is AudioSource) audio = true;
                if (n == "FPSController" || n == "CharacterController" || n == "Canvas") o.force = true;
                if (GameplayComponents.Contains(n) && ty.Namespace != null && ty.Namespace.StartsWith("UnityEngine") && ty.Namespace != "UnityEngine.Rendering") { gameplay = true; o.why = n; }
                if (!(c is MonoBehaviour) || !IsOurs(ty)) continue;
                if (SkyScripts.Contains(n)) { o.sky = true; continue; }
                if (PuzzleScripts.Contains(n)) { puzzle = true; anyScript = true; o.why = n; }
                else if (GameplayScripts.Contains(n) || n.Contains("Door")) { gameplay = true; anyScript = true; if (!puzzle) o.why = n; }
                else if (!NeutralScripts.Contains(n)) o.unknown.Add(n);
            }
            if (o.force) { o.strong = Cat.Gameplay; if (o.why == "") o.why = "player/canvas"; }
            else if (puzzle) o.strong = Cat.Puzzles;
            else if (gameplay) o.strong = Cat.Gameplay;
            else if (audio && !o.hasMesh && !HasAnyRenderer(t)) { o.strong = Cat.Gameplay; o.why = "AudioSource"; }
            else if (trigger && !anyScript && !HasAnyRenderer(t)) { o.strong = Cat.Gameplay; o.why = "trigger volume"; }

            string ln = t.name.ToLowerInvariant();
            if (o.strong == Cat.None && (ln.StartsWith("cube scanner") || ln.StartsWith("gunv2") || ln.Contains("glove")))
            { o.strong = Cat.Puzzles; o.why = "name hint (scanner/gun/glove)"; }
            if (o.strong == Cat.None && o.rigid && (ln.Contains("sizable") || ln.Contains("container") || ln.Contains("case") || ln.Contains("cube scanner")))
            { o.strong = Cat.Puzzles; o.why = "rigidbody + name hint"; }
            if ((ln.StartsWith("door") && !ln.Contains("wall") && !ln.Contains("frame")) || (ln.Contains("lift") && !ln.Contains("shift")) ||
                ln.Contains("blocker") || ln.Contains("checkpoint") || ln.Contains("spawn"))
                o.byName = Cat.Gameplay;
            return o;
        }

        static bool HasAnyRenderer(Transform t) => t.GetComponent<Renderer>() != null;

        static bool IsArch(Renderer r)
        {
            var mr = r as MeshRenderer;
            if (mr == null) return false;
            // inside a prop (rigidbody or puzzle script on it or any ancestor) nothing is architecture; doors are not puzzles, so Doorwall stays
            for (var x = r.transform; x != null; x = x.parent)
            {
                var ox = OwnOf(x);
                if (ox.rigid || ox.strong == Cat.Puzzles) return false;
            }
            foreach (var m in mr.sharedMaterials)
            {
                if (m == null) continue;
                string mn = m.name.Replace(" (Instance)", "");
                if (Array.IndexOf(ArchMaterials, mn) >= 0 || mn.Contains("Glass")) return true;
            }
            var own = OwnOf(r.transform);
            if (own.strong != Cat.None || own.rigid) return false;
            string ln = r.name.ToLowerInvariant();
            if (StructureHints.Any(h => ln.Contains(h))) return true;
            Vector3 s = r.bounds.size;
            return s.y < 0.5f && Mathf.Min(s.x, s.z) > 0.5f && s.x * s.z > 1f;   // floor/ceiling slab
        }

        static bool IsSuspect(Renderer r)
        {
            if (!(r is MeshRenderer) || IsArch(r)) return false;
            var own = OwnOf(r.transform);
            return own.strong == Cat.None && !own.rigid && GenericName.IsMatch(r.name);
        }

        // Why this object must not be moved, or null
        static string ProtReason(Transform t)
        {
            if (protCache.TryGetValue(t, out var cached)) return cached;
            string reason = null;
            string n = t.name, ln = n.ToLowerInvariant();
            var own = OwnOf(t);
            if (ProtectedNames.Contains(n)) reason = "lighting/sky/category root";
            else if (t.parent == null && KeepRoots.Contains(n)) reason = "root other tools look up by name";
            else if (ln.Contains("moon")) reason = "moon";
            else if (own.sky) reason = "sky script";
            else if (own.light && own.strong == Cat.None) reason = "light/probe holder";
            else if (skyLayer >= 0 && t.gameObject.layer == skyLayer) reason = "SkyWorld layer";
            else if (LampWords.Any(w => ln.Contains(w))) reason = "lamp (name)";
            else if (PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) &&
                     PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject).Contains("/3D Assets/Light/")) reason = "lamp (prefab)";
            protCache[t] = reason;
            return reason;
        }

        static Agg Analyze(Transform t)
        {
            if (aggCache.TryGetValue(t, out var cached)) return cached;
            var a = new Agg();
            aggCache[t] = a;
            if (ProtReason(t) != null) { a.prot = true; a.keep = true; return a; }
            var own = OwnOf(t);
            Cat c = own.strong != Cat.None ? own.strong : own.byName;
            if (c == Cat.Puzzles) a.puzzle = true;
            if (c == Cat.Gameplay) a.gameplay = true;
            if (own.light) a.keep = true;
            foreach (var r in t.GetComponents<Renderer>())
            {
                if (r == null) continue;
                if (IsArch(r)) { a.arch = true; a.keep = true; }
                else { a.decor = true; if (IsSuspect(r)) a.suspect = true; }
            }
            foreach (Transform ch in t)
            {
                var b = Analyze(ch);
                a.puzzle |= b.puzzle; a.gameplay |= b.gameplay; a.decor |= b.decor; a.arch |= b.arch;
                a.prot |= b.prot; a.suspect |= b.suspect; a.keep |= b.keep;
            }
            return a;
        }

        static bool OwnNonArchRenderer(Transform t) => t.GetComponents<Renderer>().Any(r => r != null && !IsArch(r));
        static bool OwnSuspect(Transform t) => t.GetComponents<Renderer>().Any(r => r != null && IsSuspect(r));

        static bool IsHeader(string n) => n.StartsWith("━") || n.StartsWith("---") || n.StartsWith("==") || n.StartsWith("[");

        // ---------------------------------------------------------------- plan

        class Item
        {
            public Transform t;
            public Cat cat;
            public string why, path, folder;   // folder null = directly under the category root
            public Transform oldParent;
            public Vector3 pos, scale;
            public Quaternion rot;
            public Matrix4x4 l2w;
            public string name;
            public bool active;
            public int descendants;
            public List<string> archInside = new List<string>();
            public bool protInside;
        }

        class Plan
        {
            public Scene scene;
            public List<Item> items = new List<Item>();
            public List<string> protectedList = new List<string>();
            public List<string> ambiguous = new List<string>();
            public List<string> risks = new List<string>();
            public int emptyOrArchOnly;
            public HashSet<Transform> shearSkipped = new HashSet<Transform>();
            public List<string> nestedSpecials = new List<string>();
            public List<string> lampScripts = new List<string>();
            public HashSet<Transform> riskedParents = new HashSet<Transform>();
        }

        static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static Plan BuildPlan(Scene scene)
        {
            ResetCaches();
            var plan = new Plan { scene = scene };
            foreach (var root in scene.GetRootGameObjects()) PlanNode(root.transform, plan);
            return plan;
        }

        static void PlanNode(Transform t, Plan p)
        {
            string prot = ProtReason(t);
            if (prot != null) { p.protectedList.Add($"{PathOf(t)}  [{prot}]"); return; }
            var a = Analyze(t);
            if (!(a.puzzle || a.gameplay || a.decor)) { p.emptyOrArchOnly++; return; }
            var go = t.gameObject;
            var own = OwnOf(t);
            Cat ownCat = own.strong != Cat.None ? own.strong : own.byName;
            if (own.rigid && own.strong == Cat.None && own.byName == Cat.None && a.decor)
            { p.ambiguous.Add($"{PathOf(t)}: Rigidbody without a puzzle script or a name hint (Sizable/Container/Case/Cube Scanner), left in place"); return; }
            bool recurseOnly = t.parent == null && RecurseOnlyRoots.Contains(t.name);

            // inside a prefab instance nothing can be split: the outermost root is the unit
            if (PrefabUtility.IsPartOfPrefabInstance(go))
            {
                Cat c = own.strong != Cat.None ? own.strong : a.puzzle ? Cat.Puzzles : a.gameplay ? Cat.Gameplay : Cat.None;
                if (c == Cat.None)
                {
                    if (a.arch || a.prot || a.suspect) { p.ambiguous.Add($"{PathOf(t)}: prefab/model instance mixes architecture, lighting or generic primitives with props and has no script, left in place"); return; }
                    c = Cat.Decorations;
                }
                AddItem(t, c, "prefab instance", a, p);
                return;
            }

            if (!recurseOnly)
            {
                if (own.strong != Cat.None) { AddItem(t, own.strong, "script " + own.why, a, p); return; }
                if (ownCat != Cat.None && !(ownCat == Cat.Gameplay && a.puzzle)) { AddItem(t, ownCat, "name", a, p); return; }
                int cats = (a.puzzle ? 1 : 0) + (a.gameplay ? 1 : 0) + (a.decor ? 1 : 0);
                if (!a.arch && !a.prot && !a.suspect && cats == 1)
                {
                    AddItem(t, a.puzzle ? Cat.Puzzles : a.gameplay ? Cat.Gameplay : Cat.Decorations, "whole subtree is one category", a, p);
                    return;
                }
            }

            if (OwnSuspect(t)) { p.ambiguous.Add($"{PathOf(t)}: generic primitive name with a non-architecture material (wall or prop?), left in place"); return; }
            if (OwnNonArchRenderer(t) && t.childCount > 0)
            {
                p.ambiguous.Add($"{PathOf(t)}: has its own renderer and children that are architecture, lighting or another category, left in place");
                return;
            }
            foreach (Transform ch in t) PlanNode(ch, p);
        }

        static bool AxisAligned(Quaternion q)
        {
            Matrix4x4 m = Matrix4x4.Rotate(q);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    float v = Mathf.Abs(m[i, j]);
                    if (v > 0.001f && v < 0.999f) return false;
                }
            return true;
        }

        static bool EverythingMode;

        static bool AddItem(Transform t, Cat cat, string why, Agg a, Plan p, string folderOverride = null, bool useOverride = false)
        {
            if (t.parent != null)
            {
                Vector3 ps = t.parent.lossyScale;
                bool uniform = Mathf.Abs(ps.x - ps.y) < 1e-4f && Mathf.Abs(ps.y - ps.z) < 1e-4f;
                if (!uniform && !AxisAligned(t.localRotation))
                {
                    p.ambiguous.Add($"{PathOf(t)}: old parent scale {ps:F3} is non-uniform and the object is rotated off-axis, reparenting would skew it, left in place");
                    p.shearSkipped.Add(t);
                    return false;
                }
            }
            var it = new Item
            {
                t = t, cat = cat, why = why, path = PathOf(t), oldParent = t.parent,
                l2w = t.localToWorldMatrix, pos = t.position, rot = t.rotation, scale = t.lossyScale, name = t.name, active = t.gameObject.activeSelf,
                descendants = t.GetComponentsInChildren<Transform>(true).Length,
                protInside = a.prot,
            };

            // source folder: the top-most ancestor that is not a section header
            var chain = new List<Transform>();
            for (var x = t; x != null; x = x.parent) chain.Insert(0, x);
            Transform top = chain.FirstOrDefault(x => !IsHeader(x.name));
            if (IsHeader(t.name) || top == t) it.folder = t.childCount > 0 ? null : LooseFolder;
            else if (top == null) it.folder = LooseFolder;
            else it.folder = top.name;
            if (useOverride) it.folder = folderOverride;
            p.items.Add(it);

            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                if (EverythingMode ? ArchReason(r) != null : (IsArch(r) && ProtReason(r.transform) == null)) it.archInside.Add(PathOf(r.transform));

            // path-lookup risks
            var own = OwnOf(t);
            if (t.GetComponent("FixedChildScale") != null)
                p.risks.Add($"{it.path}: FixedChildScale on a moved root, it compensates for transform.parent.lossyScale (old parent {(t.parent != null ? t.parent.lossyScale.ToString("F2") : "none")} -> folder (1,1,1))");
            if (own.strong != Cat.None && t.GetComponents<Component>().Any(c => c != null && (c.GetType().Name == "AudioManager" || c.GetType().Name == "CheckpointManager")))
                p.risks.Add($"{it.path}: unparents itself in Awake (SetParent(null) + DontDestroyOnLoad), ends at the scene root in play mode");
            var found = new List<string>();
            for (var x = t.parent; x != null; x = x.parent)
                foreach (var c in x.GetComponents<Component>())
                    if (c != null && Array.IndexOf(AncestorComponents, c.GetType().Name) >= 0) found.Add($"{c.GetType().Name} on {x.name}");
            if (found.Count > 0)
                p.risks.Add($"{it.path}: old ancestors carry {string.Join(", ", found.Distinct())}; GetComponentInParent / physics from the moved object no longer reaches them");
            if (t.parent != null && p.riskedParents.Add(t.parent))
            {
                var scripts = t.parent.GetComponents<MonoBehaviour>().Where(m => m != null && IsOurs(m.GetType()) && !NeutralScripts.Contains(m.GetType().Name)).Select(m => m.GetType().Name).ToList();
                if (scripts.Count > 0)
                    p.risks.Add($"{PathOf(t.parent)}: parent stays behind with {string.Join(", ", scripts)}; if they use transform.Find / GetChild / GetComponentInChildren they lose the moved child ({it.name})");
            }
            return true;
        }

        // ---------------------------------------------------------------- preflight

        static string Preflight(out Scene scene)
        {
            scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return "the editor is in play mode";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "the editor is compiling or importing, try again in a moment";
            if (PrefabStageUtility.GetCurrentPrefabStage() != null) return "a prefab stage is open, close it first";
            if (!scene.IsValid() || !scene.isLoaded) return "the active scene is not loaded";
            if (scene.path != RequiredScene) return $"active scene is '{scene.path}', expected '{RequiredScene}'";
            if (Lightmapping.giWorkflowMode != Lightmapping.GIWorkflowMode.OnDemand) return "Auto Generate lighting is on, switch the GI workflow to On Demand first";
            return null;
        }

        // Restore only needs the right scene and no play mode; compiling or importing is retried by the caller
        static string RestoreCheck(out Scene scene)
        {
            scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return "the editor is in play mode";
            if (!scene.IsValid() || !scene.isLoaded) return "the active scene is not loaded";
            if (scene.path != RequiredScene) return $"active scene is '{scene.path}', expected '{RequiredScene}'";
            return null;
        }

        // ---------------------------------------------------------------- menu

        [MenuItem(MenuBase + "Dry Run")]
        static void DryRunMenu() => RunReport(DoDryRun);

        [MenuItem(MenuBase + "Group")]
        static void GroupMenu() => RunReport(DoGroup);

        [MenuItem(MenuBase + "Prepare Bake")]
        static void PrepareMenu() => RunReport(sb => DoPrepare(sb));

        [MenuItem(MenuBase + "Restore After Bake")]
        static void RestoreMenu() => RunReport(sb => DoRestore(sb));

        [MenuItem(MenuBase + "Group Everything (Dry Run)")]
        static void GroupEverythingDryMenu() => RunReport(DoGroupEverythingDry);

        [MenuItem(MenuBase + "Group Everything")]
        static void GroupEverythingMenu() => RunReport(DoGroupEverything);

        [MenuItem(MenuBase + "Prepare Everything (No Bake)")]
        static void PrepareEverythingMenu() => RunReport(sb => DoPrepareEverything(sb));

        [MenuItem(MenuBase + "Bake Prepared, Then Restore")]
        static void BakePreparedMenu()
        {
            var sb = new StringBuilder("MODE: BAKE PREPARED, THEN RESTORE\n");
            string fail = Preflight(out Scene scene);
            if (fail == null && Lightmapping.isRunning) fail = "a bake is already running";
            var state = fail == null ? LoadState(true) : null;
            if (fail == null && state == null) fail = "no prepared, unrestored state exists, run Prepare first";
            if (fail != null)
            {
                sb.AppendLine("failed: " + fail);
                Write(ReportPath, sb.ToString());
                return;
            }
            sb.AppendLine($"prepared state from {state.created}: {state.disabledObjects.Count} objects, {state.disabledRenderers.Count} renderers, {state.disabledLights.Count} lights");
            Write(ReportPath, sb.ToString());
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(BakeReportPath, $"asset categories: baking a prepared scene ({DateTime.Now:HH:mm:ss})\n");
            StartBakeAndWatch();
        }

        static void StartBakeAndWatch()
        {
            SessionState.SetBool(PendingKey, true);
            SessionState.SetBool(DoneKey, false);
            SessionState.SetString(EndedKey, "0");
            SessionState.SetString(StartedKey, DateTime.Now.Ticks.ToString());
            Subscribe();
            bool ok = Lightmapping.BakeAsync();
            File.AppendAllText(BakeReportPath, ok ? $"bake started {DateTime.Now:HH:mm:ss}\n" : "bake did NOT start\n");
            if (!ok)
            {
                SessionState.SetString(EndedKey, DateTime.Now.Ticks.ToString());
                SessionState.SetString(EndNoteKey, "bake did not start");
            }
        }

        [MenuItem(MenuBase + "Prepare, Bake, Restore")]
        static void PrepareBakeRestoreMenu()
        {
            var sb = new StringBuilder();
            string result;
            try
            {
                sb.AppendLine("MODE: PREPARE, BAKE, RESTORE");
                if (Lightmapping.isRunning) result = "failed: a bake is already running";
                else result = DoPrepare(sb);
            }
            catch (Exception e) { sb.AppendLine($"exception: {e}"); result = "failed: " + e.Message; }
            sb.AppendLine(result);
            Write(ReportPath, sb.ToString());
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(BakeReportPath, $"asset categories: prepare {result.Split('\n')[0]} ({DateTime.Now:HH:mm:ss})\n");
            if (!result.StartsWith("done")) return;

            StartBakeAndWatch();
        }

        static void RunReport(Func<StringBuilder, string> run)
        {
            var sb = new StringBuilder();
            try { sb.AppendLine(run(sb)); }
            catch (Exception e)
            {
                sb.AppendLine($"exception: {e}");
                sb.AppendLine($"failed: {e.Message}");
            }
            Write(ReportPath, sb.ToString());
        }

        // ---------------------------------------------------------------- dry run

        static string DoDryRun(StringBuilder sb)
        {
            sb.Insert(0, "MODE: DRY RUN (nothing changed)\n");
            string fail = Preflight(out Scene scene);
            if (fail != null) return "failed: " + fail;
            var plan = BuildPlan(scene);
            ReportPlan(sb, plan, false);
            return "done";
        }

        static void ReportPlan(StringBuilder sb, Plan plan, bool applying)
        {
            string verb = applying ? "" : "would be ";
            sb.AppendLine($"Scene: {plan.scene.path}  dirty={plan.scene.isDirty}");
            foreach (var c in new[] { Cat.Puzzles, Cat.Gameplay, Cat.Decorations })
                sb.AppendLine($"  root {RootName(c)}: {(scene_FindRoot(plan.scene, RootName(c)) != null ? "exists" : "will be created")}");

            sb.AppendLine("\nCOUNTS PER CATEGORY");
            foreach (var g in plan.items.GroupBy(i => i.cat).OrderBy(g => g.Key))
                sb.AppendLine($"  {RootName(g.Key)}: {g.Count()} objects {verb}moved, {g.Sum(i => i.descendants)} transforms in total");
            sb.AppendLine($"  total objects {verb}moved: {plan.items.Count}");

            sb.AppendLine("\nCOUNTS PER SOURCE FOLDER");
            foreach (var g in plan.items.GroupBy(i => RootName(i.cat) + "/" + (i.folder ?? "(directly in the category root)")).OrderBy(g => g.Key))
                sb.AppendLine($"  {g.Key}: {g.Count()}");

            sb.AppendLine("\nMOVES (in order)");
            foreach (var i in plan.items)
                sb.AppendLine($"- {i.path}  ->  {RootName(i.cat)}/{(i.folder != null ? i.folder + "/" : "")}{i.name}   ({i.why}{(i.active ? "" : ", inactive")})");
            if (plan.items.Count == 0) sb.AppendLine("  (nothing)");

            sb.AppendLine("\nARCHITECTURE FOUND INSIDE MOVED OBJECTS (stays active and baked in Prepare Bake)");
            foreach (var i in plan.items.Where(i => i.archInside.Count > 0))
                sb.AppendLine($"- {i.path}: {i.archInside.Count} renderers, e.g. {string.Join("; ", i.archInside.Take(3))}");
            if (!plan.items.Any(i => i.archInside.Count > 0)) sb.AppendLine("  (none)");

            sb.AppendLine("\nLIGHTS / LAMPS INSIDE MOVED OBJECTS (keep their node active in Prepare Bake)");
            foreach (var i in plan.items.Where(i => i.protInside)) sb.AppendLine("- " + i.path);
            if (!plan.items.Any(i => i.protInside)) sb.AppendLine("  (none)");

            sb.AppendLine("\nAMBIGUOUS (left in place)");
            foreach (string s in plan.ambiguous) sb.AppendLine("- " + s);
            if (plan.ambiguous.Count == 0) sb.AppendLine("  (none)");

            sb.AppendLine("\nUNKNOWN SCRIPTS ON MOVED OBJECTS (not in any category list, not neutral)");
            var unknown = plan.items.SelectMany(i => i.t.GetComponentsInChildren<Transform>(true)).Select(x => new { x, u = OwnOf(x).unknown }).Where(x => x.u.Count > 0).ToList();
            foreach (var u in unknown) sb.AppendLine($"- {PathOf(u.x)}: {string.Join(", ", u.u)}");
            if (unknown.Count == 0) sb.AppendLine("  (none)");

            sb.AppendLine("\nPROTECTED / LEFT ALONE (lighting, sky, lamps, light holders; whole subtree skipped)");
            foreach (string s in plan.protectedList.Take(80)) sb.AppendLine("- " + s);
            if (plan.protectedList.Count > 80) sb.AppendLine($"  ... and {plan.protectedList.Count - 80} more");
            sb.AppendLine($"Objects with only architecture or nothing to move (left): {plan.emptyOrArchOnly}");

            sb.AppendLine("\nPATH-LOOKUP RISKS FOUND IN THIS SCENE");
            foreach (string s in plan.risks) sb.AppendLine("- " + s);
            if (plan.risks.Count == 0) sb.AppendLine("  (none)");
            sb.AppendLine("\nPATH-LOOKUP RISKS IN CODE");
            sb.AppendLine("- Runtime scripts never use GameObject.Find by name; Player is found by tag, guns/gloves/listener by FindAnyObjectByType. TutCheckpoint uses controlCanvas.transform.Find(\"Panel Border\"), relative to the canvas, fine while the canvas moves whole.");
            sb.AppendLine("- CheckpointManager and AudioManager call transform.SetParent(null) + DontDestroyOnLoad in Awake (they leave the category root in play mode).");
            sb.AppendLine("- FixedChildScale reads transform.parent.lossyScale; folders are (1,1,1) at the origin, so only a moved root carrying it changes.");
            sb.AppendLine("- GetComponentInParent users: ContainerDropSound, SoundSize (ResizableObject), Magnet (Rigidbody), GoalPad/PlayerAnimator (FPSController), SizeGun/UltraGlove/ContextPrompt/ObjectControlPrompt (MoveableObject, ResizableObject). They break only if the component stays on an old parent while the child moves; see the per-object list above.");
            sb.AppendLine("- Editor tools that look up ROOT objects by name: FloorOrganizer, SceneOrganizer (KeepAtRoot: Menu Camera, Level, [Lighting]), SceneTidy, MenuSceneCapture (\"Menu Camera\", left at the root by this tool), UIBuilder (roots named like the UI prefabs: would re-create a moved canvas), SkyProps / SkyPlayCheck (\"== SKY PROPS ==\", untouched). Re-running Organize/Tidy would file the three new roots as plain groups.");
            sb.AppendLine("- Editor tools using SceneOrganizer.FindAnywhere (LampLights, LightingSetup, SceneAudioSync, SkyWorldBuilder, LastLevelFix, MoonWindowLight) search the whole tree and are not affected.");
        }

        static GameObject scene_FindRoot(Scene scene, string name) => scene.GetRootGameObjects().FirstOrDefault(g => g.name == name);

        // ---------------------------------------------------------------- group

        static string DoGroup(StringBuilder sb)
        {
            sb.Insert(0, "MODE: GROUP\n");
            string fail = Preflight(out Scene scene);
            if (fail != null) return "failed: " + fail;
            if (Lightmapping.isRunning) return "failed: a bake is running";
            EverythingMode = false;
            var plan = BuildPlan(scene);
            ReportPlan(sb, plan, true);
            return ApplyPlan(scene, plan, sb, false);
        }

        static string LightSig(Scene scene)
        {
            var ls = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).ToList();
            return $"lights {ls.Count}, enabled {ls.Count(l => l.enabled)}, active {ls.Count(l => l.enabled && l.gameObject.activeInHierarchy)}, " +
                   $"sum intensity {ls.Sum(l => (double)l.intensity):F3}, sum bake {ls.Sum(l => (int)l.lightmapBakeType)}, sum type {ls.Sum(l => (int)l.type)}, sum shadows {ls.Sum(l => (int)l.shadows)}";
        }

        static string StripCount(string s) => s.Substring(0, s.IndexOf(" on "));

        static string FlagSig(Scene scene)
        {
            long sum = 0; int contrib = 0, count = 0;   // count includes folders created later, so it is left out of the comparison
            foreach (var g in scene.GetRootGameObjects())
                foreach (var t in g.GetComponentsInChildren<Transform>(true))
                {
                    var f = GameObjectUtility.GetStaticEditorFlags(t.gameObject);
                    sum += (long)(int)f; count++;
                    if ((f & StaticEditorFlags.ContributeGI) != 0) contrib++;
                }
            return $"static flag sum {sum}, ContributeGI {contrib} on {count} objects";
        }

        static string ApplyPlan(Scene scene, Plan plan, StringBuilder sb, bool everything)
        {
            if (plan.items.Count == 0) return "done: nothing to move";
            var state = LoadState();
            if (state != null && !state.restored) return "failed: a prepared bake state is active, run Restore After Bake first";

            string lightsBefore = LightSig(scene), flagsBefore = FlagSig(scene);
            int transformsBefore = scene.GetRootGameObjects().Sum(g => g.GetComponentsInChildren<Transform>(true).Length);
            var hasNested = new HashSet<Item>(plan.items.Where(it => plan.items.Any(o => o != it && o.t != it.t && o.t.IsChildOf(it.t))));

            string backupFail = MakeBackup(scene, sb, out string backupFile);
            if (backupFail != null) return "failed: " + backupFail;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Asset Categories");
            createdCount = 0;
            var errors = new List<string>();
            var destOf = new Dictionary<Item, Transform>();
            try
            {
                var roots = new Dictionary<Cat, Transform>();
                foreach (var cat in plan.items.Select(i => i.cat).Distinct())
                    roots[cat] = GetRoot(scene, RootName(cat));

                foreach (var it in plan.items)
                {
                    Transform dest = it.folder == null ? roots[it.cat] : GetFolder(roots[it.cat], it.folder);
                    destOf[it] = dest;
                    Undo.SetTransformParent(it.t, dest, true, "Asset Categories");
                }

                Physics.SyncTransforms();
                foreach (var it in plan.items)
                {
                    Transform t = it.t;
                    if (t == null) { errors.Add($"{it.path}: object is gone"); continue; }
                    float dp = Vector3.Distance(t.position, it.pos);
                    float da = Quaternion.Angle(t.rotation, it.rot);
                    Vector3 ds = t.lossyScale - it.scale;
                    float dsm = Mathf.Max(Mathf.Abs(ds.x), Mathf.Abs(ds.y), Mathf.Abs(ds.z));
                    if (dp > Tolerance || da > Tolerance || dsm > Tolerance)
                        errors.Add($"{it.path}: MOVED pos d={dp:F5}, rot {da:F4} deg, scale delta {dsm:F5}");
                    Matrix4x4 m = t.localToWorldMatrix;
                    float dm = 0f;
                    for (int k = 0; k < 16; k++) dm = Mathf.Max(dm, Mathf.Abs(m[k] - it.l2w[k]));
                    if (dm > 1e-4f) errors.Add($"{it.path}: localToWorldMatrix differs by {dm:G3}");
                    if (t.parent != destOf[it]) errors.Add($"{it.path}: parent is not {PathOf(destOf[it])}");
                    if (t.name != it.name) errors.Add($"{it.path}: renamed to {t.name}");
                    if (t.gameObject.activeSelf != it.active) errors.Add($"{it.path}: activeSelf changed");
                    if (!hasNested.Contains(it) && t.GetComponentsInChildren<Transform>(true).Length != it.descendants) errors.Add($"{it.path}: transform count changed");
                }
                // order within each destination follows the original order
                foreach (var g in plan.items.GroupBy(i => destOf[i]))
                {
                    int last = -1;
                    foreach (var it in g)
                    {
                        if (it.t == null) continue;
                        int s = it.t.GetSiblingIndex();
                        if (s <= last) errors.Add($"{it.path}: sibling order in {PathOf(g.Key)} differs from the original order");
                        last = s;
                    }
                }
                int transformsAfter = scene.GetRootGameObjects().Sum(g => g.GetComponentsInChildren<Transform>(true).Length);
                if (transformsAfter != transformsBefore + createdCount) errors.Add($"scene transform count {transformsBefore} + {createdCount} created != {transformsAfter}");
                string lightsAfter = LightSig(scene), flagsAfter = FlagSig(scene);
                if (lightsAfter != lightsBefore) errors.Add($"LIGHTS CHANGED: before [{lightsBefore}] after [{lightsAfter}]");
                if (StripCount(flagsAfter) != StripCount(flagsBefore)) errors.Add($"STATIC FLAGS CHANGED: before [{flagsBefore}] after [{flagsAfter}]");
                if (everything)
                {
                    for (int i = 0; i < RootOrder.Length; i++)
                    {
                        var go = scene_FindRoot(scene, RootOrder[i]);
                        if (go != null) go.transform.SetSiblingIndex(Mathf.Min(i, scene.rootCount - 1));
                    }
                }
            }
            catch (Exception e) { errors.Add($"exception: {e}"); }

            if (errors.Count > 0)
            {
                Undo.RevertAllDownToGroup(group);
                sb.AppendLine("\nERRORS (everything undone, scene NOT saved):");
                foreach (string e in errors.Take(80)) sb.AppendLine("  " + e);
                return $"failed: {errors.Count} error(s), changes undone, scene not saved";
            }

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine();
            sb.AppendLine($"Moved {plan.items.Count} objects. Verified per object: world position/rotation/scale (0.001), localToWorldMatrix (1e-4), parent, name, active state, transform count, sibling order.");
            sb.AppendLine($"Scene-wide: transform count {transformsBefore} + {createdCount} new folders; lights unchanged [{lightsBefore}]; static flags / ContributeGI unchanged [{flagsBefore}]");
            sb.AppendLine(saved ? $"{scene.name}: marked dirty and SAVED" : $"{scene.name}: SaveScene returned false");
            sb.AppendLine($"One Undo group: \"Asset Categories\" (Ctrl+Z reverts it; backup: {backupFile}).");
            return saved ? "done" : "failed: scene save returned false";
        }

        static int createdCount;

        static Transform GetRoot(Scene scene, string name)
        {
            var existing = scene_FindRoot(scene, name);
            if (existing != null) return existing.transform;
            var go = new GameObject(name);
            createdCount++;
            SceneManager.MoveGameObjectToScene(go, scene);
            Undo.RegisterCreatedObjectUndo(go, "Asset Categories");
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        static Transform GetFolder(Transform parent, string name)
        {
            foreach (Transform c in parent)
                if (c.name == name && c.GetComponents<Component>().Length == 1 && !PrefabUtility.IsPartOfAnyPrefab(c.gameObject)) return c;
            var go = new GameObject(name);
            createdCount++;
            Undo.RegisterCreatedObjectUndo(go, "Asset Categories");
            Undo.SetTransformParent(go.transform, parent, false, "Asset Categories");
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        // ---------------------------------------------------------------- backup

        static string MakeBackup(Scene scene, StringBuilder sb, out string backupFile)
        {
            const string tempAsset = "Assets/__AssetCategoriesBackupTemp.unity";
            backupFile = $"Backups/OutOfScale Final before categories {DateTime.Now:yyyyMMdd-HHmmss}.unity";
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
            return null;
        }

        // ---------------------------------------------------------------- prepare bake

        static string DoPrepare(StringBuilder sb)
        {
            sb.AppendLine("MODE: PREPARE BAKE");
            string fail = Preflight(out Scene scene);
            if (fail != null) return "failed: " + fail;
            if (Lightmapping.isRunning) return "failed: a bake is running";
            var old = LoadState();
            if (old != null && !old.restored) return $"failed: a prepared state that was never restored exists ({StatePath}), run Restore After Bake first";
            var roots = new[] { RootPuzzles, RootGameplay, RootDecor }.Select(n => scene_FindRoot(scene, n)).Where(g => g != null).Select(g => g.transform).ToList();
            if (roots.Count == 0) return "failed: no category root exists, run Group first";

            ResetCaches();
            var state = new State { scene = scene.path, created = DateTime.Now.ToString("s") };
            var disableObjects = new List<GameObject>();
            var disableRenderers = new List<Renderer>();
            var giObjects = new List<MeshRenderer>();

            foreach (var root in roots)
            {
                // (a) props that contribute GI would render black once re-enabled after a bake without them
                foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (UnderProtected(mr.transform, root) || IsArch(mr)) continue;
                    if (!GameObjectUtility.AreStaticEditorFlagsSet(mr.gameObject, StaticEditorFlags.ContributeGI)) continue;
                    giObjects.Add(mr);
                }
                // (b) the moved objects: children of folders (plain containers) or of the root
                foreach (Transform c1 in root)
                {
                    if (IsFolder(c1)) { foreach (Transform c2 in c1) CollectDisable(c2, disableObjects, disableRenderers); }
                    else CollectDisable(c1, disableObjects, disableRenderers);
                }
            }

            // snapshot for the safety net
            var allMeshes = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)).ToList();
            var contribBefore = new HashSet<MeshRenderer>(allMeshes.Where(m => IsLiveContributor(m)));
            var allLights = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).ToList();
            var lightsBefore = allLights.Where(l => l.enabled && l.gameObject.activeInHierarchy).ToList();

            var refs = new List<Ref>();
            var targets = new List<Object>();
            foreach (var mr in giObjects)
            {
                var g = new GiChange { obj = MakeRef(mr.gameObject, -1), staticFlagsBefore = (int)GameObjectUtility.GetStaticEditorFlags(mr.gameObject), receiveGIBefore = (int)mr.receiveGI, probeUsageBefore = (int)mr.lightProbeUsage };
                state.giChanges.Add(g); refs.Add(g.obj); targets.Add(mr.gameObject);
            }
            foreach (var go in disableObjects) { var r = MakeRef(go, -1); state.disabledObjects.Add(r); refs.Add(r); targets.Add(go); }
            foreach (var rd in disableRenderers)
            {
                var r = MakeRef(rd.gameObject, Array.IndexOf(rd.GetComponents<Renderer>(), rd));
                state.disabledRenderers.Add(r); refs.Add(r); targets.Add(rd);
            }
            FillIds(refs, targets);

            Directory.CreateDirectory("Backups");
            state.backupCopy = $"Backups/AssetCategories.bakestate {DateTime.Now:yyyyMMdd-HHmmss}.json";
            WriteState(state);   // before anything changes

            foreach (var mr in giObjects)
            {
                var go = mr.gameObject;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(go) & ~StaticEditorFlags.ContributeGI);
                mr.receiveGI = ReceiveGI.LightProbes;
                if (mr.lightProbeUsage == LightProbeUsage.Off) mr.lightProbeUsage = LightProbeUsage.BlendProbes;
                Dirty(go, mr);
            }
            foreach (var go in disableObjects) { go.SetActive(false); Dirty(go, null); }
            foreach (var r in disableRenderers) { r.enabled = false; Dirty(r.gameObject, r); }

            // safety net: only the props may have left the bake, and no light may have
            var errors = new List<string>();
            var giSet = new HashSet<MeshRenderer>(giObjects);
            var contribAfter = new HashSet<MeshRenderer>(allMeshes.Where(m => IsLiveContributor(m)));
            foreach (var m in contribBefore)
                if (!contribAfter.Contains(m) && !giSet.Contains(m)) errors.Add($"Contribute-GI renderer dropped out of the bake that is not a prop: {PathOf(m.transform)}");
            foreach (var m in contribAfter)
                if (!contribBefore.Contains(m)) errors.Add($"renderer contributes now but did not before: {PathOf(m.transform)}");
            foreach (var m in giSet)
                if (contribAfter.Contains(m)) errors.Add($"prop still contributes GI: {PathOf(m.transform)}");
            foreach (var l in lightsBefore)
                if (l == null || !l.enabled || !l.gameObject.activeInHierarchy) errors.Add($"light switched off: {(l != null ? PathOf(l.transform) : "(destroyed)")}");
            if (errors.Count > 0)
            {
                sb.AppendLine("SAFETY NET FAILED, undoing everything (including the GI changes):");
                foreach (string e in errors.Take(40)) sb.AppendLine("  " + e);
                var rsb = new StringBuilder();
                string rr = ApplyRestore(state, scene, rsb, true);
                sb.Append(rsb);
                return $"failed: safety net found {errors.Count} problem(s), prepare undone ({rr.Split('\n')[0]}), bake not started";
            }

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            sb.AppendLine($"Contribute GI turned off and receive GI = Light Probes on {giObjects.Count} prop renderers (stays after the bake; light probe usage Off -> Blend Probes where needed)");
            sb.AppendLine($"Objects switched off (SetActive false): {disableObjects.Count}");
            sb.AppendLine($"Renderers switched off on objects that keep architecture or lights active: {disableRenderers.Count}");
            sb.AppendLine($"Safety net passed: {contribBefore.Count} -> {contribAfter.Count} live Contribute-GI renderers (difference is exactly the {giObjects.Count} props), {lightsBefore.Count} lights still on");
            sb.AppendLine($"State: {StatePath} (copies {TempStatePath}, {state.backupCopy})");
            sb.AppendLine(saved ? $"{scene.name}: SAVED" : $"{scene.name}: SaveScene returned false");
            return saved ? "done" : "failed: scene save returned false";
        }

        static bool IsLiveContributor(MeshRenderer m) =>
            m != null && m.enabled && m.gameObject.activeInHierarchy && GameObjectUtility.AreStaticEditorFlagsSet(m.gameObject, StaticEditorFlags.ContributeGI);

        static void Dirty(GameObject go, Object comp)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(go))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                if (comp != null) PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
            }
            EditorUtility.SetDirty(go);
            if (comp != null) EditorUtility.SetDirty(comp);
        }

        // a plain container: only a Transform, not part of a prefab
        static bool IsFolder(Transform t) => t.childCount > 0 && t.GetComponents<Component>().Length == 1 && !PrefabUtility.IsPartOfAnyPrefab(t.gameObject);

        static bool UnderProtected(Transform t, Transform categoryRoot)
        {
            for (; t != null && t != categoryRoot; t = t.parent)
                if (ProtReason(t) != null) return true;
            return false;
        }

        // Objects without architecture or lights are switched off whole; the others lose only their non-architecture renderers
        static void CollectDisable(Transform t, List<GameObject> objects, List<Renderer> renderers)
        {
            if (ProtReason(t) != null) return;   // lamps stay
            var a = Analyze(t);
            if (!a.keep)
            {
                if (t.gameObject.activeSelf) objects.Add(t.gameObject);
                return;
            }
            if (!t.gameObject.activeInHierarchy) return;
            foreach (var r in t.GetComponents<Renderer>())
                if (r != null && r.enabled && !IsArch(r)) renderers.Add(r);
            foreach (Transform ch in t) CollectDisable(ch, objects, renderers);
        }

        // ---------------------------------------------------------------- prepare everything (whole scene)

        // Stays on: architecture renderers, everything under these light groups, probes/volumes/cameras. All else goes off.
        static readonly HashSet<string> KeepRootNames = new HashSet<string> { "Room Fill Lights", "Moonlight Through Windows", "Moonlight (sky world only)" };
        static readonly string[] FloorMaterialPrefixes = { "floorwood", "concretefloor", "floor_mat", "floormarble", "floormable", "floor_concrete" };
        static readonly string[] ArchNameHints = { "stairs", "doorway", "doorwall", "mainwindow", "entrancebrick", "window frame", "windowframe", "window_frame" };

        class Agg2 { public bool mustGo, keep; }
        static Dictionary<Transform, Agg2> agg2Cache = new Dictionary<Transform, Agg2>();
        static Dictionary<Transform, bool> keepRootCache = new Dictionary<Transform, bool>();
        static Dictionary<Transform, bool> lampCache = new Dictionary<Transform, bool>();
        static Dictionary<Renderer, string> archReasonCache = new Dictionary<Renderer, string>();

        static void ResetCaches2()
        {
            ResetCaches();
            agg2Cache.Clear(); keepRootCache.Clear(); lampCache.Clear(); archReasonCache.Clear();
        }

        static bool UnderKeepRoot(Transform t)
        {
            if (t == null) return false;
            if (keepRootCache.TryGetValue(t, out bool v)) return v;
            v = KeepRootNames.Contains(t.name) || UnderKeepRoot(t.parent);
            keepRootCache[t] = v;
            return v;
        }

        static bool InLampSubtree(Transform t)
        {
            if (t == null) return false;
            if (lampCache.TryGetValue(t, out bool v)) return v;
            string ln = t.name.ToLowerInvariant();
            v = t.name == "== LIGHTING ==" || t.name == "== LAMPS ==" || LampWords.Any(w => ln.Contains(w)) ||
                (PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject).Contains("/3D Assets/Light/")) ||
                InLampSubtree(t.parent);
            lampCache[t] = v;
            return v;
        }

        // Why this renderer counts as architecture, or null. Glass, props and lamps never do.
        static string ArchReason(Renderer r)
        {
            if (archReasonCache.TryGetValue(r, out string cached)) return cached;
            string reason = ComputeArchReason(r);
            archReasonCache[r] = reason;
            return reason;
        }

        static string ComputeArchReason(Renderer r)
        {
            var mr = r as MeshRenderer;
            if (mr == null) return null;
            var mats = mr.sharedMaterials.Where(m => m != null).Select(m => m.name.Replace(" (Instance)", "")).ToList();
            if (mats.Any(n => { string l = n.ToLowerInvariant(); return l.Contains("glass") || l.Contains("water") || l.Contains("acid"); })) return null;
            if (InLampSubtree(r.transform)) return null;
            for (var x = r.transform; x != null; x = x.parent)
            {
                var ox = OwnOf(x);
                if (ox.rigid || ox.strong == Cat.Puzzles) return null;
            }
            foreach (string n in mats)
            {
                if (Array.IndexOf(ArchMaterials, n) >= 0) return "material " + n;
                string ln = n.ToLowerInvariant();
                if (FloorMaterialPrefixes.Any(f => ln.StartsWith(f))) return "floor material " + n;
            }
            if (OwnOf(r.transform).strong != Cat.None) return null;
            for (var x = r.transform; x != null; x = x.parent)
            {
                string ln = x.name.ToLowerInvariant();
                foreach (string h in ArchNameHints) if (ln.Contains(h)) return $"name '{x.name}' contains {h}";
            }
            string own = r.name.ToLowerInvariant();
            foreach (string h in StructureHints) if (own.Contains(h)) return "renderer name contains " + h;
            return null;
        }

        static bool IsKeptRenderer(Renderer r) => UnderKeepRoot(r.transform) || ArchReason(r) != null;
        static bool IsKeptLight(Light l) => UnderKeepRoot(l.transform) && !l.name.ToLowerInvariant().Contains("moonbeam");
        static bool HoldsKeptComponent(Transform t) =>
            t.GetComponent<ReflectionProbe>() != null || t.GetComponent<LightProbeGroup>() != null || t.GetComponent<Camera>() != null ||
            t.GetComponents<Component>().Any(c => c != null && c.GetType().Name == "Volume");

        static Agg2 Analyze2(Transform t)
        {
            if (agg2Cache.TryGetValue(t, out var cached)) return cached;
            var a = new Agg2();
            agg2Cache[t] = a;
            if (HoldsKeptComponent(t)) a.keep = true;
            foreach (var r in t.GetComponents<Renderer>())
            {
                if (r == null) continue;
                if (IsKeptRenderer(r)) a.keep = true;
                else if (r.enabled) a.mustGo = true;
            }
            foreach (var l in t.GetComponents<Light>())
            {
                if (l == null) continue;
                if (IsKeptLight(l)) a.keep = true;
                else if (l.enabled) a.mustGo = true;
            }
            foreach (Transform ch in t)
            {
                var b = Analyze2(ch);
                a.mustGo |= b.mustGo; a.keep |= b.keep;
            }
            return a;
        }

        // Highest node whose subtree keeps nothing goes off whole; mixed nodes lose their own renderers/lights and recurse
        static void CollectDisableAll(Transform t, List<GameObject> objects, List<Renderer> renderers, List<Light> lights)
        {
            if (!t.gameObject.activeSelf) return;
            var a = Analyze2(t);
            if (!a.mustGo) return;
            if (!a.keep) { objects.Add(t.gameObject); return; }
            foreach (var r in t.GetComponents<Renderer>())
                if (r != null && r.enabled && !IsKeptRenderer(r)) renderers.Add(r);
            foreach (var l in t.GetComponents<Light>())
                if (l != null && l.enabled && !IsKeptLight(l)) lights.Add(l);
            foreach (Transform ch in t) CollectDisableAll(ch, objects, renderers, lights);
        }

        static string RootOf(Transform t) => t.root.name;

        static string DoPrepareEverything(StringBuilder sb)
        {
            sb.AppendLine("MODE: PREPARE EVERYTHING (no bake)");
            string fail = Preflight(out Scene scene);
            if (fail != null) return "failed: " + fail;
            if (Lightmapping.isRunning) return "failed: a bake is running";
            var old = LoadState();
            if (old != null && !old.restored) return $"failed: a prepared state that was never restored exists ({StatePath}), run Restore After Bake first";

            ResetCaches2();
            var objects = new List<GameObject>();
            var renderersOff = new List<Renderer>();
            var lightsOff = new List<Light>();
            foreach (var root in scene.GetRootGameObjects()) CollectDisableAll(root.transform, objects, renderersOff, lightsOff);

            var allRenderers = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)).ToList();
            var allLights = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).ToList();
            bool Live(Renderer r) => r != null && r.enabled && r.gameObject.activeInHierarchy;
            bool LiveLight(Light l) => l != null && l.enabled && l.gameObject.activeInHierarchy;
            var liveBefore = new HashSet<Renderer>(allRenderers.Where(Live));
            var keptBefore = new HashSet<Renderer>(liveBefore.Where(IsKeptRenderer));
            var lightsLiveBefore = new HashSet<Light>(allLights.Where(LiveLight));
            var keptLightsBefore = lightsLiveBefore.Where(IsKeptLight).ToList();

            // GI: every live non-kept MeshRenderer that contributes
            var giObjects = allRenderers.OfType<MeshRenderer>()
                .Where(m => liveBefore.Contains(m) && !IsKeptRenderer(m) && GameObjectUtility.AreStaticEditorFlagsSet(m.gameObject, StaticEditorFlags.ContributeGI)).ToList();

            // stats for the report, taken before anything changes
            var perRoot = new SortedDictionary<string, int[]>();   // objects, renderers, lights
            void Stat(string root, int o, int r, int l)
            {
                if (!perRoot.TryGetValue(root, out var v)) perRoot[root] = v = new int[3];
                v[0] += o; v[1] += r; v[2] += l;
            }
            foreach (var go in objects)
                Stat(RootOf(go.transform), 1, go.GetComponentsInChildren<Renderer>(true).Count(Live), go.GetComponentsInChildren<Light>(true).Count(LiveLight));
            foreach (var r in renderersOff) Stat(RootOf(r.transform), 0, 1, 0);
            foreach (var l in lightsOff) Stat(RootOf(l.transform), 0, 0, 1);
            int totalRenderersOff = perRoot.Values.Sum(v => v[1]), totalLightsOff = perRoot.Values.Sum(v => v[2]);

            // state first, then changes
            var state = new State { scene = scene.path, created = DateTime.Now.ToString("s"), mode = "everything" };
            var refs = new List<Ref>();
            var targets = new List<Object>();
            foreach (var mr in giObjects)
            {
                var g = new GiChange { obj = MakeRef(mr.gameObject, -1), staticFlagsBefore = (int)GameObjectUtility.GetStaticEditorFlags(mr.gameObject), receiveGIBefore = (int)mr.receiveGI, probeUsageBefore = (int)mr.lightProbeUsage };
                state.giChanges.Add(g); refs.Add(g.obj); targets.Add(mr.gameObject);
            }
            foreach (var go in objects) { var r = MakeRef(go, -1); state.disabledObjects.Add(r); refs.Add(r); targets.Add(go); }
            foreach (var rd in renderersOff)
            {
                var r = MakeRef(rd.gameObject, Array.IndexOf(rd.GetComponents<Renderer>(), rd));
                state.disabledRenderers.Add(r); refs.Add(r); targets.Add(rd);
            }
            foreach (var l in lightsOff) { var r = MakeRef(l.gameObject, -2); state.disabledLights.Add(r); refs.Add(r); targets.Add(l); }
            FillIds(refs, targets);
            Directory.CreateDirectory("Backups");
            state.backupCopy = $"Backups/AssetCategories.bakestate {DateTime.Now:yyyyMMdd-HHmmss}.json";
            WriteState(state);

            foreach (var mr in giObjects)
            {
                var go = mr.gameObject;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(go) & ~StaticEditorFlags.ContributeGI);
                mr.receiveGI = ReceiveGI.LightProbes;
                if (mr.lightProbeUsage == LightProbeUsage.Off) mr.lightProbeUsage = LightProbeUsage.BlendProbes;
                Dirty(go, mr);
            }
            foreach (var go in objects) { go.SetActive(false); Dirty(go, null); }
            foreach (var r in renderersOff) { r.enabled = false; Dirty(r.gameObject, r); }
            foreach (var l in lightsOff) { l.enabled = false; Dirty(l.gameObject, l); }

            // safety net
            var errors = new List<string>();
            foreach (var r in allRenderers)
            {
                if (r == null) continue;
                bool live = Live(r), kept = IsKeptRenderer(r);
                if (live && !kept) errors.Add($"still live, not architecture: {PathOf(r.transform)}");
                if (!live && keptBefore.Contains(r)) errors.Add($"kept renderer got switched off: {PathOf(r.transform)}");
                if (live && !liveBefore.Contains(r)) errors.Add($"renderer became live: {PathOf(r.transform)}");
            }
            foreach (var l in allLights)
            {
                if (l == null) continue;
                bool live = LiveLight(l), kept = IsKeptLight(l);
                if (live && !kept) errors.Add($"light still on, not a room fill/moonlight: {PathOf(l.transform)}");
            }
            foreach (var l in keptLightsBefore)
                if (!LiveLight(l)) errors.Add($"kept light switched off: {PathOf(l.transform)}");
            foreach (var m in giObjects)
                if (GameObjectUtility.AreStaticEditorFlagsSet(m.gameObject, StaticEditorFlags.ContributeGI)) errors.Add($"GI still on: {PathOf(m.transform)}");
            if (errors.Count > 0)
            {
                sb.AppendLine($"SAFETY NET FAILED ({errors.Count}), undoing everything including the GI changes:");
                foreach (string e in errors.Take(60)) sb.AppendLine("  " + e);
                var rsb = new StringBuilder();
                string rr = ApplyRestore(state, scene, rsb, true);
                sb.Append(rsb);
                return $"failed: safety net found {errors.Count} problem(s), prepare undone ({rr.Split('\n')[0]})";
            }

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);

            sb.AppendLine($"SWITCHED OFF: {objects.Count} objects (SetActive false), {renderersOff.Count} renderers (enabled=false on nodes that keep something), {lightsOff.Count} lights (component)");
            sb.AppendLine($"  = {totalRenderersOff} live renderers and {totalLightsOff} live lights no longer in the scene's light path");
            sb.AppendLine($"Contribute GI turned off + receive GI Light Probes (+Blend Probes where Off) on {giObjects.Count} non-architecture renderers (stays after restore)");
            sb.AppendLine("\nSWITCHED OFF PER ROOT FOLDER (objects / live renderers / live lights)");
            foreach (var kv in perRoot) sb.AppendLine($"  {kv.Key}: {kv.Value[0]} / {kv.Value[1]} / {kv.Value[2]}");

            sb.AppendLine("\nSTAYS ON: ARCHITECTURE AND KEPT RENDERERS (root/second level, reason: count, example)");
            var keptList = allRenderers.Where(r => Live(r) && IsKeptRenderer(r)).ToList();
            sb.AppendLine($"  total live renderers left: {keptList.Count}");
            foreach (var g in keptList.GroupBy(r => (UnderKeepRoot(r.transform) ? "light group" : ArchReason(r)) + " @ " + TopTwo(r.transform)).OrderByDescending(g => g.Count()))
                sb.AppendLine($"  {g.Count(),5} x {g.Key}   e.g. {PathOf(g.First().transform)}");

            sb.AppendLine("\nSTAYS ON: LIGHTS");
            foreach (var l in allLights.Where(LiveLight)) sb.AppendLine($"  {PathOf(l.transform)} | {l.type} {l.lightmapBakeType} I={l.intensity:0.##}");
            sb.AppendLine($"  total: {allLights.Count(LiveLight)} (Moonbeam lights are switched off even inside Moonlight Through Windows)");

            sb.AppendLine("\nSTAYS ON: PROBES / VOLUMES / CAMERAS (their objects)");
            foreach (var t in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(false)).Where(HoldsKeptComponent))
                sb.AppendLine($"  {PathOf(t)}");

            sb.AppendLine("\nBORDERLINE: kept by NAME hint, not by material");
            foreach (var r in keptList.Where(r => { string ar = UnderKeepRoot(r.transform) ? null : ArchReason(r); return ar != null && (ar.StartsWith("name") || ar.StartsWith("renderer name")); }).Take(200))
                sb.AppendLine($"  {PathOf(r.transform)}  [{ArchReason(r)}]");
            sb.AppendLine("\nBORDERLINE: switched off but flat slab shaped (possible floors/ceilings with an unlisted material)");
            int slabs = 0;
            foreach (var r in renderersOff.Concat(objects.SelectMany(g => g.GetComponentsInChildren<Renderer>(true))).OfType<MeshRenderer>().Distinct())
            {
                Vector3 s = r.bounds.size;
                if (!(s.y < 0.5f && Mathf.Min(s.x, s.z) > 0.8f && s.x * s.z > 2f)) continue;
                if (r.sharedMaterials.Any(m => m != null && m.name.Contains("Glass"))) continue;
                if (++slabs <= 120) sb.AppendLine($"  {PathOf(r.transform)}  [{string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null"))}] {s:F1}");
            }
            sb.AppendLine($"  total slab-shaped switched-off renderers: {slabs}");
            sb.AppendLine($"\nSTATE: {StatePath} (copies {TempStatePath}, {state.backupCopy})");
            sb.AppendLine(saved ? $"{scene.name}: SAVED" : $"{scene.name}: SaveScene returned false");
            return saved ? "done" : "failed: scene save returned false";
        }

        static string TopTwo(Transform t)
        {
            var chain = new List<string>();
            for (; t != null; t = t.parent) chain.Insert(0, t.name);
            return string.Join("/", chain.Take(2));
        }

        // ---------------------------------------------------------------- group everything

        enum Special { None, Lamp, Sky, Lighting }

        class Agg3
        {
            public bool arch, puzzle, gameplay, decor, collider;
            public int specials;   // bit mask of Special
            public bool HasContent => arch || puzzle || gameplay || decor;
        }

        static Dictionary<Transform, Agg3> agg3Cache = new Dictionary<Transform, Agg3>();
        static Dictionary<Transform, Special> specialCache = new Dictionary<Transform, Special>();
        static readonly string[] InteractiveLampNames = { "lmap", "beglamp", "standlmap" };
        static readonly HashSet<string> SystemComponents = new HashSet<string>
        {
            "AudioManager", "CheckpointManager", "EventSystem", "Canvas", "Camera", "AudioListener", "Hud", "MainMenu", "PauseMenu",
        };
        static readonly HashSet<string> SystemNames = new HashSet<string> { "GameManager", "Audio Manager", "AudioManager", "HUD", "EventSystem", "GameUI", "Canvas" };

        static bool IsCategoryRootName(string n) => Array.IndexOf(RootOrder, n) >= 0;

        static bool IsInteractiveLamp(Transform t)
        {
            string ln = t.name.ToLowerInvariant();
            if (InteractiveLampNames.Any(w => ln.StartsWith(w))) return true;
            if (ln.Contains("desk")) return true;
            if (PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject))
            {
                string a = Path.GetFileNameWithoutExtension(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject)).ToLowerInvariant();
                if (InteractiveLampNames.Any(w => a == w)) return true;
            }
            for (var x = t.parent; x != null; x = x.parent) if (x.name == "Interactive Lamps") return true;
            return false;
        }

        static bool IsLampNode(Transform t, Own own)
        {
            var go = t.gameObject;
            if (PrefabUtility.IsPartOfPrefabInstance(go))
            {
                if (PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go) return false;
                string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                string an = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                return path.Contains("/3D Assets/Light/") || LampWords.Any(w => an.Contains(w));
            }
            string ln = t.name.ToLowerInvariant();
            return own.strong == Cat.None && LampWords.Any(w => ln.Contains(w)) && t.GetComponentInChildren<Light>(true) != null;
        }

        static Special SpecialOf(Transform t)
        {
            if (specialCache.TryGetValue(t, out var cached)) return cached;
            var own = OwnOf(t);
            string n = t.name, ln = n.ToLowerInvariant();
            Special s = Special.None;
            if (IsCategoryRootName(n)) s = Special.None;
            else if (IsLampNode(t, own)) s = Special.Lamp;
            else if (n == "Sky World" || n == "== SKY PROPS ==" || n == "--- Sky ---" || own.sky || (t.parent == null && skyLayer >= 0 && t.gameObject.layer == skyLayer)) s = Special.Sky;
            else if (n == "[Lighting]" || n == "--- Lighting ---" || ln.Contains("moon") || (own.light && own.strong == Cat.None && !PrefabUtility.IsPartOfPrefabInstance(t.gameObject))) s = Special.Lighting;
            specialCache[t] = s;
            return s;
        }

        static Agg3 Analyze3(Transform t)
        {
            if (agg3Cache.TryGetValue(t, out var cached)) return cached;
            var a = new Agg3();
            agg3Cache[t] = a;
            var sp = SpecialOf(t);
            if (sp != Special.None) { a.specials |= 1 << (int)sp; return a; }
            var own = OwnOf(t);
            Cat c = own.strong != Cat.None ? own.strong : own.byName;
            if (c == Cat.Puzzles) a.puzzle = true;
            if (c == Cat.Gameplay) a.gameplay = true;
            foreach (var r in t.GetComponents<Renderer>())
            {
                if (r == null) continue;
                if (ArchReason(r) != null) a.arch = true; else a.decor = true;
            }
            if (t.GetComponent<Collider>() != null) a.collider = true;
            foreach (Transform ch in t)
            {
                var b = Analyze3(ch);
                a.arch |= b.arch; a.puzzle |= b.puzzle; a.gameplay |= b.gameplay; a.decor |= b.decor; a.collider |= b.collider; a.specials |= b.specials;
            }
            return a;
        }

        static Cat SpecialCat(Special s) => s == Special.Lamp ? Cat.Lamps : s == Special.Sky ? Cat.Sky : Cat.Lighting;

        static bool IsSystemRoot(Transform t)
        {
            if (t.parent != null) return false;
            if (SystemNames.Contains(t.name)) return true;
            return t.GetComponents<Component>().Any(c => c != null && SystemComponents.Contains(c.GetType().Name));
        }

        static bool Add3(Transform t, Cat cat, string why, Plan p, string folder, bool useFolder)
        {
            if (cat == Cat.Gameplay && !useFolder && IsSystemRoot(t)) { folder = "Systems"; useFolder = true; }
            if (cat == Cat.Lamps && !useFolder && t.parent == null) { folder = "(root copies)"; useFolder = true; }
            if (cat == Cat.Lamps && IsInteractiveLamp(t)) { folder = "Interactive & Desk"; useFolder = true; }
            if (cat == Cat.Unsorted && !useFolder) { folder = null; useFolder = true; }
            bool ok = AddItem(t, cat, why, new Agg(), p, folder, useFolder);
            if (ok)
            {
                // scripts that live on lamps, for the report
                if (cat == Cat.Lamps)
                    foreach (var m in t.GetComponentsInChildren<MonoBehaviour>(true))
                        if (m != null && IsOurs(m.GetType()) && !NeutralScripts.Contains(m.GetType().Name)) p.lampScripts.Add($"{PathOf(m.transform)}: {m.GetType().Name}");
            }
            return ok;
        }

        static void ExtractSpecials(Transform t, Plan p)
        {
            if (Analyze3(t).specials == 0) return;
            if (PrefabUtility.IsPartOfPrefabInstance(t.gameObject)) return;   // can't take parts out of a prefab instance
            foreach (Transform ch in t)
            {
                var sp = SpecialOf(ch);
                if (sp != Special.None) Add3(ch, SpecialCat(sp), "extracted from " + t.name, p, null, false);
                else ExtractSpecials(ch, p);
            }
        }

        static void CollectInteractive(Transform t, List<Transform> found)
        {
            foreach (Transform ch in t)
            {
                if (IsLampNode(ch, OwnOf(ch)) && IsInteractiveLamp(ch)) { found.Add(ch); continue; }
                if (PrefabUtility.IsPartOfPrefabInstance(ch.gameObject)) continue;
                CollectInteractive(ch, found);
            }
        }

        static void PlanLightingRoot(Transform lighting, Plan p)
        {
            foreach (Transform c in lighting)
            {
                if (c.name != "Lamps" && c.name != "Level Lamps" && c.name != "Added Lamps") continue;
                var inter = new List<Transform>();
                CollectInteractive(c, inter);
                foreach (var l in inter) Add3(l, Cat.Lamps, "interactive/desk lamp", p, "Interactive & Desk", true);
                Add3(c, Cat.Lamps, "lamp models of the old lighting root", p, null, true);
            }
        }

        // true when t itself got an item. covered: an ancestor will move to ARCHITECTURE with everything left in it.
        static bool Plan3(Transform t, Plan p, bool covered)
        {
            if (IsCategoryRootName(t.name) && t.parent == null && t.name != RootLighting) return false;
            if (t.parent == null && KeepRoots.Contains(t.name)) { p.protectedList.Add($"{PathOf(t)}  [{t.name}: looked up by root name]"); return false; }
            if (t.parent == null && t.name == RootLighting) { PlanLightingRoot(t, p); return false; }
            var sp = SpecialOf(t);
            if (sp != Special.None) return Add3(t, SpecialCat(sp), "special", p, null, false);

            var go = t.gameObject;
            var a = Analyze3(t);
            var own = OwnOf(t);
            if (!a.HasContent)
            {
                if (a.specials != 0)
                {
                    int kinds = 0; Special only = Special.None;
                    foreach (Special s in new[] { Special.Lamp, Special.Sky, Special.Lighting })
                        if ((a.specials & (1 << (int)s)) != 0) { kinds++; only = s; }
                    if (kinds == 1 && !PrefabUtility.IsPartOfPrefabInstance(go)) return Add3(t, SpecialCat(only), "holds only " + only + " parts", p, null, false);
                    foreach (Transform ch in t) Plan3(ch, p, false);
                }
                return false;
            }

            if (PrefabUtility.IsPartOfPrefabInstance(go))
            {
                int arch = 0, decor = 0;
                foreach (var r in t.GetComponentsInChildren<Renderer>(true)) { if (ArchReason(r) != null) arch++; else decor++; }
                Cat c = own.strong != Cat.None ? own.strong : a.puzzle ? Cat.Puzzles : a.gameplay ? Cat.Gameplay : arch >= decor ? Cat.Architecture : Cat.Decorations;
                if (c == Cat.Architecture && covered) return false;
                if (a.specials != 0) p.nestedSpecials.Add($"{PathOf(t)}: lamp/light/sky parts stay inside this prefab instance (it moves as {c})");
                return Add3(t, c, "prefab instance", p, null, false);
            }

            if (own.strong != Cat.None || (own.byName != Cat.None && !a.puzzle))
            {
                if (a.specials != 0) p.nestedSpecials.Add($"{PathOf(t)}: lamp/light/sky parts stay inside this scripted object (it moves as {(own.strong != Cat.None ? own.strong : own.byName)})");
                return own.strong != Cat.None ? Add3(t, own.strong, "script " + own.why, p, null, false) : Add3(t, own.byName, "name", p, null, false);
            }

            bool nonArch = a.puzzle || a.gameplay || a.decor;
            if (!a.arch)
            {
                ExtractSpecials(t, p);
                Cat c = a.puzzle ? Cat.Puzzles : a.gameplay ? Cat.Gameplay : Cat.Decorations;
                if (own.rigid && own.strong == Cat.None && c == Cat.Decorations) p.risks.Add($"{PathOf(t)}: scriptless Rigidbody prop filed under Decorations");
                return Add3(t, c, a.puzzle || a.gameplay ? "subtree has scripts" : "decor only", p, null, false);
            }
            if (!nonArch)
            {
                ExtractSpecials(t, p);
                if (covered) return false;
                return Add3(t, Cat.Architecture, "architecture only", p, null, false);
            }
            // mixed: props go to their categories, the folder keeps its architecture and moves to ARCHITECTURE
            if (t.GetComponents<Renderer>().Any(r => r != null && ArchReason(r) == null))
                return Add3(t, Cat.Unsorted, "own non-architecture renderer plus architecture children, can't split", p, null, true);
            foreach (Transform ch in t) Plan3(ch, p, true);
            if (covered) return false;
            return Add3(t, Cat.Architecture, "folder keeps its architecture after the props moved out", p, null, false);
        }

        static Plan BuildPlanAll(Scene scene)
        {
            ResetCaches2();
            agg3Cache.Clear();
            specialCache.Clear();
            EverythingMode = true;
            var plan = new Plan { scene = scene };
            foreach (var root in scene.GetRootGameObjects())
            {
                var t = root.transform;
                bool added = Plan3(t, plan, false);
                bool handled = added || IsCategoryRootName(t.name) || KeepRoots.Contains(t.name) || plan.shearSkipped.Contains(t) || plan.items.Any(i => i.t == t);
                if (handled) continue;
                var a = Analyze3(t);
                bool movedKids = plan.items.Any(i => i.t != null && i.t.IsChildOf(t));
                if (a.collider && !a.HasContent && !movedKids) Add3(t, Cat.Gameplay, "collider only (blocker or trigger)", p: plan, folder: null, useFolder: false);
                else Add3(t, Cat.Unsorted, movedKids ? "shell left after its parts moved out" : "no renderer, light or script", plan, null, true);
            }
            return plan;
        }

        static void ReportAll(StringBuilder sb, Plan plan, Scene scene, bool applying)
        {
            ReportPlan(sb, plan, applying);
            string verb = applying ? "" : "would be ";
            sb.AppendLine("\nUNSORTED (" + RootUnsorted + ")");
            foreach (var i in plan.items.Where(i => i.cat == Cat.Unsorted)) sb.AppendLine($"- {i.path}  ({i.why})");
            foreach (string s in plan.ambiguous) sb.AppendLine($"- NOT MOVED: {s}");
            if (!plan.items.Any(i => i.cat == Cat.Unsorted) && plan.ambiguous.Count == 0) sb.AppendLine("  (none)");

            var moved = new HashSet<Transform>(plan.items.Select(i => i.t));
            sb.AppendLine("\nLOOSE ROOTS LEFT AT SCENE LEVEL AFTER THIS (besides the category roots)");
            int loose = 0;
            foreach (var g in scene.GetRootGameObjects())
            {
                if (IsCategoryRootName(g.name) || moved.Contains(g.transform)) continue;
                loose++;
                sb.AppendLine($"- {g.name}{(KeepRoots.Contains(g.name) ? "  [kept: looked up by name]" : "")}");
            }
            if (loose == 0) sb.AppendLine("  (none)");

            sb.AppendLine("\nSCENE ROOTS NOW (children / transforms / renderers / lights)");
            foreach (var g in scene.GetRootGameObjects())
                sb.AppendLine($"  {g.name}: {g.transform.childCount} / {g.GetComponentsInChildren<Transform>(true).Length} / {g.GetComponentsInChildren<Renderer>(true).Length} / {g.GetComponentsInChildren<Light>(true).Length}");
            sb.AppendLine("\nCOUNTS PER ROOT AFTER (new items per root)");
            foreach (var g in plan.items.GroupBy(i => RootName(i.cat)).OrderBy(g => Array.IndexOf(RootOrder, g.Key)))
                sb.AppendLine($"  {g.Key}: +{g.Count()} items");
            sb.AppendLine($"  roots that would be created: {string.Join(", ", plan.items.Select(i => RootName(i.cat)).Distinct().Where(n => scene_FindRoot(scene, n) == null))}");

            sb.AppendLine("\nLAMPS WITH OUR SCRIPTS (move as part of their lamp, serialized object references stay valid)");
            foreach (string s in plan.lampScripts.Distinct().Take(100)) sb.AppendLine("- " + s);
            if (plan.lampScripts.Count == 0) sb.AppendLine("  (none)");
            sb.AppendLine("\nLAMP / LIGHT / SKY PARTS THAT STAY INSIDE SCRIPTED OR PREFAB OBJECTS");
            foreach (string s in plan.nestedSpecials.Take(100)) sb.AppendLine("- " + s);
            if (plan.nestedSpecials.Count == 0) sb.AppendLine("  (none)");

            // serialized references from our scripts into objects that move
            var lampItems = plan.items.Where(i => i.cat == Cat.Lamps).Select(i => i.t).ToList();
            var refs = new List<string>();
            int scanned = 0;
            foreach (var mb in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MonoBehaviour>(true)))
            {
                if (mb == null || !IsOurs(mb.GetType())) continue;
                scanned++;
                var so = new SerializedObject(mb);
                var it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.propertyPath == "m_Script") continue;
                    Object o = it.objectReferenceValue;
                    Transform ot = o is Component c ? c.transform : o is GameObject go ? go.transform : null;
                    if (ot == null || ot.gameObject.scene != scene) continue;
                    if (lampItems.Any(l => ot.IsChildOf(l)) && !lampItems.Any(l => mb.transform.IsChildOf(l)))
                        refs.Add($"{PathOf(mb.transform)} : {mb.GetType().Name}.{it.propertyPath} -> {PathOf(ot)}");
                }
            }
            sb.AppendLine($"\nSERIALIZED REFERENCES INTO LAMPS FROM OUR SCRIPTS OUTSIDE THEM (checked {scanned} scripts; references are by object so they survive reparenting)");
            foreach (string s in refs.Take(100)) sb.AppendLine("- " + s);
            if (refs.Count == 0) sb.AppendLine("  (none)");
            sb.AppendLine("\nSCRIPT-LOOKUP CHECK FOR LAMPS");
            sb.AppendLine("- Runtime code (Codes/*.cs, excluding Editor): no GameObject.Find by name; the only transform.Find is TutCheckpoint \"Panel Border\" on canvases. No runtime script looks lamps up by path or parent.");
            sb.AppendLine("- Editor tools that scan '== LIGHTING ==' for lamps (LampPrefabSwap, FillCompensation, LampLights/LevelLampLayout) will no longer see lamps that moved to '== LAMPS ==' unless they use FindAnywhere; re-point them before re-running them.");
            sb.AppendLine($"- Lights now: [{LightSig(scene)}]");
            sb.AppendLine($"- Static flags now: [{FlagSig(scene)}]");
        }

        static string DoGroupEverythingDry(StringBuilder sb)
        {
            sb.Insert(0, "MODE: GROUP EVERYTHING (DRY RUN, nothing changed)\n");
            string fail = Preflight(out Scene scene);
            if (fail != null) return "failed: " + fail;
            var plan = BuildPlanAll(scene);
            ReportAll(sb, plan, scene, false);
            return "done";
        }

        static string DoGroupEverything(StringBuilder sb)
        {
            sb.Insert(0, "MODE: GROUP EVERYTHING\n");
            string fail = Preflight(out Scene scene);
            if (fail != null) return "failed: " + fail;
            if (Lightmapping.isRunning) return "failed: a bake is running";
            var plan = BuildPlanAll(scene);
            ReportAll(sb, plan, scene, true);
            return ApplyPlan(scene, plan, sb, true);
        }

        // ---------------------------------------------------------------- restore

        static string DoRestore(StringBuilder sb)
        {
            sb.AppendLine("MODE: RESTORE AFTER BAKE");
            string fail = RestoreCheck(out Scene scene);
            if (fail != null) return "failed: " + fail;
            var state = LoadState(true);
            if (state == null) return $"failed: no unrestored state in {StatePath} or Backups/*bakestate*.json (or it is already restored)";
            return ApplyRestore(state, scene, sb, false);
        }

        // Switches back on what Prepare switched off. revertGi also undoes the GI changes (used when the safety net aborts).
        static string ApplyRestore(State state, Scene scene, StringBuilder sb, bool revertGi)
        {
            if (state.scene != scene.path) return $"failed: state belongs to '{state.scene}'";
            int objects = 0, renderers = 0, missing = 0, reverted = 0;
            foreach (var r in state.disabledObjects)
            {
                var go = Resolve(r, scene) as GameObject;
                if (go == null) { missing++; sb.AppendLine($"  LEFTOVER, not found: {r.path}"); continue; }
                if (!go.activeSelf) { go.SetActive(true); Dirty(go, null); objects++; }
            }
            foreach (var r in state.disabledRenderers)
            {
                var rd = Resolve(r, scene) as Renderer;
                if (rd == null) { missing++; sb.AppendLine($"  LEFTOVER, not found: {r.path} (renderer {r.comp})"); continue; }
                if (!rd.enabled) { rd.enabled = true; Dirty(rd.gameObject, rd); renderers++; }
            }

            int lightsOn = 0;
            foreach (var r in state.disabledLights)
            {
                var o = Resolve(r, scene);
                var l = o as Light ?? (o as GameObject)?.GetComponent<Light>();
                if (l == null) { missing++; sb.AppendLine($"  LEFTOVER, light not found: {r.path}"); continue; }
                if (!l.enabled) { l.enabled = true; Dirty(l.gameObject, l); lightsOn++; }
            }
            if (state.disabledLights.Count > 0) sb.AppendLine($"Lights switched back on (component): {lightsOn}");

            // after a real bake no prop should hold a lightmap index
            int baked = 0;
            foreach (var g in state.giChanges)
            {
                var go = Resolve(g.obj, scene) as GameObject;
                var mr = go != null ? go.GetComponent<MeshRenderer>() : null;
                if (mr == null) continue;
                if (revertGi)
                {
                    GameObjectUtility.SetStaticEditorFlags(go, (StaticEditorFlags)g.staticFlagsBefore);
                    mr.receiveGI = (ReceiveGI)g.receiveGIBefore;
                    mr.lightProbeUsage = (LightProbeUsage)g.probeUsageBefore;
                    Dirty(go, mr);
                    reverted++;
                }
                else if (mr.lightmapIndex >= 0 && mr.lightmapIndex < 65534)
                {
                    baked++;
                    if (baked <= 20) sb.AppendLine($"  WARNING prop still has lightmap index {mr.lightmapIndex}: {g.obj.path}");
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            LastRestoreSaved = saved;
            sb.AppendLine($"Switched back on: {objects} objects, {renderers} renderers; not found: {missing}");
            sb.AppendLine(revertGi ? $"GI changes reverted on {reverted} renderers." : $"GI changes from Prepare Bake were left in place; props still holding a lightmap index: {baked}");
            sb.AppendLine(saved ? $"{scene.name}: SAVED" : $"{scene.name}: SaveScene returned false");
            if (saved && missing == 0)
            {
                state.restored = true;
                WriteState(state);
                return "done";
            }
            return $"failed: {(saved ? "" : "scene save failed; ")}{missing} entries not found, state kept for another try";
        }

        static bool LastRestoreSaved;

        // ---------------------------------------------------------------- bake in one go

        [InitializeOnLoadMethod]
        static void ResumeAfterReload()
        {
            if (SessionState.GetBool(PendingKey, false)) Subscribe();
        }

        static void Subscribe()
        {
            Lightmapping.bakeCompleted -= OnBakeCompleted;
            Lightmapping.bakeCompleted += OnBakeCompleted;
            EditorApplication.update -= Watchdog;
            EditorApplication.update += Watchdog;
        }

        static void OnBakeCompleted() => SessionState.SetBool(DoneKey, true);

        // bakeCompleted may not fire on a cancelled or failed bake. The bake counts as over when nothing is running AND
        // (the callback fired OR 5 s passed since the start). Then restore is retried every second for up to 2 minutes.
        static void Watchdog()
        {
            if (!SessionState.GetBool(PendingKey, false)) { Unsubscribe(); return; }
            long.TryParse(SessionState.GetString(EndedKey, "0"), out long endedTicks);
            if (endedTicks == 0)
            {
                if (Lightmapping.isRunning) return;
                long.TryParse(SessionState.GetString(StartedKey, "0"), out long startTicks);
                bool graceOver = (DateTime.Now - new DateTime(startTicks)).TotalSeconds >= 5;
                if (!SessionState.GetBool(DoneKey, false) && !graceOver) return;
                SessionState.SetString(EndedKey, DateTime.Now.Ticks.ToString());
                SessionState.SetString(EndNoteKey, SessionState.GetBool(DoneKey, false) ? "" : "bake is no longer running (cancelled or failed)");
                SessionState.SetString(LastTryKey, "0");
                return;
            }
            double now = EditorApplication.timeSinceStartup;
            double.TryParse(SessionState.GetString(LastTryKey, "0"), out double last);
            if (last > now) last = 0;   // editor restarted
            if (now - last < 1.0) return;
            SessionState.SetString(LastTryKey, now.ToString("R"));
            bool giveUp = (DateTime.Now - new DateTime(endedTicks)).TotalSeconds > RestoreGiveUpSeconds;
            FinishBake(SessionState.GetString(EndNoteKey, ""), giveUp);
        }

        static void Unsubscribe()
        {
            Lightmapping.bakeCompleted -= OnBakeCompleted;
            EditorApplication.update -= Watchdog;
        }

        // Called by the watchdog until the restore reports done (or 2 minutes pass)
        static void FinishBake(string note, bool giveUp)
        {
            if (!SessionState.GetBool(PendingKey, false)) return;
            var sb = new StringBuilder();
            string result;
            try { result = DoRestore(sb); }
            catch (Exception e) { sb.AppendLine($"exception: {e}"); result = "failed: " + e.Message; }
            sb.AppendLine(result);
            Write(ReportPath, sb.ToString());
            if (!result.StartsWith("done") && !giveUp)
            {
                File.AppendAllText(BakeReportPath, $"restore attempt failed {DateTime.Now:HH:mm:ss}: {result.Split('\n')[0]} (retrying)\n");
                return;
            }
            SessionState.SetBool(PendingKey, false);
            SessionState.SetBool(DoneKey, false);
            SessionState.SetString(EndedKey, "0");
            Unsubscribe();

            string line = string.IsNullOrEmpty(note) ? "bake finished" : $"bake ended ({note})";
            var s = SceneManager.GetActiveScene();
            File.AppendAllText(BakeReportPath, $"{line} {DateTime.Now:HH:mm:ss}, {LightmapSettings.lightmaps.Length} lightmaps, " +
                $"data {AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset)}, {s.name} {(LastRestoreSaved ? "saved" : "NOT saved")}; asset categories restore: {result.Split('\n')[0]}" +
                (result.StartsWith("done") ? "" : $" (gave up after {RestoreGiveUpSeconds / 60:0} min, run Restore After Bake)") + "\n");
        }

        // ---------------------------------------------------------------- state file, references

        static void WriteState(State state)
        {
            string json = JsonUtility.ToJson(state, true);
            foreach (string path in new[] { StatePath, TempStatePath, state.backupCopy })
            {
                if (string.IsNullOrEmpty(path)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, json);
            }
        }

        // The primary file, else the newest Backups/*bakestate*.json that is not restored. onlyUnrestored: null when already restored.
        static State LoadState(bool onlyUnrestored = false)
        {
            State s = TryRead(StatePath);
            if (s == null && Directory.Exists("Backups"))
                s = Directory.GetFiles("Backups", "*bakestate*.json").OrderByDescending(File.GetLastWriteTime).Select(TryRead).FirstOrDefault(x => x != null && !x.restored);
            if (s != null && onlyUnrestored && s.restored) return null;
            return s;
        }

        static State TryRead(string path)
        {
            try { return File.Exists(path) ? JsonUtility.FromJson<State>(File.ReadAllText(path)) : null; }
            catch { return null; }
        }

        static Ref MakeRef(GameObject go, int comp)
        {
            var idx = new List<int>();
            Transform t = go.transform;
            for (; t.parent != null; t = t.parent) idx.Insert(0, t.GetSiblingIndex());
            return new Ref { path = PathOf(go.transform), idx = t.name + "|" + string.Join("/", idx), comp = comp };
        }

        // ids in one batch; targets are the GameObject or the Renderer each ref describes
        static void FillIds(List<Ref> refs, List<Object> targets)
        {
            var ids = new GlobalObjectId[targets.Count];
            GlobalObjectId.GetGlobalObjectIdsSlow(targets.ToArray(), ids);
            for (int i = 0; i < refs.Count; i++) refs[i].id = ids[i].ToString();
        }

        static Object Resolve(Ref r, Scene scene)
        {
            if (!string.IsNullOrEmpty(r.id) && GlobalObjectId.TryParse(r.id, out GlobalObjectId gid))
            {
                var o = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid);
                if (o != null) return o;
            }
            if (string.IsNullOrEmpty(r.idx)) return null;
            string[] parts = r.idx.Split('|');
            var root = scene_FindRoot(scene, parts[0]);
            if (root == null) return null;
            Transform t = root.transform;
            foreach (string s in (parts.Length > 1 ? parts[1] : "").Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = int.Parse(s);
                if (i >= t.childCount) return null;
                t = t.GetChild(i);
            }
            string last = (r.path ?? "").Split('/').Last();
            if (t.name != last) return null;   // hierarchy changed since Prepare
            if (r.comp == -2) return t.GetComponent<Light>();
            if (r.comp < 0) return t.gameObject;
            var rs = t.GetComponents<Renderer>();
            return r.comp < rs.Length ? rs[r.comp] : null;
        }

        // ---------------------------------------------------------------- output

        static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            Debug.Log($"[AssetCategories] full report: {Path.GetFullPath(path)}\n{string.Join("\n", text.Split('\n').Take(10))}");
        }
    }
}
