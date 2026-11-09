using System;

namespace OutOfScale.SceneMerge
{
    /// <summary>Tells doors from objects that merely have "door" somewhere in their name.</summary>
    public static class DoorName
    {
        /// <summary>Door, Gate or Hatch.</summary>
        public static bool IsDoor(string name)
        {
            return StartsWithWord(name, "Door") || StartsWithWord(name, "Gate") || StartsWithWord(name, "Hatch");
        }

        /// <summary>The name begins with the word, ignoring case, and no letter follows it: "Door", "Door (2)", "Door3", "Door_Left".</summary>
        public static bool StartsWithWord(string name, string word)
        {
            if (name == null || !name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return false;
            return name.Length == word.Length || !char.IsLetter(name[word.Length]);
        }
    }
}
