using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace OutOfScale
{
    // Read-only: how many baked light probes are black / dim / ok, and where the black ones are.
    // Output: Temp/ClaudeCommands/ProbeHealth.report
    public static class ProbeHealthReport
    {
        [MenuItem("Tools/Out of Scale/Lighting/Probe Health Report")]
        static void Run()
        {
            var sb = new StringBuilder();
            var lp = LightmapSettings.lightProbes;
            if (lp == null) { Write("no light probes in LightmapSettings\n"); return; }
            Vector3[] pos = lp.positions;
            SphericalHarmonicsL2[] sh = lp.bakedProbes;
            int black = 0, dim = 0, ok = 0;
            var blackPos = new System.Collections.Generic.List<Vector3>();
            for (int i = 0; i < sh.Length; i++)
            {
                float dc = sh[i][0, 0] + sh[i][1, 0] + sh[i][2, 0];
                if (dc <= 1e-6f) { black++; if (i < pos.Length) blackPos.Add(pos[i]); }
                else if (dc < 0.01f) dim++;
                else ok++;
            }
            sb.AppendLine($"probes {sh.Length}: black {black}, dim (<0.01) {dim}, ok {ok}");
            sb.AppendLine($"lightmaps {LightmapSettings.lightmaps.Length}");
            foreach (var g in blackPos.GroupBy(p => $"y{Mathf.FloorToInt(p.y / 6f) * 6}").OrderBy(g => g.Key))
                sb.AppendLine($"  black at {g.Key}: {g.Count()}  e.g. {g.First()}");
            Write(sb.ToString());
        }

        static void Write(string s)
        {
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/ProbeHealth.report", s);
        }
    }
}
