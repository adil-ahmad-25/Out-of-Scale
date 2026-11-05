using System.Collections.Generic;
using OutOfScale.SceneMerge;

namespace OutOfScale.SceneMerge.App
{
    /// <summary>A choice shown in a drop-down list.</summary>
    public sealed class Option<T>
    {
        public string Label { get; }
        public T Value { get; }

        public Option(string label, T value)
        {
            Label = label;
            Value = value;
        }
    }

    public static class Options
    {
        public static List<Option<UnsureAction>> UnsureActions { get; } = new List<Option<UnsureAction>>
        {
            new Option<UnsureAction>("Choose...", UnsureAction.Undecided),
            new Option<UnsureAction>("Same object: keep the base copy", UnsureAction.SameObjectKeepBase),
            new Option<UnsureAction>("Same object: merge changes", UnsureAction.SameObjectMerge),
            new Option<UnsureAction>("Different objects: add as new", UnsureAction.AddAsNew),
        };

        public static List<Option<DifferenceChoice>> DifferenceChoices { get; } = new List<Option<DifferenceChoice>>
        {
            new Option<DifferenceChoice>("Keep base", DifferenceChoice.KeepBase),
            new Option<DifferenceChoice>("Use other", DifferenceChoice.UseOther),
        };

        public static List<Option<DifferenceDefault>> DifferenceDefaults { get; } = new List<Option<DifferenceDefault>>
        {
            new Option<DifferenceDefault>("Look from the other scene, the rest from the base", DifferenceDefault.LookFromOtherRestFromBase),
            new Option<DifferenceDefault>("Keep the base scene's value", DifferenceDefault.KeepBase),
            new Option<DifferenceDefault>("Use the other scene's value", DifferenceDefault.UseOther),
        };
    }

    /// <summary>One unsure object in the list.</summary>
    public sealed class UnsureRow
    {
        public UnsureItem Item { get; }

        public UnsureRow(UnsureItem item)
        {
            Item = item;
        }

        public string Object => Item.Other.FullPath;
        public string Position => Item.Other.PositionText;
        public string Components => Item.Other.Components;
        public string Reason => Item.Reason;
        public List<ObjectInfo> Candidates => Item.Candidates;
        public List<Option<UnsureAction>> Actions => Options.UnsureActions;

        public int CandidateIndex
        {
            get => Item.CandidateIndex;
            set => Item.CandidateIndex = value;
        }

        public UnsureAction Action
        {
            get => Item.Action;
            set => Item.Action = value;
        }
    }

    /// <summary>One differing setting in the list.</summary>
    public sealed class DifferenceRow
    {
        public DifferenceItem Item { get; }

        public DifferenceRow(DifferenceItem item)
        {
            Item = item;
        }

        public string Object => Item.ObjectPath;
        public string Component => Item.Component;
        public string Setting => Item.Setting;
        public string BaseValue => SceneMerger.Short(Item.BaseValue);
        public string OtherValue => SceneMerger.Short(Item.OtherValue);
        public List<Option<DifferenceChoice>> Choices => Options.DifferenceChoices;

        public DifferenceChoice Choice
        {
            get => Item.Choice;
            set => Item.Choice = value;
        }
    }
}
