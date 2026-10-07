using System.IO;
using UnityEditor;
using UnityEngine;

// Lets tools outside Unity (e.g. Claude Code) trigger this project's editor menu items while the editor is open.
// Drop a file in Temp/ClaudeCommands/<name>.cmd containing one menu path; the result is written to <name>.result.
// Only "Tools/More of You/..." items are allowed, plus "!refresh" to import changed files. Temp/ is wiped when Unity closes.
[InitializeOnLoad]
public static class ClaudeCommandBridge
{
    const string CommandFolder = "Temp/ClaudeCommands";
    const string AllowedPrefix = "Tools/More of You/";
    const double PollInterval = 1.0;

    static double nextPoll;

    static ClaudeCommandBridge()
    {
        EditorApplication.update += Poll;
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

        foreach (string file in Directory.GetFiles(CommandFolder, "*.cmd"))
        {
            string menuPath = File.ReadAllText(file).Trim();
            File.Delete(file);

            string result;
            if (menuPath == "!refresh")
            {
                // Pick up script/asset changes without the editor window needing focus
                AssetDatabase.Refresh();
                result = "ok";
            }
            else if (!menuPath.StartsWith(AllowedPrefix))
                result = $"failed: only '{AllowedPrefix}' menu items are allowed";
            else if (EditorApplication.ExecuteMenuItem(menuPath))
                result = "ok";
            else
                result = $"failed: menu item '{menuPath}' not found";

            File.WriteAllText(Path.ChangeExtension(file, ".result"), result);
            Debug.Log($"[ClaudeCommandBridge] {menuPath} -> {result}");
        }
    }
}
