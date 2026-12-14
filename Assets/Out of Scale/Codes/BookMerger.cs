using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // The library holds about 2,800 books of 4 pieces each: 11,000 objects Unity has to check every frame and again for
    // every lamp shadow. When a level loads, this joins each bookcase's books into one mesh per material and switches the
    // separate books off. Merged books don't cast shadows (the bookcase around them still does). The scene file is untouched.
    // Needs Read/Write on in the import settings of Randomized_Library_Shelves.fbx; without it the books stay as they are.
    public static class BookMerger
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook()
        {
            SceneManager.sceneLoaded -= OnLoaded;
            SceneManager.sceneLoaded += OnLoaded;
        }

        static void OnLoaded(Scene scene, LoadSceneMode mode)
        {
            var cases = new Dictionary<Transform, List<Transform>>();   // bookcase -> its books
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>())
                    if (IsBook(t))
                    {
                        if (!cases.TryGetValue(t.parent.parent, out var books)) cases[t.parent.parent] = books = new List<Transform>();
                        books.Add(t);
                    }
            foreach (var kv in cases) Merge(kv.Key, kv.Value);
        }

        // Bookshelf_38 > Shelf_01 > Book_4050_Book26 > Part_1..4
        static bool IsBook(Transform t) =>
            t.name.StartsWith("Book_") && t.childCount > 0 && t.parent != null && t.parent.parent != null && t.parent.name.StartsWith("Shelf");

        static void Merge(Transform bookcase, List<Transform> books)
        {
            var pieces = new Dictionary<Material, List<CombineInstance>>();
            MeshRenderer sample = null;
            var toCase = bookcase.worldToLocalMatrix;
            foreach (var book in books)
                foreach (var rend in book.GetComponentsInChildren<MeshRenderer>())
                {
                    var filter = rend.GetComponent<MeshFilter>();
                    var mesh = filter != null ? filter.sharedMesh : null;
                    if (mesh == null || !rend.enabled) continue;
                    var m = toCase * rend.localToWorldMatrix;
                    var mats = rend.sharedMaterials;
                    // anything unusual: leave this whole bookcase alone
                    if (!mesh.isReadable || rend.lightmapIndex >= 0 || m.determinant < 0f || mats.Length != mesh.subMeshCount) return;
                    if (sample == null) sample = rend;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null) continue;
                        if (!pieces.TryGetValue(mats[i], out var list)) pieces[mats[i]] = list = new List<CombineInstance>();
                        list.Add(new CombineInstance { mesh = mesh, subMeshIndex = i, transform = m });
                    }
                }
            if (sample == null) return;

            foreach (var kv in pieces)
            {
                var mesh = new Mesh { name = bookcase.name + " books", indexFormat = IndexFormat.UInt32 };
                mesh.CombineMeshes(kv.Value.ToArray(), true, true);
                mesh.UploadMeshData(true);

                var go = new GameObject("Books " + kv.Key.name) { layer = sample.gameObject.layer };
                go.transform.SetParent(bookcase, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var rend = go.AddComponent<MeshRenderer>();
                rend.sharedMaterial = kv.Key;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.lightProbeUsage = sample.lightProbeUsage;
                rend.reflectionProbeUsage = sample.reflectionProbeUsage;
                rend.renderingLayerMask = sample.renderingLayerMask;
            }
            foreach (var book in books) book.gameObject.SetActive(false);
        }
    }
}
