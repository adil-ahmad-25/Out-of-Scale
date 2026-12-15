using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Tools > Out of Scale > Audio > Place Acid Pool Sound
    // Adds acid_pool to the AudioManager library (an existing entry keeps its volume and distances) and puts looping
    // emitters over each "acid pool" in the open scene. Only its own "Acid Pool Sounds" group is rebuilt, so it is safe
    // to run again after moving the pool. Saves the scene only if it had no unsaved edits before.
    public static class AcidPoolSoundSetup
    {
        const string Id = "acid_pool";
        const string ClipPath = "Assets/Out of Scale/Audio/SFX/Ambience/acid_pool_bubbling.wav";
        const string LibraryPath = "Assets/Out of Scale/Audio/Resources/AudioManager.prefab";
        const string PoolName = "acid pool";
        const string GroupName = "Acid Pool Sounds";
        const string ReportPath = "Temp/ClaudeCommands/AcidPool.report";
        const float Spacing = 6f;

        [MenuItem("Tools/Out of Scale/Audio/Place Acid Pool Sound")]
        static void Run()
        {
            var sb = new StringBuilder();
            if (AddToLibrary(sb)) Place(sb);
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, sb.ToString());
            Debug.Log("[AcidPoolSoundSetup]\n" + sb);
        }

        static bool AddToLibrary(StringBuilder sb)
        {
            AssetDatabase.ImportAsset(ClipPath);
            if (!(AssetImporter.GetAtPath(ClipPath) is AudioImporter importer)) { sb.AppendLine("missing " + ClipPath); return false; }
            var settings = importer.defaultSampleSettings;
            if (settings.loadType != AudioClipLoadType.Streaming)
            {
                settings.loadType = AudioClipLoadType.Streaming;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = 0.7f;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
            }

            GameObject root = PrefabUtility.LoadPrefabContents(LibraryPath);
            try
            {
                var so = new SerializedObject(root.GetComponent<AudioManager>());
                var list = so.FindProperty("sounds");
                SerializedProperty el = null;
                for (int i = 0; i < list.arraySize && el == null; i++)
                    if (list.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue == Id) el = list.GetArrayElementAtIndex(i);
                bool isNew = el == null;
                if (isNew)
                {
                    list.arraySize++;
                    el = list.GetArrayElementAtIndex(list.arraySize - 1);
                    el.FindPropertyRelative("id").stringValue = Id;
                    el.FindPropertyRelative("category").enumValueIndex = (int)AudioManager.Category.Environment;
                    el.FindPropertyRelative("volume").floatValue = 0.6f;
                    el.FindPropertyRelative("volumeVariation").floatValue = 0f;
                    el.FindPropertyRelative("pitch").vector2Value = new Vector2(0.95f, 1.05f);
                    el.FindPropertyRelative("channel").enumValueIndex = 0; // SFX slider, like the pipes
                    el.FindPropertyRelative("loop").boolValue = true;
                    el.FindPropertyRelative("cooldown").floatValue = 0f;
                    el.FindPropertyRelative("ignorePause").boolValue = false;
                    el.FindPropertyRelative("minDistance").floatValue = 2f;
                    el.FindPropertyRelative("maxDistance").floatValue = 14f;
                    el.FindPropertyRelative("initialised").boolValue = true;
                }
                var clips = el.FindPropertyRelative("clips");
                clips.arraySize = 1;
                clips.GetArrayElementAtIndex(0).objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, LibraryPath);
                sb.AppendLine($"{(isNew ? "added" : "kept")} {Id} in the library ({list.arraySize} sounds)");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return true;
        }

        static void Place(StringBuilder sb)
        {
            Scene scene = SceneManager.GetActiveScene();
            bool wasDirty = scene.isDirty;
            var pools = scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<Renderer>(false))
                .Where(r => r.name.ToLowerInvariant().StartsWith(PoolName)).ToList();
            sb.AppendLine($"{scene.name}: {pools.Count} pool(s)");
            if (pools.Count == 0) return;

            foreach (var old in SceneOrganizer.FindAllAnywhere(scene, GroupName)) Object.DestroyImmediate(old);
            var group = new GameObject(GroupName);
            SceneManager.MoveGameObjectToScene(group, scene);

            int made = 0;
            foreach (var pool in pools)
            {
                Bounds b = pool.bounds;
                int nx = Mathf.Clamp(Mathf.RoundToInt(b.size.x / Spacing), 1, 3), nz = Mathf.Clamp(Mathf.RoundToInt(b.size.z / Spacing), 1, 3);
                sb.AppendLine($"  {pool.name} centre {b.center} size {b.size}");
                for (int x = 0; x < nx; x++)
                    for (int z = 0; z < nz; z++)
                    {
                        var go = new GameObject($"Acid Pool {++made}");
                        go.transform.SetParent(group.transform, false);
                        go.transform.position = new Vector3(
                            b.min.x + b.size.x * (x + 0.5f) / nx, b.max.y, b.min.z + b.size.z * (z + 0.5f) / nz);
                        var e = go.AddComponent<SoundEmitter>();
                        e.sound = Id;
                        e.maxPlaying = 4;
                        sb.AppendLine($"    emitter at {go.transform.position}");
                    }
            }
            SceneOrganizer.PlaceInSection(group, SceneOrganizer.Audio);

            EditorSceneManager.MarkSceneDirty(scene);
            if (wasDirty) sb.AppendLine("scene had unsaved edits: NOT saved");
            else sb.AppendLine("saved: " + EditorSceneManager.SaveScene(scene));
        }
    }
}
