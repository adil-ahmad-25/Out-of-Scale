using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OutOfScale.SceneMerge.Git;

namespace OutOfScale.SceneMerge.Cli
{
    internal static class Program
    {
        const string Usage =
@"scenemerge: combines two Unity scenes into a new scene, with no questions asked.

The base scene decides the layout. The other scene's dressing is added and moved
along with any room the base scene moved.

  --base <file>             The scene that decides the layout.
  --other <file>            The scene to add from.
  --base-git <ref:path>     Read the base scene from git instead.
  --other-git <ref:path>    Read the other scene from git instead.
  --repo <folder>           The git repository (default: current folder).
  --out <file>              The new scene to write. Leave out to only check.
  --other-lighting          Use the other scene's lighting, skybox and fog.

This makes the merge decisions only. Merge inside Unity to repair overlaps and
blocked routes too: Tools > Out of Scale > Merge Scenes.

Exit codes: 0 done, 1 error.";

        static int Main(string[] args)
        {
            try
            {
                return Run(args);
            }
            catch (Exception e) when (e is SceneParseException || e is MergeValidationException || e is InvalidOperationException || e is IOException || e is ArgumentException)
            {
                Console.Error.WriteLine("Error: " + e.Message);
                if (e is MergeValidationException v)
                    foreach (string issue in v.Issues.Take(20)) Console.Error.WriteLine("  " + issue);
                return 1;
            }
        }

        static int Run(string[] args)
        {
            Dictionary<string, string> o = ParseArgs(args);
            if (o.Count == 0 || o.ContainsKey("help"))
            {
                Console.WriteLine(Usage);
                return o.Count == 0 ? 1 : 0;
            }

            var clock = Stopwatch.StartNew();
            string repo = Get(o, "repo") ?? Directory.GetCurrentDirectory();
            SceneFile baseScene = LoadScene(o, "base", repo);
            SceneFile otherScene = LoadScene(o, "other", repo);

            MergeResult result = SceneMerger.Merge(baseScene, otherScene, new MergeOptions { UseOtherLighting = o.ContainsKey("other-lighting") });

            Console.WriteLine("Matched by ID: " + result.MatchedById);
            Console.WriteLine("Matched by kind and place: " + result.MatchedByPlace);
            Console.WriteLine("Room moves found: " + result.RoomMoves.Count);
            foreach (RoomMove m in result.RoomMoves)
                Console.WriteLine("  shift " + m.Shift + ": " + m.ObjectsLinedUp + " lined up, " + m.DressingMoved + " added objects moved with it");
            Console.WriteLine("Objects added: " + result.ObjectsAdded + " (" + result.ObjectsMovedWithRoom + " moved with their room)");
            Console.WriteLine("Objects left out: " + result.LeftOut.Count);
            foreach (IGrouping<LeftOutReason, LeftOutObject> g in result.LeftOut.GroupBy(l => l.Reason))
                Console.WriteLine("  " + g.Key + ": " + g.Count());
            Console.WriteLine("Components added: " + result.ComponentsAdded);
            Console.WriteLine("Settings from other: " + result.SettingsFromOther + ", kept from base: " + result.SettingsKeptFromBase);
            Console.WriteLine("Checks passed. Problems already in the inputs: " + result.ExistingProblems);

            string output = Get(o, "out");
            if (output != null)
            {
                result.Save(output, Get(o, "base"), Get(o, "other"));
                Console.WriteLine("Wrote " + output);
                Console.WriteLine("Report: " + MergeResult.ReportPathFor(Path.GetFullPath(output)));
            }
            Console.WriteLine("Took " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s");
            return 0;
        }

        static SceneFile LoadScene(Dictionary<string, string> o, string name, string repo)
        {
            string file = Get(o, name);
            string git = Get(o, name + "-git");
            if ((file == null) == (git == null))
                throw new ArgumentException("Give exactly one of --" + name + " or --" + name + "-git.");
            if (file != null) return SceneFile.Load(file);

            int colon = git.IndexOf(':');
            if (colon <= 0) throw new ArgumentException("--" + name + "-git must look like branch:Assets/Scene.unity.");
            return SceneFile.FromBytes(GitSceneReader.ReadScene(repo, git.Substring(0, colon), git.Substring(colon + 1)), git);
        }

        static string Get(Dictionary<string, string> o, string key)
        {
            return o.TryGetValue(key, out string v) ? v : null;
        }

        static Dictionary<string, string> ParseArgs(string[] args)
        {
            var o = new Dictionary<string, string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Unexpected argument: " + args[i]);
                string key = args[i].Substring(2);
                if (key == "other-lighting" || key == "help") o[key] = "";
                else if (i + 1 < args.Length) o[key] = args[++i];
                else throw new ArgumentException("--" + key + " needs a value.");
            }
            return o;
        }
    }
}
