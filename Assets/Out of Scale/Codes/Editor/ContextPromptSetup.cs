using System.IO;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Tools > Out of Scale > Add Context Prompt To GameUI
    // Puts a "Context Prompt" child (ContextPrompt builds its own label) under the GameUI prefab root. Safe to re-run.
    public static class ContextPromptSetup
    {
        const string PrefabPath = "Assets/Out of Scale/UI/GameUI.prefab";
        const string ReportPath = "Temp/ClaudeCommands/ContextPrompt.report";

        [MenuItem("Tools/Out of Scale/Add Context Prompt To GameUI")]
        static void Add()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            string result;
            try
            {
                if (root.GetComponentInChildren<ContextPrompt>(true) != null)
                    result = "GameUI already has a ContextPrompt";
                else
                {
                    var go = new GameObject("Context Prompt", typeof(RectTransform));
                    go.layer = root.layer;
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<ContextPrompt>();
                    PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                    result = "Added Context Prompt to GameUI";
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, result);
            Debug.Log("[ContextPromptSetup] " + result);
        }
    }
}
