using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Draws a [SoundId] string as a dropdown of every sound in the library of the AudioManager in the open scene.
    // An id that isn't in the library is kept and shown as "(missing)".
    // With no AudioManager in the scene it logs a warning to the console and falls back to a text box.
    [CustomPropertyDrawer(typeof(SoundIdAttribute))]
    public class SoundIdDrawer : PropertyDrawer
    {
        const string None = "(none)";
        const double RefreshSeconds = 1.0;

        static AudioManager cached;
        static double nextSearch;
        static bool warned;

        // The AudioManager in any open scene. Searched at most once a second since this runs on every repaint.
        static AudioManager FindSceneManager()
        {
            if (cached != null || EditorApplication.timeSinceStartup < nextSearch) return cached;
            nextSearch = EditorApplication.timeSinceStartup + RefreshSeconds;

            cached = null;
            for (int i = 0; i < SceneManager.sceneCount && cached == null; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    cached = root.GetComponentInChildren<AudioManager>(true);
                    if (cached != null) break;
                }
            }
            return cached;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var library = property.propertyType == SerializedPropertyType.String ? FindSceneManager() : null;
            if (library == null)
            {
                if (property.propertyType == SerializedPropertyType.String && !warned)
                {
                    warned = true;
                    Debug.LogWarning("[SoundId] No AudioManager in the open scene, so the sound list can't be shown. " +
                        "Add an AudioManager object to the scene (Tools/Out of Scale/Audio/Create Or Update Audio Manager).",
                        property.serializedObject.targetObject);
                }
                EditorGUI.PropertyField(position, property, label);
                return;
            }
            warned = false;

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
