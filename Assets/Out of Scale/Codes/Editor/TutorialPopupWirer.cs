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
    // Tools > Out of Scale > Tutorial Pop-ups > ...
    // Survey: reports where the stairs, the study and the podiums are (Temp/ClaudeCommands/TutPopups.report).
    public static class TutorialPopupWirer
    {
        const string ScenePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string ReportPath = "Temp/ClaudeCommands/TutPopups.report";

        [MenuItem("Tools/Out of Scale/Tutorial Pop-ups/Survey")]
        public static void Survey()
        {
            var r = new StringBuilder();
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            r.AppendLine($"Final scene loaded: {scene.IsValid() && scene.isLoaded}; active scene: {SceneManager.GetActiveScene().path}");
            if (!scene.IsValid() || !scene.isLoaded) { Write(r); return; }

            var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
            foreach (var t in all)
            {
                string n = t.name;
                bool interesting = n.StartsWith("Stair") || n.Contains("Broken Stair") || n == "Telescope" || n.Contains("Gramophone")
                                   || n.Contains("Checkpoint") || n.StartsWith("Podium") || n.Contains("Bookshel");
                if (interesting) r.AppendLine($"{Path(t)}  pos {t.position}  bounds {Bounds(t)}");
            }
            foreach (var e in all.Select(t => t.GetComponent<TriggerPressEEnabler>()).Where(e => e != null))
            {
                var so = new SerializedObject(e);
                var target = so.FindProperty("targetObject").objectReferenceValue as GameObject;
                r.AppendLine($"PressE {Path(e.transform)} pos {e.transform.position} -> target {(target ? Path(target.transform) : "none")}");
            }
            foreach (var g in all.Select(t => t.GetComponent<SizeGun>()).Where(c => c != null))
                r.AppendLine($"SizeGun {Path(g.transform)} activeSelf {g.gameObject.activeSelf}");
            foreach (var g in all.Select(t => t.GetComponent<UltraGlove>()).Where(c => c != null))
                r.AppendLine($"UltraGlove {Path(g.transform)} activeSelf {g.gameObject.activeSelf}");
            foreach (var t in all.Where(t => t.CompareTag("Player")))
                r.AppendLine($"Player-tagged {Path(t)} pos {t.position}");
            var tel = all.FirstOrDefault(t => t.name == "Telescope");
            if (tel != null)
                foreach (var t in all.Where(t => t.name.Contains("Door") && Vector3.Distance(t.position, tel.position) < 20f))
                    r.AppendLine($"Door near telescope {Path(t)} pos {t.position} bounds {Bounds(t)}");
            // Everything solid around the start stairs, to find the landing before the jump
            var area = new UnityEngine.Bounds(new Vector3(-38f, 5f, -5f), new Vector3(30f, 12f, 26f));
            foreach (var c in all.SelectMany(t => t.GetComponents<Collider>()))
                if (!c.isTrigger && c.enabled && area.Intersects(c.bounds) && c.bounds.size.y < 10f)
                    r.AppendLine($"Col {Path(c.transform)} min {c.bounds.min} max {c.bounds.max}");
            foreach (var v in all.Select(t => t.GetComponent<Volume>()).Where(v => v != null && v.name == "Prompt Blur"))
                r.AppendLine("Prompt Blur volume present");
            Write(r);
        }

        // Wire: under "[Tutorial Prompts]" puts each ControlPrompt canvas, a "Popup - <name>" holding its TutCheckpoint
        // (no collider, so only a trigger can start it) and a "Tutorial Trigger - <name>" holding a TutorialPopupTrigger.
        // Safe to re-run: a trigger that already exists keeps its position, size and delay (your tweaks); only its
        // links are refreshed. Also retitles the Rotate prompt "Rotate and Tilt" and hides its "Tap to carry" item.
        const string PromptFolder = "Assets/Out of Scale/UI/ControlPrompts";

        struct Spot
        {
            public string name;
            public TutorialPopupTrigger.ShowWhen when;
            public float delay;
            public Vector3 center, size;
            public string podium; // pick-up modes: the podium whose target is the item
        }

        static readonly Spot[] Spots =
        {
            // the landing at the top of the first flight, right before the gap to the next flight
            new Spot { name = "Jump", when = TutorialPopupTrigger.ShowWhen.PlayerEntersZone, delay = 0f,
                       center = new Vector3(-33.8f, 6.6f, -13.65f), size = new Vector3(1.9f, 3f, 3.1f) },
            new Spot { name = "Resize", when = TutorialPopupTrigger.ShowWhen.SizeGunPickedUp, delay = 0.75f,
                       podium = "Podium", center = new Vector3(-40.64f, 8.3f, 4.38f) },
            new Spot { name = "Grab", when = TutorialPopupTrigger.ShowWhen.UltraGlovePickedUp, delay = 0.75f,
                       podium = "Podium (1)", center = new Vector3(-20.84f, 12.1f, 39.24f) },
            // just inside the study's doorway (Door (27)), telescope room
            new Spot { name = "Rotate", when = TutorialPopupTrigger.ShowWhen.PlayerEntersZone, delay = 0.5f,
                       center = new Vector3(-11.9f, 16.45f, 39.19f), size = new Vector3(1.6f, 3f, 3.6f) },
        };

        [MenuItem("Tools/Out of Scale/Tutorial Pop-ups/Wire")]
        public static void Wire()
        {
            var r = new StringBuilder();
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                r.AppendLine("OutOfScale Final.unity is not open; open it first");
                Write(r);
                return;
            }
            bool hadUnsavedEdits = scene.isDirty;

            FixRotatePrefab(r);
            Volume blur = TutCheckpointWirer.EnsureBlurVolume(scene);

            Transform holder = Find(scene, "[Tutorial Prompts]");
            if (holder == null)
            {
                var go = new GameObject("[Tutorial Prompts]");
                SceneManager.MoveGameObjectToScene(go, scene);
                holder = go.transform;
            }

            foreach (var s in Spots)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PromptFolder}/ControlPrompt_{s.name}.prefab");
                if (prefab == null) { r.AppendLine($"{s.name}: prefab missing, skipped"); continue; }

                Transform prompt = Find(scene, "ControlPrompt_" + s.name);
                if (prompt == null)
                    prompt = ((GameObject)PrefabUtility.InstantiatePrefab(prefab, scene)).transform;
                prompt.SetParent(holder, false);
                var canvas = prompt.GetComponent<Canvas>();
                canvas.enabled = false;

                Transform popupT = Child(holder, "Popup - " + s.name, out _);
                var popup = popupT.GetComponent<TutCheckpoint>();
                if (popup == null) popup = popupT.gameObject.AddComponent<TutCheckpoint>();
                popup.controlCanvas = new[] { canvas };
                popup.trigger = new GameObject[0];
                popup.blurVolume = blur;
                EditorUtility.SetDirty(popup);

                Transform trigT = Child(holder, "Tutorial Trigger - " + s.name, out bool created);
                var trig = trigT.GetComponent<TutorialPopupTrigger>();
                if (trig == null) trig = trigT.gameObject.AddComponent<TutorialPopupTrigger>();
                trig.popup = popup;
                trig.showWhen = s.when;
                if (created)
                {
                    trigT.position = s.center;
                    trig.delay = s.delay;
                }
                var box = trigT.GetComponent<BoxCollider>();
                if (s.when == TutorialPopupTrigger.ShowWhen.PlayerEntersZone)
                {
                    if (box == null) { box = trigT.gameObject.AddComponent<BoxCollider>(); box.size = s.size; }
                    box.isTrigger = true;
                }
                else
                {
                    if (box != null) Object.DestroyImmediate(box);
                    var press = scene.GetRootGameObjects()
                        .SelectMany(g => g.GetComponentsInChildren<TriggerPressEEnabler>(true))
                        .FirstOrDefault(e => e.name == s.podium);
                    trig.podium = press;
                    trig.item = press != null
                        ? new SerializedObject(press).FindProperty("targetObject").objectReferenceValue as GameObject
                        : null;
                }
                EditorUtility.SetDirty(trig);
                r.AppendLine($"{s.name}: {s.when}, delay {trig.delay}s, at {trigT.position}" +
                             (trig.podium != null ? $", podium {Path(trig.podium.transform)} gives {(trig.item ? Path(trig.item.transform) : "?")}" : "") +
                             (created ? " (new)" : " (kept your placement)"));
            }

            EditorSceneManager.MarkSceneDirty(scene);
            if (hadUnsavedEdits)
                r.AppendLine("Scene had unsaved edits, so it is wired but NOT saved; save it yourself");
            else
            {
                EditorSceneManager.SaveScene(scene);
                r.AppendLine("Scene saved");
            }
            Write(r);
        }

        static void FixRotatePrefab(StringBuilder r)
        {
            string path = $"{PromptFolder}/ControlPrompt_Rotate.prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var title = root.transform.Find("Panel Border/Panel/Title");
                var tmp = title != null ? title.GetComponent<TMPro.TMP_Text>() : null;
                if (tmp != null) tmp.text = "Rotate and Tilt";
                var carry = root.transform.Find("Panel Border/Panel/Controls/Tap to carry Item");
                if (carry != null) carry.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                r.AppendLine($"Rotate prompt: title {(tmp != null ? "set to 'Rotate and Tilt'" : "NOT FOUND")}, " +
                             $"Tap to carry {(carry != null ? "hidden" : "NOT FOUND")}");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static Transform Child(Transform parent, string name, out bool created)
        {
            Transform t = parent.Find(name);
            created = t == null;
            if (created)
            {
                t = new GameObject(name).transform;
                t.SetParent(parent, false);
            }
            return t;
        }

        static Transform Find(Scene scene, string name)
        {
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t;
            return null;
        }

        static string Bounds(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0)
            {
                var cs = t.GetComponentsInChildren<Collider>(true);
                if (cs.Length == 0) return "-";
                var cb = cs[0].bounds; foreach (var c in cs) cb.Encapsulate(c.bounds);
                return $"min {cb.min} max {cb.max}";
            }
            var b = rs[0].bounds; foreach (var x in rs) b.Encapsulate(x.bounds);
            return $"min {b.min} max {b.max}";
        }

        static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;

        static void Write(StringBuilder r)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, r.ToString());
            Debug.Log("[TutorialPopupWirer]\n" + r);
        }
    }
}
