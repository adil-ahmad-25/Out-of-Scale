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

    static ClaudeCommandBridge()
    {
        EditorApplication.update += Poll;
    }

    // Each script is imported here at most once per edit. The compiled DLLs are not a reliable "last compiled" time
    // (Unity leaves a DLL untouched when its output doesn't change, e.g. the editor DLL after a game-script-only edit),
    // so comparing against them re-imported the same scripts every poll and recompiled in a loop.
    static void ImportMissedChanges()
    {
        const string Key = "ClaudeCommandBridge.LastImportScan";
        long last = long.TryParse(SessionState.GetString(Key, ""), out long v) ? v : 0;
        if (last == 0 && Directory.Exists("Library/ScriptAssemblies"))
            foreach (string dll in Directory.GetFiles("Library/ScriptAssemblies", "*.dll"))
                last = System.Math.Max(last, File.GetLastWriteTimeUtc(dll).Ticks);
        long newest = last;
        foreach (string path in Directory.GetFiles("Assets", "*.cs", SearchOption.AllDirectories))
        {
            long t = File.GetLastWriteTimeUtc(path).Ticks;
            if (t <= last) continue;
            newest = System.Math.Max(newest, t);
            AssetDatabase.ImportAsset(path.Replace('\\', '/'), ImportAssetOptions.ForceUpdate);
        }
        SessionState.SetString(Key, newest.ToString());
    }

    const string WaitKey = "ClaudeCommandBridge.WaitSince";

    // when the newest command was first seen (timeSinceStartup survives domain reloads)
    static double Waited() =>
        double.TryParse(SessionState.GetString(WaitKey, ""), out double t) ? t : 0.0;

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
        // edited since the last scan. This happens ONCE per new command (remembered across domain reloads):
        // refreshing on every poll while a command waited made a backgrounded editor queue compile after compile.
        const string SeenKey = "ClaudeCommandBridge.Seen";
        string seen = SessionState.GetString(SeenKey, "");
        bool fresh = false;
        foreach (string file in commands)
            if (!seen.Contains("|" + file + "|")) { seen += "|" + file + "|"; fresh = true; }
        if (fresh)
        {
            SessionState.SetString(SeenKey, seen);
            SessionState.SetString(WaitKey, EditorApplication.timeSinceStartup.ToString());
            ImportMissedChanges();
            AssetDatabase.Refresh();
            return;
        }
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
            else if (EditorApplication.timeSinceStartup - Waited() < 90.0)
                continue; // the item may be in a script that is still being compiled: wait, without refreshing again
            else
                result = $"failed: menu item '{menuPath}' not found";

            SessionState.SetString(SeenKey, SessionState.GetString(SeenKey, "").Replace("|" + file + "|", ""));
            File.Delete(file);

            File.WriteAllText(Path.ChangeExtension(file, ".result"), result);
            Debug.Log($"[ClaudeCommandBridge] {menuPath} -> {result}");
        }
    }
}
