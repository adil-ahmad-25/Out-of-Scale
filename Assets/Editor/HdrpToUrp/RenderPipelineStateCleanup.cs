using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace OutOfScale.EditorTools
{
    // Repairs the editor after HDRP is removed while Unity is open (restarting Unity also fixes it).
    // The Rendering Debugger's serializer survives domain reloads and keeps entries whose HDRP types no longer
    // exist (null). URP's constructor hits them after initializing the Blitter, so every retry then fails with
    // "Blitter is already initialized". This drops the dead entries and resets the Blitter so URP can start.
    [InitializeOnLoad]
    static class RenderPipelineStateCleanup
    {
        static RenderPipelineStateCleanup()
        {
            EditorApplication.delayCall += () => Run(false);
        }

        [MenuItem("Tools/Out of Scale/Reset Render Pipeline State")]
        static void RunFromMenu() => Run(true);

        static void Run(bool logIfClean)
        {
            var field = typeof(DebugDisplaySerializer).GetField("m_Settings", BindingFlags.NonPublic | BindingFlags.Instance);
            var settings = field?.GetValue(DebugDisplaySerializer.instance) as IList;

            int removed = 0;
            if (settings != null)
            {
                for (int i = settings.Count - 1; i >= 0; i--)
                {
                    if (settings[i] == null)
                    {
                        settings.RemoveAt(i);
                        removed++;
                    }
                }
            }

            if (removed == 0)
            {
                if (logIfClean)
                    Debug.Log("[Render Pipeline] State is clean; nothing to reset.");
                return;
            }

            // URP retries creating the pipeline on the next repaint; it needs a fresh Blitter
            Blitter.Cleanup();
            Debug.Log($"[Render Pipeline] Removed {removed} stale Rendering Debugger entries left by HDRP and reset the Blitter.");
        }
    }
}
