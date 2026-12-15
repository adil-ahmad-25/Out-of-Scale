using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Tools > Out of Scale > Check Checkpoints
    // Read-only. Stands the player's capsule at every checkpoint in the open scene and reports what it overlaps, how far
    // the drop to the floor is, and missing references. Doors are tested where they stand in the editor (closed).
    public static class CheckpointCheck
    {
        const string ReportPath = "Temp/ClaudeCommands/CheckpointCheck.report";

        [MenuItem("Tools/Out of Scale/Check Checkpoints")]
        public static void Run()
        {
            var sb = new StringBuilder();
            var player = Object.FindAnyObjectByType<FPSController>();
            var capsule = player != null ? player.GetComponent<CapsuleCollider>() : null;
            if (capsule == null) sb.AppendLine("No player capsule in the open scene");
            else
            {
                Physics.SyncTransforms();
                Vector3 scale = player.transform.lossyScale;
                float radius = capsule.radius * Mathf.Max(scale.x, scale.z);
                float half = Mathf.Max(capsule.height * scale.y * 0.5f, radius);
                sb.AppendLine($"player {player.name} radius {radius:0.00} height {half * 2f:0.00}");

                foreach (var c in Object.FindObjectsByType<Checkpoint>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                             .OrderBy(c => c.transform.position.y))
                {
                    Quaternion facing = c.spawnDirection != null
                        ? Quaternion.Euler(0f, c.spawnDirection.eulerAngles.y, 0f) : Quaternion.identity;
                    Vector3 root = c.transform.position;
                    Vector3 mid = root + facing * Vector3.Scale(capsule.center, scale);
                    Vector3 up = Vector3.up * (half - radius);

                    var hits = Physics.OverlapCapsule(mid - up, mid + up, radius, ~0, QueryTriggerInteraction.Ignore)
                        .Where(h => !h.transform.IsChildOf(player.transform)
                                    && !Physics.GetIgnoreLayerCollision(player.gameObject.layer, h.gameObject.layer))
                        .Select(h => Physics.ComputePenetration(capsule, root, facing, h, h.transform.position,
                            h.transform.rotation, out Vector3 dir, out float depth)
                            ? $"{h.name} [{h.transform.parent?.name}] depth {depth:0.00} push {dir}" : $"{h.name} (touching)");

                    float drop = Physics.RaycastAll(mid, Vector3.down, 100f, ~0, QueryTriggerInteraction.Ignore)
                        .Where(h => !h.transform.IsChildOf(player.transform))
                        .Select(h => h.distance - half).DefaultIfEmpty(float.PositiveInfinity).Min();

                    sb.AppendLine($"{c.name} {root:F1} yaw {facing.eulerAngles.y:0} active={c.isActiveAndEnabled}"
                                  + $" dir={(c.spawnDirection != null)} sound={(c.checkpointSound != null)} drop={drop:0.00}"
                                  + $" | {string.Join("; ", hits)}");
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, sb.ToString());
            Debug.Log("[CheckpointCheck]\n" + sb);
        }
    }
}
