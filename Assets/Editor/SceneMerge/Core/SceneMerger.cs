using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace OutOfScale.SceneMerge
{
    /// <summary>
    /// Combines two scenes. The base scene is kept whole and the other scene's work is added on top.
    /// Use: Analyze, set an Action on each Unsure item, ComputeDifferences, adjust any Choice, Merge.
    /// </summary>
    public sealed class SceneMerger
    {
        const double PositionTolerance = 0.01;
        const string PrefabDefault = "(prefab default)";

        static readonly HashSet<string> StructuralFields = new HashSet<string>
        {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset",
            "m_GameObject", "m_Component", "m_Children", "serializedVersion", "m_Modification",
        };

        // Where a light sits and points is part of how a scene looks, so these follow the look rule on a light's
        // Transform. The parent goes with them because a local position only means something relative to it.
        static readonly HashSet<string> LightPlacementFields = new HashSet<string>
        {
            "m_LocalPosition", "m_LocalRotation", "m_LocalEulerAnglesHint", "m_Father",
        };

        public readonly SceneFile Base;
        public readonly SceneFile Other;
        public readonly MergeOptions Options;

        public readonly List<MatchInfo> Matches = new List<MatchInfo>();
        public readonly List<UnsureItem> Unsure = new List<UnsureItem>();
        public readonly List<ObjectInfo> OnlyInOther = new List<ObjectInfo>();
        public List<DifferenceItem> Differences { get; private set; } = new List<DifferenceItem>();

        readonly SceneIndex baseIndex;
        readonly SceneIndex otherIndex;

        // Other-scene ID to base-scene ID, for documents that are the same object in both scenes.
        Dictionary<long, long> pairs;
        // Other-scene IDs whose new ID differs from their old one. Dropped objects map to 0.
        Dictionary<long, long> map;
        HashSet<long> pairedBase;
        HashSet<long> keepBaseIds;
        HashSet<long> dropped;
        bool prepared;

        SceneMerger(SceneFile baseScene, SceneFile otherScene, MergeOptions options)
        {
            Base = baseScene;
            Other = otherScene.WithNewline(baseScene.Newline);
            Options = options ?? new MergeOptions();
            baseIndex = new SceneIndex(Base);
            otherIndex = new SceneIndex(Other);
        }

        // ---------------------------------------------------------------- matching

        public static SceneMerger Analyze(SceneFile baseScene, SceneFile otherScene, MergeOptions options = null)
        {
            var merger = new SceneMerger(baseScene, otherScene, options);
            merger.MatchObjects();
            return merger;
        }

        void MatchObjects()
        {
            var freeBase = new HashSet<long>();
            var freeOtherGos = new List<SceneDocument>();
            var freeOtherInstances = new List<SceneDocument>();

            foreach (SceneDocument b in baseIndex.GameObjects) if (!IsExact(Other, b)) freeBase.Add(b.FileId);
            foreach (SceneDocument b in baseIndex.Instances) if (!IsExact(Other, b)) freeBase.Add(b.FileId);

            foreach (SceneDocument o in otherIndex.GameObjects)
            {
                if (IsExact(Base, o)) Matches.Add(new MatchInfo { Kind = MatchKind.Exact, Base = Describe(baseIndex, Base.ById[o.FileId]), Other = Describe(otherIndex, o) });
                else freeOtherGos.Add(o);
            }
            foreach (SceneDocument o in otherIndex.Instances)
            {
                if (IsExact(Base, o)) Matches.Add(new MatchInfo { Kind = MatchKind.Exact, Base = Describe(baseIndex, Base.ById[o.FileId]), Other = Describe(otherIndex, o) });
                else freeOtherInstances.Add(o);
            }

            var strong = new Dictionary<long, List<long>>();
            var weak = new Dictionary<long, List<long>>();
            var strongCount = new Dictionary<long, int>();
            CollectGameObjectCandidates(freeOtherGos, freeBase, strong, weak, strongCount);
            CollectInstanceCandidates(freeOtherInstances, freeBase, strong, weak, strongCount);

            var strongMatched = new HashSet<long>();
            foreach (SceneDocument o in freeOtherGos.Concat(freeOtherInstances))
            {
                strong.TryGetValue(o.FileId, out List<long> s);
                if (s != null && s.Count == 1 && strongCount[s[0]] == 1)
                {
                    freeBase.Remove(s[0]);
                    strongMatched.Add(o.FileId);
                    Matches.Add(new MatchInfo { Kind = MatchKind.Strong, Base = Describe(baseIndex, Base.ById[s[0]]), Other = Describe(otherIndex, o) });
                }
            }

            foreach (SceneDocument o in freeOtherGos.Concat(freeOtherInstances))
            {
                if (strongMatched.Contains(o.FileId)) continue;

                strong.TryGetValue(o.FileId, out List<long> s);
                weak.TryGetValue(o.FileId, out List<long> w);
                var candidates = new List<long>();
                if (s != null) candidates.AddRange(s.Where(freeBase.Contains));
                if (w != null) candidates.AddRange(w.Where(id => freeBase.Contains(id) && !candidates.Contains(id)));
                if (candidates.Count == 0) continue;

                var item = new UnsureItem
                {
                    Other = Describe(otherIndex, o),
                    Reason = candidates.Count > 1 ? "Several objects in the base scene look like this one" : "Looks similar but has a different ID",
                };
                foreach (long id in candidates) item.Candidates.Add(Describe(baseIndex, Base.ById[id]));
                Unsure.Add(item);
            }
        }

        static bool IsExact(SceneFile scene, SceneDocument d)
        {
            return scene.ById.TryGetValue(d.FileId, out SceneDocument x) && x.ClassId == d.ClassId && x.Stripped == d.Stripped;
        }

        void CollectGameObjectCandidates(List<SceneDocument> others, HashSet<long> freeBase,
            Dictionary<long, List<long>> strong, Dictionary<long, List<long>> weak, Dictionary<long, int> strongCount)
        {
            var byName = new Dictionary<string, List<SceneDocument>>();
            var byMesh = new Dictionary<string, List<SceneDocument>>();
            foreach (SceneDocument b in baseIndex.GameObjects)
            {
                if (!freeBase.Contains(b.FileId)) continue;
                AddTo(byName, baseIndex.NameOf(b), b);
                string mesh = baseIndex.MeshKey(b);
                if (mesh.Length > 0) AddTo(byMesh, mesh, b);
            }

            foreach (SceneDocument o in others)
            {
                string name = otherIndex.NameOf(o);
                string path = otherIndex.ParentPathOf(o);
                double[] pos = otherIndex.PositionOf(o);
                string signature = otherIndex.ComponentSignature(o);

                if (byName.TryGetValue(name, out List<SceneDocument> sameName))
                    foreach (SceneDocument b in sameName)
                    {
                        if (baseIndex.ParentPathOf(b) != path) continue;
                        if (baseIndex.ComponentSignature(b) == signature && Near(baseIndex.PositionOf(b), pos))
                            AddCandidate(strong, o.FileId, b.FileId, strongCount);
                        else
                            AddCandidate(weak, o.FileId, b.FileId, null);
                    }

                string otherMesh = otherIndex.MeshKey(o);
                if (otherMesh.Length > 0 && byMesh.TryGetValue(otherMesh, out List<SceneDocument> sameMesh))
                    foreach (SceneDocument b in sameMesh)
                        if (Near(baseIndex.PositionOf(b), pos))
                            AddCandidate(weak, o.FileId, b.FileId, null);
            }
        }

        void CollectInstanceCandidates(List<SceneDocument> others, HashSet<long> freeBase,
            Dictionary<long, List<long>> strong, Dictionary<long, List<long>> weak, Dictionary<long, int> strongCount)
        {
            var byGuid = new Dictionary<string, List<SceneDocument>>();
            foreach (SceneDocument b in baseIndex.Instances)
                if (freeBase.Contains(b.FileId)) AddTo(byGuid, Yaml.GuidOf(b.Find("m_SourcePrefab")?.Text), b);

            foreach (SceneDocument o in others)
            {
                string guid = Yaml.GuidOf(o.Find("m_SourcePrefab")?.Text);
                if (!byGuid.TryGetValue(guid, out List<SceneDocument> same)) continue;
                double[] pos = otherIndex.InstancePosition(o);
                string name = otherIndex.InstanceName(o);
                foreach (SceneDocument b in same)
                {
                    if (Near(baseIndex.InstancePosition(b), pos)) AddCandidate(strong, o.FileId, b.FileId, strongCount);
                    else if (baseIndex.InstanceName(b) == name) AddCandidate(weak, o.FileId, b.FileId, null);
                }
            }
        }

        static void AddTo(Dictionary<string, List<SceneDocument>> groups, string key, SceneDocument d)
        {
            if (!groups.TryGetValue(key, out List<SceneDocument> list)) groups[key] = list = new List<SceneDocument>();
            list.Add(d);
        }

        static void AddCandidate(Dictionary<long, List<long>> table, long other, long baseId, Dictionary<long, int> counts)
        {
            if (!table.TryGetValue(other, out List<long> list)) table[other] = list = new List<long>();
            if (list.Contains(baseId)) return;
            list.Add(baseId);
            if (counts != null)
            {
                counts.TryGetValue(baseId, out int n);
                counts[baseId] = n + 1;
            }
        }

        static bool Near(double[] a, double[] b)
        {
            if (a == null || b == null) return false;
            for (int i = 0; i < 3; i++)
                if (Math.Abs(a[i] - b[i]) > PositionTolerance) return false;
            return true;
        }

        static ObjectInfo Describe(SceneIndex index, SceneDocument d)
        {
            if (d.ClassId == UnityClass.PrefabInstance)
                return new ObjectInfo
                {
                    Id = d.FileId,
                    IsPrefab = true,
                    Name = index.InstanceName(d),
                    ParentPath = index.PathOfInstance(d),
                    Position = index.InstancePosition(d),
                    Components = "Prefab instance",
                };
            return new ObjectInfo
            {
                Id = d.FileId,
                Name = index.NameOf(d),
                ParentPath = index.ParentPathOf(d),
                Position = index.PositionOf(d),
                Components = index.ComponentNames(d),
            };
        }

        // ---------------------------------------------------------------- decisions

        /// <summary>Applies one action to every unsure item that does not have one yet.</summary>
        public void SetRemainingUnsure(UnsureAction action)
        {
            foreach (UnsureItem item in Unsure)
                if (item.Action == UnsureAction.Undecided) item.Action = action;
        }

        /// <summary>Problems that stop the merge from going ahead, in plain words. Empty means it can proceed.</summary>
        public List<string> DecisionProblems()
        {
            var problems = new List<string>();
            int undecided = Unsure.Count(u => u.Action == UnsureAction.Undecided);
            if (undecided > 0) problems.Add(undecided + " unsure object(s) still need a choice.");

            var seen = new Dictionary<long, UnsureItem>();
            foreach (UnsureItem item in Unsure)
            {
                if (item.Action != UnsureAction.SameObjectKeepBase && item.Action != UnsureAction.SameObjectMerge) continue;
                if (seen.TryGetValue(item.Candidate.Id, out UnsureItem first))
                    problems.Add("'" + first.Other.FullPath + "' and '" + item.Other.FullPath + "' are both set as the same base object '" + item.Candidate.FullPath + "'.");
                else
                    seen[item.Candidate.Id] = item;
            }
            return problems;
        }

        /// <summary>Works out what differs on shared objects. Call after every unsure item has an action.</summary>
        public void ComputeDifferences()
        {
            List<string> problems = DecisionProblems();
            if (problems.Count > 0) throw new InvalidOperationException(problems[0]);

            BuildPairs();
            BuildMap();
            CollectOnlyInOther();
            Differences = CollectDifferences();
            prepared = true;
        }

        void BuildPairs()
        {
            pairs = new Dictionary<long, long>();
            pairedBase = new HashSet<long>();
            keepBaseIds = new HashSet<long>();
            dropped = new HashSet<long>();

            foreach (SceneDocument o in Other.Documents)
                if (IsExact(Base, o)) Pair(o.FileId, o.FileId);

            foreach (MatchInfo m in Matches) PairObject(m.Other.Id, m.Base.Id, false);

            foreach (UnsureItem u in Unsure)
            {
                if (u.Action == UnsureAction.SameObjectMerge) PairObject(u.Other.Id, u.Candidate.Id, false);
                else if (u.Action == UnsureAction.SameObjectKeepBase) PairObject(u.Other.Id, u.Candidate.Id, true);
            }
        }

        void Pair(long otherId, long baseId)
        {
            pairs[otherId] = baseId;
            pairedBase.Add(baseId);
        }

        void PairObject(long otherId, long baseId, bool keepBase)
        {
            Pair(otherId, baseId);
            if (keepBase) keepBaseIds.Add(otherId);

            SceneDocument o = Other.ById[otherId];
            SceneDocument b = Base.ById[baseId];
            if (o.ClassId == UnityClass.GameObject) PairComponents(o, b, keepBase);
            else if (o.ClassId == UnityClass.PrefabInstance) PairStripped(o, b, keepBase);
        }

        void PairComponents(SceneDocument otherGo, SceneDocument baseGo, bool keepBase)
        {
            var free = SceneIndex.ComponentsOf(baseGo).Where(c => !pairedBase.Contains(c) && Base.ById.ContainsKey(c)).ToList();
            foreach (long oc in SceneIndex.ComponentsOf(otherGo))
            {
                if (!Other.ById.TryGetValue(oc, out SceneDocument comp)) continue;
                if (pairs.ContainsKey(oc))
                {
                    if (keepBase) keepBaseIds.Add(oc);
                    continue;
                }
                string key = otherIndex.ComponentKey(comp);
                int at = free.FindIndex(c => baseIndex.ComponentKey(Base.ById[c]) == key);
                if (at >= 0)
                {
                    Pair(oc, free[at]);
                    free.RemoveAt(at);
                    if (keepBase) keepBaseIds.Add(oc);
                }
                else if (keepBase)
                {
                    dropped.Add(oc);
                }
            }
        }

        void PairStripped(SceneDocument otherInstance, SceneDocument baseInstance, bool keepBase)
        {
            var free = baseIndex.StrippedOf(baseInstance.FileId).Where(d => !pairedBase.Contains(d.FileId)).ToList();
            foreach (SceneDocument s in otherIndex.StrippedOf(otherInstance.FileId))
            {
                if (pairs.ContainsKey(s.FileId)) continue;
                string source = s.Find("m_CorrespondingSourceObject")?.Value;
                int at = free.FindIndex(d => d.ClassId == s.ClassId && d.Find("m_CorrespondingSourceObject")?.Value == source);
                if (at >= 0)
                {
                    Pair(s.FileId, free[at].FileId);
                    free.RemoveAt(at);
                }
                else if (keepBase)
                {
                    dropped.Add(s.FileId);
                }
            }
        }

        void BuildMap()
        {
            map = new Dictionary<long, long>();
            var random = new Random(20261105);
            var used = new HashSet<long>(Base.ById.Keys);
            used.UnionWith(Other.ById.Keys);

            foreach (SceneDocument o in Other.Documents)
            {
                if (dropped.Contains(o.FileId))
                {
                    map[o.FileId] = 0;
                }
                else if (pairs.TryGetValue(o.FileId, out long b))
                {
                    if (b != o.FileId) map[o.FileId] = b;
                }
                else if (Base.ById.ContainsKey(o.FileId))
                {
                    long fresh;
                    do fresh = random.Next(1, int.MaxValue);
                    while (!used.Add(fresh));
                    map[o.FileId] = fresh;
                }
            }
        }

        bool StartsAdded(SceneDocument o)
        {
            if (pairs.ContainsKey(o.FileId) || dropped.Contains(o.FileId) || UnityClass.IsSceneSetting(o.ClassId)) return false;
            if (o.ClassId == UnityClass.GameObject || o.ClassId == UnityClass.PrefabInstance || o.Stripped) return true;
            return o.Text.Contains("\n  m_GameObject: {fileID:") && Yaml.RefOf(o, "m_GameObject") != 0;
        }

        void CollectOnlyInOther()
        {
            OnlyInOther.Clear();
            foreach (SceneDocument o in otherIndex.GameObjects.Concat(otherIndex.Instances))
                if (StartsAdded(o)) OnlyInOther.Add(Describe(otherIndex, o));
        }

        // ---------------------------------------------------------------- differences

        List<DifferenceItem> CollectDifferences()
        {
            var items = new List<DifferenceItem>();
            foreach (SceneDocument o in Other.Documents)
            {
                if (!pairs.TryGetValue(o.FileId, out long baseId) || keepBaseIds.Contains(o.FileId) || o.Stripped) continue;
                if (UnityClass.IsSceneSetting(o.ClassId)) continue;

                SceneDocument b = Base.ById[baseId];
                if (baseId == o.FileId && b.Text == o.Text) continue;

                if (o.ClassId == UnityClass.PrefabInstance) CollectPrefabDifferences(o, b, items);
                else if (o.ClassId != UnityClass.GameObject && Yaml.RefOf(o, "m_GameObject") == 0) CollectWholeDifference(o, b, items);
                else CollectFieldDifferences(o, b, items);
            }
            return items;
        }

        DifferenceChoice DefaultFor(bool isLook)
        {
            switch (Options.DifferenceDefault)
            {
                case DifferenceDefault.KeepBase: return DifferenceChoice.KeepBase;
                case DifferenceDefault.UseOther: return DifferenceChoice.UseOther;
                default: return isLook ? DifferenceChoice.UseOther : DifferenceChoice.KeepBase;
            }
        }

        string ObjectPathOf(SceneDocument baseDoc)
        {
            long owner = baseDoc.ClassId == UnityClass.GameObject ? baseDoc.FileId : Yaml.RefOf(baseDoc, "m_GameObject");
            if (owner != 0 && Base.ById.TryGetValue(owner, out SceneDocument go))
            {
                if (go.Stripped) return "(inside prefab)";
                return SceneIndex.Join(baseIndex.ParentPathOf(go), baseIndex.NameOf(go));
            }
            if (baseDoc.ClassId == UnityClass.PrefabInstance)
                return SceneIndex.Join(baseIndex.PathOfInstance(baseDoc), baseIndex.InstanceName(baseDoc));
            DocField name = baseDoc.Find("m_Name");
            return name != null && name.Value.Length > 0 ? name.Value : "(object " + baseDoc.FileId + ")";
        }

        void CollectWholeDifference(SceneDocument o, SceneDocument b, List<DifferenceItem> items)
        {
            string remapped = Yaml.Remap(BodyOf(o.Text), map);
            if (remapped == BodyOf(b.Text)) return;
            items.Add(new DifferenceItem
            {
                Kind = DifferenceKind.WholeObject,
                ObjectPath = ObjectPathOf(b),
                Component = b.RootKey,
                Setting = "(whole object)",
                BaseValue = "(base version)",
                OtherValue = "(other version)",
                Choice = DefaultFor(UnityClass.IsLook(o.ClassId)),
                BaseId = b.FileId,
                OtherId = o.FileId,
                OtherText = remapped,
                OtherRawText = o.Text,
            });
        }

        static string BodyOf(string docText)
        {
            return docText.Substring(SceneDocument.NextLine(docText, 0));
        }

        void CollectFieldDifferences(SceneDocument o, SceneDocument b, List<DifferenceItem> items)
        {
            string path = null;
            foreach (DocField f in o.Fields)
            {
                if (StructuralFields.Contains(f.Name)) continue;
                string remapped = Yaml.Remap(f.Text, map);
                DocField mine = b.Find(f.Name);
                if (mine != null && mine.Text == remapped) continue;

                if (path == null) path = ObjectPathOf(b);
                items.Add(new DifferenceItem
                {
                    Kind = DifferenceKind.Field,
                    ObjectPath = path,
                    Component = b.RootKey,
                    Setting = f.Name,
                    BaseValue = mine == null ? "(not set)" : mine.Value,
                    OtherValue = Yaml.Remap(f.Value, map),
                    Choice = DefaultFor(UnityClass.IsLook(o.ClassId) || IsLightPlacement(o, b, f.Name)),
                    BaseId = b.FileId,
                    OtherId = o.FileId,
                    OtherText = remapped,
                    OtherRawText = f.Text,
                });
            }
        }

        bool IsLightPlacement(SceneDocument other, SceneDocument baseDoc, string field)
        {
            return UnityClass.IsTransform(other.ClassId) && LightPlacementFields.Contains(field)
                && (OwnerHasLight(Other, other) || OwnerHasLight(Base, baseDoc));
        }

        static bool OwnerHasLight(SceneFile scene, SceneDocument transform)
        {
            if (!scene.ById.TryGetValue(Yaml.RefOf(transform, "m_GameObject"), out SceneDocument go)) return false;
            foreach (long c in SceneIndex.ComponentsOf(go))
                if (scene.ById.TryGetValue(c, out SceneDocument comp) && comp.ClassId == UnityClass.Light) return true;
            return false;
        }

        void CollectPrefabDifferences(SceneDocument o, SceneDocument b, List<DifferenceItem> items)
        {
            string path = ObjectPathOf(b);
            foreach (DocField f in o.Fields)
            {
                if (StructuralFields.Contains(f.Name)) continue;
                string remapped = Yaml.Remap(f.Text, map);
                DocField mine = b.Find(f.Name);
                if (mine != null && mine.Text == remapped) continue;
                items.Add(new DifferenceItem
                {
                    Kind = DifferenceKind.Field,
                    ObjectPath = path,
                    Component = "PrefabInstance",
                    Setting = f.Name,
                    BaseValue = mine == null ? "(not set)" : mine.Value,
                    OtherValue = Yaml.Remap(f.Value, map),
                    Choice = DifferenceChoice.KeepBase,
                    BaseId = b.FileId,
                    OtherId = o.FileId,
                    OtherText = remapped,
                    OtherRawText = f.Text,
                });
            }

            PrefabBlock baseBlock = baseIndex.BlockOf(b);
            PrefabBlock otherBlock = PrefabBlock.Parse(o.WithText(Yaml.Remap(o.Text, map)));
            PrefabBlock otherRaw = otherIndex.BlockOf(o);
            if (baseBlock == null || otherBlock == null) return;

            if (baseBlock.TransformParent != otherBlock.TransformParent)
                items.Add(new DifferenceItem
                {
                    Kind = DifferenceKind.PrefabParent,
                    ObjectPath = path,
                    Component = "PrefabInstance",
                    Setting = "m_TransformParent",
                    BaseValue = baseBlock.SubText("m_TransformParent").Trim(),
                    OtherValue = otherBlock.SubText("m_TransformParent").Trim(),
                    Choice = DefaultFor(false),
                    BaseId = b.FileId,
                    OtherId = o.FileId,
                    OtherText = otherBlock.SubText("m_TransformParent"),
                    OtherRawText = otherRaw.SubText("m_TransformParent"),
                });

            var baseMods = new Dictionary<string, ModEntry>();
            foreach (ModEntry e in baseBlock.Mods) baseMods[e.Key] = e;
            var otherKeys = new HashSet<string>();
            for (int i = 0; i < otherBlock.Mods.Count; i++)
            {
                ModEntry e = otherBlock.Mods[i];
                otherKeys.Add(e.Key);
                baseMods.TryGetValue(e.Key, out ModEntry mine);
                if (mine != null && mine.Text == e.Text) continue;
                items.Add(new DifferenceItem
                {
                    Kind = DifferenceKind.PrefabOverride,
                    ObjectPath = path,
                    Component = "PrefabInstance",
                    Setting = e.Path,
                    BaseValue = mine == null ? PrefabDefault : mine.Display,
                    OtherValue = e.Display,
                    Choice = DefaultFor(UnityClass.IsLookPath(e.Path ?? "")),
                    BaseId = b.FileId,
                    OtherId = o.FileId,
                    OtherText = e.Text,
                    OtherRawText = otherRaw.Mods[i].Text,
                    OverrideKey = e.Key,
                });
            }

            // An override only the base scene has stays unless the user asks to remove it.
            foreach (ModEntry e in baseBlock.Mods)
            {
                if (otherKeys.Contains(e.Key)) continue;
                items.Add(new DifferenceItem
                {
                    Kind = DifferenceKind.PrefabOverride,
                    ObjectPath = path,
                    Component = "PrefabInstance",
                    Setting = e.Path,
                    BaseValue = e.Display,
                    OtherValue = PrefabDefault,
                    Choice = DifferenceChoice.KeepBase,
                    BaseId = b.FileId,
                    OtherId = o.FileId,
                    OverrideKey = e.Key,
                });
            }
        }

        // ---------------------------------------------------------------- merge

        public MergeResult Merge()
        {
            if (!prepared) ComputeDifferences();

            var result = new List<SceneDocument>();
            var byId = new Dictionary<long, SceneDocument>();
            foreach (SceneDocument d in Base.Documents)
            {
                SceneDocument copy = d.WithText(d.Text);
                result.Add(copy);
                byId[copy.FileId] = copy;
            }

            string nl = Base.Newline;
            List<DifferenceItem> taken = Differences.Where(d => d.Choice == DifferenceChoice.UseOther).ToList();
            List<SceneDocument> lighting = Options.UseOtherLighting
                ? Other.Documents.Where(d => d.ClassId == UnityClass.RenderSettings || d.ClassId == UnityClass.LightmapSettings).ToList()
                : new List<SceneDocument>();

            List<SceneDocument> addedSource = CollectAdded(taken, lighting);
            var added = new List<SceneDocument>();
            foreach (SceneDocument o in addedSource)
            {
                long id = map.TryGetValue(o.FileId, out long to) ? to : o.FileId;
                SceneDocument remapped = o.WithText(Yaml.Remap(o.Text, map));
                SceneDocument placed = id == o.FileId ? remapped : remapped.WithId(id);
                added.Add(placed);
                byId[placed.FileId] = placed;
            }

            int rootsAt = result.FindIndex(d => d.ClassId == UnityClass.SceneRoots);
            result.InsertRange(rootsAt < 0 ? result.Count : rootsAt, added);

            ApplyLighting(lighting, result, byId);

            // Record parents before the choices change them, so the child lists can follow.
            var moves = new List<ParentMove>();
            foreach (DifferenceItem d in taken)
            {
                if (d.Kind == DifferenceKind.Field && d.Setting == "m_Father")
                    moves.Add(new ParentMove { Child = d.BaseId, IsInstance = false, From = Yaml.RefOf(byId[d.BaseId], "m_Father"), To = Yaml.RefOf(d.OtherText) });
                else if (d.Kind == DifferenceKind.PrefabParent)
                    moves.Add(new ParentMove { Child = d.BaseId, IsInstance = true, From = PrefabBlock.Parse(byId[d.BaseId]).TransformParent, To = Yaml.RefOf(d.OtherText) });
            }

            ApplyDifferences(taken, byId, nl);
            int componentsAdded = AddComponentsToSharedObjects(byId, nl);
            UnionPrefabAdditions(byId, nl);

            var rebuilt = new HierarchyFix(this, result, byId, nl);
            rebuilt.Apply(added, addedSource, moves);

            string text = Base.Preamble + string.Concat(result.Select(d => d.Text));
            SceneFile reparsed = SceneFile.Parse(text, "merged scene");

            int existing = Validate(reparsed);

            int objectsAdded = addedSource.Count(d => !d.Stripped && (d.ClassId == UnityClass.GameObject || d.ClassId == UnityClass.PrefabInstance));
            var mergeResult = new MergeResult
            {
                Text = text,
                ObjectsAdded = objectsAdded,
                ComponentsAdded = componentsAdded,
                SettingsFromOther = taken.Count,
                SettingsKeptFromBase = Differences.Count - taken.Count,
                ExistingProblems = existing,
            };
            mergeResult.Report = BuildReport(mergeResult);
            return mergeResult;
        }

        /// <summary>Everything to copy from the other scene, including what those objects depend on, such as embedded meshes.</summary>
        List<SceneDocument> CollectAdded(List<DifferenceItem> taken, List<SceneDocument> lighting)
        {
            var included = new HashSet<long>();
            var pending = new Queue<string>();
            foreach (SceneDocument o in Other.Documents)
                if (StartsAdded(o))
                {
                    included.Add(o.FileId);
                    pending.Enqueue(o.Text);
                }
            foreach (DifferenceItem d in taken)
                if (d.OtherRawText != null) pending.Enqueue(d.OtherRawText);
            foreach (SceneDocument d in lighting) pending.Enqueue(d.Text);

            while (pending.Count > 0)
                foreach (long id in Yaml.RefsOf(pending.Dequeue()))
                {
                    if (id == 0 || pairs.ContainsKey(id) || dropped.Contains(id)) continue;
                    if (!Other.ById.TryGetValue(id, out SceneDocument dep) || UnityClass.IsSceneSetting(dep.ClassId)) continue;
                    if (included.Add(id)) pending.Enqueue(dep.Text);
                }

            return Other.Documents.Where(d => included.Contains(d.FileId)).ToList();
        }

        void ApplyLighting(List<SceneDocument> lighting, List<SceneDocument> result, Dictionary<long, SceneDocument> byId)
        {
            foreach (SceneDocument o in lighting)
            {
                int at = result.FindIndex(d => d.ClassId == o.ClassId);
                if (at < 0) continue;
                SceneDocument existing = result[at];
                string body = Yaml.Remap(BodyOf(o.Text), map);
                string header = existing.Text.Substring(0, SceneDocument.NextLine(existing.Text, 0));
                SceneDocument replaced = existing.WithText(header + body);
                result[at] = replaced;
                byId[replaced.FileId] = replaced;
            }
        }

        void ApplyDifferences(List<DifferenceItem> taken, Dictionary<long, SceneDocument> byId, string nl)
        {
            var blocks = new Dictionary<long, PrefabBlock>();
            PrefabBlock BlockFor(long id)
            {
                if (!blocks.TryGetValue(id, out PrefabBlock b)) blocks[id] = b = PrefabBlock.Parse(byId[id]);
                return b;
            }

            foreach (DifferenceItem d in taken)
            {
                switch (d.Kind)
                {
                    case DifferenceKind.Field:
                        byId[d.BaseId].SetField(d.Setting, d.OtherText);
                        break;
                    case DifferenceKind.WholeObject:
                        SceneDocument doc = byId[d.BaseId];
                        string header = doc.Text.Substring(0, SceneDocument.NextLine(doc.Text, 0));
                        doc.ReplaceText(header + d.OtherText);
                        break;
                    case DifferenceKind.PrefabParent:
                        BlockFor(d.BaseId).SetSub("m_TransformParent", d.OtherText);
                        break;
                    case DifferenceKind.PrefabOverride:
                        List<ModEntry> mods = BlockFor(d.BaseId).Mods;
                        int at = mods.FindIndex(e => e.Key == d.OverrideKey);
                        if (d.OtherText == null)
                        {
                            if (at >= 0) mods.RemoveAt(at);
                        }
                        else
                        {
                            var entry = PrefabEntryFrom(d);
                            if (at >= 0) mods[at] = entry;
                            else mods.Add(entry);
                        }
                        break;
                }
            }
            foreach (KeyValuePair<long, PrefabBlock> pair in blocks) pair.Value.WriteTo(byId[pair.Key], nl);
        }

        static ModEntry PrefabEntryFrom(DifferenceItem d)
        {
            int bar = d.OverrideKey.LastIndexOf('|');
            return new ModEntry { Text = d.OtherText, Target = d.OverrideKey.Substring(0, bar), Path = d.OverrideKey.Substring(bar + 1), Value = d.OtherValue };
        }

        int AddComponentsToSharedObjects(Dictionary<long, SceneDocument> byId, string nl)
        {
            int count = 0;
            foreach (SceneDocument o in otherIndex.GameObjects)
            {
                if (!pairs.TryGetValue(o.FileId, out long baseGo) || keepBaseIds.Contains(o.FileId)) continue;
                SceneDocument go = byId[baseGo];
                foreach (long c in SceneIndex.ComponentsOf(o))
                {
                    if (pairs.ContainsKey(c) || dropped.Contains(c) || !Other.ById.ContainsKey(c)) continue;
                    long id = map.TryGetValue(c, out long to) ? to : c;
                    if (!byId.ContainsKey(id)) continue;
                    DocField list = go.Find("m_Component");
                    go.SetField("m_Component", Yaml.AddListLine(list.Text, "  - component: {fileID: " + id + "}", nl));
                    count++;
                }
            }
            return count;
        }

        void UnionPrefabAdditions(Dictionary<long, SceneDocument> byId, string nl)
        {
            foreach (SceneDocument o in otherIndex.Instances)
            {
                if (!pairs.TryGetValue(o.FileId, out long baseId) || keepBaseIds.Contains(o.FileId)) continue;
                PrefabBlock other = PrefabBlock.Parse(o.WithText(Yaml.Remap(o.Text, map)));
                SceneDocument doc = byId[baseId];
                PrefabBlock mine = PrefabBlock.Parse(doc);
                if (other == null || mine == null) continue;

                string addedGos = other.SubText("m_AddedGameObjects");
                string addedComps = other.SubText("m_AddedComponents");
                if (!HasEntries(addedGos) && !HasEntries(addedComps)) continue;

                mine.UnionAddedList("m_AddedGameObjects", addedGos, nl);
                mine.UnionAddedList("m_AddedComponents", addedComps, nl);
                mine.WriteTo(doc, nl);
            }
        }

        static bool HasEntries(string subText)
        {
            return subText != null && !subText.TrimEnd().EndsWith("[]", StringComparison.Ordinal);
        }

        int Validate(SceneFile merged)
        {
            HashSet<string> known = SceneValidator.Check(Base);
            foreach (string issue in SceneValidator.Check(Other)) known.Add(RemapIssue(issue));

            var fresh = new List<string>();
            int existing = 0;
            foreach (string issue in SceneValidator.Check(merged))
            {
                if (known.Contains(issue)) existing++;
                else fresh.Add(issue);
            }
            if (fresh.Count > 0) throw new MergeValidationException(fresh);
            return existing;
        }

        string RemapIssue(string issue)
        {
            return System.Text.RegularExpressions.Regex.Replace(issue, @"-?\d+", m =>
            {
                long id = long.Parse(m.Value);
                return map.TryGetValue(id, out long to) ? to.ToString() : m.Value;
            });
        }

        string BuildReport(MergeResult r)
        {
            var sb = new StringBuilder();
            string nl = Environment.NewLine;
            sb.Append("Scene merge report").Append(nl);
            sb.Append("Base scene:  ").Append(Base.SourceName).Append(nl);
            sb.Append("Other scene: ").Append(Other.SourceName).Append(nl);
            sb.Append("Lighting, skybox and fog from: ").Append(Options.UseOtherLighting ? "other scene" : "base scene").Append(nl);
            sb.Append("Rebake lighting and NavMesh in Unity after opening this scene.").Append(nl).Append(nl);

            sb.Append("Objects matched automatically: ").Append(Matches.Count).Append(nl);
            sb.Append("Objects you decided: ").Append(Unsure.Count).Append(nl);
            sb.Append("Objects added: ").Append(r.ObjectsAdded).Append(nl);
            sb.Append("Components added to shared objects: ").Append(r.ComponentsAdded).Append(nl);
            sb.Append("Settings taken from the other scene: ").Append(r.SettingsFromOther).Append(nl);
            sb.Append("Settings kept from the base scene: ").Append(r.SettingsKeptFromBase).Append(nl);
            sb.Append("Problems already in the input scenes (not caused by this merge): ").Append(r.ExistingProblems).Append(nl);

            Section(sb, "Added from the other scene", OnlyInOther.Select(o => o.ToString()));
            Section(sb, "Your decisions on unsure objects", Unsure.Select(u => u.Other + " -> " + u.Action + (u.Action == UnsureAction.AddAsNew ? "" : " (" + u.Candidate.FullPath + ")")));
            Section(sb, "Matched by name and position, not ID", Matches.Where(m => m.Kind == MatchKind.Strong).Select(m => m.Other.FullPath));
            Section(sb, "Settings taken from the other scene", Differences.Where(d => d.Choice == DifferenceChoice.UseOther).Select(Line));
            Section(sb, "Settings kept from the base scene", Differences.Where(d => d.Choice == DifferenceChoice.KeepBase).Select(Line));
            Section(sb, "Parts removed inside a prefab differ between the scenes (the base scene's list was kept)", PrefabRemovalNotes());
            return sb.ToString();
        }

        IEnumerable<string> PrefabRemovalNotes()
        {
            foreach (SceneDocument o in otherIndex.Instances)
            {
                if (!pairs.TryGetValue(o.FileId, out long baseId)) continue;
                SceneDocument b = Base.ById[baseId];
                PrefabBlock mine = baseIndex.BlockOf(b);
                PrefabBlock theirs = otherIndex.BlockOf(o);
                if (mine == null || theirs == null) continue;

                foreach (string list in new[] { "m_RemovedGameObjects", "m_RemovedComponents" })
                {
                    string baseText = mine.SubText(list);
                    string otherText = theirs.SubText(list);
                    if (baseText != otherText)
                        yield return ObjectPathOf(b) + ": " + list + " base removes " + CountListEntries(baseText) + ", other removes " + CountListEntries(otherText);
                }
            }
        }

        static int CountListEntries(string subText)
        {
            if (subText == null) return 0;
            int count = 0;
            for (int at = subText.IndexOf("\n    - ", StringComparison.Ordinal); at >= 0; at = subText.IndexOf("\n    - ", at + 1, StringComparison.Ordinal))
                count++;
            return count;
        }

        static string Line(DifferenceItem d)
        {
            return d.ObjectPath + " | " + d.Component + " | " + d.Setting + " | base: " + Short(d.BaseValue) + " | other: " + Short(d.OtherValue);
        }

        public static string Short(string value)
        {
            if (value == null) return "";
            string flat = value.Replace("\r", " ").Replace("\n", " ");
            return flat.Length <= 80 ? flat : flat.Substring(0, 77) + "...";
        }

        static void Section(StringBuilder sb, string title, IEnumerable<string> lines)
        {
            string nl = Environment.NewLine;
            sb.Append(nl).Append(title).Append(':').Append(nl);
            int n = 0;
            foreach (string line in lines)
            {
                sb.Append("  ").Append(line).Append(nl);
                n++;
            }
            if (n == 0) sb.Append("  (none)").Append(nl);
        }

        internal sealed class ParentMove
        {
            public long Child;
            public bool IsInstance;
            public long From;
            public long To;
        }

        /// <summary>Keeps child lists and the scene root list in step with the merged parents.</summary>
        sealed class HierarchyFix
        {
            readonly SceneMerger owner;
            readonly Dictionary<long, SceneDocument> byId;
            readonly string nl;
            readonly SceneDocument roots;

            public HierarchyFix(SceneMerger owner, List<SceneDocument> result, Dictionary<long, SceneDocument> byId, string nl)
            {
                this.owner = owner;
                this.byId = byId;
                this.nl = nl;
                roots = result.FirstOrDefault(d => d.ClassId == UnityClass.SceneRoots);
            }

            long FatherOf(long id)
            {
                if (!byId.TryGetValue(id, out SceneDocument d)) return long.MinValue;
                if (!d.Stripped) return Yaml.RefOf(d, "m_Father");
                if (!byId.TryGetValue(Yaml.RefOf(d, "m_PrefabInstance"), out SceneDocument instance)) return long.MinValue;
                PrefabBlock b = PrefabBlock.Parse(instance);
                return b == null ? long.MinValue : b.TransformParent;
            }

            void AddChild(long parent, long child)
            {
                if (parent == 0) return;
                if (!byId.TryGetValue(parent, out SceneDocument p) || p.Stripped) return;
                DocField list = p.Find("m_Children");
                if (list == null) return;
                if (Yaml.RefsOf(list.Text).Contains(child)) return;
                p.SetField("m_Children", Yaml.AddListLine(list.Text, "  - {fileID: " + child + "}", nl));
            }

            void RemoveChild(long parent, long child)
            {
                if (!byId.TryGetValue(parent, out SceneDocument p) || p.Stripped) return;
                DocField list = p.Find("m_Children");
                if (list != null) p.SetField("m_Children", Yaml.RemoveListRef(list.Text, child, nl));
            }

            void AddRoot(long id)
            {
                if (roots == null) return;
                DocField list = roots.Find("m_Roots");
                if (list == null || Yaml.RefsOf(list.Text).Contains(id)) return;
                roots.SetField("m_Roots", Yaml.AddListLine(list.Text, "  - {fileID: " + id + "}", nl));
            }

            void RemoveRoot(long id)
            {
                if (roots == null) return;
                DocField list = roots.Find("m_Roots");
                if (list != null) roots.SetField("m_Roots", Yaml.RemoveListRef(list.Text, id, nl));
            }

            long MapId(long otherId)
            {
                return owner.map.TryGetValue(otherId, out long to) ? to : otherId;
            }

            /// <summary>The stripped transforms of an instance that a parent lists as children.</summary>
            List<long> ListedChildrenOf(SceneDocument parent, long instanceId)
            {
                var found = new List<long>();
                if (parent == null) return found;
                foreach (long child in Yaml.RefsOf(parent.Find("m_Children")?.Text))
                    if (byId.TryGetValue(child, out SceneDocument d) && d.Stripped && Yaml.RefOf(d, "m_PrefabInstance") == instanceId)
                        found.Add(child);
                return found;
            }

            public void Apply(List<SceneDocument> added, List<SceneDocument> addedSource, List<ParentMove> moves)
            {
                foreach (SceneDocument t in added)
                {
                    if (t.Stripped || !UnityClass.IsTransform(t.ClassId)) continue;

                    DocField list = t.Find("m_Children");
                    if (list != null)
                        foreach (long child in Yaml.RefsOf(list.Text))
                            if (FatherOf(child) != t.FileId)
                                t.SetField("m_Children", Yaml.RemoveListRef(t.Find("m_Children").Text, child, nl));

                    long father = Yaml.RefOf(t, "m_Father");
                    if (father == 0) AddRoot(t.FileId);
                    else AddChild(father, t.FileId);
                }

                for (int i = 0; i < added.Count; i++)
                {
                    if (added[i].ClassId != UnityClass.PrefabInstance) continue;
                    PrefabBlock block = PrefabBlock.Parse(added[i]);
                    if (block == null) continue;

                    long parent = block.TransformParent;
                    if (parent == 0)
                    {
                        AddRoot(added[i].FileId);
                        continue;
                    }

                    // The merged parent may be a base object, whose list does not mention this instance yet,
                    // so the other scene's parent says which stripped transform is the instance's root.
                    long otherInstance = addedSource[i].FileId;
                    long otherParent = Yaml.RefOf(PrefabBlock.Parse(addedSource[i]).SubText("m_TransformParent"));
                    if (owner.Other.ById.TryGetValue(otherParent, out SceneDocument otherParentDoc))
                        foreach (long child in Yaml.RefsOf(otherParentDoc.Find("m_Children")?.Text))
                            if (owner.Other.ById.TryGetValue(child, out SceneDocument d) && d.Stripped && Yaml.RefOf(d, "m_PrefabInstance") == otherInstance)
                                AddChild(parent, MapId(child));
                }

                foreach (ParentMove m in moves)
                {
                    if (m.IsInstance)
                    {
                        byId.TryGetValue(m.From, out SceneDocument oldParent);
                        List<long> listed = ListedChildrenOf(oldParent, m.Child);
                        if (m.From == 0) RemoveRoot(m.Child);
                        foreach (long child in listed) RemoveChild(m.From, child);
                        if (m.To == 0) AddRoot(m.Child);
                        foreach (long child in listed) AddChild(m.To, child);
                    }
                    else
                    {
                        if (m.From == 0) RemoveRoot(m.Child);
                        else RemoveChild(m.From, m.Child);
                        if (m.To == 0) AddRoot(m.Child);
                        else AddChild(m.To, m.Child);
                    }
                }
            }
        }
    }
}
