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
@"scenemerge: combines two Unity scenes into a new scene.

The base scene is kept whole. The other scene's work is added on top.

  --base <file>             The scene to keep whole.
  --other <file>            The scene to add from.
  --base-git <ref:path>     Read the base scene from git instead.
  --other-git <ref:path>    Read the other scene from git instead.
  --repo <folder>           The git repository (default: current folder).
  --out <file>              The new scene to write. Leave out to only analyze.
  --differences <rule>      look (default): look from other, the rest from base.
                            base: keep base. other: use other.
  --unsure <choice>         What to do with every unsure object:
                            keep: same object, keep the base copy.
                            merge: same object, merge changes.
                            new: different objects, add as new.
                            Without this, unsure objects stop the merge.
  --other-lighting          Use the other scene's lighting, skybox and fog.

Exit codes: 0 done, 1 error, 2 unsure objects need a choice.";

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

            var options = new MergeOptions { UseOtherLighting = o.ContainsKey("other-lighting") };
            switch (Get(o, "differences") ?? "look")
            {
                case "look": options.DifferenceDefault = DifferenceDefault.LookFromOtherRestFromBase; break;
                case "base": options.DifferenceDefault = DifferenceDefault.KeepBase; break;
                case "other": options.DifferenceDefault = DifferenceDefault.UseOther; break;
                default: throw new ArgumentException("--differences must be look, base or other.");
            }

            SceneMerger merger = SceneMerger.Analyze(baseScene, otherScene, options);
            Console.WriteLine("Base scene:  " + baseScene.Documents.Count + " documents");
            Console.WriteLine("Other scene: " + otherScene.Documents.Count + " documents");
            Console.WriteLine("Matched by ID: " + merger.Matches.Count(m => m.Kind == MatchKind.Exact));
            Console.WriteLine("Matched by name and position: " + merger.Matches.Count(m => m.Kind == MatchKind.Strong));
            Console.WriteLine("Unsure: " + merger.Unsure.Count);

            string unsure = Get(o, "unsure");
            if (unsure != null)
            {
                switch (unsure)
                {
                    case "keep": merger.SetRemainingUnsure(UnsureAction.SameObjectKeepBase); break;
                    case "merge": merger.SetRemainingUnsure(UnsureAction.SameObjectMerge); break;
                    case "new": merger.SetRemainingUnsure(UnsureAction.AddAsNew); break;
                    default: throw new ArgumentException("--unsure must be keep, merge or new.");
                }
            }

            List<string> problems = merger.DecisionProblems();
            if (problems.Count > 0)
            {
                foreach (UnsureItem item in merger.Unsure.Take(30))
                    Console.WriteLine("  unsure: " + item.Other + " might be: " + string.Join("; ", item.Candidates));
                foreach (string p in problems) Console.Error.WriteLine(p);
                return 2;
            }

            merger.ComputeDifferences();
            Console.WriteLine("Only in other: " + merger.OnlyInOther.Count);
            Console.WriteLine("Differences on shared objects: " + merger.Differences.Count);
            foreach (IGrouping<string, DifferenceItem> g in merger.Differences.GroupBy(d => d.Component + " " + d.Choice).OrderByDescending(g => g.Count()).Take(12))
                Console.WriteLine("  " + g.Count() + " x " + g.Key);

            MergeResult result = merger.Merge();
            Console.WriteLine("Checks passed. Problems already in the inputs: " + result.ExistingProblems);
            Console.WriteLine("Objects added: " + result.ObjectsAdded + ", components added: " + result.ComponentsAdded + ", settings from other: " + result.SettingsFromOther);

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
