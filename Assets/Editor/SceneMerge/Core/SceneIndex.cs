using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace OutOfScale.SceneMerge
{
    public static class UnityClass
    {
        public const int GameObject = 1;
        public const int Transform = 4;
        public const int RectTransform = 224;
        public const int MonoBehaviour = 114;
        public const int MeshFilter = 33;
        public const int Mesh = 43;
        public const int Light = 108;
        public const int RenderSettings = 104;
        public const int LightmapSettings = 157;
        public const int PrefabInstance = 1001;
        public const int SceneRoots = 1660057539;

        public static bool IsTransform(int classId) { return classId == Transform || classId == RectTransform; }

        /// <summary>Scene-wide documents. These are never merged object by object.</summary>
        public static bool IsSceneSetting(int classId)
        {
            return classId == 29 || classId == RenderSettings || classId == LightmapSettings || classId == 196 || classId == SceneRoots;
        }

        /// <summary>Components that decide how an object looks.</summary>
        public static bool IsLook(int classId)
        {
            switch (classId)
            {
                case 96: // TrailRenderer
                case Light:
                case 119: // Projector
                case 120: // LineRenderer
                case 198: // ParticleSystem
                case 199: // ParticleSystemRenderer
                case 205: // LODGroup
                case 212: // SpriteRenderer
                case 215: // ReflectionProbe
                case 220: // LightProbeGroup
                    return true;
                default:
                    return false;
            }
        }

        // Meshes are left out on purpose. The base scene's mesh and its collider have to stay a matching pair.
        static readonly string[] LookPaths =
        {
            "m_Materials", "m_Color", "m_Intensity", "m_Range", "m_SpotAngle", "m_InnerSpotAngle",
            "m_Shadows", "m_Cookie", "m_BounceIntensity", "m_CastShadows", "m_ReceiveShadows",
        };

        /// <summary>The same idea as IsLook, for a prefab override path such as "m_Materials.Array.data[0]".</summary>
        public static bool IsLookPath(string propertyPath)
        {
            foreach (string p in LookPaths)
                if (propertyPath.StartsWith(p, System.StringComparison.Ordinal)) return true;
            return false;
        }
    }

    internal sealed class ModEntry
    {
        public string Text;
        public string Target;
        public string Path;
        public string Value;
        public string ObjectReference;

        public string Key { get { return Target + "|" + Path; } }
        public string Display { get { return ObjectReference != null && ObjectReference != "{fileID: 0}" ? ObjectReference : Value; } }
    }

    /// <summary>The m_Modification block of a PrefabInstance, split so overrides can be merged one at a time.</summary>
    internal sealed class PrefabBlock
    {
        sealed class Sub { public string Name; public string Text; }

        const string Field = "m_Modification";
        const string ModsName = "m_Modifications";
        static readonly Regex AddedObject = new Regex(@"addedObject: (\{fileID: -?\d+\})", RegexOptions.Compiled);

        string head;
        readonly List<Sub> subs = new List<Sub>();
        public readonly List<ModEntry> Mods = new List<ModEntry>();

        public static PrefabBlock Parse(SceneDocument doc)
        {
            DocField f = doc.Find(Field);
            if (f == null) return null;

            var block = new PrefabBlock();
            string t = f.Text;
            int pos = SceneDocument.NextLine(t, 0);
            block.head = t.Substring(0, pos);
            Sub current = null;
            ModEntry entry = null;
            var entryText = new StringBuilder();
            while (pos < t.Length)
            {
                int next = SceneDocument.NextLine(t, pos);
                string line = t.Substring(pos, next - pos);
                if (IsSubStart(line))
                {
                    block.FinishEntry(ref entry, entryText);
                    int colon = line.IndexOf(':');
                    current = new Sub { Name = line.Substring(4, colon - 4), Text = line };
                    block.subs.Add(current);
                }
                else if (current != null && current.Name == ModsName)
                {
                    if (line.StartsWith("    - target:", System.StringComparison.Ordinal))
                    {
                        block.FinishEntry(ref entry, entryText);
                        entry = new ModEntry { Target = line.Substring(line.IndexOf(':') + 1).Trim() };
                    }
                    entryText.Append(line);
                    if (entry != null)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.StartsWith("propertyPath:", System.StringComparison.Ordinal)) entry.Path = trimmed.Substring(13).Trim();
                        else if (trimmed.StartsWith("value:", System.StringComparison.Ordinal)) entry.Value = trimmed.Substring(6).Trim();
                        else if (trimmed.StartsWith("objectReference:", System.StringComparison.Ordinal)) entry.ObjectReference = trimmed.Substring(16).Trim();
                    }
                }
                else if (current != null)
                {
                    current.Text += line;
                }
                pos = next;
            }
            block.FinishEntry(ref entry, entryText);
            return block;
        }

        static bool IsSubStart(string line)
        {
            return line.Length > 4 && line.StartsWith("    ", System.StringComparison.Ordinal) && line[4] != ' ' && line[4] != '-' && line.IndexOf(':') > 0;
        }

        void FinishEntry(ref ModEntry entry, StringBuilder text)
        {
            if (entry != null)
            {
                entry.Text = text.ToString();
                Mods.Add(entry);
            }
            entry = null;
            text.Clear();
        }

        public string SubText(string name)
        {
            foreach (Sub s in subs)
                if (s.Name == name) return s.Text;
            return null;
        }

        public void SetSub(string name, string text)
        {
            foreach (Sub s in subs)
                if (s.Name == name) { s.Text = text; return; }
            subs.Add(new Sub { Name = name, Text = text });
        }

        public long TransformParent { get { return Yaml.RefOf(SubText("m_TransformParent")); } }

        /// <summary>Adds entries from the same list in another instance, such as m_AddedComponents. Already-listed objects are skipped.</summary>
        public void UnionAddedList(string name, string otherText, string newline)
        {
            if (otherText == null) return;
            string mine = SubText(name);
            int pos = SceneDocument.NextLine(otherText, 0);
            var entry = new StringBuilder();
            while (pos <= otherText.Length)
            {
                bool atEnd = pos == otherText.Length;
                bool startsEntry = !atEnd && string.CompareOrdinal(otherText, pos, "    - ", 0, 6) == 0;
                if ((atEnd || startsEntry) && entry.Length > 0)
                {
                    Match m = AddedObject.Match(entry.ToString());
                    if (m.Success && (mine == null || !mine.Contains("addedObject: " + m.Groups[1].Value)))
                    {
                        if (mine == null) mine = "    " + name + ":" + newline;
                        string trimmed = mine.TrimEnd();
                        if (trimmed.EndsWith("[]", System.StringComparison.Ordinal))
                            mine = trimmed.Substring(0, trimmed.Length - 2).TrimEnd() + newline;
                        mine += entry.ToString();
                    }
                    entry.Clear();
                }
                if (atEnd) break;
                int next = SceneDocument.NextLine(otherText, pos);
                entry.Append(otherText, pos, next - pos);
                pos = next;
            }
            if (mine != null) SetSub(name, mine);
        }

        public string Build(string newline)
        {
            var sb = new StringBuilder(head);
            foreach (Sub s in subs)
            {
                if (s.Name != ModsName) { sb.Append(s.Text); continue; }
                if (Mods.Count == 0) { sb.Append("    ").Append(ModsName).Append(": []").Append(newline); continue; }
                sb.Append("    ").Append(ModsName).Append(':').Append(newline);
                foreach (ModEntry e in Mods) sb.Append(e.Text);
            }
            return sb.ToString();
        }

        public void WriteTo(SceneDocument doc, string newline)
        {
            doc.SetField(Field, Build(newline));
        }
    }

    /// <summary>Read-only questions about how the objects in one scene relate to each other.</summary>
    internal sealed class SceneIndex
    {
        static readonly Regex ComponentRef = new Regex(@"component: \{fileID: (-?\d+)\}", RegexOptions.Compiled);

        public readonly SceneFile Scene;
        public readonly List<SceneDocument> GameObjects = new List<SceneDocument>();
        public readonly List<SceneDocument> Instances = new List<SceneDocument>();

        readonly Dictionary<long, long> transformToGo = new Dictionary<long, long>();
        readonly Dictionary<long, string> paths = new Dictionary<long, string>();
        readonly Dictionary<long, PrefabBlock> blocks = new Dictionary<long, PrefabBlock>();
        readonly Dictionary<long, List<SceneDocument>> strippedByInstance = new Dictionary<long, List<SceneDocument>>();

        public SceneIndex(SceneFile scene)
        {
            Scene = scene;
            foreach (SceneDocument d in scene.Documents)
            {
                if (d.Stripped)
                {
                    long inst = Yaml.RefOf(d, "m_PrefabInstance");
                    if (!strippedByInstance.TryGetValue(inst, out List<SceneDocument> list))
                        strippedByInstance[inst] = list = new List<SceneDocument>();
                    list.Add(d);
                }
                else if (d.ClassId == UnityClass.GameObject)
                {
                    GameObjects.Add(d);
                    foreach (long c in ComponentsOf(d))
                        if (scene.ById.TryGetValue(c, out SceneDocument comp) && UnityClass.IsTransform(comp.ClassId))
                            transformToGo[c] = d.FileId;
                }
                else if (d.ClassId == UnityClass.PrefabInstance)
                {
                    Instances.Add(d);
                }
            }
        }

        public static List<long> ComponentsOf(SceneDocument go)
        {
            var list = new List<long>();
            DocField f = go.Find("m_Component");
            if (f == null) return list;
            foreach (Match m in ComponentRef.Matches(f.Text)) list.Add(long.Parse(m.Groups[1].Value));
            return list;
        }

        public List<SceneDocument> StrippedOf(long instanceId)
        {
            return strippedByInstance.TryGetValue(instanceId, out List<SceneDocument> list) ? list : new List<SceneDocument>();
        }

        public PrefabBlock BlockOf(SceneDocument instance)
        {
            if (!blocks.TryGetValue(instance.FileId, out PrefabBlock b))
                blocks[instance.FileId] = b = PrefabBlock.Parse(instance);
            return b;
        }

        public SceneDocument TransformOf(SceneDocument go)
        {
            foreach (long c in ComponentsOf(go))
                if (Scene.ById.TryGetValue(c, out SceneDocument d) && UnityClass.IsTransform(d.ClassId)) return d;
            return null;
        }

        public string NameOf(SceneDocument go)
        {
            DocField f = go.Find("m_Name");
            return f == null ? "" : f.Value;
        }

        public string InstanceName(SceneDocument instance)
        {
            PrefabBlock b = BlockOf(instance);
            if (b != null)
                foreach (ModEntry e in b.Mods)
                    if (e.Path == "m_Name") return e.Value;
            return "(prefab " + Yaml.GuidOf(instance.Find("m_SourcePrefab")?.Text) + ")";
        }

        public double[] PositionOf(SceneDocument go)
        {
            SceneDocument t = TransformOf(go);
            return t == null ? null : Yaml.VectorOf(t.Find("m_LocalPosition")?.Text);
        }

        public double[] InstancePosition(SceneDocument instance)
        {
            PrefabBlock b = BlockOf(instance);
            if (b == null) return null;
            var byTarget = new Dictionary<string, double[]>();
            foreach (ModEntry e in b.Mods)
            {
                int axis = e.Path == "m_LocalPosition.x" ? 0 : e.Path == "m_LocalPosition.y" ? 1 : e.Path == "m_LocalPosition.z" ? 2 : -1;
                if (axis < 0) continue;
                if (!byTarget.TryGetValue(e.Target, out double[] v))
                    byTarget[e.Target] = v = new[] { double.NaN, double.NaN, double.NaN };
                double.TryParse(e.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[axis]);
            }
            foreach (double[] v in byTarget.Values)
                if (!double.IsNaN(v[0]) && !double.IsNaN(v[1]) && !double.IsNaN(v[2])) return v;
            return null;
        }

        /// <summary>The names of an object's parents, from the top of the hierarchy down, joined with "/".</summary>
        public string ParentPathOfTransform(long transformId)
        {
            if (transformId == 0) return "";
            if (paths.TryGetValue(transformId, out string cached)) return cached;
            paths[transformId] = ""; // stops a corrupt parent loop from recursing forever

            string result = "";
            if (Scene.ById.TryGetValue(transformId, out SceneDocument t))
            {
                if (t.Stripped)
                {
                    long inst = Yaml.RefOf(t, "m_PrefabInstance");
                    if (Scene.ById.TryGetValue(inst, out SceneDocument instance))
                    {
                        PrefabBlock b = BlockOf(instance);
                        string above = b == null ? "" : ParentPathOfTransform(b.TransformParent);
                        result = Join(above, InstanceName(instance));
                    }
                }
                else if (transformToGo.TryGetValue(transformId, out long go) && Scene.ById.TryGetValue(go, out SceneDocument goDoc))
                {
                    result = Join(ParentPathOfTransform(Yaml.RefOf(t, "m_Father")), NameOf(goDoc));
                }
            }
            paths[transformId] = result;
            return result;
        }

        public string ParentPathOf(SceneDocument go)
        {
            SceneDocument t = TransformOf(go);
            return t == null ? "" : ParentPathOfTransform(Yaml.RefOf(t, "m_Father"));
        }

        public string PathOfInstance(SceneDocument instance)
        {
            PrefabBlock b = BlockOf(instance);
            return b == null ? "" : ParentPathOfTransform(b.TransformParent);
        }

        public string ComponentKey(SceneDocument comp)
        {
            return comp.ClassId == UnityClass.MonoBehaviour
                ? "114:" + Yaml.GuidOf(comp.Find("m_Script")?.Text)
                : comp.ClassId.ToString();
        }

        /// <summary>A sorted description of an object's components, used to compare objects.</summary>
        public string ComponentSignature(SceneDocument go)
        {
            var keys = new List<string>();
            foreach (long c in ComponentsOf(go))
                if (Scene.ById.TryGetValue(c, out SceneDocument d)) keys.Add(ComponentKey(d));
            keys.Sort(System.StringComparer.Ordinal);
            return string.Join(",", keys);
        }

        public string ComponentNames(SceneDocument go)
        {
            var names = new List<string>();
            foreach (long c in ComponentsOf(go))
                if (Scene.ById.TryGetValue(c, out SceneDocument d)) names.Add(d.RootKey);
            return string.Join(", ", names);
        }

        /// <summary>The mesh asset an object uses, or "" when it has none or the mesh is embedded in the scene.</summary>
        public string MeshKey(SceneDocument go)
        {
            foreach (long c in ComponentsOf(go))
                if (Scene.ById.TryGetValue(c, out SceneDocument d) && d.ClassId == UnityClass.MeshFilter)
                {
                    string value = d.Find("m_Mesh")?.Value ?? "";
                    return value.Contains("guid:") ? value : "";
                }
            return "";
        }

        internal static string Join(string above, string name)
        {
            return above.Length == 0 ? name : above + "/" + name;
        }

        // ---------------------------------------------------------------- world placement

        readonly Dictionary<long, Pose> worldPoses = new Dictionary<long, Pose>();

        /// <summary>
        /// The world placement of a transform or prefab instance. A stripped transform lives inside a prefab, so the
        /// scene file doesn't say where it is. The instance's own placement is the closest thing known.
        /// </summary>
        public Pose WorldOf(long id)
        {
            if (id == 0 || !Scene.ById.TryGetValue(id, out SceneDocument d)) return Pose.Identity;
            if (worldPoses.TryGetValue(id, out Pose cached)) return cached;
            worldPoses[id] = Pose.Identity; // stops a corrupt parent loop from recursing forever

            Pose result;
            if (d.ClassId == UnityClass.PrefabInstance)
            {
                PrefabBlock b = BlockOf(d);
                result = b == null ? Pose.Identity : WorldOf(b.TransformParent).Child(InstanceLocal(d));
            }
            else if (d.Stripped)
            {
                result = WorldOf(Yaml.RefOf(d, "m_PrefabInstance"));
            }
            else
            {
                result = WorldOf(Yaml.RefOf(d, "m_Father")).Child(TransformLocal(d));
            }
            worldPoses[id] = result;
            return result;
        }

        static Pose TransformLocal(SceneDocument t)
        {
            Pose local = Pose.Identity;
            double[] p = Yaml.VectorOf(t.Find("m_LocalPosition")?.Text);
            if (p != null) local.P = V3.From(p);
            double[] s = Yaml.VectorOf(t.Find("m_LocalScale")?.Text);
            if (s != null) local.S = V3.From(s);
            double[] q = Yaml.QuaternionOf(t.Find("m_LocalRotation")?.Text);
            if (q != null)
            {
                local.Qx = q[0];
                local.Qy = q[1];
                local.Qz = q[2];
                local.Qw = q[3];
            }
            return local;
        }

        /// <summary>A prefab instance's placement relative to its parent, from the root overrides it stores.</summary>
        public Pose InstanceLocal(SceneDocument instance)
        {
            Pose local = Pose.Identity;
            PrefabBlock b = BlockOf(instance);
            string root = b == null ? null : RootTarget(b);
            if (root == null) return local;
            foreach (ModEntry e in b.Mods)
            {
                if (e.Target != root) continue;
                if (!double.TryParse(e.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) continue;
                switch (e.Path)
                {
                    case "m_LocalPosition.x": local.P.X = v; break;
                    case "m_LocalPosition.y": local.P.Y = v; break;
                    case "m_LocalPosition.z": local.P.Z = v; break;
                    case "m_LocalScale.x": local.S.X = v; break;
                    case "m_LocalScale.y": local.S.Y = v; break;
                    case "m_LocalScale.z": local.S.Z = v; break;
                    case "m_LocalRotation.x": local.Qx = v; break;
                    case "m_LocalRotation.y": local.Qy = v; break;
                    case "m_LocalRotation.z": local.Qz = v; break;
                    case "m_LocalRotation.w": local.Qw = v; break;
                }
            }
            return local;
        }

        /// <summary>
        /// The override target that is the prefab's root. Unity always stores a full placement for the root, including
        /// its rotation hint. A part inside the prefab may also override its position, but rarely all of that.
        /// </summary>
        public static string RootTarget(PrefabBlock b)
        {
            var scores = new Dictionary<string, int>();
            foreach (ModEntry e in b.Mods)
            {
                bool position = e.Path == "m_LocalPosition.x" || e.Path == "m_LocalPosition.y" || e.Path == "m_LocalPosition.z";
                bool rotation = e.Path == "m_LocalRotation.w" || e.Path == "m_LocalRotation.x" || e.Path == "m_LocalRotation.y" || e.Path == "m_LocalRotation.z";
                bool hint = e.Path.StartsWith("m_LocalEulerAnglesHint", System.StringComparison.Ordinal);
                if (!position && !rotation && !hint) continue;
                scores.TryGetValue(e.Target, out int n);
                scores[e.Target] = n + 1;
            }

            string best = null;
            int bestScore = 0;
            foreach (ModEntry e in b.Mods)
            {
                if (e.Path != "m_LocalPosition.x" || !scores.TryGetValue(e.Target, out int score) || score <= bestScore) continue;
                if (!HasFullPosition(b, e.Target)) continue;
                best = e.Target;
                bestScore = score;
            }
            return best;
        }

        static bool HasFullPosition(PrefabBlock b, string target)
        {
            int axes = 0;
            foreach (ModEntry e in b.Mods)
                if (e.Target == target && (e.Path == "m_LocalPosition.x" || e.Path == "m_LocalPosition.y" || e.Path == "m_LocalPosition.z")) axes++;
            return axes == 3;
        }

        public bool IsProtected(long transformId)
        {
            // The player, cameras and UI belong to the base scene. Adding to them would give it two guns or two HUDs.
            var seen = new HashSet<long>();
            long id = transformId;
            while (id != 0 && seen.Add(id) && Scene.ById.TryGetValue(id, out SceneDocument t))
            {
                if (t.ClassId == UnityClass.RectTransform) return true;
                if (t.Stripped)
                {
                    if (!Scene.ById.TryGetValue(Yaml.RefOf(t, "m_PrefabInstance"), out SceneDocument instance)) return false;
                    PrefabBlock b = BlockOf(instance);
                    id = b == null ? 0 : b.TransformParent;
                    continue;
                }
                if (Scene.ById.TryGetValue(Yaml.RefOf(t, "m_GameObject"), out SceneDocument go) && go.Find("m_TagString") is DocField tag && tag.Value != "Untagged")
                    return true;
                id = Yaml.RefOf(t, "m_Father");
            }
            return false;
        }

        public bool HasComponent(SceneDocument go, int classId)
        {
            foreach (long c in ComponentsOf(go))
                if (Scene.ById.TryGetValue(c, out SceneDocument d) && d.ClassId == classId) return true;
            return false;
        }

        /// <summary>What sort of thing an object is, for matching objects whose names and IDs can't be trusted.</summary>
        public string KindOf(SceneDocument d)
        {
            if (d.ClassId == UnityClass.PrefabInstance) return "prefab:" + Yaml.GuidOf(d.Find("m_SourcePrefab")?.Text);
            string mesh = MeshKey(d);
            return mesh.Length > 0 ? "mesh:" + mesh : "name:" + WithoutNumber(NameOf(d));
        }

        /// <summary>"Wall (12)" becomes "Wall". Unity adds the number when an object is duplicated.</summary>
        public static string WithoutNumber(string name)
        {
            int open = name.LastIndexOf(" (", System.StringComparison.Ordinal);
            return open > 0 && name.EndsWith(")", System.StringComparison.Ordinal) ? name.Substring(0, open) : name;
        }
    }
}
