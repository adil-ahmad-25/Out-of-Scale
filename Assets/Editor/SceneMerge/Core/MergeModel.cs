using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OutOfScale.SceneMerge
{
    public sealed class MergeOptions
    {
        /// <summary>Use the other scene's lighting, skybox, fog and sun instead of the base scene's.</summary>
        public bool UseOtherLighting;

        /// <summary>
        /// Objects from the other scene to leave out, by their ID in the other scene. Unity fills this in after
        /// measuring a first merge, because only Unity knows how big a prefab really is.
        /// </summary>
        public readonly Dictionary<long, LeftOutReason> LeaveOut = new Dictionary<long, LeftOutReason>();

        /// <summary>
        /// Small world-space corrections to added objects, as x, y, z by their ID in the other scene. Unity fills this
        /// in to push an object out of a wall or settle it back on a floor.
        /// </summary>
        public readonly Dictionary<long, double[]> Nudges = new Dictionary<long, double[]>();

        /// <summary>Unity will measure the result, so rough checks that can only guess at an object's size can be skipped.</summary>
        public bool RealSizesMeasuredLater;

        /// <summary>Lines to add to the report, describing what was fixed and how the final checks went.</summary>
        public readonly List<string> FixNotes = new List<string>();

        // Room fitting. Unity measures the rooms and fills these in. Empty means the merge works exactly as before.

        /// <summary>Where an object of the other scene has to end up, and how big, by its ID in the other scene.</summary>
        public readonly Dictionary<long, ObjectFit> Fits = new Dictionary<long, ObjectFit>();

        /// <summary>Objects of the other scene to add even if the base scene uses their kind, or no room move covers them.</summary>
        public readonly HashSet<long> Keep = new HashSet<long>();

        /// <summary>Plain walls of the base scene to swap for a copy of one of the other scene's wall pieces.</summary>
        public readonly List<WallSwap> WallSwaps = new List<WallSwap>();

        /// <summary>Base scene objects to move and rescale, such as a wall that has to reach a new ceiling.</summary>
        public readonly List<BaseResize> BaseResizes = new List<BaseResize>();

        /// <summary>Plain strips copied from a base scene object, such as filling the gap above a door.</summary>
        public readonly List<PlainStrip> PlainStrips = new List<PlainStrip>();

        /// <summary>Base scene objects whose mesh renderer is switched off. Colliders stay.</summary>
        public readonly List<HideRenderer> HideRenderers = new List<HideRenderer>();

        /// <summary>
        /// GUIDs of scripts a base wall may carry and still be swapped, such as ProBuilder's. A wall with any other script
        /// is left alone, because the script may be doing something the replacement would lose. Unity fills this in.
        /// </summary>
        public readonly HashSet<string> AllowedWallScripts = new HashSet<string>();

        /// <summary>Lines for the "Rooms fitted" part of the report.</summary>
        public readonly List<string> RoomNotes = new List<string>();
    }

    /// <summary>Where an added object goes and how big it is. Either part can be null to leave it alone.</summary>
    public sealed class ObjectFit
    {
        /// <summary>World position of the object's pivot, as x, y, z.</summary>
        public double[] Place;

        /// <summary>The object's new local scale, as x, y, z.</summary>
        public double[] Scale;
    }

    public sealed class HideRenderer
    {
        /// <summary>ID of the base scene's GameObject, or of its root PrefabInstance.</summary>
        public long BaseObject;

        /// <summary>
        /// For a prefab instance: the renderer's target inside the prefab, written the way the scene writes it,
        /// such as "{fileID: 123, guid: abc, type: 3}". Null for a plain GameObject.
        /// </summary>
        public string RendererTarget;
    }

    public sealed class WallSwap
    {
        /// <summary>ID of the base scene's wall: a GameObject, or a PrefabInstance.</summary>
        public long BaseWall;

        /// <summary>ID of the other scene's prefab instance to copy.</summary>
        public long KitInstance;

        public string Name;
        public double[] Position;

        /// <summary>A quaternion as x, y, z, w.</summary>
        public double[] Rotation;
        public double[] Scale;
    }

    public sealed class BaseResize
    {
        /// <summary>GameObject ID or PrefabInstance ID in the base scene.</summary>
        public long BaseObject;

        /// <summary>World position, or null to leave it.</summary>
        public double[] Position;

        /// <summary>Local scale, or null to leave it.</summary>
        public double[] Scale;
    }

    public sealed class PlainStrip
    {
        /// <summary>GameObject ID or PrefabInstance ID in the base scene. It can be a wall that a swap removes.</summary>
        public long CopyOf;

        public string Name;
        public double[] Position;
        public double[] Scale;
    }

    /// <summary>An object added from the other scene, for checking its real size in Unity.</summary>
    public sealed class AddedObject
    {
        public long OtherId;
        public long MergedId;
        public string Path;

        /// <summary>Which room move it followed, or -1. Objects in different rooms can land on each other.</summary>
        public int Room = -1;
    }

    /// <summary>A part of the other scene that lines up with the base scene once it is shifted.</summary>
    public sealed class RoomMove
    {
        public string Shift;
        public int ObjectsLinedUp;
        public int DressingMoved;

        /// <summary>The same shift as numbers: x, y, z.</summary>
        public double[] ShiftValues;
    }

    public enum LeftOutReason
    {
        /// <summary>The base scene uses this kind of object, but doesn't have one here.</summary>
        BaseDecidesLayout,

        /// <summary>It sits under the player, a camera or the UI, which belong to the base scene.</summary>
        BaseOwnsIt,

        /// <summary>No room in the base scene lines up with it, and it isn't near anything there.</summary>
        NothingNearby,

        /// <summary>It has nothing to show on its own, such as an empty holder or a lone script.</summary>
        NothingToShow,

        /// <summary>Most of it would be hidden inside something solid in the base scene.</summary>
        InsideBaseObject,

        /// <summary>Its collider would get in the way of a door or a gameplay object in the base scene.</summary>
        InTheWay,

        /// <summary>It's a grabbable or puzzle object of a sort the base scene uses, and the base decides gameplay.</summary>
        GameplayObject,

        /// <summary>A walkable route in the base scene is cut off when this object is there.</summary>
        BlocksPath,

        /// <summary>It would stick out of both sides of a wall, or visibly cut into something solid.</summary>
        ThroughSomething,

        /// <summary>One of its scripts points at something that was left out, or it has a missing script or prefab.</summary>
        BrokenLinks,

        /// <summary>Another added object of the same kind ended up in the same place.</summary>
        Duplicate,

        /// <summary>It rested on a floor or hung from a ceiling in the other scene, and has nothing to rest on here.</summary>
        NothingToRestOn,

        /// <summary>It is a piece of the other scene's wall kit, and the base scene's plain walls were swapped for copies of it.</summary>
        ReplacedBaseWall,
    }

    public static class LeftOutText
    {
        public static string For(LeftOutReason reason)
        {
            switch (reason)
            {
                case LeftOutReason.BaseDecidesLayout: return "the base scene uses this kind of object, but not here";
                case LeftOutReason.BaseOwnsIt: return "belongs to the base scene's player, camera, UI or sun";
                case LeftOutReason.NothingNearby: return "no matching room in the base scene";
                case LeftOutReason.InsideBaseObject: return "would be hidden inside something solid";
                case LeftOutReason.InTheWay: return "would block a door, a spawn point or a gameplay object";
                case LeftOutReason.GameplayObject: return "is a gameplay object, and the base scene decides gameplay";
                case LeftOutReason.BlocksPath: return "would cut off a walkable route";
                case LeftOutReason.ThroughSomething: return "would stick through a wall or visibly cut into something";
                case LeftOutReason.BrokenLinks: return "has a broken script link, missing script or missing prefab";
                case LeftOutReason.Duplicate: return "another added object is already in that spot";
                case LeftOutReason.NothingToRestOn: return "has no floor or ceiling to rest on here";
                case LeftOutReason.ReplacedBaseWall: return "a wall piece whose copies replaced the base scene's plain walls";
                default: return "nothing to show on its own";
            }
        }
    }

    public sealed class LeftOutObject
    {
        /// <summary>The object's ID in the other scene.</summary>
        public long OtherId;
        public string Path;
        public string Position;
        public LeftOutReason Reason;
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

        public int MatchedById;
        public int MatchedByPlace;
        public int ObjectsAdded;
        public int ObjectsMovedWithRoom;
        public int ComponentsAdded;
        public int SettingsFromOther;
        public int SettingsKeptFromBase;
        public int ExistingProblems;

        /// <summary>The base scene has baked lighting or a baked NavMesh, which the added objects have made out of date.</summary>
        public bool NeedsRebake;

        // What the automatic fixes did, when the merge ran inside Unity.
        public int Rounds;
        public int MovedClear;
        public int Settled;
        public int FlickerFixed;
        public int RoutesRepaired;
        public string RouteSummary;
        public int StillBuried;
        public int StillOverlapping;
        public int MissingReferences;

        // What room fitting did.
        public int RoomsFitted;
        public int WallsReplaced;

        /// <summary>Base scene IDs that were matched to something in the other scene.</summary>
        public readonly HashSet<long> PairedBase = new HashSet<long>();

        /// <summary>Wall swaps that were skipped because something else refers to the wall (base GameObject IDs).</summary>
        public readonly List<long> WallsKept = new List<long>();

        /// <summary>Wall swaps that were refused or could not be made (base IDs as given in WallSwap.BaseWall), with the reasons in SkippedNotes.</summary>
        public readonly List<long> WallsRefused = new List<long>();

        /// <summary>Requested changes that were skipped or refused, with the reason. Also listed in the report.</summary>
        public readonly List<string> SkippedNotes = new List<string>();

        public readonly List<RoomMove> RoomMoves = new List<RoomMove>();
        public readonly List<LeftOutObject> LeftOut = new List<LeftOutObject>();
        public readonly List<AddedObject> Added = new List<AddedObject>();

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
