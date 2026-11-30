using System.IO;
using UnityEditor;
using UnityEngine;

// Lets tools outside Unity (e.g. Claude Code) trigger this project's editor menu items while the editor is open.
// Drop a file in Temp/ClaudeCommands/<name>.cmd containing one menu path; the result is written to <name>.result.
// Only "Tools/Out of Scale/..." items are allowed. Temp/ is wiped when Unity closes.
[InitializeOnLoad]
public static class ClaudeCommandBridge
{
    const string CommandFolder = "Temp/ClaudeCommands";
    static readonly string[] AllowedPrefixes = { "Tools/Out of Scale/" };
    const double PollInterval = 1.0;

    static double nextPoll;
    static readonly System.Collections.Generic.HashSet<string> refreshedFor = new System.Collections.Generic.HashSet<string>();

    static ClaudeCommandBridge()
    {
        EditorApplication.update += Poll;
    }

    static void ImportMissedChanges()
    {
        string dll = "Library/ScriptAssemblies/Assembly-CSharp-Editor.dll";
        if (!File.Exists(dll)) return;
        var compiled = File.GetLastWriteTimeUtc(dll);
        foreach (string path in Directory.GetFiles("Assets", "*.cs", SearchOption.AllDirectories))
            if (File.GetLastWriteTimeUtc(path) > compiled.AddSeconds(1))
                AssetDatabase.ImportAsset(path.Replace('\\', '/'), ImportAssetOptions.ForceUpdate);
    }

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < nextPoll)
            return;
        nextPoll = EditorApplication.timeSinceStartup + PollInterval;

        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            return;
        if (!Directory.Exists(CommandFolder))
            return;

        string[] commands = Directory.GetFiles(CommandFolder, "*.cmd");
        if (commands.Length == 0)
            return;

        // Pick up script edits made outside Unity first; if that starts a compile, run the commands after it.
        // The file watcher can miss writes made while the editor is in the background, so also import any script
        // newer than the last compile directly.
        ImportMissedChanges();
        AssetDatabase.Refresh();
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            return;

        foreach (string file in commands)
        {
            string menuPath = File.ReadAllText(file).Trim();

            string result;
            if (!System.Array.Exists(AllowedPrefixes, menuPath.StartsWith))
                result = $"failed: only '{string.Join("', '", AllowedPrefixes)}' menu items are allowed";
            else if (EditorApplication.ExecuteMenuItem(menuPath))
                result = "ok";
            else if (!refreshedFor.Contains(file))
            {
                // The item may live in a script Unity hasn't imported yet (editor not focused): import, recompile,
                // and keep the command for the next poll
                refreshedFor.Add(file);
                AssetDatabase.Refresh();
                continue;
            }
            else
                result = $"failed: menu item '{menuPath}' not found";

            refreshedFor.Remove(file);
            File.Delete(file);

            File.WriteAllText(Path.ChangeExtension(file, ".result"), result);
            Debug.Log($"[ClaudeCommandBridge] {menuPath} -> {result}");
        }
    }
}
