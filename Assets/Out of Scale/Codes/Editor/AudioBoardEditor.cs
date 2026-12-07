using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OutOfScale
{
    // Inspector for the scene's Audio Manager board (AudioBoard):
    //   Background music   pick the track for this scene, preview it, set its volume
    //   Sounds by type     Environment / Player / Interact / Music / UI, each sound with its clips, volume and
    //                      the objects in this scene that use it. Edits go straight into the AudioManager prefab.
    //   Other audio        AudioSources in the scene that play a clip directly instead of through the library
    // "Used by" comes from a scan of the open scene (sound ids in components' fields, and ids written in a script's
    // code for every object that has that script). Rescan after adding or changing objects.
    [CustomEditor(typeof(AudioBoard))]
    public class AudioBoardEditor : Editor
    {
        const string ManagerPrefab = "Assets/Out of Scale/Audio/Resources/AudioManager.prefab";
        const string MusicFolder = "Assets/Out of Scale/Audio/Music";
        const string CodeFolder = "Assets/Out of Scale/Codes";

        static readonly AudioManager.Category[] Groups =
        {
            AudioManager.Category.Environment, AudioManager.Category.Player, AudioManager.Category.Interact,
            AudioManager.Category.Music, AudioManager.Category.UI,
        };
        static readonly string[] GroupNames = { "Environment", "Player", "Interact", "Background Music", "UI / Menu" };

        static readonly Dictionary<AudioManager.Category, bool> groupOpen = new Dictionary<AudioManager.Category, bool>();
        static readonly HashSet<string> soundOpen = new HashSet<string>();
        static bool otherOpen;

        SerializedObject library;
        AudioManager manager;
        string search = "";

        // scan results
        Dictionary<string, List<Use>> uses;
        List<AudioSource> directSources;
        AudioClip[] tracks;
        string[] trackNames;

        struct Use
        {
            public Object target;   // a scene object, or a script asset when no object in the scene has it
            public string how;
        }

        void OnEnable()
        {
            manager = AssetDatabase.LoadAssetAtPath<AudioManager>(ManagerPrefab);
            if (manager != null) library = new SerializedObject(manager);
            LoadTracks();
            Scan();
        }

        void OnDisable() => StopPreview();

        public override void OnInspectorGUI()
        {
            DrawMusic();
            EditorGUILayout.Space(10);
            DrawAmbience();
            EditorGUILayout.Space(10);
            DrawGroupVolumes();
            EditorGUILayout.Space(10);

            if (library == null)
            {
                EditorGUILayout.HelpBox($"No AudioManager prefab at {ManagerPrefab}.", MessageType.Error);
                return;
            }
            library.Update();

            using (new EditorGUILayout.HorizontalScope())
            {
                search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
                if (GUILayout.Button("Rescan scene", GUILayout.Width(100))) Scan();
                if (GUILayout.Button("Open prefab", GUILayout.Width(90))) AssetDatabase.OpenAsset(manager.gameObject);
            }
            EditorGUILayout.Space(4);

            var sounds = library.FindProperty("sounds");
            var byGroup = new Dictionary<AudioManager.Category, List<int>>();
            foreach (var g in Groups) byGroup[g] = new List<int>();
            var list = Sounds();
            for (int i = 0; i < sounds.arraySize && i < list.Count; i++)
            {
                if (list[i] == null) continue;
                if (search.Length > 0 && (list[i].id ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                byGroup[AudioManager.ResolveCategory(list[i])].Add(i);
            }

            for (int g = 0; g < Groups.Length; g++)
            {
                var cat = Groups[g];
                var idx = byGroup[cat];
                int used = idx.Count(i => UsesOf(list[i].id).Count > 0);
                groupOpen.TryGetValue(cat, out bool open);
                open = EditorGUILayout.BeginFoldoutHeaderGroup(open || search.Length > 0,
                    $"{GroupNames[g]}   ({idx.Count} sounds, {used} used in this scene)");
                if (search.Length == 0) groupOpen[cat] = open;
                if (open)
                    foreach (int i in idx) DrawSound(sounds.GetArrayElementAtIndex(i), list[i]);
                EditorGUILayout.EndFoldoutHeaderGroup();
            }

            EditorGUILayout.Space(6);
            otherOpen = EditorGUILayout.BeginFoldoutHeaderGroup(otherOpen,
                $"Other audio in this scene   ({directSources?.Count ?? 0} AudioSources playing clips directly)");
            if (otherOpen && directSources != null)
            {
                foreach (var src in directSources)
                {
                    if (src == null) continue;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(src.name, EditorStyles.linkLabel, GUILayout.Width(180))) Ping(src.gameObject);
                        EditorGUILayout.ObjectField(src.clip, typeof(AudioClip), false);
                        PreviewButtons(src.clip);
                    }
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();

            if (library.ApplyModifiedProperties())
            {
                EditorUtility.SetDirty(manager);
                AssetDatabase.SaveAssetIfDirty(manager);
            }
        }

        // ---------- Background music ----------

        void DrawMusic()
        {
            var board = (AudioBoard)target;
            serializedObject.Update();
            EditorGUILayout.LabelField("Background Music", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("playMusic"), new GUIContent("Play Music"));

            using (new EditorGUI.DisabledScope(!board.playMusic))
            {
                var musicProp = serializedObject.FindProperty("music");
                int current = Array.IndexOf(tracks, board.music);
                using (new EditorGUILayout.HorizontalScope())
                {
                    int picked = EditorGUILayout.Popup("Track", current < 0 ? 0 : current + 1, trackNames);
                    if (picked != (current < 0 ? 0 : current + 1))
                        musicProp.objectReferenceValue = picked == 0 ? board.music : tracks[picked - 1];
                    PreviewButtons(board.music);
                }
                EditorGUILayout.PropertyField(musicProp, new GUIContent("Clip", "Any clip; the list above has the tracks in Audio/Music."));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("musicVolume"), new GUIContent("Volume"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("musicFade"), new GUIContent("Fade In (s)"));
            }
            if (serializedObject.ApplyModifiedProperties() && Application.isPlaying)
                board.ApplyMusic();

            EditorGUILayout.HelpBox(board.playMusic && board.music != null
                ? $"\"{board.music.name}\" plays when this scene starts (replaces the scene's MusicCue music)."
                : "No background music in this scene.", MessageType.None);
        }

        // The scene's background loops (the MusicCue's ambience and layer, or the prefab's default ambience),
        // each with a volume slider. The volume is the sound's library volume, so it is the same in every scene.
        void DrawAmbience()
        {
            if (library == null) return;
            library.Update();
            var board = (AudioBoard)target;
            var cue = board.gameObject.scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<MusicCue>(true)).FirstOrDefault();
            string amb = cue != null && !string.IsNullOrEmpty(cue.ambience)
                ? cue.ambience : (string)typeof(AudioManager).GetField("ambience", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(manager);
            string layer = cue != null ? cue.layer : null;

            EditorGUILayout.LabelField("Background Ambience", EditorStyles.boldLabel);
            if (string.IsNullOrEmpty(amb) && string.IsNullOrEmpty(layer))
            {
                EditorGUILayout.LabelField("No background loop in this scene.", EditorStyles.miniLabel);
                return;
            }
            bool changed = false;
            if (!string.IsNullOrEmpty(amb)) changed |= VolumeRow("Ambience", amb, out _);
            if (!string.IsNullOrEmpty(layer) && VolumeRow("Layer", layer, out float v))
            {
                changed = true;
                if (Application.isPlaying && cue != null) cue.RefreshLayerVolume(v);
            }
            if (changed && library.ApplyModifiedProperties())
            {
                EditorUtility.SetDirty(manager);
                AssetDatabase.SaveAssetIfDirty(manager);
                if (Application.isPlaying)
                {
                    // the running game uses its own copy of the library: copy the new volumes across
                    var live = AudioManager.Instance;
                    var f = typeof(AudioManager).GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (live != null && f != null)
                    {
                        var src = Sounds();
                        foreach (var ls in (List<AudioManager.Sound>)f.GetValue(live))
                        {
                            var a = src.FirstOrDefault(x => x != null && ls != null && x.id == ls.id);
                            if (a != null) ls.volume = a.volume;
                        }
                    }
                    AudioManager.RefreshAmbienceVolume();
                }
            }
            EditorGUILayout.LabelField("These are library volumes: the same sound is this loud in every scene.", EditorStyles.miniLabel);
        }

        static readonly string[] GroupFields = { "environmentVolume", "playerVolume", "interactVolume", "musicGroupVolume", "uiVolume" };

        // One slider per group: scales every sound in it without touching their own volumes. Saved in the
        // AudioManager prefab, so it applies in every scene; in Play mode the change is heard at once.
        void DrawGroupVolumes()
        {
            if (library == null) return;
            library.Update();
            EditorGUILayout.LabelField("Group Volumes", EditorStyles.boldLabel);
            for (int g = 0; g < Groups.Length; g++)
            {
                var prop = library.FindProperty(GroupFields[g]);
                if (prop == null) continue;
                EditorGUI.BeginChangeCheck();
                float v = EditorGUILayout.Slider(GroupNames[g], prop.floatValue, 0f, 1f);
                if (EditorGUI.EndChangeCheck())
                {
                    prop.floatValue = v;
                    if (Application.isPlaying) AudioManager.SetGroupVolume(Groups[g], v);
                }
            }
            if (library.ApplyModifiedProperties())
            {
                EditorUtility.SetDirty(manager);
                AssetDatabase.SaveAssetIfDirty(manager);
            }
            EditorGUILayout.LabelField("Scales the whole group, on top of each sound's own volume. Same in every scene.", EditorStyles.miniLabel);
        }

        bool VolumeRow(string label, string id, out float value)
        {
            value = 0f;
            var sounds = library.FindProperty("sounds");
            var list = Sounds();
            int i = list.FindIndex(x => x != null && string.Equals(x.id, id, StringComparison.OrdinalIgnoreCase));
            if (i < 0 || i >= sounds.arraySize)
            {
                EditorGUILayout.LabelField(label, $"{id} (not in the library)");
                return false;
            }
            var vol = sounds.GetArrayElementAtIndex(i).FindPropertyRelative("volume");
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                float v = EditorGUILayout.Slider(new GUIContent($"{label}: {id}"), vol.floatValue, 0f, 1f);
                bool changed = EditorGUI.EndChangeCheck();
                if (changed) vol.floatValue = v;
                value = vol.floatValue;
                var s = list[i];
                PreviewButtons(s.clips != null && s.clips.Length > 0 ? s.clips[0] : null);
                return changed;
            }
        }

        void LoadTracks()
        {
            tracks = AssetDatabase.FindAssets("t:AudioClip", new[] { MusicFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !p.Contains("/Layers/"))
                .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
                .Where(c => c != null).OrderBy(c => c.name).ToArray();
            trackNames = new[] { "(pick a track)" }.Concat(tracks.Select(Nice)).ToArray();
        }

        static string Nice(AudioClip c)
        {
            string n = c.name;
            if (n.StartsWith("music_game_")) n = "Game / " + n.Substring(11);
            else if (n.StartsWith("music_menu_")) n = "Menu / " + n.Substring(11);
            return n.Replace('_', ' ');
        }

        // ---------- One sound ----------

        void DrawSound(SerializedProperty p, AudioManager.Sound s)
        {
            string id = s.id ?? "";
            var users = UsesOf(id);
            bool open = soundOpen.Contains(id);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(12);
                bool now = EditorGUILayout.Foldout(open, id, true);
                if (now != open) { if (now) soundOpen.Add(id); else soundOpen.Remove(id); }

                var style = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = users.Count > 0 ? new Color(0.55f, 0.8f, 0.55f) : Color.gray } };
                GUILayout.Label(users.Count > 0 ? $"{users.Count} user{(users.Count == 1 ? "" : "s")}" : "not found in scene", style, GUILayout.Width(110));
                var vol = p.FindPropertyRelative("volume");
                vol.floatValue = GUILayout.HorizontalSlider(vol.floatValue, 0f, 1f, GUILayout.Width(80));
                GUILayout.Label(vol.floatValue.ToString("0.00"), EditorStyles.miniLabel, GUILayout.Width(30));
                PreviewButtons(s.clips != null && s.clips.Length > 0 ? s.clips[UnityEngine.Random.Range(0, s.clips.Length)] : null);
            }

            if (!open) return;
            EditorGUI.indentLevel += 2;
            EditorGUILayout.PropertyField(p.FindPropertyRelative("category"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("clips"), true);
            EditorGUILayout.PropertyField(p.FindPropertyRelative("volumeVariation"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("pitch"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("channel"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("loop"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("cooldown"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("minDistance"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("maxDistance"));

            EditorGUILayout.LabelField("Used by", EditorStyles.boldLabel);
            if (users.Count == 0)
                EditorGUILayout.LabelField("Nothing in this scene refers to it (it may be used in another scene, or unused).", EditorStyles.wordWrappedMiniLabel);
            foreach (var u in users)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(EditorGUI.indentLevel * 15f);
                    string label = u.target is GameObject go ? PathOf(go.transform) : u.target != null ? u.target.name + " (script)" : "?";
                    if (GUILayout.Button(label, EditorStyles.linkLabel)) Ping(u.target);
                    GUILayout.Label(u.how, EditorStyles.miniLabel);
                }
            }
            EditorGUI.indentLevel -= 2;
            EditorGUILayout.Space(4);
        }

        List<AudioManager.Sound> Sounds()
        {
            var f = typeof(AudioManager).GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance);
            return f?.GetValue(manager) as List<AudioManager.Sound> ?? new List<AudioManager.Sound>();
        }

        List<Use> UsesOf(string id) =>
            uses != null && uses.TryGetValue(id ?? "", out var l) ? l : new List<Use>();

        // ---------- Scene scan ----------

        void Scan()
        {
            uses = new Dictionary<string, List<Use>>(StringComparer.OrdinalIgnoreCase);
            directSources = new List<AudioSource>();
            if (manager == null) return;

            var list = Sounds().Where(s => s != null && !string.IsNullOrEmpty(s.id)).ToList();
            var ids = list.Select(s => s.id).ToList();
            var clipOwner = new Dictionary<AudioClip, string>();
            foreach (var s in list)
                if (s.clips != null)
                    foreach (var c in s.clips) if (c != null && !clipOwner.ContainsKey(c)) clipOwner[c] = s.id;

            // ids written in each script's code: "door_open", or a prefix like "gun_grow_start_"
            var codeIds = new Dictionary<Type, HashSet<string>>();
            foreach (var path in AssetDatabase.FindAssets("t:MonoScript", new[] { CodeFolder }).Select(AssetDatabase.GUIDToAssetPath))
            {
                if (path.Contains("/Editor/")) continue;
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                var type = script != null ? script.GetClass() : null;
                if (type == null || type == typeof(AudioManager)) continue;
                var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in Regex.Matches(File.ReadAllText(path), "\"([A-Za-z0-9_]+)\""))
                    foreach (var id in Matching(ids, m.Groups[1].Value)) found.Add(id);
                if (found.Count > 0) codeIds[type] = found;
            }

            var scene = EditorSceneManager.GetActiveScene();
            var typesInScene = new HashSet<Type>();
            foreach (var root in scene.GetRootGameObjects())
            foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || mb is AudioBoard) continue;
                var type = mb.GetType();
                typesInScene.Add(type);
                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // sound ids in the component's fields
                var so = new SerializedObject(mb);
                var it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.String || string.IsNullOrEmpty(it.stringValue)) continue;
                    foreach (var id in Matching(ids, it.stringValue))
                        if (added.Add(id)) Add(id, mb.gameObject, $"{type.Name}.{it.displayName}");
                }
                // ids in the component's code
                if (codeIds.TryGetValue(type, out var inCode))
                    foreach (var id in inCode)
                        if (added.Add(id)) Add(id, mb.gameObject, $"{type.Name} (in code)");
            }

            // scripts that play an id in code but sit on nothing in this scene (e.g. created at runtime)
            foreach (var kv in codeIds)
                if (!typesInScene.Contains(kv.Key))
                {
                    var script = AssetDatabase.FindAssets($"t:MonoScript {kv.Key.Name}", new[] { CodeFolder })
                        .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<MonoScript>)
                        .FirstOrDefault(m => m != null && m.GetClass() == kv.Key);
                    foreach (var id in kv.Value)
                        if (UsesOf(id).Count == 0 || !UsesOf(id).Any(u => u.target == script))
                            Add(id, script, "script, not placed in the scene (made at runtime or global)");
                }

            // AudioSources on scene objects
            foreach (var root in scene.GetRootGameObjects())
            foreach (var src in root.GetComponentsInChildren<AudioSource>(true))
            {
                if (src.clip == null) continue;
                if (clipOwner.TryGetValue(src.clip, out var id)) Add(id, src.gameObject, "AudioSource clip");
                else directSources.Add(src);
            }
        }

        // a value names a sound if it is its id exactly, or the id minus a one-letter variant ending
        // ("gun_grow_start" or "gun_grow_start_" -> gun_grow_start_a / _b / _c). Ids are lower case, so this is
        // case-sensitive: an animator parameter "Land" is not the sound "land".
        static IEnumerable<string> Matching(List<string> ids, string value)
        {
            string stem = value.EndsWith("_") ? value : value + "_";
            foreach (var id in ids)
                if (id == value || (id.Length == stem.Length + 1 && id.StartsWith(stem, StringComparison.Ordinal)))
                    yield return id;
        }

        void Add(string id, Object target, string how)
        {
            if (!uses.TryGetValue(id, out var l)) uses[id] = l = new List<Use>();
            if (!l.Any(u => u.target == target && u.how == how)) l.Add(new Use { target = target, how = how });
        }

        static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

        static void Ping(Object o)
        {
            if (o == null) return;
            EditorGUIUtility.PingObject(o);
            Selection.activeObject = o;
        }

        // ---------- Preview (editor only, through Unity's own audio preview) ----------

        static readonly Type AudioUtil = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("UnityEditor.AudioUtil")).FirstOrDefault(t => t != null);

        static void PreviewButtons(AudioClip clip)
        {
            using (new EditorGUI.DisabledScope(clip == null || AudioUtil == null))
            {
                if (GUILayout.Button(EditorGUIUtility.IconContent("PlayButton"), EditorStyles.miniButtonLeft, GUILayout.Width(26), GUILayout.Height(18)))
                {
                    StopPreview();
                    Call("PlayPreviewClip", clip, 0, false);
                }
                if (GUILayout.Button(EditorGUIUtility.IconContent("PauseButton"), EditorStyles.miniButtonRight, GUILayout.Width(26), GUILayout.Height(18)))
                    StopPreview();
            }
        }

        static void StopPreview() => Call("StopAllPreviewClips");

        static void Call(string name, params object[] args)
        {
            var m = AudioUtil?.GetMethods(BindingFlags.Static | BindingFlags.Public)
                .FirstOrDefault(x => x.Name == name && x.GetParameters().Length == args.Length);
            try { m?.Invoke(null, args); } catch { /* preview is a convenience only */ }
        }

        // ---------- Setup ----------

        [MenuItem("Tools/Out of Scale/Audio/Add Audio Manager To Scene")]
        static void AddToScene()
        {
            var board = AddBoard(EditorSceneManager.GetActiveScene());
            Selection.activeObject = board.gameObject;
            Report(board);
        }

        // Adds the Audio Manager to the main menu without touching the scene you have open: the menu is opened
        // alongside it, given the board, saved and closed again
        [MenuItem("Tools/Out of Scale/Audio/Add Audio Manager To Main Menu")]
        static void AddToMainMenu()
        {
            const string MenuScene = "Assets/Out of Scale/MainMenuV2.unity";
            var already = EditorSceneManager.GetSceneByPath(MenuScene);
            bool wasOpen = already.IsValid() && already.isLoaded;
            var scene = wasOpen ? already : EditorSceneManager.OpenScene(MenuScene, OpenSceneMode.Additive);
            var board = AddBoard(scene);
            Report(board);
            if (!wasOpen) EditorSceneManager.CloseScene(scene, true);
        }

        static AudioBoard AddBoard(UnityEngine.SceneManagement.Scene scene)
        {
            var roots = scene.GetRootGameObjects();
            var board = roots.SelectMany(r => r.GetComponentsInChildren<AudioBoard>(true)).FirstOrDefault();
            if (board == null)
            {
                var go = new GameObject("Audio Manager");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
                Undo.RegisterCreatedObjectUndo(go, "Add Audio Manager");
                board = go.AddComponent<AudioBoard>();

                // start from the music the scene played before (its MusicCue), so nothing changes until a track is picked
                var cue = roots.SelectMany(r => r.GetComponentsInChildren<MusicCue>(true)).FirstOrDefault();
                var manager = AssetDatabase.LoadAssetAtPath<AudioManager>(ManagerPrefab);
                var f = typeof(AudioManager).GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance);
                var list = f?.GetValue(manager) as List<AudioManager.Sound>;
                var s = cue != null && list != null ? list.FirstOrDefault(x => x != null && string.Equals(x.id, cue.music, StringComparison.OrdinalIgnoreCase)) : null;
                if (s != null && s.clips != null && s.clips.Length > 0)
                {
                    board.music = s.clips[0];
                    board.musicVolume = s.volume;
                }
                else board.playMusic = false;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return board;
        }

        static void Report(AudioBoard board)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/AudioBoard.report",
                $"scene {board.gameObject.scene.name}: {board.name}, music {(board.music != null ? board.music.name : "none")} ({(board.playMusic ? "on" : "off")}), volume {board.musicVolume}");
        }

        // ui_click / ui_hover back to the original button sounds. The steampunk typewriter clips stay in the library
        // as ui_click_typewriter / ui_hover_typewriter, so they can be swapped back in (or used elsewhere).
        [MenuItem("Tools/Out of Scale/Audio/Restore Old UI Button Sounds")]
        static void RestoreOldUi()
        {
            var root = PrefabUtility.LoadPrefabContents(ManagerPrefab);
            var m = root.GetComponent<AudioManager>();
            var f = typeof(AudioManager).GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance);
            var list = (List<AudioManager.Sound>)f.GetValue(m);
            var log = new System.Text.StringBuilder();
            foreach (var (id, old) in new[] { ("ui_click", "Assets/Out of Scale/Audio/Resources/Sfx/ui_click.wav"),
                                              ("ui_hover", "Assets/Out of Scale/Audio/Resources/Sfx/ui_hover.wav") })
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(old);
                var s = list.FirstOrDefault(x => x != null && x.id == id);
                if (clip == null || s == null) { log.AppendLine($"{id}: skipped (clip {clip != null}, sound {s != null})"); continue; }
                string alt = id + "_typewriter";
                if (!list.Any(x => x != null && x.id == alt) && s.clips != null && !s.clips.Contains(clip))
                    list.Add(new AudioManager.Sound
                    {
                        id = alt, category = AudioManager.Category.UI, clips = s.clips, volume = s.volume,
                        volumeVariation = s.volumeVariation, pitch = s.pitch, channel = s.channel, cooldown = s.cooldown,
                        ignorePause = s.ignorePause, minDistance = s.minDistance, maxDistance = s.maxDistance,
                    });
                s.clips = new[] { clip };
                log.AppendLine($"{id}: {clip.name}; typewriter kept as {alt}");
            }
            PrefabUtility.SaveAsPrefabAsset(root, ManagerPrefab);
            PrefabUtility.UnloadPrefabContents(root);
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/RestoreUi.report", log.ToString());
        }
    }
}
