using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Brings the moonlit level (OutofScale Final Moon) up to date with the audio of the build level (OutOfScale Final):
    // copies the music cue and the ambience/reverb zones across at the same world positions, then adds the pipe
    // sounds, drop sounds and ambient sounds the same way they were added to Final, and files it all under
    // --- Audio ---. Lamps and lighting are never touched. Saves Moon, then reopens Final.
    // Also: Snapshot Transforms, which writes every object's world transform (and every light's settings) to a
    // file, to prove a reorganise moved nothing.
    public static class SceneAudioSync
    {
        const string FinalPath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string MoonPath = "Assets/Out of Scale/OutofScale Final Moon.unity";
        const string ReportPath = "Temp/ClaudeCommands/SceneAudioSync.report";
        static readonly string[] CopyGroups = { "Audio Zones", "MusicCue" };

        [MenuItem("Tools/Out of Scale/Audio/Bring Moon Scene Audio Up To Date")]
        static void SyncMenu()
        {
            var sb = new StringBuilder();
            foreach (var s in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt))
                if (s.isDirty) { Write($"{s.name} has unsaved edits. Save it and run this again."); return; }

            Scene moon = EditorSceneManager.OpenScene(MoonPath, OpenSceneMode.Single);
            Scene final = EditorSceneManager.OpenScene(FinalPath, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(moon);

            foreach (string name in CopyGroups)
            {
                foreach (var old in SceneOrganizer.FindAllAnywhere(moon, name)) Object.DestroyImmediate(old);
                var src = SceneOrganizer.FindAnywhere(final, name);
                if (src == null) { sb.AppendLine($"  {name}: not in Final, skipped"); continue; }
                var copy = Object.Instantiate(src);
                copy.name = src.name;
                SceneManager.MoveGameObjectToScene(copy, moon);
                copy.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);
                copy.transform.localScale = src.transform.lossyScale;
                SceneOrganizer.PlaceInSection(copy, SceneOrganizer.Audio);
                sb.AppendLine($"  copied {name} ({copy.GetComponentsInChildren<Transform>(true).Length - 1} children)");
            }
            EditorSceneManager.CloseScene(final, true);

            EditorSceneManager.MarkSceneDirty(moon);
            EditorSceneManager.SaveScene(moon);

            // The same tools that set up Final, run on Moon (they work on the open scenes)
            foreach (string item in new[]
            {
                "Tools/Out of Scale/Audio/Add Player Audio To Open Scenes",
                "Tools/Out of Scale/Audio/Add Drop Sounds To Open Scenes",
                "Tools/Out of Scale/Audio/Add Pipe Sounds To Open Scenes",
            })
                sb.AppendLine($"  {item.Split('/').Last()}: {(EditorApplication.ExecuteMenuItem(item) ? "ran" : "NOT FOUND")}");
            if (moon.isDirty) EditorSceneManager.SaveScene(moon);

            AmbientSoundPlacer.Place(moon, sb);
            EditorSceneManager.MarkSceneDirty(moon);
            EditorSceneManager.SaveScene(moon);
            sb.AppendLine($"{moon.name}: saved");

            EditorSceneManager.OpenScene(FinalPath, OpenSceneMode.Single);
            Write(sb.ToString());
        }

        // Opens the scene whose path is written in Temp/ClaudeCommands/open.scene (refuses if the open scene has unsaved edits)
        [MenuItem("Tools/Out of Scale/Scene/Open Scene From File")]
        static void OpenMenu()
        {
            const string file = "Temp/ClaudeCommands/open.scene";
            string path = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
            if (!File.Exists(path)) { Write($"no scene at '{path}'"); return; }
            Scene active = SceneManager.GetActiveScene();
            if (active.isDirty) { Write($"{active.name} has unsaved edits. Save it and run this again."); return; }
            Scene opened = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            Write($"opened {opened.name}");
        }

        [MenuItem("Tools/Out of Scale/Scene/Snapshot Transforms")]
        static void SnapshotMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)))
            {
                string id = GlobalObjectId.GetGlobalObjectIdSlow(t.gameObject).ToString();
                Vector3 p = t.position, e = t.rotation.eulerAngles, s = t.lossyScale;
                sb.Append(id).Append('\t').Append(t.name).Append('\t')
                  .Append(string.Format(inv, "{0:F3} {1:F3} {2:F3}|{3:F2} {4:F2} {5:F2}|{6:F3} {7:F3} {8:F3}", p.x, p.y, p.z, e.x, e.y, e.z, s.x, s.y, s.z));
                var l = t.GetComponent<Light>();
                if (l != null)
                    sb.Append('\t').Append(string.Format(inv, "LIGHT {0} {1} {2:F3} {3:F3} {4}", l.type, l.lightmapBakeType, l.intensity, l.range, l.enabled));
                sb.Append('\n');
            }
            string path = $"Temp/ClaudeCommands/{scene.name}.transforms.txt";
            File.WriteAllText(path, sb.ToString());
            Write($"{path}: {sb.ToString().Count(c => c == '\n')} objects");
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text);
        }
    }
}
