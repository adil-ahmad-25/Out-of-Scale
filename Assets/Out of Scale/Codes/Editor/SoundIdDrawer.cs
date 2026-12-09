using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Draws a [SoundId] string as a dropdown of every sound in the AudioManager prefab's library.
    // An id that isn't in the library is kept and shown as "(missing)"; with no prefab yet it falls back to a text box.
    [CustomPropertyDrawer(typeof(SoundIdAttribute))]
    public class SoundIdDrawer : PropertyDrawer
    {
        const string None = "(none)";

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var library = property.propertyType == SerializedPropertyType.String
                ? Resources.Load<AudioManager>("AudioManager")
                : null;
            if (library == null)
            {
                EditorGUI.PropertyField(position, property, label);
                return;
            }

            List<string> ids = library.SoundIds
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();

            string current = property.stringValue;
            var options = new List<GUIContent> { new GUIContent(None) };
            options.AddRange(ids.Select(id => new GUIContent(id)));

            int index = string.IsNullOrEmpty(current)
                ? 0
                : ids.FindIndex(id => string.Equals(id, current, StringComparison.OrdinalIgnoreCase)) + 1;
            if (index == 0 && !string.IsNullOrEmpty(current))
            {
                options.Add(new GUIContent(current + " (missing)"));
                index = options.Count - 1;
            }

            EditorGUI.BeginProperty(position, label, property);
            EditorGUI.BeginChangeCheck();
            int picked = EditorGUI.Popup(position, label, index, options.ToArray());
            if (EditorGUI.EndChangeCheck())
                property.stringValue = picked == 0 ? "" : picked <= ids.Count ? ids[picked - 1] : current;
            EditorGUI.EndProperty();
        }
    }
}
