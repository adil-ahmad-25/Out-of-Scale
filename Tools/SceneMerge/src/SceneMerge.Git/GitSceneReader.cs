using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace OutOfScale.SceneMerge.Git
{
    /// <summary>Reads scenes straight from git, without touching the working tree.</summary>
    public static class GitSceneReader
    {
        const string LfsPointerStart = "version https://git-lfs";

        /// <summary>The scene's bytes at a branch or commit. LFS content is downloaded if it is not already cached.</summary>
        public static byte[] ReadScene(string repo, string gitRef, string scenePath)
        {
            string path = scenePath.Replace('\\', '/');
            byte[] bytes = Run(repo, null, "show", gitRef + ":" + path);
            if (bytes.Length >= LfsPointerStart.Length && Encoding.ASCII.GetString(bytes, 0, LfsPointerStart.Length) == LfsPointerStart)
                return Run(repo, bytes, "lfs", "smudge", "--", path);
            return bytes;
        }

        public static List<string> Branches(string repo)
        {
            return Lines(Run(repo, null, "branch", "-a", "--format=%(refname:short)"))
                .Where(b => !b.EndsWith("/HEAD", StringComparison.Ordinal) && b != "origin")
                .ToList();
        }

        public static List<string> Scenes(string repo, string gitRef)
        {
            return Lines(Run(repo, null, "-c", "core.quotepath=off", "ls-tree", "-r", "--name-only", gitRef))
                .Where(p => p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        static IEnumerable<string> Lines(byte[] output)
        {
            return Encoding.UTF8.GetString(output).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
        }

        static byte[] Run(string repo, byte[] input, params string[] args)
        {
            var info = new ProcessStartInfo("git")
            {
                WorkingDirectory = repo,
                RedirectStandardInput = input != null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (string a in args) info.ArgumentList.Add(a);

            Process process;
            try
            {
                process = Process.Start(info);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException("Could not run git. Is it installed? " + e.Message);
            }

            using (process)
            using (var output = new MemoryStream())
            {
                // Both pipes are read at once so a large scene cannot block the other stream.
                Task copy = process.StandardOutput.BaseStream.CopyToAsync(output);
                Task<string> errors = process.StandardError.ReadToEndAsync();
                if (input != null)
                {
                    process.StandardInput.BaseStream.Write(input, 0, input.Length);
                    process.StandardInput.Close();
                }
                copy.Wait();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("git " + string.Join(" ", args) + " failed: " + errors.Result.Trim());
                return output.ToArray();
            }
        }
    }
}
