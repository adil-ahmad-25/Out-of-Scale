using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace OutOfScale
{
    // Opens TongVisualWeek10, enters Play mode and, once the scene settles, saves presentation shots to
    // Temp/Captures/presentation_*.png: the Game view as the player sees it (HUD included), plus clean
    // 1920x1080 renders from the player's camera turned around the spawn point. Leaves Play mode afterwards.
    [InitializeOnLoad]
    public static class PresentationCapture
    {
        const string ScenePath = "Assets/Out of Scale/TongVisualWeek10.unity";
        const string Folder = "Temp/Captures";
        const string ReportPath = "Temp/ClaudeCommands/PresentationCapture.report";
        const string PendingKey = "OutOfScale.PresentationCapture.Pending";
        const int SettleFrames = 150;
        const int Width = 1920, Height = 1080;

        static int frames;

        static PresentationCapture()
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

        [MenuItem("Tools/Out of Scale/Capture/Presentation Shots (TongVisualWeek10)")]
        static void Run()
        {
            if (EditorApplication.isPlaying) return;
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            foreach (string old in Directory.GetFiles(Folder, "presentation_*.png")) File.Delete(old);

            var active = EditorSceneManager.GetActiveScene();
            if (active.path != ScenePath)
            {
                for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                {
                    if (EditorSceneManager.GetSceneAt(i).isDirty)
                    {
                        File.WriteAllText(ReportPath, "failed: open scene has unsaved changes: " + EditorSceneManager.GetSceneAt(i).path);
                        return;
                    }
                }
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            File.WriteAllText(ReportPath, "running");
            SessionState.SetBool(PendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        static void Tick()
        {
            frames++;
            if (frames == SettleFrames)
            {
                ScreenCapture.CaptureScreenshot($"{Folder}/presentation_00_gameview.png", 2);
            }
            else if (frames == SettleFrames + 5)
            {
                string report = RenderViews();
                File.WriteAllText(ReportPath, "done\n" + report);
            }
            else if (frames == SettleFrames + 15)
            {
                EditorApplication.update -= Tick;
                SessionState.SetBool(PendingKey, false);
                EditorApplication.ExitPlaymode();
            }
        }

        static string RenderViews()
        {
            Camera source = Camera.main;
            if (source == null)
                foreach (var c in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
                    if (c.enabled && c.targetTexture == null) { source = c; break; }
            if (source == null) return "no camera found";

            var go = new GameObject("Presentation Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(source);
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;

            Vector3 pos = source.transform.position;
            Vector3 e = source.transform.eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, e.x), -10f, 15f);
            string report = $"camera '{source.name}' at {pos} rot {e}\n";
            try
            {
                Render(cam, pos, source.transform.rotation, "presentation_01_player_view");
                string[] names = { "right", "behind", "left" };
                for (int i = 0; i < 3; i++)
                    Render(cam, pos, Quaternion.Euler(pitch, e.y + 90f * (i + 1), 0f), $"presentation_0{i + 2}_{names[i]}");
                // Raised wide shot from behind the player, looking the same way
                Vector3 back = pos - Quaternion.Euler(0f, e.y, 0f) * Vector3.forward * 3f + Vector3.up * 1.5f;
                cam.fieldOfView = Mathf.Max(source.fieldOfView, 70f);
                Render(cam, back, Quaternion.Euler(18f, e.y, 0f), "presentation_05_wide");
            }
            finally { Object.DestroyImmediate(go); }
            return report;
        }

        static void Render(Camera cam, Vector3 position, Quaternion rotation, string name)
        {
            cam.transform.SetPositionAndRotation(position, rotation);
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;
            for (int i = 0; i < 4; i++) cam.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            File.WriteAllBytes($"{Folder}/{name}.png", tex.EncodeToPNG());
            RenderTexture.active = previous;

            cam.targetTexture = null;
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
        }
    }
}
