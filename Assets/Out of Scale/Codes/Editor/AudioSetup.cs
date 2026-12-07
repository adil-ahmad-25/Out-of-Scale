using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Builds the AudioManager prefab and fills its library with the project's sounds, puts PlayerAudio on the player
    // and SoundEmitters on the copper pipes.
    // All safe to run again: existing sounds and components are never overwritten, only missing ones are added
    // (the pipe emitters are the exception: that set is rebuilt each run).
    public static class AudioSetup
    {
        const string PrefabFolder = "Assets/Out of Scale/Audio/Resources";
        const string PrefabPath = PrefabFolder + "/AudioManager.prefab";
        const string SfxFolder = "Assets/Out of Scale/Audio/Resources/Sfx";
        const string FootstepFolder = "Assets/Out of Scale/Audio/SFX/Player/Footsteps/Original";
        const string JumpClip = "Assets/Out of Scale/Audio/SFX/Player/jump.wav";
        const string LandClip = "Assets/Out of Scale/Audio/SFX/Player/land.wav";
        const string RoomToneClip = "Assets/Out of Scale/Audio/SFX/Ambience/ambience_room_tone_loop.ogg";
        const string RoomToneId = "ambience_room_tone";
        const string PipeClip = "Assets/Out of Scale/Audio/SFX/Ambience/pipe_air_loop.ogg";
        const string PipeId = "pipe_air";
        const string PipeModelFolder = "Assets/Out of Scale/3D Assets/Pipe/";
        const string PipeSoundsRoot = "Pipe Sounds";
        // Pipe pieces closer together than this share one emitter, so a long run doesn't stack dozens of loops
        const float PipeClusterSize = 6f;
        const string ReportPath = "Temp/ClaudeCommands/AudioSetup.report";

        [MenuItem("Tools/Out of Scale/Audio/Create Or Update Audio Manager")]
        static void CreateOrUpdateManager()
        {
            var report = new StringBuilder();
            EnsureFolder(PrefabFolder);

            bool exists = File.Exists(PrefabPath);
            GameObject root = exists ? PrefabUtility.LoadPrefabContents(PrefabPath) : new GameObject("AudioManager");
            try
            {
                var manager = root.GetComponent<AudioManager>();
                if (manager == null) manager = root.AddComponent<AudioManager>();

                AddDefaultSounds(manager, report);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                if (exists) PrefabUtility.UnloadPrefabContents(root);
                else Object.DestroyImmediate(root);
            }

            report.Insert(0, $"{(exists ? "Updated" : "Created")} {PrefabPath}\n");
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
            Finish(report);
        }

        [MenuItem("Tools/Out of Scale/Audio/Add Player Audio To Open Scenes")]
        static void AddPlayerAudio()
        {
            var report = new StringBuilder();
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded)
                    continue;

                // Only save when the scene had no other unsaved edits, so we never commit someone's work in progress
                bool wasDirty = scene.isDirty;
                bool changed = false;

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (FPSController player in root.GetComponentsInChildren<FPSController>(true))
                    {
                        if (player.GetComponent<PlayerAudio>() != null)
                        {
                            report.AppendLine($"{scene.name}: {player.name} already has PlayerAudio");
                            continue;
                        }
                        Undo.AddComponent<PlayerAudio>(player.gameObject);
                        report.AppendLine($"{scene.name}: added PlayerAudio to {player.name}");
                        changed = true;
                    }
                }

                if (!changed)
                    continue;
                EditorSceneManager.MarkSceneDirty(scene);
                if (!wasDirty)
                    EditorSceneManager.SaveScene(scene);
                else
                    report.AppendLine($"{scene.name}: had unsaved edits, so it was left unsaved");
            }

            if (report.Length == 0)
                report.AppendLine("No FPSController found in the open scenes.");
            Finish(report);
        }

        // Gives every grabbable physics object (MoveableObject + Rigidbody) a ContainerDropSound, so loose
        // scene objects thud like the Container prefab does.
        [MenuItem("Tools/Out of Scale/Audio/Add Drop Sounds To Open Scenes")]
        static void AddDropSounds()
        {
            var report = new StringBuilder();
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded)
                    continue;

                bool wasDirty = scene.isDirty;
                int added = 0, had = 0;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (MoveableObject moveable in root.GetComponentsInChildren<MoveableObject>(true))
                    {
                        if (moveable.GetComponent<Rigidbody>() == null)
                            continue;
                        if (moveable.GetComponent<ContainerDropSound>() != null) { had++; continue; }
                        Undo.AddComponent<ContainerDropSound>(moveable.gameObject);
                        added++;
                    }
                }
                report.AppendLine($"{scene.name}: added drop sound to {added} objects ({had} already had one)");

                if (added == 0)
                    continue;
                EditorSceneManager.MarkSceneDirty(scene);
                if (!wasDirty)
                    EditorSceneManager.SaveScene(scene);
                else
                    report.AppendLine($"{scene.name}: had unsaved edits, so it was left unsaved");
            }
            Finish(report);
        }

        // Puts a SoundEmitter on every cluster of copper pipe pieces (pipe models or copper material).
        // The emitters live under a "Pipe Sounds" object, which is rebuilt from scratch on every run.
        [MenuItem("Tools/Out of Scale/Audio/Add Pipe Sounds To Open Scenes")]
        static void AddPipeSounds()
        {
            var report = new StringBuilder();
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded)
                    continue;

                bool wasDirty = scene.isDirty;
                var clusters = new Dictionary<Vector3Int, Bounds>();
                int pieces = 0;

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root.name == PipeSoundsRoot || root.name == "--- Sky ---")
                        continue;
                    foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if (SceneOrganizer.IsUnder(renderer.transform, PipeSoundsRoot) || SceneOrganizer.IsUnder(renderer.transform, "Sky World"))
                            continue;
                        if (!IsPipe(renderer))
                            continue;
                        pieces++;
                        Bounds b = renderer.bounds;
                        Vector3Int cell = Vector3Int.FloorToInt(b.center / PipeClusterSize);
                        if (clusters.TryGetValue(cell, out Bounds existing))
                        {
                            existing.Encapsulate(b);
                            clusters[cell] = existing;
                        }
                        else clusters[cell] = b;
                    }
                }

                // the organizer may have split the emitters into one "Pipe Sounds" group per floor: remove them all
                var olds = SceneOrganizer.FindAllAnywhere(scene, PipeSoundsRoot);
                if (clusters.Count == 0 && olds.Count == 0)
                    continue;
                foreach (var old in olds)
                    if (old != null) Undo.DestroyObjectImmediate(old);

                if (clusters.Count > 0)
                {
                    var parent = new GameObject(PipeSoundsRoot);
                    SceneManager.MoveGameObjectToScene(parent, scene);
                    Undo.RegisterCreatedObjectUndo(parent, "Add Pipe Sounds");
                    SceneOrganizer.PlaceInSection(parent, SceneOrganizer.Audio);
                    int n = 0;
                    foreach (Bounds b in clusters.Values)
                    {
                        var emitter = new GameObject($"Pipe Sound {++n}");
                        emitter.transform.SetParent(parent.transform, false);
                        emitter.transform.position = b.center;
                        emitter.AddComponent<SoundEmitter>().sound = PipeId;
                    }
                }
                report.AppendLine($"{scene.name}: {pieces} pipe pieces -> {clusters.Count} emitters{(olds.Count > 0 ? " (replaced the old set)" : "")}");

                EditorSceneManager.MarkSceneDirty(scene);
                if (!wasDirty)
                    EditorSceneManager.SaveScene(scene);
                else
                    report.AppendLine($"{scene.name}: had unsaved edits, so it was left unsaved");
            }

            if (report.Length == 0)
                report.AppendLine("No pipe pieces found in the open scenes.");
            Finish(report);
        }

        static bool IsPipe(Renderer renderer)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null &&
                AssetDatabase.GetAssetPath(filter.sharedMesh).StartsWith(PipeModelFolder))
                return true;
            foreach (Material m in renderer.sharedMaterials)
                if (m != null && m.name.StartsWith("Copper"))
                    return true;
            return false;
        }

        static void AddDefaultSounds(AudioManager manager, StringBuilder report)
        {
            // The gun, glove and UI clips the old SfxPlayer / UIAudio load, at the volumes they used
            foreach (AudioClip clip in LoadClips(SfxFolder))
            {
                string id = clip.name;
                bool loop = id.EndsWith("_loop");
                bool ui = id.StartsWith("ui_") || id == "death";
                float volume = id == "ui_hover" ? 0.35f
                    : id == "ui_click" ? 0.7f
                    : id == "death" ? 0.9f
                    : loop ? 0.35f : 0.8f;
                Add(manager, report, new AudioManager.Sound
                {
                    id = id, clips = new[] { clip }, volume = volume, loop = loop, ignorePause = ui,
                });
            }

            var steps = LoadClips(FootstepFolder);
            if (steps.Length > 0)
                Add(manager, report, new AudioManager.Sound
                {
                    id = "footstep_wood", clips = steps, volume = 0.5f, volumeVariation = 0.15f,
                    pitch = new Vector2(0.92f, 1.08f), cooldown = 0.1f,
                });
            else
                report.AppendLine($"  skipped footstep_wood: no clips in {FootstepFolder}");

            AddSingle(manager, report, "jump", JumpClip, 0.6f, 0.2f);
            AddSingle(manager, report, "land", LandClip, 0.7f, 0.15f);

            // Quiet industrial room tone under every scene; the clip is already a seamless loop.
            // It's three minutes long, so stream it instead of decompressing ~30 MB into memory.
            if (AssetImporter.GetAtPath(RoomToneClip) is AudioImporter importer)
            {
                var settings = importer.defaultSampleSettings;
                if (settings.loadType != AudioClipLoadType.Streaming)
                {
                    settings.loadType = AudioClipLoadType.Streaming;
                    importer.defaultSampleSettings = settings;
                    importer.SaveAndReimport();
                    report.AppendLine($"  {RoomToneId}: load type set to Streaming");
                }
            }
            var roomTone = AssetDatabase.LoadAssetAtPath<AudioClip>(RoomToneClip);
            if (roomTone != null)
            {
                Add(manager, report, new AudioManager.Sound { id = RoomToneId, clips = new[] { roomTone }, volume = 1f, loop = true });
                if (string.IsNullOrEmpty(manager.Ambience))
                {
                    manager.Ambience = RoomToneId;
                    report.AppendLine($"  ambience set to {RoomToneId}");
                }
            }
            else
                report.AppendLine($"  skipped {RoomToneId}: {RoomToneClip} not found");

            // Air through copper pipes, played by SoundEmitters: full volume within 1.5 m, silent past 12 m
            var pipe = AssetDatabase.LoadAssetAtPath<AudioClip>(PipeClip);
            if (pipe != null)
                Add(manager, report, new AudioManager.Sound
                {
                    id = PipeId, clips = new[] { pipe }, volume = 0.5f, pitch = new Vector2(0.94f, 1.06f), loop = true,
                    minDistance = 1.5f, maxDistance = 12f,
                });
            else
                report.AppendLine($"  skipped {PipeId}: {PipeClip} not found");
        }

        static void AddSingle(AudioManager manager, StringBuilder report, string id, string path, float volume, float cooldown)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null)
            {
                report.AppendLine($"  skipped {id}: {path} not found");
                return;
            }
            Add(manager, report, new AudioManager.Sound
            {
                id = id, clips = new[] { clip }, volume = volume, pitch = new Vector2(0.95f, 1.05f), cooldown = cooldown,
            });
        }

        static void Add(AudioManager manager, StringBuilder report, AudioManager.Sound sound)
        {
            if (manager.Contains(sound.id))
            {
                report.AppendLine($"  kept {sound.id} (already in the library)");
                return;
            }
            manager.AddSound(sound);
            report.AppendLine($"  added {sound.id} ({sound.clips.Length} clip{(sound.clips.Length == 1 ? "" : "s")})");
        }

        static AudioClip[] LoadClips(string folder)
        {
            if (!AssetDatabase.IsValidFolder(folder))
                return new AudioClip[0];
            return AssetDatabase.FindAssets("t:AudioClip", new[] { folder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => Path.GetDirectoryName(p).Replace('\\', '/') == folder)
                .OrderBy(p => p)
                .Select(p => AssetDatabase.LoadAssetAtPath<AudioClip>(p))
                .Where(c => c != null)
                .ToArray();
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        static void Finish(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[AudioSetup]\n" + report);
        }
    }
}
