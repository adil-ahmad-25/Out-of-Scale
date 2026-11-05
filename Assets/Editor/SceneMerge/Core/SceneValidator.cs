using System.Collections.Generic;

namespace OutOfScale.SceneMerge
{
    /// <summary>
    /// Lists structural problems in a scene. Real scenes can already contain some, such as a stale reference,
    /// so the merger only rejects problems that neither input scene had.
    /// </summary>
    internal static class SceneValidator
    {
        public static HashSet<string> Check(SceneFile scene)
        {
            var issues = new HashSet<string>();
            var index = new SceneIndex(scene);

            foreach (SceneDocument d in scene.Documents)
                foreach (long id in Yaml.RefsOf(d.Text))
                    if (id != 0 && !scene.ById.ContainsKey(id))
                        issues.Add("Object " + d.FileId + " references missing object " + id);

            foreach (SceneDocument go in index.GameObjects)
                foreach (long c in SceneIndex.ComponentsOf(go))
                    if (scene.ById.TryGetValue(c, out SceneDocument comp) && Yaml.RefOf(comp, "m_GameObject") != go.FileId)
                        issues.Add("GameObject " + go.FileId + " lists component " + c + " owned by another object");

            var roots = new HashSet<long>();
            foreach (SceneDocument d in scene.Documents)
                if (d.ClassId == UnityClass.SceneRoots)
                    foreach (long id in Yaml.RefsOf(d.Find("m_Roots")?.Text)) roots.Add(id);

            foreach (SceneDocument t in scene.Documents)
            {
                if (t.Stripped || !UnityClass.IsTransform(t.ClassId)) continue;

                foreach (long child in Yaml.RefsOf(t.Find("m_Children")?.Text))
                    if (scene.ById.ContainsKey(child) && FatherOf(scene, child) != t.FileId)
                        issues.Add("Transform " + t.FileId + " lists child " + child + " whose parent differs");

                long father = Yaml.RefOf(t, "m_Father");
                if (father == 0)
                {
                    if (!roots.Contains(t.FileId))
                        issues.Add("Root transform " + t.FileId + " is missing from the scene root list");
                }
                else if (scene.ById.TryGetValue(father, out SceneDocument parent) && !parent.Stripped
                    && !Yaml.RefsOf(parent.Find("m_Children")?.Text).Contains(t.FileId))
                {
                    issues.Add("Transform " + t.FileId + " is missing from the child list of " + father);
                }
            }

            foreach (SceneDocument inst in index.Instances)
            {
                PrefabBlock block = index.BlockOf(inst);
                if (block != null && block.TransformParent == 0 && !roots.Contains(inst.FileId))
                    issues.Add("Root prefab instance " + inst.FileId + " is missing from the scene root list");
            }

            return issues;
        }

        /// <summary>The parent of a transform. A stripped transform's parent is stored on its prefab instance.</summary>
        public static long FatherOf(SceneFile scene, long transformId)
        {
            if (!scene.ById.TryGetValue(transformId, out SceneDocument d)) return 0;
            if (!d.Stripped) return Yaml.RefOf(d, "m_Father");
            if (!scene.ById.TryGetValue(Yaml.RefOf(d, "m_PrefabInstance"), out SceneDocument instance)) return 0;
            PrefabBlock block = PrefabBlock.Parse(instance);
            return block == null ? 0 : block.TransformParent;
        }
    }
}
