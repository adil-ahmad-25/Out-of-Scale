using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace OutOfScale.SceneMerge
{
    /// <summary>
    /// Combines two scenes with no questions asked. The base scene decides the layout and is kept whole. The other
    /// scene's dressing is added, moved along with any room the base scene moved, and its look is applied to objects
    /// in both scenes. Anything that would break the base scene is left out and listed in the report.
    /// </summary>
    public sealed class SceneMerger
    {
        const double SameSpot = 0.25;

        /// <summary>Something with no room to follow is still added if it's this close to the base scene's objects.</summary>
        const double NearBaseObjects = 12;

        const string PrefabDefault = "(prefab default)";

        static readonly HashSet<string> StructuralFields = new HashSet<string>
        {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset",
            "m_GameObject", "m_Component", "m_Children", "serializedVersion", "m_Modification",
        };

        static readonly HashSet<string> RendererLookFields = new HashSet<string> { "m_Materials", "m_CastShadows", "m_ReceiveShadows" };

        static readonly HashSet<string> LightPlacementFields = new HashSet<string> { "m_LocalPosition", "m_LocalRotation", "m_LocalEulerAnglesHint" };

        readonly SceneFile baseScene;
        readonly SceneFile other;
        readonly MergeOptions options;
        readonly SceneIndex baseIndex;
        readonly SceneIndex otherIndex;
        readonly SceneObjects baseObjects;
        readonly SceneObjects otherObjects;

        // Other-scene ID to base-scene ID, for documents that are the same thing in both scenes.
        readonly Dictionary<long, long> pairs = new Dictionary<long, long>();
        readonly HashSet<long> pairedBase = new HashSet<long>();
        readonly HashSet<long> dropped = new HashSet<long>();

        // Other-scene IDs whose new ID differs from their old one. Dropped objects map to 0.
        readonly Dictionary<long, long> map = new Dictionary<long, long>();

        // Where an added object has to end up in the world, by other-scene ID.
        readonly Dictionary<long, V3> newWorldPlaces = new Dictionary<long, V3>();

        readonly List<SceneObject> addedTops = new List<SceneObject>();
        readonly Dictionary<long, Section> movedWithRoom = new Dictionary<long, Section>();
        readonly List<DifferenceItem> differences = new List<DifferenceItem>();
        readonly List<string> addedNames = new List<string>();
        readonly List<string> matchedByPlaceNames = new List<string>();
        readonly MergeResult result = new MergeResult();
        LayoutAligner aligner;

        // New IDs come from one place, so nothing made later can clash with an ID handed out earlier.
        readonly Random idRandom = new Random(20261105);
        readonly HashSet<long> usedIds;

        // Fitted objects that were actually changed, by other-scene ID.
        readonly HashSet<long> fitted = new HashSet<long>();

        // Fits with usable numbers, by other-scene ID.
        readonly Dictionary<long, ObjectFit> fits = new Dictionary<long, ObjectFit>();

        // Requested changes that could not be made, for the report.
        readonly List<string> skipNotes = new List<string>();

        // Embedded meshes that removed base walls pointed at. Any that nothing points at in the end are removed too.
        readonly HashSet<long> meshCandidates = new HashSet<long>();

        // Components a wall may have and still be swapped: Transform, MeshRenderer, MeshFilter, MeshCollider, BoxCollider.
        static readonly HashSet<int> WallClasses = new HashSet<int> { 4, 23, 33, 64, 65 };

        // What happened to the wall swaps, for the report.
        readonly List<string> replacedWallNotes = new List<string>();
        readonly List<string> keptWallNotes = new List<string>();

        // A plain strip keeps the transform, mesh filter, mesh renderer and the four kinds of collider.
        static readonly HashSet<int> StripClasses = new HashSet<int> { 4, 23, 33, 64, 65, 135, 136 };

        SceneMerger(SceneFile baseFile, SceneFile otherFile, MergeOptions options)
        {
            baseScene = baseFile;
            other = otherFile.WithNewline(baseFile.Newline);
            this.options = options ?? new MergeOptions();
            foreach (KeyValuePair<long, ObjectFit> entry in this.options.Fits)
            {
                if (entry.Value == null) continue;
                if (WrongLength(entry.Value.Place, 3) || WrongLength(entry.Value.Scale, 3))
                    Skip("fit of object " + entry.Key + ": position and scale need three numbers (x, y, z)");
                else if (NotFinite(entry.Value.Place) || NotFinite(entry.Value.Scale))
                    Skip("fit of object " + entry.Key + ": position or scale has a number that is not finite (NaN or infinity)");
                else
                    fits[entry.Key] = entry.Value;
            }
            usedIds = new HashSet<long>(baseScene.ById.Keys);
            usedIds.UnionWith(other.ById.Keys);
            baseIndex = new SceneIndex(baseScene);
            otherIndex = new SceneIndex(other);
            baseObjects = new SceneObjects(baseIndex);
            otherObjects = new SceneObjects(otherIndex);
        }

        public static MergeResult Merge(SceneFile baseFile, SceneFile otherFile, MergeOptions options = null)
        {
            var merger = new SceneMerger(baseFile, otherFile, options);
            merger.Decide();
            return merger.Build();
        }

        // ---------------------------------------------------------------- deciding what each object is

        void Decide()
        {
            MatchById();
            MatchMovedRooms();
            MatchLoneScripts();
            foreach (SceneObject o in otherObjects.Top) DecideObject(o);
            SpreadDrops();
            DropBrokenLinks();
            BuildMap();
            CollectDifferences();
        }

        void MatchById()
        {
            foreach (SceneDocument o in other.Documents)
                if (IsSameById(o)) Pair(o.FileId, o.FileId);

            int count = 0;
            foreach (SceneDocument o in otherIndex.GameObjects.Concat(otherIndex.Instances))
                if (pairs.TryGetValue(o.FileId, out long b))
                {
                    PairParts(o, baseScene.ById[b]);
                    count++;
                }
            result.MatchedById = count;
        }

        bool IsSameById(SceneDocument d)
        {
            return baseScene.ById.TryGetValue(d.FileId, out SceneDocument b) && b.ClassId == d.ClassId && b.Stripped == d.Stripped;
        }

        void MatchMovedRooms()
        {
            aligner = new LayoutAligner(baseObjects, otherObjects, pairs);
            aligner.Run();
            foreach (Section s in aligner.Sections)
                foreach (KeyValuePair<SceneObject, SceneObject> pair in s.NewPairs) PairByPlace(pair.Key, pair.Value);
        }

        static bool HasBakedData(SceneFile scene)
        {
            foreach (SceneDocument d in scene.Documents)
            {
                if (d.ClassId == UnityClass.LightmapSettings && Yaml.RefOrGuid(d.Find("m_LightingDataAsset")?.Text)) return true;
                if (d.ClassId == 196 && Yaml.RefOrGuid(d.Find("m_NavMeshData")?.Text)) return true;
            }
            return false;
        }

        /// <summary>
        /// An object with a script that exactly one unmatched object in each scene has is the same object, such as a
        /// game manager under another name. Otherwise the new scene would run two of them.
        /// </summary>
        void MatchLoneScripts()
        {
            Dictionary<string, SceneDocument> baseLone = LoneScripts(baseIndex, pairedBase);
            Dictionary<string, SceneDocument> otherLone = LoneScripts(otherIndex, new HashSet<long>(pairs.Keys));
            foreach (KeyValuePair<string, SceneDocument> entry in otherLone.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                if (pairs.ContainsKey(entry.Value.FileId)) continue;
                if (!baseLone.TryGetValue(entry.Key, out SceneDocument b) || pairedBase.Contains(b.FileId)) continue;
                Pair(entry.Value.FileId, b.FileId);
                PairParts(entry.Value, b);
                result.MatchedByPlace++;
                matchedByPlaceNames.Add(otherIndex.NameOf(entry.Value) + " (same script as " + baseIndex.NameOf(b) + ")");
            }
        }

        static Dictionary<string, SceneDocument> LoneScripts(SceneIndex index, HashSet<long> matched)
        {
            var counts = new Dictionary<string, List<SceneDocument>>();
            foreach (SceneDocument go in index.GameObjects)
                foreach (long c in SceneIndex.ComponentsOf(go))
                {
                    if (!index.Scene.ById.TryGetValue(c, out SceneDocument comp) || comp.ClassId != UnityClass.MonoBehaviour) continue;
                    string script = Yaml.GuidOf(comp.Find("m_Script")?.Text);
                    if (script.Length == 0) continue;
                    if (!counts.TryGetValue(script, out List<SceneDocument> list)) counts[script] = list = new List<SceneDocument>();
                    if (!list.Contains(go)) list.Add(go);
                }

            var lone = new Dictionary<string, SceneDocument>();
            foreach (KeyValuePair<string, List<SceneDocument>> entry in counts)
                if (entry.Value.Count == 1 && !matched.Contains(entry.Value[0].FileId) && !index.HasComponent(entry.Value[0], UnityClass.RectTransform))
                    lone[entry.Key] = entry.Value[0];
            return lone;
        }

        void PairByPlace(SceneObject o, SceneObject b)
        {
            Pair(o.Id, b.Id);
            PairParts(o.Doc, b.Doc);
            result.MatchedByPlace++;
            matchedByPlaceNames.Add(Describe(otherIndex, o.Doc) + " is " + Describe(baseIndex, b.Doc));
        }

        void Pair(long otherId, long baseId)
        {
            pairs[otherId] = baseId;
            pairedBase.Add(baseId);
        }

        void PairParts(SceneDocument o, SceneDocument b)
        {
            if (o.ClassId == UnityClass.GameObject) PairComponents(o, b);
            else if (o.ClassId == UnityClass.PrefabInstance) PairStripped(o, b);
        }

        void PairComponents(SceneDocument otherGo, SceneDocument baseGo)
        {
            var free = SceneIndex.ComponentsOf(baseGo).Where(c => !pairedBase.Contains(c) && baseScene.ById.ContainsKey(c)).ToList();
            SceneDocument baseTransform = baseIndex.TransformOf(baseGo);
            bool protectedObject = baseTransform != null && baseIndex.IsProtected(baseTransform.FileId);
            foreach (long oc in SceneIndex.ComponentsOf(otherGo))
            {
                if (pairs.ContainsKey(oc) || !other.ById.TryGetValue(oc, out SceneDocument comp)) continue;
                string key = otherIndex.ComponentKey(comp);
                int at = free.FindIndex(c => baseIndex.ComponentKey(baseScene.ById[c]) == key);
                if (at >= 0)
                {
                    Pair(oc, free[at]);
                    free.RemoveAt(at);
                }
                else if (protectedObject)
                {
                    dropped.Add(oc);
                }
            }
        }

        void PairStripped(SceneDocument otherInstance, SceneDocument baseInstance)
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
            }
        }

        void DecideObject(SceneObject o)
        {
            if (pairs.ContainsKey(o.Id))
            {
                foreach (SceneObject child in o.Children) DecideObject(child);
                return;
            }

            if (options.LeaveOut.TryGetValue(o.Id, out LeftOutReason measured))
            {
                LeaveOut(o, measured);
                return;
            }

            if (o.ParentTransform != 0 && pairs.TryGetValue(o.ParentTransform, out long baseParent) && baseIndex.IsProtected(baseParent))
            {
                LeaveOut(o, LeftOutReason.BaseOwnsIt);
                return;
            }

            // One sun per scene. Lighting belongs to the base unless the merge was asked to use the other scene's.
            if (o.HasLight && IsDirectional(other, o.Doc) && !options.UseOtherLighting && baseObjects.All.Any(b => b.HasLight && IsDirectional(baseScene, b.Doc)))
            {
                LeaveOut(o, LeftOutReason.BaseOwnsIt);
                return;
            }

            if (o.IsHolder && !o.HasScript)
            {
                // A holder has no place of its own. Each thing in it is decided alone, and it stays if anything does.
                foreach (SceneObject child in o.Children) DecideObject(child);
                if (o.Children.All(c => dropped.Contains(c.Id))) dropped.Add(o.Id);
                return;
            }

            if (!o.IsSolid && !o.HasLight && !o.IsHolder)
            {
                LeaveOut(o, LeftOutReason.NothingToShow);
                return;
            }

            Section room = aligner.SectionAt(o.World);
            V3 shift = room == null ? new V3() : room.Shift;
            V3 place = o.World + shift;

            // A fit says exactly where the object goes. Nudges are added on top of it.
            fits.TryGetValue(o.Id, out ObjectFit fit);
            bool fitPlace = fit != null && fit.Place != null;
            if (fitPlace) place = V3.From(fit.Place);
            bool keep = options.Keep.Contains(o.Id);

            if (o.IsSolid)
            {
                // Already there: the same kind of object at the same spot, whichever way it was reached.
                SceneObject same = FindSameSpot(o.Kind, place) ?? FindSameSpot(o.Kind, o.World);
                if (same != null)
                {
                    PairByPlace(o, same);
                    return;
                }

                if (!keep && baseObjects.All.Any(b => b.Kind == o.Kind))
                {
                    LeaveOut(o, LeftOutReason.BaseDecidesLayout);
                    return;
                }
            }

            // Where rooms were found, dressing has to belong to one. Otherwise it came from a part of the other scene the
            // base scene doesn't have. Either way, it has to land near something, or it would float on its own.
            // The distance check only sees pivots, so a big floor can look far away. Unity measures real footprints instead.
            bool layoutKnown = aligner.Sections.Count > 0;
            bool farAway = !options.RealSizesMeasuredLater && !NearBase(place);
            if (!keep && !fitPlace && baseObjects.All.Any(b => b.IsSolid) && ((layoutKnown && room == null) || farAway))
            {
                LeaveOut(o, LeftOutReason.NothingNearby);
                return;
            }

            addedTops.Add(o);
            if (room != null && shift.Length > 0)
            {
                movedWithRoom[o.Id] = room;
                newWorldPlaces[o.Id] = place;
            }
            if (fitPlace) newWorldPlaces[o.Id] = place;
            if (options.Nudges.TryGetValue(o.Id, out double[] nudge))
            {
                if (nudge != null && nudge.Length == 3 && !NotFinite(nudge)) newWorldPlaces[o.Id] = place + new V3(nudge[0], nudge[1], nudge[2]);
                else Skip("nudge of " + FitName(o.Id) + ": needs three finite numbers (x, y, z)");
            }
        }

        static bool IsDirectional(SceneFile scene, SceneDocument go)
        {
            foreach (long c in SceneIndex.ComponentsOf(go))
                if (scene.ById.TryGetValue(c, out SceneDocument comp) && comp.ClassId == UnityClass.Light)
                    return comp.Find("m_Type")?.Value == "1";
            return false;
        }

        bool OwnerIsDirectional(SceneFile scene, SceneDocument component)
        {
            return scene.ById.TryGetValue(Yaml.RefOf(component, "m_GameObject"), out SceneDocument go) && IsDirectional(scene, go);
        }

        SceneObject FindSameSpot(string kind, V3 place)
        {
            foreach (SceneObject b in baseObjects.All)
                if (b.Kind == kind && !pairedBase.Contains(b.Id) && b.World.Near(place, SameSpot)) return b;
            return null;
        }

        bool NearBase(V3 place)
        {
            foreach (SceneObject b in baseObjects.All)
                if (b.IsSolid && (b.World - place).Length <= NearBaseObjects) return true;
            return false;
        }

        void LeaveOut(SceneObject o, LeftOutReason reason)
        {
            dropped.Add(o.Id);
            result.LeftOut.Add(new LeftOutObject { OtherId = o.Id, Path = Describe(otherIndex, o.Doc), Position = o.World.ToString(), Reason = reason });
        }

        /// <summary>Everything belonging to a left-out object goes with it.</summary>
        void SpreadDrops()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (SceneDocument d in other.Documents)
                {
                    if (dropped.Contains(d.FileId) || pairs.ContainsKey(d.FileId) || !BelongsToDropped(d)) continue;
                    dropped.Add(d.FileId);
                    changed = true;
                }
            }
        }

        /// <summary>
        /// A script that points at something left out would find nothing there when the game runs, and could fail. Its
        /// object goes too, which can break another script's link, so this repeats until nothing changes.
        /// </summary>
        void DropBrokenLinks()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (SceneDocument d in other.Documents)
                {
                    if (d.ClassId != UnityClass.MonoBehaviour || d.Stripped || dropped.Contains(d.FileId) || pairs.ContainsKey(d.FileId)) continue;
                    long owner = Yaml.RefOf(d, "m_GameObject");
                    if (owner == 0 || pairs.ContainsKey(owner) || !other.ById.TryGetValue(owner, out SceneDocument go) || dropped.Contains(owner)) continue;
                    if (!Yaml.RefsOf(d.Text).Any(id => id != 0 && dropped.Contains(id))) continue;

                    dropped.Add(owner);
                    result.LeftOut.Add(new LeftOutObject
                    {
                        OtherId = owner,
                        Path = Describe(otherIndex, go),
                        Position = otherIndex.TransformOf(go) is SceneDocument t ? otherIndex.WorldOf(t.FileId).P.ToString() : "",
                        Reason = LeftOutReason.BrokenLinks,
                    });
                    changed = true;
                }
                if (changed) SpreadDrops();
            }
        }

        bool BelongsToDropped(SceneDocument d)
        {
            if (d.Stripped) return dropped.Contains(Yaml.RefOf(d, "m_PrefabInstance"));
            if (d.ClassId == UnityClass.PrefabInstance)
            {
                PrefabBlock b = otherIndex.BlockOf(d);
                return b != null && dropped.Contains(b.TransformParent);
            }
            if (d.ClassId == UnityClass.GameObject)
            {
                SceneDocument t = otherIndex.TransformOf(d);
                return t != null && dropped.Contains(t.FileId);
            }
            if (UnityClass.IsTransform(d.ClassId))
                return dropped.Contains(Yaml.RefOf(d, "m_Father")) || dropped.Contains(Yaml.RefOf(d, "m_GameObject"));
            return d.Text.Contains("\n  m_GameObject: {fileID:") && dropped.Contains(Yaml.RefOf(d, "m_GameObject"));
        }

        void BuildMap()
        {
            foreach (SceneDocument o in other.Documents)
            {
                if (dropped.Contains(o.FileId))
                {
                    map[o.FileId] = 0;
                }
                else if (pairs.TryGetValue(o.FileId, out long b))
                {
                    if (b != o.FileId) map[o.FileId] = b;
                }
                else if (baseScene.ById.ContainsKey(o.FileId))
                {
                    map[o.FileId] = FreshId();
                }
            }
        }

        /// <summary>An ID that no document in either scene, or made earlier, uses.</summary>
        long FreshId()
        {
            long fresh;
            do fresh = idRandom.Next(1, int.MaxValue);
            while (!usedIds.Add(fresh));
            return fresh;
        }

        bool StartsAdded(SceneDocument o)
        {
            if (pairs.ContainsKey(o.FileId) || dropped.Contains(o.FileId) || UnityClass.IsSceneSetting(o.ClassId)) return false;
            if (o.ClassId == UnityClass.GameObject || o.ClassId == UnityClass.PrefabInstance || o.Stripped) return true;
            return o.Text.Contains("\n  m_GameObject: {fileID:") && Yaml.RefOf(o, "m_GameObject") != 0;
        }

        // ---------------------------------------------------------------- settings on shared objects

        enum DifferenceKind { Field, PrefabOverride }

        sealed class DifferenceItem
        {
            public DifferenceKind Kind;
            public string ObjectPath;
            public string Component;
            public string Setting;
            public string BaseValue;
            public string OtherValue;
            public bool UseOther;
            public long BaseId;
            public string OtherText;
            public string OtherRawText;
            public string OverrideKey;
        }

        void CollectDifferences()
        {
            foreach (SceneDocument o in other.Documents)
            {
                if (!pairs.TryGetValue(o.FileId, out long baseId) || o.Stripped || UnityClass.IsSceneSetting(o.ClassId)) continue;
                SceneDocument b = baseScene.ById[baseId];
                if (baseId == o.FileId && b.Text == o.Text) continue;

                if (o.ClassId == UnityClass.PrefabInstance) CollectPrefabDifferences(o, b);
                else if (o.ClassId == UnityClass.GameObject || Yaml.RefOf(o, "m_GameObject") != 0) CollectFieldDifferences(o, b);
            }
        }

        static string BodyOf(string docText)
        {
            return docText.Substring(SceneDocument.NextLine(docText, 0));
        }

        string ObjectPathOf(SceneDocument baseDoc)
        {
            long owner = baseDoc.ClassId == UnityClass.GameObject ? baseDoc.FileId : Yaml.RefOf(baseDoc, "m_GameObject");
            if (owner != 0 && baseScene.ById.TryGetValue(owner, out SceneDocument go))
                return go.Stripped ? "(inside prefab)" : SceneIndex.Join(baseIndex.ParentPathOf(go), baseIndex.NameOf(go));
            if (baseDoc.ClassId == UnityClass.PrefabInstance)
                return SceneIndex.Join(baseIndex.PathOfInstance(baseDoc), baseIndex.InstanceName(baseDoc));
            return "(object " + baseDoc.FileId + ")";
        }

        static string Describe(SceneIndex index, SceneDocument d)
        {
            if (d.ClassId == UnityClass.PrefabInstance) return SceneIndex.Join(index.PathOfInstance(d), index.InstanceName(d));
            return SceneIndex.Join(index.ParentPathOf(d), index.NameOf(d));
        }

        void CollectFieldDifferences(SceneDocument o, SceneDocument b)
        {
            string path = null;
            foreach (DocField f in o.Fields)
            {
                if (StructuralFields.Contains(f.Name)) continue;
                string remapped = Yaml.Remap(f.Text, map);
                DocField mine = b.Find(f.Name);
                if (mine != null && mine.Text == remapped) continue;

                bool useOther = TakesOtherValue(o, b, f, mine);
                string text = remapped;
                if (useOther && UnityClass.IsTransform(o.ClassId) && f.Name == "m_LocalPosition")
                {
                    text = LightPositionInBaseLayout(o, b, f);
                    if (mine != null && mine.Text == text) continue;
                }

                if (path == null) path = ObjectPathOf(b);
                differences.Add(new DifferenceItem
                {
                    Kind = DifferenceKind.Field,
                    ObjectPath = path,
                    Component = b.RootKey,
                    Setting = f.Name,
                    BaseValue = mine == null ? "(not set)" : mine.Value,
                    OtherValue = Yaml.Remap(f.Value, map),
                    UseOther = useOther,
                    BaseId = b.FileId,
                    OtherText = text,
                    OtherRawText = f.Text,
                });
            }
        }

        bool TakesOtherValue(SceneDocument o, SceneDocument b, DocField field, DocField mine)
        {
            // The sun lights the whole scene, so it counts as scene lighting and not as dressing.
            if (!options.UseOtherLighting && OwnerIsDirectional(other, o)) return false;

            if (UnityClass.IsLook(o.ClassId)) return true;
            if (o.ClassId == 23 || o.ClassId == 137)
            {
                if (!RendererLookFields.Contains(field.Name)) return false;
                // Something solid in the base scene (stairs, walls) is its layout; the base scene's look for it stays.
                if (HasBaseCollider(b)) return false;
                // A material list of another length belongs to a different mesh, and the base scene's mesh stays.
                return field.Name != "m_Materials" || mine == null || CountListLines(field.Text) == CountListLines(mine.Text);
            }
            if (o.ClassId == UnityClass.MonoBehaviour) return o.Find("m_AdditionalLightsShadowResolutionTier") != null;
            if (UnityClass.IsTransform(o.ClassId) && LightPlacementFields.Contains(field.Name))
            {
                // A light's place follows the other scene, in the base scene's layout. If its parent changed, the numbers mean something else.
                return OwnerHasLight(other, o) && Yaml.Remap("{fileID: " + Yaml.RefOf(o, "m_Father") + "}", map) == "{fileID: " + Yaml.RefOf(b, "m_Father") + "}";
            }
            return false;
        }

        bool HasBaseCollider(SceneDocument renderer)
        {
            if (!baseScene.ById.TryGetValue(Yaml.RefOf(renderer, "m_GameObject"), out SceneDocument go)) return false;
            foreach (long c in SceneIndex.ComponentsOf(go))
                if (baseScene.ById.TryGetValue(c, out SceneDocument comp) && (comp.ClassId == 64 || comp.ClassId == 65 || comp.ClassId == 135 || comp.ClassId == 136))
                    return true;
            return false;
        }

        string LightPositionInBaseLayout(SceneDocument o, SceneDocument b, DocField field)
        {
            V3 world = otherIndex.WorldOf(o.FileId).P;
            Section room = aligner.SectionAt(world);
            if (room != null) world = world + room.Shift;
            V3 local = baseIndex.WorldOf(Yaml.RefOf(b, "m_Father")).ToLocal(world);
            return PositionField(local, baseScene.Newline);
        }

        static string PositionField(V3 local, string newline)
        {
            return "  m_LocalPosition: {x: " + Yaml.Number(local.X) + ", y: " + Yaml.Number(local.Y) + ", z: " + Yaml.Number(local.Z) + "}" + newline;
        }

        static int CountListLines(string fieldText)
        {
            int count = 0;
            for (int at = fieldText.IndexOf("\n  - ", StringComparison.Ordinal); at >= 0; at = fieldText.IndexOf("\n  - ", at + 1, StringComparison.Ordinal))
                count++;
            return count;
        }

        static bool OwnerHasLight(SceneFile scene, SceneDocument transform)
        {
            if (!scene.ById.TryGetValue(Yaml.RefOf(transform, "m_GameObject"), out SceneDocument go)) return false;
            foreach (long c in SceneIndex.ComponentsOf(go))
                if (scene.ById.TryGetValue(c, out SceneDocument comp) && comp.ClassId == UnityClass.Light) return true;
            return false;
        }

        void CollectPrefabDifferences(SceneDocument o, SceneDocument b)
        {
            string path = ObjectPathOf(b);
            PrefabBlock baseBlock = baseIndex.BlockOf(b);
            PrefabBlock otherBlock = PrefabBlock.Parse(o.WithText(Yaml.Remap(o.Text, map)));
            PrefabBlock otherRaw = otherIndex.BlockOf(o);
            if (baseBlock == null || otherBlock == null) return;

            var baseMods = new Dictionary<string, ModEntry>();
            foreach (ModEntry e in baseBlock.Mods) baseMods[e.Key] = e;
            var otherKeys = new HashSet<string>();
            for (int i = 0; i < otherBlock.Mods.Count; i++)
            {
                ModEntry e = otherBlock.Mods[i];
                otherKeys.Add(e.Key);
                baseMods.TryGetValue(e.Key, out ModEntry mine);
                if (mine != null && mine.Text == e.Text) continue;
                differences.Add(new DifferenceItem
                {
                    Kind = DifferenceKind.PrefabOverride,
                    ObjectPath = path,
                    Component = "PrefabInstance",
                    Setting = e.Path,
                    BaseValue = mine == null ? PrefabDefault : mine.Display,
                    OtherValue = e.Display,
                    UseOther = UnityClass.IsLookPath(e.Path ?? ""),
                    BaseId = b.FileId,
                    OtherText = e.Text,
                    OtherRawText = otherRaw.Mods[i].Text,
                    OverrideKey = e.Key,
                });
            }

            foreach (ModEntry e in baseBlock.Mods)
            {
                if (otherKeys.Contains(e.Key)) continue;
                differences.Add(new DifferenceItem
                {
                    Kind = DifferenceKind.PrefabOverride,
                    ObjectPath = path,
                    Component = "PrefabInstance",
                    Setting = e.Path,
                    BaseValue = e.Display,
                    OtherValue = PrefabDefault,
                    UseOther = false,
                    BaseId = b.FileId,
                    OverrideKey = e.Key,
                });
            }
        }

        // ---------------------------------------------------------------- building the new scene

        MergeResult Build()
        {
            var built = new List<SceneDocument>();
            var byId = new Dictionary<long, SceneDocument>();
            foreach (SceneDocument d in baseScene.Documents)
            {
                SceneDocument copy = d.WithText(d.Text);
                built.Add(copy);
                byId[copy.FileId] = copy;
            }

            string nl = baseScene.Newline;
            List<DifferenceItem> taken = differences.Where(d => d.UseOther).ToList();
            List<SceneDocument> lighting = options.UseOtherLighting
                ? other.Documents.Where(d => d.ClassId == UnityClass.RenderSettings || d.ClassId == UnityClass.LightmapSettings).ToList()
                : new List<SceneDocument>();

            List<SceneDocument> addedSource = CollectAdded(taken, lighting);
            var added = new List<SceneDocument>();
            foreach (SceneDocument o in addedSource)
            {
                long id = map.TryGetValue(o.FileId, out long to) ? to : o.FileId;
                SceneDocument remapped = o.WithText(Yaml.Remap(o.Text, map));
                SceneDocument placed = id == o.FileId ? remapped : remapped.WithId(id);

                // A lightmap index points into the other scene's lightmaps, which this scene doesn't use.
                if (placed.Find("m_LightmapIndex") != null) placed.SetField("m_LightmapIndex", "  m_LightmapIndex: 65535" + nl);
                added.Add(placed);
                byId[placed.FileId] = placed;
            }

            int rootsAt = built.FindIndex(d => d.ClassId == UnityClass.SceneRoots);
            built.InsertRange(rootsAt < 0 ? built.Count : rootsAt, added);

            ApplyLighting(lighting, built, byId);
            ApplyDifferences(taken, byId, nl);
            int componentsAdded = AddComponentsToSharedObjects(byId, nl);
            UnionPrefabAdditions(byId, nl);
            var hierarchy = new HierarchyFix(this, built, byId, nl);
            hierarchy.Apply(added, addedSource);
            MoveAddedObjects(byId, nl);
            ApplyFitScales(byId, nl);
            ApplyWallSwaps(built, byId, hierarchy, nl);
            ApplyBaseResizes(byId, nl);
            AddPlainStrips(built, byId, hierarchy, nl);
            HideBaseRenderers(byId, nl);
            RemoveOrphanMeshes(built, byId);

            string text = baseScene.Preamble + string.Concat(built.Select(d => d.Text));
            SceneFile reparsed = SceneFile.Parse(text, "merged scene");

            result.Text = text;
            result.ExistingProblems = Validate(reparsed);
            result.ComponentsAdded = componentsAdded;
            result.ObjectsAdded = addedSource.Count(d => !d.Stripped && (d.ClassId == UnityClass.GameObject || d.ClassId == UnityClass.PrefabInstance));
            result.SettingsFromOther = taken.Count;
            result.SettingsKeptFromBase = differences.Count - taken.Count;
            result.NeedsRebake = HasBakedData(baseScene) || (options.UseOtherLighting && HasBakedData(other));
            foreach (KeyValuePair<long, Section> moved in movedWithRoom)
                if (!dropped.Contains(moved.Key))
                {
                    moved.Value.DressingMoved++;
                    result.ObjectsMovedWithRoom++;
                }
            result.RoomsFitted = fitted.Count;
            result.SkippedNotes.AddRange(skipNotes);
            result.PairedBase.UnionWith(pairedBase);
            for (int i = 0; i < aligner.Sections.Count; i++) result.RoomMoves.Add(new RoomMove { Shift = aligner.Sections[i].Shift.ToString(), ShiftValues = new[] { aligner.Sections[i].Shift.X, aligner.Sections[i].Shift.Y, aligner.Sections[i].Shift.Z }, ObjectsLinedUp = aligner.Sections[i].Members.Count, DressingMoved = aligner.Sections[i].DressingMoved });
            foreach (SceneDocument d in addedSource)
                if (!d.Stripped && (d.ClassId == UnityClass.GameObject || d.ClassId == UnityClass.PrefabInstance))
                    addedNames.Add(Describe(otherIndex, d));
            foreach (SceneObject o in addedTops.Where(a => !dropped.Contains(a.Id)))
                result.Added.Add(new AddedObject
                {
                    OtherId = o.Id,
                    MergedId = map.TryGetValue(o.Id, out long mergedId) ? mergedId : o.Id,
                    Path = Describe(otherIndex, o.Doc),
                    Room = movedWithRoom.TryGetValue(o.Id, out Section room) ? aligner.Sections.IndexOf(room) : -1,
                });
            result.Report = BuildReport();
            return result;
        }

        /// <summary>Everything to copy from the other scene, including what those objects depend on, such as embedded meshes.</summary>
        List<SceneDocument> CollectAdded(List<DifferenceItem> taken, List<SceneDocument> lighting)
        {
            var included = new HashSet<long>();
            var pending = new Queue<string>();
            foreach (SceneDocument o in other.Documents)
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
                    if (!other.ById.TryGetValue(id, out SceneDocument dep) || UnityClass.IsSceneSetting(dep.ClassId)) continue;
                    if (included.Add(id)) pending.Enqueue(dep.Text);
                }

            return other.Documents.Where(d => included.Contains(d.FileId)).ToList();
        }

        void ApplyLighting(List<SceneDocument> lighting, List<SceneDocument> built, Dictionary<long, SceneDocument> byId)
        {
            foreach (SceneDocument o in lighting)
            {
                int at = built.FindIndex(d => d.ClassId == o.ClassId);
                if (at < 0) continue;
                SceneDocument existing = built[at];
                string header = existing.Text.Substring(0, SceneDocument.NextLine(existing.Text, 0));
                existing.ReplaceText(header + Yaml.Remap(BodyOf(o.Text), map));
            }
        }

        void ApplyDifferences(List<DifferenceItem> taken, Dictionary<long, SceneDocument> byId, string nl)
        {
            var blocks = new Dictionary<long, PrefabBlock>();
            foreach (DifferenceItem d in taken)
            {
                if (d.Kind == DifferenceKind.Field)
                {
                    byId[d.BaseId].SetField(d.Setting, d.OtherText);
                    continue;
                }

                if (!blocks.TryGetValue(d.BaseId, out PrefabBlock block)) blocks[d.BaseId] = block = PrefabBlock.Parse(byId[d.BaseId]);
                int bar = d.OverrideKey.LastIndexOf('|');
                var entry = new ModEntry { Text = d.OtherText, Target = d.OverrideKey.Substring(0, bar), Path = d.OverrideKey.Substring(bar + 1), Value = d.OtherValue };
                int at = block.Mods.FindIndex(e => e.Key == d.OverrideKey);
                if (at >= 0) block.Mods[at] = entry;
                else block.Mods.Add(entry);
            }
            foreach (KeyValuePair<long, PrefabBlock> pair in blocks) pair.Value.WriteTo(byId[pair.Key], nl);
        }

        int AddComponentsToSharedObjects(Dictionary<long, SceneDocument> byId, string nl)
        {
            int count = 0;
            foreach (SceneDocument o in otherIndex.GameObjects)
            {
                if (!pairs.TryGetValue(o.FileId, out long baseGo)) continue;
                SceneDocument go = byId[baseGo];
                foreach (long c in SceneIndex.ComponentsOf(o))
                {
                    if (pairs.ContainsKey(c) || dropped.Contains(c) || !other.ById.ContainsKey(c)) continue;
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
                if (!pairs.TryGetValue(o.FileId, out long baseId)) continue;
                PrefabBlock theirs = PrefabBlock.Parse(o.WithText(Yaml.Remap(o.Text, map)));
                SceneDocument doc = byId[baseId];
                PrefabBlock mine = PrefabBlock.Parse(doc);
                if (theirs == null || mine == null) continue;

                string addedGos = theirs.SubText("m_AddedGameObjects");
                string addedComps = theirs.SubText("m_AddedComponents");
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

        /// <summary>Puts dressing where its room is now, working out the local position under its new parent.</summary>
        void MoveAddedObjects(Dictionary<long, SceneDocument> byId, string nl)
        {
            foreach (KeyValuePair<long, V3> move in newWorldPlaces)
            {
                long id = map.TryGetValue(move.Key, out long to) ? to : move.Key;
                if (!byId.TryGetValue(id, out SceneDocument doc)) continue;

                if (doc.ClassId == UnityClass.PrefabInstance)
                {
                    PrefabBlock block = PrefabBlock.Parse(doc);
                    string root = block == null ? null : SceneIndex.RootTarget(block);
                    if (root == null)
                    {
                        if (HasFitPlace(move.Key)) Skip("fit of " + FitName(move.Key) + ": the prefab instance has no stored place, so it was not moved");
                        continue;
                    }
                    V3 local = ParentPose(block.TransformParent).ToLocal(move.Value);
                    for (int i = 0; i < block.Mods.Count; i++)
                    {
                        ModEntry e = block.Mods[i];
                        if (e.Target != root) continue;
                        if (e.Path == "m_LocalPosition.x") block.Mods[i] = WithValue(e, local.X);
                        else if (e.Path == "m_LocalPosition.y") block.Mods[i] = WithValue(e, local.Y);
                        else if (e.Path == "m_LocalPosition.z") block.Mods[i] = WithValue(e, local.Z);
                    }
                    block.WriteTo(doc, nl);
                }
                else if (doc.ClassId == UnityClass.GameObject)
                {
                    SceneDocument transform = TransformIn(doc, byId);
                    if (transform == null)
                    {
                        if (HasFitPlace(move.Key)) Skip("fit of " + FitName(move.Key) + ": the object has no transform, so it was not moved");
                        continue;
                    }
                    V3 local = ParentPose(Yaml.RefOf(transform, "m_Father")).ToLocal(move.Value);
                    transform.SetField("m_LocalPosition", PositionField(local, nl));
                }
                else
                {
                    if (HasFitPlace(move.Key)) Skip("fit of " + FitName(move.Key) + ": not a game object or prefab instance, so it was not moved");
                    continue;
                }

                if (HasFitPlace(move.Key)) fitted.Add(move.Key);
            }
        }

        bool HasFitPlace(long otherId)
        {
            return fits.TryGetValue(otherId, out ObjectFit fit) && fit != null && fit.Place != null;
        }

        string FitName(long otherId)
        {
            return other.ById.TryGetValue(otherId, out SceneDocument d) ? Describe(otherIndex, d) : "object " + otherId;
        }

        void Skip(string note)
        {
            skipNotes.Add(note);
        }

        static SceneDocument TransformIn(SceneDocument go, Dictionary<long, SceneDocument> byId)
        {
            foreach (long c in SceneIndex.ComponentsOf(go))
                if (byId.TryGetValue(c, out SceneDocument t) && UnityClass.IsTransform(t.ClassId)) return t;
            return null;
        }

        /// <summary>Gives fitted objects their new size. A prefab instance gets the scale as an override on its root.</summary>
        void ApplyFitScales(Dictionary<long, SceneDocument> byId, string nl)
        {
            foreach (KeyValuePair<long, ObjectFit> entry in fits)
            {
                ObjectFit fit = entry.Value;
                if (!other.ById.ContainsKey(entry.Key))
                {
                    Skip("fit of object " + entry.Key + ": no such object in the other scene");
                    continue;
                }
                if (fit == null || fit.Scale == null) continue;
                if (dropped.Contains(entry.Key) || pairs.ContainsKey(entry.Key)) continue;
                long id = map.TryGetValue(entry.Key, out long to) ? to : entry.Key;
                if (!byId.TryGetValue(id, out SceneDocument doc)) continue;

                if (doc.ClassId == UnityClass.PrefabInstance)
                {
                    PrefabBlock block = PrefabBlock.Parse(doc);
                    string root = block == null ? null : SceneIndex.RootTarget(block);
                    if (root == null)
                    {
                        Skip("fit of " + FitName(entry.Key) + ": the prefab instance has no stored place, so it was not rescaled");
                        continue;
                    }
                    SetRootValue(block, root, "m_LocalScale.x", fit.Scale[0]);
                    SetRootValue(block, root, "m_LocalScale.y", fit.Scale[1]);
                    SetRootValue(block, root, "m_LocalScale.z", fit.Scale[2]);
                    block.WriteTo(doc, nl);
                }
                else if (doc.ClassId == UnityClass.GameObject)
                {
                    SceneDocument transform = TransformIn(doc, byId);
                    if (transform == null)
                    {
                        Skip("fit of " + FitName(entry.Key) + ": the object has no transform, so it was not rescaled");
                        continue;
                    }
                    transform.SetField("m_LocalScale", ScaleField(fit.Scale, nl));
                }
                else
                {
                    Skip("fit of " + FitName(entry.Key) + ": not a game object or prefab instance, so it was not rescaled");
                    continue;
                }
                fitted.Add(entry.Key);
            }
        }

        /// <summary>Sets a root override. If the instance has none yet, it is made from a copy of the root's position entry.</summary>
        static void SetRootValue(PrefabBlock block, string root, string path, double value)
        {
            int at = block.Mods.FindIndex(e => e.Target == root && e.Path == path);
            if (at >= 0)
            {
                block.Mods[at] = WithValue(block.Mods[at], value);
                return;
            }
            ModEntry template = block.Mods.First(e => e.Target == root && e.Path == "m_LocalPosition.x");
            block.Mods.Add(EntryLike(template, path, value));
        }

        static ModEntry EntryLike(ModEntry template, string path, double value)
        {
            int start = template.Text.IndexOf("      propertyPath:", StringComparison.Ordinal);
            int end = SceneDocument.NextLine(template.Text, start);
            string lineEnd = template.Text.Substring(start, end - start).EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            string text = template.Text.Substring(0, start) + "      propertyPath: " + path + lineEnd + template.Text.Substring(end);
            return WithValue(new ModEntry { Text = text, Target = template.Target, Path = path, Value = template.Value, ObjectReference = template.ObjectReference }, value);
        }

        static string ScaleField(double[] scale, string newline)
        {
            return "  m_LocalScale: {x: " + Yaml.Number(scale[0]) + ", y: " + Yaml.Number(scale[1]) + ", z: " + Yaml.Number(scale[2]) + "}" + newline;
        }

        static string RotationField(double[] q, string newline)
        {
            return "  m_LocalRotation: {x: " + Yaml.Number(q[0]) + ", y: " + Yaml.Number(q[1]) + ", z: " + Yaml.Number(q[2]) + ", w: " + Yaml.Number(q[3]) + "}" + newline;
        }

        // ---------------------------------------------------------------- replacing and reshaping base scene objects

        static bool WrongLength(double[] v, int n)
        {
            return v != null && v.Length != n;
        }

        /// <summary>Null when the numbers are usable; otherwise what is wrong with them.</summary>
        static string BadNumbers(double[] position, double[] rotation, double[] scale)
        {
            if (WrongLength(position, 3)) return "position needs three numbers (x, y, z)";
            if (WrongLength(rotation, 4)) return "rotation needs four numbers (x, y, z, w)";
            if (WrongLength(scale, 3)) return "scale needs three numbers (x, y, z)";
            if (NotFinite(position)) return "position has a number that is not finite (NaN or infinity)";
            if (NotFinite(rotation)) return "rotation has a number that is not finite (NaN or infinity)";
            if (NotFinite(scale)) return "scale has a number that is not finite (NaN or infinity)";
            return null;
        }

        static bool NotFinite(double[] v)
        {
            if (v == null) return false;
            foreach (double d in v)
                if (double.IsNaN(d) || double.IsInfinity(d)) return true;
            return false;
        }

        /// <summary>
        /// Writes a name into YAML the way Unity does: plain unless that would read back as something else, then in single
        /// quotes with any quote doubled.
        /// </summary>
        static string YamlScalar(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var flat = new StringBuilder(value.Length);
            foreach (char c in value) flat.Append(c < ' ' ? ' ' : c);
            string v = flat.ToString();

            string lower = v.ToLowerInvariant();
            bool word = lower == "true" || lower == "false" || lower == "yes" || lower == "no" || lower == "on" || lower == "off"
                || lower == "y" || lower == "n" || lower == "null" || lower == "~" || lower == ".inf" || lower == ".nan";
            bool number = double.TryParse(v.Replace("_", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double ignored)
                || lower.StartsWith("0x", StringComparison.Ordinal);
            bool quote = word || number || v != v.Trim() || "-?:,[]{}#&*!|>'\"%@`".IndexOf(v[0]) >= 0
                || v.Contains(": ") || v.Contains(" #") || v.EndsWith(":", StringComparison.Ordinal);
            return quote ? "'" + v.Replace("'", "''") + "'" : v;
        }

        /// <summary>A base object that can be swapped, resized or copied: a plain GameObject with its parts, or a PrefabInstance with its stripped documents.</summary>
        sealed class BaseThing
        {
            public SceneDocument Main;

            /// <summary>Plain objects only.</summary>
            public SceneDocument Transform;

            /// <summary>Prefab instances only.</summary>
            public PrefabBlock Block;

            /// <summary>Everything that goes if the object is removed.</summary>
            public readonly List<SceneDocument> Docs = new List<SceneDocument>();

            /// <summary>IDs that belong to the object, so references from them do not count.</summary>
            public readonly HashSet<long> Own = new HashSet<long>();

            /// <summary>IDs that a parent's child list or the scene root list may carry for this object.</summary>
            public readonly List<long> Listed = new List<long>();

            public long Parent;

            public bool IsInstance { get { return Main.ClassId == UnityClass.PrefabInstance; } }
        }

        BaseThing FindBaseThing(long id, Dictionary<long, SceneDocument> byId)
        {
            if (!byId.TryGetValue(id, out SceneDocument main) || main.Stripped) return null;
            var thing = new BaseThing { Main = main };

            if (main.ClassId == UnityClass.GameObject)
            {
                thing.Transform = TransformIn(main, byId);
                if (thing.Transform == null) return thing;
                thing.Parent = Yaml.RefOf(thing.Transform, "m_Father");
                thing.Docs.Add(main);
                thing.Own.Add(main.FileId);
                foreach (long c in SceneIndex.ComponentsOf(main))
                {
                    thing.Own.Add(c);
                    if (byId.TryGetValue(c, out SceneDocument comp) && Yaml.RefOf(comp, "m_GameObject") == main.FileId) thing.Docs.Add(comp);
                }
                thing.Listed.Add(thing.Transform.FileId);
                return thing;
            }

            if (main.ClassId == UnityClass.PrefabInstance)
            {
                thing.Block = PrefabBlock.Parse(main);
                thing.Parent = thing.Block == null ? 0 : thing.Block.TransformParent;
                thing.Docs.Add(main);
                thing.Own.Add(main.FileId);
                thing.Listed.Add(main.FileId);
                foreach (SceneDocument s in baseIndex.StrippedOf(main.FileId))
                {
                    if (!byId.TryGetValue(s.FileId, out SceneDocument current)) continue;
                    thing.Docs.Add(current);
                    thing.Own.Add(s.FileId);
                    if (UnityClass.IsTransform(s.ClassId)) thing.Listed.Add(s.FileId);
                }
                return thing;
            }
            return null;
        }

        string BaseName(long id)
        {
            return baseScene.ById.TryGetValue(id, out SceneDocument d) ? Describe(baseIndex, d) : "object " + id;
        }

        /// <summary>
        /// Swaps base walls for copies of one of the other scene's wall pieces. A wall that anything else points at, or
        /// that does more than be a wall, is left alone, because removing it would leave that link empty or lose its job.
        /// </summary>
        void ApplyWallSwaps(List<SceneDocument> built, Dictionary<long, SceneDocument> byId, HierarchyFix hierarchy, string nl)
        {
            if (options.WallSwaps.Count == 0) return;
            Dictionary<long, List<long>> referrers = ReferrersOf(byId);

            foreach (WallSwap swap in options.WallSwaps)
            {
                if (swap == null) continue;
                BaseThing wall = FindBaseThing(swap.BaseWall, byId);
                if (wall == null)
                {
                    Refuse(swap.BaseWall, "object " + swap.BaseWall, "not a game object or prefab instance in the base scene");
                    continue;
                }
                string wallName = BaseName(swap.BaseWall);

                if (!wall.IsInstance && wall.Transform == null)
                {
                    Refuse(swap.BaseWall, wallName, "no transform");
                    continue;
                }

                string numbers = BadNumbers(swap.Position, swap.Rotation, swap.Scale);
                if (numbers != null)
                {
                    Refuse(swap.BaseWall, wallName, numbers);
                    continue;
                }

                string refusal = WallRefusal(wall, byId);
                if (refusal != null)
                {
                    Refuse(swap.BaseWall, wallName, refusal);
                    continue;
                }

                if (IsReferencedElsewhere(wall.Own, wall.Parent, byId, referrers))
                {
                    keptWallNotes.Add(wallName);
                    result.WallsKept.Add(swap.BaseWall);
                    continue;
                }

                SceneDocument copy = KitCopy(swap, nl, out string problem, out string warning);
                if (copy == null)
                {
                    Refuse(swap.BaseWall, wallName, problem);
                    continue;
                }

                // Take the old wall out of everything that listed it.
                foreach (long listed in wall.Listed)
                {
                    if (wall.Parent == 0) hierarchy.RemoveRoot(listed);
                    else hierarchy.RemoveChild(wall.Parent, listed);
                }
                foreach (SceneDocument d in wall.Docs)
                {
                    foreach (long id in Yaml.RefsOf(d.Text))
                        if (byId.TryGetValue(id, out SceneDocument target) && target.ClassId == UnityClass.Mesh && !target.Stripped) meshCandidates.Add(id);
                }
                foreach (SceneDocument d in wall.Docs) Remove(built, byId, d);

                InsertBeforeRoots(built, copy);
                byId[copy.FileId] = copy;
                hierarchy.AddRoot(copy.FileId);

                long placed = wall.IsInstance ? wall.Main.FileId : wall.Transform.FileId;
                replacedWallNotes.Add(wallName + " at " + baseIndex.WorldOf(placed).P + " is now " + swap.Name + (warning == null ? "" : " (" + warning + ")"));
                result.WallsReplaced++;
            }
        }

        /// <summary>A swap that was not made: it goes in the swap section of the report, in the skipped notes and in WallsRefused.</summary>
        void Refuse(long baseWall, string wallName, string reason)
        {
            string note = "skipped: " + wallName + " (" + reason + ")";
            replacedWallNotes.Add(note);
            Skip("wall swap " + note);
            result.WallsRefused.Add(baseWall);
        }

        /// <summary>Why a wall must not be swapped even though nothing points at it, or null if it is only a wall.</summary>
        string WallRefusal(BaseThing wall, Dictionary<long, SceneDocument> byId)
        {
            if (wall.IsInstance)
            {
                if (wall.Block == null) return "its prefab data could not be read";
                if (HasEntries(wall.Block.SubText("m_AddedComponents")) || HasEntries(wall.Block.SubText("m_AddedGameObjects")))
                    return "parts were added to this prefab instance in the scene";
                foreach (ModEntry e in wall.Block.Mods)
                    if (!IsWallOverride(e.Path))
                        return "the prefab instance overrides " + (e.Path ?? "").Trim('\'') + ", which is more than a wall's shape, place and look";
            }
            else
            {
                if (wall.Main.Find("m_IsActive")?.Value == "0") return "the object is switched off";
                string layer = wall.Main.Find("m_Layer")?.Value;
                if (layer != null && layer != "0") return "the object is on layer " + layer + ", not the default layer";
                string tag = wall.Main.Find("m_TagString")?.Value;
                if (tag != null && tag != "Untagged") return "the object has the tag " + tag;
                foreach (long c in SceneIndex.ComponentsOf(wall.Main))
                {
                    if (!byId.TryGetValue(c, out SceneDocument comp)) continue;
                    if (comp.ClassId == UnityClass.MonoBehaviour)
                    {
                        string guid = Yaml.GuidOf(comp.Find("m_Script")?.Text);
                        if (guid.Length == 0 || !options.AllowedWallScripts.Any(g => string.Equals(g, guid, StringComparison.OrdinalIgnoreCase)))
                            return "it has a script that is not on the allowed wall script list (" + (guid.Length == 0 ? "missing script" : guid) + ")";
                    }
                    else if (!WallClasses.Contains(comp.ClassId))
                    {
                        return "it has a " + comp.RootKey + " component, which is more than a wall";
                    }
                }
            }
            return AncestorRefusal(wall.Parent, byId);
        }

        // The properties a wall instance may override and still be only a wall: its name, place, look and geometry, including
        // the ProBuilder data that describes its shape. Anything else (layer, active state, trigger, physics material...) may matter to the game.
        static readonly HashSet<string> WallOverrideHeads = new HashSet<string>
        {
            "m_Name", "m_LocalPosition", "m_LocalRotation", "m_LocalScale", "m_LocalEulerAnglesHint", "m_Materials", "m_Mesh", "m_VersionIndex",
            "m_Positions", "m_Faces", "m_SharedVertices", "m_SharedTextures", "m_Textures0", "m_Textures1", "m_Textures2", "m_Textures3",
            "m_Tangents", "m_Normals", "m_Colors", "m_SelectedVertices", "m_SelectedFaces", "m_SelectedEdges",
            "m_Rotation", "m_Size", "m_Center", "m_ShapeBox", "m_Enabled",
        };

        static bool IsWallOverride(string propertyPath)
        {
            if (propertyPath == null) return false;
            string path = propertyPath.Trim().Trim('\'');
            int end = path.IndexOfAny(new[] { '.', '[' });
            return WallOverrideHeads.Contains(end < 0 ? path : path.Substring(0, end));
        }

        static bool IsGameplayClass(int classId)
        {
            return classId == UnityClass.MonoBehaviour || classId == 95 || classId == 54; // Animator, Rigidbody
        }

        /// <summary>A script, animator or rigidbody on a parent can move or react to the wall, so swapping it could change how the game plays.</summary>
        string AncestorRefusal(long start, Dictionary<long, SceneDocument> byId)
        {
            var seen = new HashSet<long>();
            long id = start;
            while (id != 0 && seen.Add(id) && byId.TryGetValue(id, out SceneDocument t))
            {
                if (t.Stripped)
                {
                    long instanceId = Yaml.RefOf(t, "m_PrefabInstance");
                    foreach (SceneDocument s in baseIndex.StrippedOf(instanceId))
                        if (IsGameplayClass(s.ClassId)) return "it sits under a prefab with a " + s.RootKey + " component";
                    PrefabBlock b = byId.TryGetValue(instanceId, out SceneDocument instance) ? PrefabBlock.Parse(instance) : null;
                    id = b == null ? 0 : b.TransformParent;
                    continue;
                }

                if (byId.TryGetValue(Yaml.RefOf(t, "m_GameObject"), out SceneDocument go))
                    foreach (long c in SceneIndex.ComponentsOf(go))
                        if (byId.TryGetValue(c, out SceneDocument comp) && IsGameplayClass(comp.ClassId))
                            return "its parent " + baseIndex.NameOf(go) + " has a " + comp.RootKey + " component";
                id = Yaml.RefOf(t, "m_Father");
            }
            return null;
        }

        /// <summary>Which documents mention each ID, so a wall's other users can be found without scanning the scene every time.</summary>
        static Dictionary<long, List<long>> ReferrersOf(Dictionary<long, SceneDocument> byId)
        {
            var referrers = new Dictionary<long, List<long>>();
            foreach (SceneDocument d in byId.Values)
                foreach (long id in new HashSet<long>(Yaml.RefsOf(d.Text)))
                {
                    if (!referrers.TryGetValue(id, out List<long> list)) referrers[id] = list = new List<long>();
                    list.Add(d.FileId);
                }
            return referrers;
        }

        /// <summary>
        /// True if anything but the wall's own documents, its parent's child list or the scene root list points at the wall.
        /// For a prefab instance, "own" holds the instance and every stripped document of it.
        /// </summary>
        static bool IsReferencedElsewhere(HashSet<long> own, long father, Dictionary<long, SceneDocument> byId, Dictionary<long, List<long>> referrers)
        {
            foreach (long id in own)
            {
                if (!referrers.TryGetValue(id, out List<long> users)) continue;
                foreach (long user in users)
                {
                    if (own.Contains(user) || !byId.TryGetValue(user, out SceneDocument d) || d.ClassId == UnityClass.SceneRoots) continue;
                    if (user != father) return true;

                    // The parent may list the wall as a child, and nothing else.
                    foreach (DocField f in d.Fields)
                        if (f.Name != "m_Children" && Yaml.RefsOf(f.Text).Any(own.Contains)) return true;
                }
            }
            return false;
        }

        /// <summary>A copy of the other scene's wall piece for the base scene: a root object with its own place, size and name.</summary>
        SceneDocument KitCopy(WallSwap swap, string nl, out string problem, out string warning)
        {
            problem = null;
            warning = null;
            if (!other.ById.TryGetValue(swap.KitInstance, out SceneDocument kit) || kit.ClassId != UnityClass.PrefabInstance || kit.Stripped)
            {
                problem = "the wall piece " + swap.KitInstance + " is not a prefab in the other scene";
                return null;
            }
            SceneDocument copy = CopyInstance(kit, otherIndex, swap.Name, swap.Position, swap.Rotation, swap.Scale, false, nl, out problem, out warning);
            if (copy == null) return null;

            // The copy is the kit as its prefab makes it: a piece in the other scene may have parts removed (end posts it shares
            // with the piece next to it) or changed, and a wall standing on its own needs all of them.
            PrefabBlock block = PrefabBlock.Parse(copy);
            string root = SceneIndex.RootTarget(block);
            block.SetSub("m_RemovedGameObjects", "    m_RemovedGameObjects: []" + nl);
            block.SetSub("m_RemovedComponents", "    m_RemovedComponents: []" + nl);
            block.Mods.RemoveAll(e => e.Target != root && e.Path != "m_Name");
            block.WriteTo(copy, nl);
            return copy;
        }

        /// <summary>
        /// A copy of a prefab instance as a root of the base scene, under a fresh ID. Overrides that point at objects of the
        /// scene it came from are dropped, as are parts added to it. With keepMeshes, an override that points at a mesh
        /// embedded in the scene stays, so the copy shares that mesh with the original.
        /// </summary>
        SceneDocument CopyInstance(SceneDocument source, SceneIndex index, string name, double[] position, double[] rotation, double[] scale,
            bool keepMeshes, string nl, out string problem, out string warning)
        {
            problem = null;
            warning = null;
            SceneDocument copy = source.WithText(source.Text);
            PrefabBlock block = PrefabBlock.Parse(copy);
            string root = block == null ? null : SceneIndex.RootTarget(block);
            if (root == null)
            {
                problem = "the prefab instance has no place stored";
                return null;
            }

            // The stored place is relative to the parent, and the copy has none, so the world values are needed.
            if (block.TransformParent != 0)
            {
                Pose world = index.WorldOf(source.FileId);
                if (position == null) position = new[] { world.P.X, world.P.Y, world.P.Z };
                if (rotation == null) rotation = new[] { world.Qx, world.Qy, world.Qz, world.Qw };
                if (scale == null) scale = new[] { world.S.X, world.S.Y, world.S.Z };
            }

            block.SetSub("m_TransformParent", "    m_TransformParent: {fileID: 0}" + nl);
            block.SetSub("m_AddedGameObjects", "    m_AddedGameObjects: []" + nl);
            block.SetSub("m_AddedComponents", "    m_AddedComponents: []" + nl);

            // Overrides that point at objects of the original scene would point at nothing here.
            block.Mods.RemoveAll(e => Yaml.RefsOf(e.ObjectReference).Any(id => id != 0 && !(keepMeshes && IsEmbeddedMeshOverride(e, id))));

            if (position != null)
            {
                SetRootValue(block, root, "m_LocalPosition.x", position[0]);
                SetRootValue(block, root, "m_LocalPosition.y", position[1]);
                SetRootValue(block, root, "m_LocalPosition.z", position[2]);
            }
            if (rotation != null)
            {
                // The editor's rotation hint would disagree with the new rotation, so it goes. Unity works it out again.
                block.Mods.RemoveAll(e => e.Target == root && e.Path.StartsWith("m_LocalEulerAnglesHint", StringComparison.Ordinal));
                SetRootValue(block, root, "m_LocalRotation.x", rotation[0]);
                SetRootValue(block, root, "m_LocalRotation.y", rotation[1]);
                SetRootValue(block, root, "m_LocalRotation.z", rotation[2]);
                SetRootValue(block, root, "m_LocalRotation.w", rotation[3]);
            }
            if (scale != null)
            {
                SetRootValue(block, root, "m_LocalScale.x", scale[0]);
                SetRootValue(block, root, "m_LocalScale.y", scale[1]);
                SetRootValue(block, root, "m_LocalScale.z", scale[2]);
            }
            // The name belongs to the prefab's top object, which is a different target from the transform. Only an existing entry can be renamed.
            if (name != null)
            {
                int at = NameOverrideIndex(block, index, source.FileId);
                if (at >= 0) block.Mods[at] = WithRawValue(block.Mods[at], YamlScalar(name));
                else warning = "the prefab has no name override, so the copy keeps the prefab's own name";
            }

            block.WriteTo(copy, nl);
            return copy.WithId(FreshId());
        }

        /// <summary>
        /// The m_Name override to rename. With several, the one on the object the scene keeps a stripped GameObject for is taken,
        /// since that is where parts are added to the prefab's top object. Otherwise the first.
        /// </summary>
        static int NameOverrideIndex(PrefabBlock block, SceneIndex index, long instanceId)
        {
            var names = new List<int>();
            for (int i = 0; i < block.Mods.Count; i++)
                if (block.Mods[i].Path == "m_Name") names.Add(i);
            if (names.Count <= 1) return names.Count == 0 ? -1 : names[0];

            var owned = new List<int>();
            foreach (SceneDocument s in index.StrippedOf(instanceId))
            {
                if (s.ClassId != UnityClass.GameObject) continue;
                string source = s.Find("m_CorrespondingSourceObject")?.Value;
                foreach (int i in names)
                    if (block.Mods[i].Target == source && !owned.Contains(i)) owned.Add(i);
            }
            return owned.Count == 1 ? owned[0] : names[0];
        }

        bool IsEmbeddedMeshOverride(ModEntry e, long id)
        {
            return e.Path == "m_Mesh" && baseScene.ById.TryGetValue(id, out SceneDocument d) && d.ClassId == UnityClass.Mesh && !d.Stripped;
        }

        static void InsertBeforeRoots(List<SceneDocument> built, SceneDocument doc)
        {
            int at = built.FindIndex(d => d.ClassId == UnityClass.SceneRoots);
            built.Insert(at < 0 ? built.Count : at, doc);
        }

        static void Remove(List<SceneDocument> built, Dictionary<long, SceneDocument> byId, SceneDocument doc)
        {
            built.Remove(doc);
            byId.Remove(doc.FileId);
        }

        /// <summary>Removes embedded meshes that only the removed walls used. A mesh that a copy or any other object still points at stays.</summary>
        void RemoveOrphanMeshes(List<SceneDocument> built, Dictionary<long, SceneDocument> byId)
        {
            if (meshCandidates.Count == 0) return;
            var used = new HashSet<long>();
            foreach (SceneDocument d in byId.Values)
                foreach (long id in Yaml.RefsOf(d.Text))
                    if (meshCandidates.Contains(id)) used.Add(id);
            foreach (long id in meshCandidates.OrderBy(i => i))
                if (!used.Contains(id) && byId.TryGetValue(id, out SceneDocument mesh)) Remove(built, byId, mesh);
        }

        /// <summary>Moves and rescales base scene objects, such as a wall that has to reach a new ceiling.</summary>
        void ApplyBaseResizes(Dictionary<long, SceneDocument> byId, string nl)
        {
            foreach (BaseResize resize in options.BaseResizes)
            {
                if (resize == null) continue;
                string label = "resize of " + BaseName(resize.BaseObject);
                string numbers = BadNumbers(resize.Position, null, resize.Scale);
                if (numbers != null)
                {
                    Skip(label + ": " + numbers);
                    continue;
                }

                BaseThing thing = FindBaseThing(resize.BaseObject, byId);
                if (thing == null)
                {
                    Skip(label + ": not a game object or prefab instance in the base scene");
                    continue;
                }

                if (thing.IsInstance)
                {
                    string root = thing.Block == null ? null : SceneIndex.RootTarget(thing.Block);
                    if (root == null)
                    {
                        Skip(label + ": the prefab instance has no stored place");
                        continue;
                    }
                    if (resize.Scale != null)
                    {
                        SetRootValue(thing.Block, root, "m_LocalScale.x", resize.Scale[0]);
                        SetRootValue(thing.Block, root, "m_LocalScale.y", resize.Scale[1]);
                        SetRootValue(thing.Block, root, "m_LocalScale.z", resize.Scale[2]);
                    }
                    if (resize.Position != null)
                    {
                        V3 local = baseIndex.WorldOf(thing.Parent).ToLocal(V3.From(resize.Position));
                        SetRootValue(thing.Block, root, "m_LocalPosition.x", local.X);
                        SetRootValue(thing.Block, root, "m_LocalPosition.y", local.Y);
                        SetRootValue(thing.Block, root, "m_LocalPosition.z", local.Z);
                    }
                    thing.Block.WriteTo(thing.Main, nl);
                    continue;
                }

                if (thing.Transform == null)
                {
                    Skip(label + ": the object has no transform");
                    continue;
                }
                if (resize.Scale != null) thing.Transform.SetField("m_LocalScale", ScaleField(resize.Scale, nl));
                if (resize.Position != null)
                {
                    V3 local = baseIndex.WorldOf(thing.Parent).ToLocal(V3.From(resize.Position));
                    thing.Transform.SetField("m_LocalPosition", PositionField(local, nl));
                }
            }
        }

        /// <summary>
        /// Adds a bare copy of a base object as a root object. A GameObject is copied with its mesh, renderer and colliders, no
        /// scripts, no children. A prefab instance is copied like a wall piece. It is copied from the base scene as it was, so it
        /// works even if a swap has removed the original.
        /// </summary>
        void AddPlainStrips(List<SceneDocument> built, Dictionary<long, SceneDocument> byId, HierarchyFix hierarchy, string nl)
        {
            foreach (PlainStrip strip in options.PlainStrips)
            {
                if (strip == null) continue;
                string label = "strip " + (strip.Name ?? "") + " copied from " + BaseName(strip.CopyOf);
                string numbers = BadNumbers(strip.Position, null, strip.Scale);
                if (numbers != null)
                {
                    Skip(label + ": " + numbers);
                    continue;
                }
                if (!baseScene.ById.TryGetValue(strip.CopyOf, out SceneDocument go) || go.Stripped
                    || (go.ClassId != UnityClass.GameObject && go.ClassId != UnityClass.PrefabInstance))
                {
                    Skip(label + ": not a game object or prefab instance in the base scene");
                    continue;
                }

                if (go.ClassId == UnityClass.PrefabInstance)
                {
                    SceneDocument instanceCopy = CopyInstance(go, baseIndex, strip.Name, strip.Position, null, strip.Scale, true, nl, out string problem, out string warning);
                    if (instanceCopy == null)
                    {
                        Skip(label + ": " + problem);
                        continue;
                    }
                    if (warning != null) Skip(label + " was made, but " + warning);
                    InsertBeforeRoots(built, instanceCopy);
                    byId[instanceCopy.FileId] = instanceCopy;
                    hierarchy.AddRoot(instanceCopy.FileId);
                    continue;
                }

                SceneDocument sourceTransform = baseIndex.TransformOf(go);
                if (sourceTransform == null || sourceTransform.Stripped)
                {
                    Skip(label + ": the object has no transform of its own");
                    continue;
                }
                if (sourceTransform.ClassId != UnityClass.Transform)
                {
                    Skip(label + ": a UI object (RectTransform) cannot be copied as a strip");
                    continue;
                }

                var parts = new List<SceneDocument>();
                foreach (long c in SceneIndex.ComponentsOf(go))
                    if (baseScene.ById.TryGetValue(c, out SceneDocument comp) && !comp.Stripped && StripClasses.Contains(comp.ClassId)) parts.Add(comp);

                var ids = new Dictionary<long, long> { { go.FileId, FreshId() } };
                foreach (SceneDocument part in parts) ids[part.FileId] = FreshId();

                var made = new List<SceneDocument>();
                SceneDocument newGo = go.WithText(Yaml.Remap(go.Text, ids)).WithId(ids[go.FileId]);
                Unlink(newGo, nl);
                var list = new StringBuilder("  m_Component:" + nl);
                foreach (SceneDocument part in parts) list.Append("  - component: {fileID: ").Append(ids[part.FileId]).Append('}').Append(nl);
                newGo.SetField("m_Component", list.ToString());
                if (strip.Name != null) newGo.SetField("m_Name", "  m_Name: " + YamlScalar(strip.Name) + nl);
                made.Add(newGo);

                foreach (SceneDocument part in parts)
                {
                    SceneDocument placed = part.WithText(Yaml.Remap(part.Text, ids)).WithId(ids[part.FileId]);
                    Unlink(placed, nl);
                    if (part.ClassId == 4)
                    {
                        placed.SetField("m_Father", "  m_Father: {fileID: 0}" + nl);
                        placed.SetField("m_Children", "  m_Children: []" + nl);
                        bool parented = Yaml.RefOf(part, "m_Father") != 0;
                        Pose world = parented ? baseIndex.WorldOf(part.FileId) : Pose.Identity;
                        if (parented)
                        {
                            // Under a parent, the stored values are relative to it. The copy is a root, so it needs the world ones.
                            placed.SetField("m_LocalRotation", RotationField(new[] { world.Qx, world.Qy, world.Qz, world.Qw }, nl));
                        }
                        if (strip.Position != null) placed.SetField("m_LocalPosition", PositionField(V3.From(strip.Position), nl));
                        else if (parented) placed.SetField("m_LocalPosition", PositionField(world.P, nl));
                        if (strip.Scale != null) placed.SetField("m_LocalScale", ScaleField(strip.Scale, nl));
                        else if (parented) placed.SetField("m_LocalScale", ScaleField(new[] { world.S.X, world.S.Y, world.S.Z }, nl));
                    }
                    else if (placed.Find("m_LightmapIndex") != null)
                    {
                        placed.SetField("m_LightmapIndex", "  m_LightmapIndex: 65535" + nl);
                    }
                    made.Add(placed);
                }

                foreach (SceneDocument d in made)
                {
                    InsertBeforeRoots(built, d);
                    byId[d.FileId] = d;
                }
                hierarchy.AddRoot(ids[sourceTransform.FileId]);
            }
        }

        /// <summary>
        /// Switches off the mesh renderer of base scene objects. The colliders stay, so the object is still solid. On a prefab
        /// instance this is an override of the renderer's m_Enabled.
        /// </summary>
        void HideBaseRenderers(Dictionary<long, SceneDocument> byId, string nl)
        {
            foreach (HideRenderer hide in options.HideRenderers)
            {
                if (hide == null) continue;
                string label = "hiding the renderer of " + BaseName(hide.BaseObject);
                if (!byId.TryGetValue(hide.BaseObject, out SceneDocument go) || go.Stripped)
                {
                    Skip(label + ": no such object in the base scene");
                    continue;
                }

                if (go.ClassId == UnityClass.GameObject)
                {
                    bool found = false;
                    foreach (long c in SceneIndex.ComponentsOf(go))
                        if (byId.TryGetValue(c, out SceneDocument comp) && comp.ClassId == 23)
                        {
                            comp.SetField("m_Enabled", "  m_Enabled: 0" + nl);
                            found = true;
                        }
                    if (!found) Skip(label + ": it has no mesh renderer");
                }
                else if (go.ClassId == UnityClass.PrefabInstance)
                {
                    string target = hide.RendererTarget == null ? "" : hide.RendererTarget.Trim();
                    if (target.Length == 0)
                    {
                        Skip(label + ": a prefab instance needs the renderer's target inside the prefab");
                        continue;
                    }
                    if (!RendererTargetPattern.IsMatch(target))
                    {
                        Skip(label + ": the renderer target \"" + target + "\" is not of the form {fileID: N, guid: 32 hex digits, type: 3}");
                        continue;
                    }
                    PrefabBlock block = PrefabBlock.Parse(go);
                    if (block == null)
                    {
                        Skip(label + ": the prefab data could not be read");
                        continue;
                    }
                    ModEntry entry = NewEntry(target, "m_Enabled", "0", nl);
                    int at = block.Mods.FindIndex(e => e.Target == target && e.Path == "m_Enabled");
                    if (at >= 0) block.Mods[at] = entry;
                    else block.Mods.Add(entry);
                    block.WriteTo(go, nl);
                }
                else
                {
                    Skip(label + ": not a game object or prefab instance");
                }
            }
        }

        /// <summary>A copy of a plain object belongs to no prefab, even if the original was part of one.</summary>
        static void Unlink(SceneDocument doc, string nl)
        {
            if (doc.Find("m_PrefabInstance") != null) doc.SetField("m_PrefabInstance", "  m_PrefabInstance: {fileID: 0}" + nl);
            if (doc.Find("m_PrefabAsset") != null) doc.SetField("m_PrefabAsset", "  m_PrefabAsset: {fileID: 0}" + nl);
        }

        static readonly System.Text.RegularExpressions.Regex RendererTargetPattern =
            new System.Text.RegularExpressions.Regex(@"^\{fileID: -?\d+, guid: [0-9a-f]{32}, type: 3\}$", System.Text.RegularExpressions.RegexOptions.Compiled);

        static ModEntry NewEntry(string target, string path, string value, string nl)
        {
            string text = "    - target: " + target + nl + "      propertyPath: " + path + nl + "      value: " + value + nl + "      objectReference: {fileID: 0}" + nl;
            return new ModEntry { Text = text, Target = target, Path = path, Value = value, ObjectReference = "{fileID: 0}" };
        }

        Pose ParentPose(long parentInMergedScene)
        {
            // A parent is either a base object, already in the base layout, or an added holder, which stays where it was.
            if (parentInMergedScene == 0) return Pose.Identity;
            if (baseScene.ById.ContainsKey(parentInMergedScene) && pairedBase.Contains(parentInMergedScene)) return baseIndex.WorldOf(parentInMergedScene);
            foreach (KeyValuePair<long, long> entry in map)
                if (entry.Value == parentInMergedScene) return otherIndex.WorldOf(entry.Key);
            return other.ById.ContainsKey(parentInMergedScene) ? otherIndex.WorldOf(parentInMergedScene) : baseIndex.WorldOf(parentInMergedScene);
        }

        static ModEntry WithValue(ModEntry e, double value)
        {
            return WithRawValue(e, Yaml.Number(value));
        }

        static ModEntry WithRawValue(ModEntry e, string value)
        {
            int start = e.Text.IndexOf("      value:", StringComparison.Ordinal);
            int end = SceneDocument.NextLine(e.Text, start);
            string lineEnd = e.Text.Substring(start, end - start).EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            string text = e.Text.Substring(0, start) + "      value: " + value + lineEnd + e.Text.Substring(end);
            return new ModEntry { Text = text, Target = e.Target, Path = e.Path, Value = value, ObjectReference = e.ObjectReference };
        }

        int Validate(SceneFile merged)
        {
            HashSet<string> known = SceneValidator.Check(baseScene);
            foreach (string issue in SceneValidator.Check(other)) known.Add(RemapIssue(issue));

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

        // ---------------------------------------------------------------- report

        string BuildReport()
        {
            var sb = new StringBuilder();
            string nl = Environment.NewLine;
            sb.Append("Scene merge report").Append(nl);
            sb.Append("Base scene:  ").Append(baseScene.SourceName).Append(nl);
            sb.Append("Other scene: ").Append(other.SourceName).Append(nl);
            sb.Append("Lighting, skybox and fog from: ").Append(options.UseOtherLighting ? "other scene" : "base scene").Append(nl);
            sb.Append(result.NeedsRebake ? "This scene has baked lighting or a baked NavMesh. Rebake it, because objects were added." : "Nothing in this scene is baked, so there is nothing to rebake.").Append(nl).Append(nl);

            sb.Append("Matched by ID: ").Append(result.MatchedById).Append(nl);
            sb.Append("Matched by kind and place: ").Append(result.MatchedByPlace).Append(nl);
            sb.Append("Objects added: ").Append(result.ObjectsAdded).Append(nl);
            sb.Append("  of those, moved with their room: ").Append(result.ObjectsMovedWithRoom).Append(nl);
            sb.Append("Objects left out: ").Append(result.LeftOut.Count).Append(nl);
            sb.Append("Components added to shared objects: ").Append(result.ComponentsAdded).Append(nl);
            sb.Append("Settings taken from the other scene: ").Append(result.SettingsFromOther).Append(nl);
            sb.Append("Settings kept from the base scene: ").Append(result.SettingsKeptFromBase).Append(nl);
            sb.Append("Problems already in the input scenes (not caused by this merge): ").Append(result.ExistingProblems).Append(nl);
            if (options.FixNotes.Count > 0) Section(sb, "Automatic fixes and final checks", options.FixNotes);

            Section(sb, "Room moves found", result.RoomMoves.Select(m => "shift " + m.Shift + ": " + m.ObjectsLinedUp + " objects lined up, " + m.DressingMoved + " added objects moved with it"));
            if (options.RoomNotes.Count > 0 || result.RoomsFitted > 0)
                Section(sb, "Rooms fitted", new[] { result.RoomsFitted + " objects fitted to their room" }.Concat(options.RoomNotes));
            if (options.WallSwaps.Count > 0)
            {
                Section(sb, "Base walls replaced or refused", replacedWallNotes);
                Section(sb, "Walls kept because something refers to them", keptWallNotes);
            }
            if (skipNotes.Count > 0) Section(sb, "Skipped changes", skipNotes);
            foreach (LeftOutReason reason in Enum.GetValues(typeof(LeftOutReason)))
            {
                // Only a merge with a wall kit has this kind, so other reports stay as they were.
                if (reason == LeftOutReason.ReplacedBaseWall && !result.LeftOut.Any(o => o.Reason == reason)) continue;
                Section(sb, "Left out: " + LeftOutText.For(reason), LeftOutLines(reason));
            }
            Section(sb, "Added from the other scene", addedNames);
            Section(sb, "Matched by kind and place", matchedByPlaceNames);
            Section(sb, "Settings taken from the other scene", differences.Where(d => d.UseOther).Select(Line));
            Section(sb, "Settings kept from the base scene", differences.Where(d => !d.UseOther).Select(Line));
            Section(sb, "Parts removed inside a prefab differ between the scenes (the base scene's list was kept)", PrefabRemovalNotes());
            return sb.ToString();
        }

        IEnumerable<string> LeftOutLines(LeftOutReason reason)
        {
            return result.LeftOut.Where(o => o.Reason == reason).Select(o => o.Path + " at " + o.Position);
        }

        IEnumerable<string> PrefabRemovalNotes()
        {
            foreach (SceneDocument o in otherIndex.Instances)
            {
                if (!pairs.TryGetValue(o.FileId, out long baseId)) continue;
                SceneDocument b = baseScene.ById[baseId];
                PrefabBlock mine = baseIndex.BlockOf(b);
                PrefabBlock theirs = otherIndex.BlockOf(o);
                if (mine == null || theirs == null) continue;

                foreach (string list in new[] { "m_RemovedGameObjects", "m_RemovedComponents" })
                {
                    string baseText = mine.SubText(list);
                    string otherText = theirs.SubText(list);
                    if (baseText != otherText)
                        yield return ObjectPathOf(b) + ": " + list + " base removes " + CountEntries(baseText) + ", other removes " + CountEntries(otherText);
                }
            }
        }

        static int CountEntries(string subText)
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

        static string Short(string value)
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

        /// <summary>Keeps child lists and the scene root list in step with the merged parents.</summary>
        sealed class HierarchyFix
        {
            readonly SceneMerger owner;
            readonly Dictionary<long, SceneDocument> byId;
            readonly string nl;
            readonly SceneDocument roots;

            public HierarchyFix(SceneMerger owner, List<SceneDocument> built, Dictionary<long, SceneDocument> byId, string nl)
            {
                this.owner = owner;
                this.byId = byId;
                this.nl = nl;
                roots = built.FirstOrDefault(d => d.ClassId == UnityClass.SceneRoots);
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
                if (list == null || Yaml.RefsOf(list.Text).Contains(child)) return;
                p.SetField("m_Children", Yaml.AddListLine(list.Text, "  - {fileID: " + child + "}", nl));
            }

            public void AddRoot(long id)
            {
                if (roots == null) return;
                DocField list = roots.Find("m_Roots");
                if (list == null || Yaml.RefsOf(list.Text).Contains(id)) return;
                roots.SetField("m_Roots", Yaml.AddListLine(list.Text, "  - {fileID: " + id + "}", nl));
            }

            public void RemoveRoot(long id)
            {
                if (roots == null) return;
                DocField list = roots.Find("m_Roots");
                if (list != null) roots.SetField("m_Roots", Yaml.RemoveListRef(list.Text, id, nl));
            }

            public void RemoveChild(long parent, long child)
            {
                if (!byId.TryGetValue(parent, out SceneDocument p) || p.Stripped) return;
                DocField list = p.Find("m_Children");
                if (list != null) p.SetField("m_Children", Yaml.RemoveListRef(list.Text, child, nl));
            }

            long MapId(long otherId)
            {
                return owner.map.TryGetValue(otherId, out long to) ? to : otherId;
            }

            public void Apply(List<SceneDocument> added, List<SceneDocument> addedSource)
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
                    if (owner.other.ById.TryGetValue(otherParent, out SceneDocument otherParentDoc))
                        foreach (long child in Yaml.RefsOf(otherParentDoc.Find("m_Children")?.Text))
                            if (owner.other.ById.TryGetValue(child, out SceneDocument d) && d.Stripped && Yaml.RefOf(d, "m_PrefabInstance") == otherInstance)
                                AddChild(parent, MapId(child));
                }
            }
        }
    }
}
