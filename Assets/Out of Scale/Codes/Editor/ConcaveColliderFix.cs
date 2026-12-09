using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OutOfScale
{
    // Unity can't simulate a concave (non-convex) Mesh Collider on a Rigidbody that physics moves: it logs
    // "Concave Mesh Colliders are not supported..." and the collider is left out of the simulation.
    //   Report: lists every such collider in the open scene, with the body's other colliders.
    //   Fix:    turns those Mesh Colliders off (Undo-able). Physics already leaves them out, so nothing plays
    //           differently: the puzzle cubes and spheres collide through their Box/Sphere Colliders. Saves the scene.
    // Writes Temp/ClaudeCommands/ConcaveColliders.report.
    public static class ConcaveColliderFix
    {
        [MenuItem("Tools/Out of Scale/Debug/Concave Colliders/Report")]
        static void Report() => Run(false);

        [MenuItem("Tools/Out of Scale/Debug/Concave Colliders/Fix (Turn Off)")]
        static void Fix() => Run(true);

        static void Run(bool fix)
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sb = new StringBuilder();
            int n = 0;
            foreach (var mc in Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (mc.gameObject.scene != scene || mc.convex || !mc.enabled) continue;
                var rb = mc.attachedRigidbody != null ? mc.attachedRigidbody : mc.GetComponentInParent<Rigidbody>(true);
                if (rb == null || rb.isKinematic) continue;
                n++;
                var others = rb.GetComponentsInChildren<Collider>(true).Where(c => c != mc)
                               .Select(c => $"{c.GetType().Name}{(c.isTrigger ? " (trigger)" : "")}{(c.enabled ? "" : " (off)")}");
                int tris = mc.sharedMesh != null ? mc.sharedMesh.triangles.Length / 3 : 0;
                sb.AppendLine($"{Path(mc.transform)} | body {rb.name} | mesh {(mc.sharedMesh ? mc.sharedMesh.name : "none")} ({tris} tris) | other colliders: {string.Join(", ", others.DefaultIfEmpty("none"))}");
                if (fix)
                {
                    Undo.RecordObject(mc, "Turn Off Concave Collider");
                    mc.enabled = false;
                    EditorUtility.SetDirty(mc);
                }
            }
            sb.Insert(0, $"{n} concave mesh colliders on dynamic bodies in {scene.name}{(fix ? " - turned off" : "")}\n");
            if (fix && n > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/ConcaveColliders.report", sb.ToString());
        }

        static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
    }
}
