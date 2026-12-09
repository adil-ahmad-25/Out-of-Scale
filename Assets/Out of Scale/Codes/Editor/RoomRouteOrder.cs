using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Numbers the rooms along the route from the player's spawn (steps through openings) and saves the scene.
    // Room Light Manager in Route mode then lights the player's room plus the rooms before / after it.
    // Report: Temp/ClaudeCommands/RouteOrder.report
    public static class RoomRouteOrder
    {
        const string ReportPath = "Temp/ClaudeCommands/RouteOrder.report";

        [MenuItem("Tools/Out of Scale/Lighting/Room Lights/Build Route Order From Spawn")]
        static void Build() => Run(true);

        [MenuItem("Tools/Out of Scale/Lighting/Room Lights/Route Order Report")]
        static void Report() => Run(false);

        static void Run(bool build)
        {
            var sb = new StringBuilder();
            var scene = EditorSceneManager.GetActiveScene();
            var reg = Object.FindAnyObjectByType<RoomRegistry>(FindObjectsInactive.Include);
            if (reg == null) { Write("failed: no RoomRegistry in the open scene\n"); return; }

            if (build)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) { Write("failed: in Play mode\n"); return; }
                var fps = Object.FindObjectsByType<FPSController>(FindObjectsInactive.Include);
                Transform spawn = fps.Length > 0 ? fps[0].transform : GameObject.FindGameObjectWithTag("Player")?.transform;
                if (spawn == null) { Write("failed: no player (FPSController / Player tag) to start the route from\n"); return; }
                bool wasDirty = scene.isDirty;
                Undo.RecordObject(reg, "Build Route Order");
                int start = reg.ComputeRouteOrder(spawn.position);
                EditorUtility.SetDirty(reg);
                sb.AppendLine($"spawn: {spawn.name} at {spawn.position:F1}; start room: {(start >= 0 ? reg.rooms[start].name : "none")}");
                bool saved = !wasDirty && EditorSceneManager.SaveScene(scene);
                sb.AppendLine(wasDirty ? "scene had other unsaved edits before this, so it was NOT saved (save it yourself)" : saved ? "scene saved" : "scene NOT saved (SaveScene returned false)");
            }

            var rooms = reg.rooms.Where(r => r != null).ToList();
            int max = rooms.Count == 0 ? -1 : rooms.Max(r => r.routeOrder);
            sb.AppendLine($"rooms: {rooms.Count}; route steps: 0..{max}; not on the route: {rooms.Count(r => r.routeOrder < 0)}; placed by nearest room (no opening reaches them): {rooms.Count(r => r.routeFromNearest)}");
            for (int o = -1; o <= max; o++)
            {
                var at = rooms.Where(r => r.routeOrder == o).ToList();
                if (at.Count == 0) continue;
                sb.AppendLine($"#{o}{(at.Count > 1 ? $"  ({at.Count} rooms share this step: branch)" : "")}");
                foreach (var r in at)
                    sb.AppendLine($"    {r.name}  floor y {r.bounds.min.y:0}-{r.bounds.max.y:0}  lamps {r.lamps.Count}{(r.routeFromNearest ? "  [no opening, took nearest room's number]" : "")}");
            }
            Write(sb.ToString());
        }

        static void Write(string s)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText(ReportPath, s);
        }
    }
}
