using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Enters Play mode, saves a Game view screenshot to Temp/Captures/play_view.png after the scene settles,
    // then leaves Play mode. Shows exactly what the player sees, post-processing included.
    [InitializeOnLoad]
    public static class PlayModeCapture
    {
        const string PendingKey = "OutOfScale.PlayModeCapture.Pending";
        const string OutputPath = "Temp/Captures/play_view.png";
        const int SettleFrames = 90;
        const int ExitFrames = 10;

        static int frames;

        static PlayModeCapture()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
                {
                    frames = 0;
                    EditorApplication.update += Tick;
                }
            };
        }

        [MenuItem("Tools/Out of Scale/Capture Play View")]
        static void Capture()
        {
            if (EditorApplication.isPlaying)
                return;
            System.IO.Directory.CreateDirectory("Temp/Captures");
            System.IO.File.Delete(OutputPath);
            SessionState.SetBool(PendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        static void Tick()
        {
            frames++;
            if (frames == SettleFrames)
                ScreenCapture.CaptureScreenshot(OutputPath);
            else if (frames == SettleFrames + ExitFrames)
            {
                EditorApplication.update -= Tick;
                SessionState.SetBool(PendingKey, false);
                EditorApplication.ExitPlaymode();
            }
        }
    }
}
