using System.IO;
using UnityEditor;

namespace OutOfScale
{
    // Cancels a running lightmap bake and notes it in Temp/ClaudeCommands/Bake.report.
    public static class CancelBake
    {
        [MenuItem("Tools/Out of Scale/Lighting/Cancel Bake")]
        static void Run()
        {
            bool was = Lightmapping.isRunning;
            if (was) Lightmapping.Cancel();
            File.AppendAllText("Temp/ClaudeCommands/Bake.report",
                $"cancel requested {System.DateTime.Now:HH:mm:ss}, bake was running: {was}\n");
        }
    }
}
