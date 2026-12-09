using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Tools/Out of Scale/Audio/Add Impact Sounds
    //   1. Adds the impact sounds to the AudioManager library (impact_glass, impact_metal, impact_wood), from the clips
    //      listed below. Existing entries are replaced, so adding clips here and rerunning updates them.
    //   2. Puts ContainerDropSound (the impact sound component) on every non-kinematic Rigidbody in the open scene that
    //      lacks one, except the player.
    //   3. Reports every impact-sounding body with the surface it was detected as.
    // Writes Temp/ClaudeCommands/ImpactSoundSetup.report. Saves the scene and the AudioManager prefab.
    public static class ImpactSoundSetup
    {
        const string ManagerPrefab = "Assets/Out of Scale/Audio/Resources/AudioManager.prefab";
        const string Sfx = "Assets/Out of Scale/Audio/SFX/";
        const string ImpactFolder = "Assets/Out of Scale/Audio/SFX/Impact/";

        // id, volume, pitch range, clips (any .wav/.mp3 in SFX/Impact whose name starts with the id is added as well)
        static readonly (string id, float volume, Vector2 pitch, string[] clips)[] Sounds =
        {
            ("impact_glass", 0.55f, new Vector2(0.9f, 1.15f), new[] { Sfx + "Interaction/49696-FOLEY_GLASS_CUP_TAP_ATTENTION_01.mp3" }),
            ("impact_metal", 0.6f, new Vector2(0.9f, 1.1f), new[]
            {
                Sfx + "Interaction/541261-zapsplat-foley-metal-box-small-set-down-soft-surface-lightly-49020.mp3",
                Sfx + "Interaction/drop_small_metal_01.wav",
                Sfx + "Interaction/drop_small_metal_02.wav",
                "Assets/Out of Scale/Audio/Library/Inventory/metal-clash.wav",
            }),
            ("impact_wood", 0.6f, new Vector2(0.9f, 1.1f), new[] { Sfx + "Interaction/50808-IMPACT_WOOD_BOX_DROP_ON_CEMENT_THUD_01.mp3" }),
        };

        [MenuItem("Tools/Out of Scale/Audio/Add Impact Sounds")]
        static void Run()
        {
            var sb = new StringBuilder();

            // 1. library
            var root = PrefabUtility.LoadPrefabContents(ManagerPrefab);
            var manager = root.GetComponent<AudioManager>();
            foreach (var (id, volume, pitch, paths) in Sounds)
            {
                var clips = paths.Select(AssetDatabase.LoadAssetAtPath<AudioClip>).Where(c => c != null).ToList();
                if (AssetDatabase.IsValidFolder(ImpactFolder.TrimEnd('/')))
                    clips.AddRange(AssetDatabase.FindAssets("t:AudioClip", new[] { ImpactFolder.TrimEnd('/') })
                        .Select(AssetDatabase.GUIDToAssetPath)
                        .Where(p => Path.GetFileName(p).StartsWith(id))
                        .Select(AssetDatabase.LoadAssetAtPath<AudioClip>));
                clips = clips.Where(c => c != null).Distinct().ToList();
                if (clips.Count == 0) { sb.AppendLine($"library: {id} skipped, no clips found"); continue; }
                manager.AddSound(new AudioManager.Sound
                {
                    id = id, clips = clips.ToArray(), volume = volume, volumeVariation = 0.1f, pitch = pitch,
                    cooldown = 0.05f, minDistance = 1f, maxDistance = 25f,
                });
                sb.AppendLine($"library: {id} = {string.Join(", ", clips.Select(c => c.name))}");
            }
            PrefabUtility.SaveAsPrefabAsset(root, ManagerPrefab);
            PrefabUtility.UnloadPrefabContents(root);

            // 2. components
            var scene = EditorSceneManager.GetActiveScene();
            int added = 0;
            foreach (var rb in Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (rb.gameObject.scene != scene || rb.isKinematic) continue;
                if (rb.CompareTag("Player") || rb.GetComponentInParent<CharacterController>() != null) continue;
                if (rb.transform.root.CompareTag("Player")) continue;
                if (rb.GetComponent<ContainerDropSound>() != null) continue;
                Undo.AddComponent<ContainerDropSound>(rb.gameObject);
                sb.AppendLine($"added to {FullPath(rb.transform)}");
                added++;
            }

            // 3. report
            sb.AppendLine($"added {added}; every impact-sounding body and its surface:");
            foreach (var d in Object.FindObjectsByType<ContainerDropSound>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                                    .Where(d => d.gameObject.scene == scene).OrderBy(d => d.name))
                sb.AppendLine($"  {d.name}: {(d.surface == ContainerDropSound.Surface.Auto ? ContainerDropSound.Detect(d.gameObject) + " (auto)" : d.surface.ToString())}" +
                              $"{(d.GetComponent<Rigidbody>().isKinematic ? " [kinematic]" : "")}");

            if (added > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/ImpactSoundSetup.report", sb.ToString());
        }

        static string FullPath(Transform t) => t.parent == null ? t.name : FullPath(t.parent) + "/" + t.name;
    }
}
