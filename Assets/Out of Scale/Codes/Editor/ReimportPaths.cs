using System.IO;
using UnityEditor;

namespace OutOfScale
{
    // Reimports the assets listed in Temp/ClaudeCommands/reimport.txt (one Assets/... path per line), for edits made to
    // .meta or asset files outside the editor. Writes Temp/ClaudeCommands/ReimportPaths.report.
    public static class ReimportPaths
    {
        [MenuItem("Tools/Out of Scale/Debug/Reimport Paths")]
        static void Run()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var raw in File.ReadAllLines("Temp/ClaudeCommands/reimport.txt"))
            {
                string p = raw.Trim();
                if (p.Length == 0) continue;
                if (!File.Exists(p)) { sb.AppendLine("missing: " + p); continue; }
                AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
                sb.AppendLine("reimported: " + p);
            }
            File.WriteAllText("Temp/ClaudeCommands/ReimportPaths.report", sb.ToString());
        }
    }
}
