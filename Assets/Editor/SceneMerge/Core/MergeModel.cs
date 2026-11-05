using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OutOfScale.SceneMerge
{
    /// <summary>What a setting that differs between the two scenes starts out as. Each one can still be changed.</summary>
    public enum DifferenceDefault
    {
        LookFromOtherRestFromBase,
        KeepBase,
        UseOther,
    }

    public sealed class MergeOptions
    {
        public DifferenceDefault DifferenceDefault = DifferenceDefault.LookFromOtherRestFromBase;

        /// <summary>Use the other scene's lighting, skybox and fog instead of the base scene's.</summary>
        public bool UseOtherLighting;
    }

    public enum MatchKind { Exact, Strong, Confirmed }

    /// <summary>What the user wants done with one unsure object.</summary>
    public enum UnsureAction
    {
        Undecided,
        SameObjectKeepBase,
        SameObjectMerge,
        AddAsNew,
    }

    public enum DifferenceChoice { KeepBase, UseOther }

    /// <summary>A GameObject or prefab instance, described for people to read.</summary>
    public sealed class ObjectInfo
    {
        public long Id;
        public bool IsPrefab;
        public string Name;
        public string ParentPath;
        public double[] Position;
        public string Components;

        public string FullPath { get { return SceneIndex.Join(ParentPath ?? "", Name ?? ""); } }

        public string PositionText
        {
            get
            {
                if (Position == null) return "-";
                var c = System.Globalization.CultureInfo.InvariantCulture;
                return string.Format(c, "{0:0.###}, {1:0.###}, {2:0.###}", Position[0], Position[1], Position[2]);
            }
        }

        public override string ToString() { return FullPath + " at " + PositionText; }
    }

    public sealed class MatchInfo
    {
        public MatchKind Kind;
        public ObjectInfo Base;
        public ObjectInfo Other;
    }

    /// <summary>An object in the other scene that may or may not already be in the base scene. The user decides.</summary>
    public sealed class UnsureItem
    {
        public ObjectInfo Other;
        public List<ObjectInfo> Candidates = new List<ObjectInfo>();
        public string Reason;
        public UnsureAction Action = UnsureAction.Undecided;

        /// <summary>Which candidate the object is treated as being, for the two "same object" actions.</summary>
        public int CandidateIndex;

        public ObjectInfo Candidate { get { return Candidates[CandidateIndex]; } }
    }

    public enum DifferenceKind { Field, WholeObject, PrefabOverride, PrefabParent }

    /// <summary>One setting on a shared object that differs between the scenes.</summary>
    public sealed class DifferenceItem
    {
        public string ObjectPath;
        public string Component;
        public string Setting;
        public string BaseValue;
        public string OtherValue;
        public DifferenceChoice Choice;

        internal DifferenceKind Kind;
        internal long BaseId;
        internal long OtherId;
        internal string OtherText;
        internal string OtherRawText;
        internal string OverrideKey;
    }

    public sealed class MergeValidationException : Exception
    {
        public readonly List<string> Issues;

        public MergeValidationException(List<string> issues)
            : base("The merged scene failed its checks, so nothing was written. First problem: " + (issues.Count > 0 ? issues[0] : "unknown"))
        {
            Issues = issues;
        }
    }

    public sealed class MergeResult
    {
        public string Text;
        public string Report;
        public int ObjectsAdded;
        public int ComponentsAdded;
        public int SettingsFromOther;
        public int SettingsKeptFromBase;
        public int ExistingProblems;

        /// <summary>Writes the scene and its report. A failure part-way leaves any existing output untouched.</summary>
        public void Save(string outputPath, params string[] protectedPaths)
        {
            string full = Path.GetFullPath(outputPath);
            foreach (string p in protectedPaths)
                if (!string.IsNullOrEmpty(p) && string.Equals(full, Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The output file cannot be one of the scenes being merged.");

            string temp = full + ".tmp";
            File.WriteAllBytes(temp, new UTF8Encoding(false).GetBytes(Text));
            if (File.Exists(full)) File.Delete(full);
            File.Move(temp, full);
            File.WriteAllText(ReportPathFor(full), Report, new UTF8Encoding(false));
        }

        public static string ReportPathFor(string scenePath)
        {
            return Path.ChangeExtension(scenePath, null) + ".merge-report.txt";
        }
    }
}
