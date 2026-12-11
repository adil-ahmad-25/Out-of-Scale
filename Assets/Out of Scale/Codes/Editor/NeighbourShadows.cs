using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Live lamp shadows only in the player's room and the closest next room; other lit rooms keep their light but drop
    // their shadows (Room Light Manager > Other Room Shadows = Off). Saves the scene only if it had no unsaved changes.
    // Report: Temp/ClaudeCommands/NeighbourShadows.report
    public static class NeighbourShadows
    {
        [MenuItem("Tools/Out of Scale/Lighting/Room Lights/Shadows Only In Closest Two Rooms")]
        static void Run()
        {
            if (EditorApplication.isPlaying) return;
            var scene = SceneManager.GetActiveScene();
            bool unsaved = scene.isDirty;
            var mgr = Object.FindObjectsByType<RoomLightManager>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(m => m.gameObject.scene == scene);
            string report;
            if (mgr == null) report = $"{scene.path}: no Room Light Manager";
            else
            {
                Undo.RecordObject(mgr, "Shadows Only In Closest Two Rooms");
                var old = mgr.otherRoomShadows;
                mgr.otherRoomShadows = RoomLightManager.ShadowTier.Off;
                EditorUtility.SetDirty(mgr);
                EditorSceneManager.MarkSceneDirty(scene);
                string saved = unsaved ? "NOT saved, the scene already had unsaved changes" : EditorSceneManager.SaveScene(scene) ? "saved" : "save FAILED";
                report = $"{scene.path}: player {mgr.playerRoomShadows}, second {mgr.secondRoomShadows}, others {old} -> {mgr.otherRoomShadows}; {saved}";
            }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/NeighbourShadows.report", report);
            Debug.Log("[NeighbourShadows] " + report);
        }
    }
}
