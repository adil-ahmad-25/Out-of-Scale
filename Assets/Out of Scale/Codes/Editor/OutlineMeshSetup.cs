using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // The Outline script edits each mesh when the game starts (it joins the parts of multi-material meshes so the
    // whole object is outlined). In a build that only works if the model has Read/Write on; the editor ignores the
    // setting, so a missing one only shows in the built game. This turns it on for every model under an Outline,
    // in the open scenes and in all prefabs. Re-run it after adding an outlined object with a new model.
    public static class OutlineMeshSetup
    {
        [MenuItem("Tools/Out of Scale/Fix Outline Meshes For Build")]
        static void Run()
        {
            var outlines = Object.FindObjectsByType<Outline>(FindObjectsInactive.Include, FindObjectsSortMode.None).ToList();
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (prefab) outlines.AddRange(prefab.GetComponentsInChildren<Outline>(true));
            }

            var models = new SortedSet<string>();
            var other = new SortedSet<string>();
            foreach (var outline in outlines)
            {
                var meshes = outline.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh)
                    .Concat(outline.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(s => s.sharedMesh));
                foreach (var mesh in meshes)
                {
                    if (!mesh || mesh.isReadable) continue;
                    string path = AssetDatabase.GetAssetPath(mesh);
                    if (AssetImporter.GetAtPath(path) is ModelImporter) models.Add(path);
                    else other.Add($"{outline.name}: {mesh.name} ({path})");
                }
            }

            foreach (string path in models)
            {
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                importer.isReadable = true;
                importer.SaveAndReimport();
            }

            string report = $"Outline meshes: Read/Write turned on for {models.Count} models\n  {string.Join("\n  ", models)}\nnot readable and not a model: {other.Count}\n  {string.Join("\n  ", other)}";
            Debug.Log(report);
            Directory.CreateDirectory("Temp/ClaudeCommands");
            File.WriteAllText("Temp/ClaudeCommands/OutlineMeshSetup.report", report);
        }
    }
}
