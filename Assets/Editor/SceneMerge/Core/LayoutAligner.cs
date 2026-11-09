using System;
using System.Collections.Generic;
using System.Linq;

namespace OutOfScale.SceneMerge
{
    /// <summary>A GameObject or prefab instance treated as one thing: a wall, a carton, a lamp.</summary>
    internal sealed class SceneObject
    {
        public SceneDocument Doc;
        public long Id { get { return Doc.FileId; } }
        public string Kind;
        public V3 World;
        public long ParentTransform;
        public bool IsPrefab;
        public bool HasMesh;
        public bool HasLight;

        /// <summary>It has a script, so its children are parts of one working thing and not just things kept in a holder.</summary>
        public bool HasScript;

        /// <summary>Part of the player, a camera or the UI. These move for their own reasons, so they say nothing about rooms.</summary>
        public bool IsProtected;

        /// <summary>The objects under a plain holder with nothing of its own to show.</summary>
        public List<SceneObject> Children = new List<SceneObject>();

        public bool IsHolder { get { return !IsPrefab && !HasMesh && !HasLight && Children.Count > 0; } }
        public bool IsSolid { get { return IsPrefab || HasMesh; } }
    }

    /// <summary>The objects a scene is made of, top down. It stops at anything with its own mesh, light or prefab.</summary>
    internal sealed class SceneObjects
    {
        public readonly List<SceneObject> Top = new List<SceneObject>();
        public readonly List<SceneObject> All = new List<SceneObject>();

        public SceneObjects(SceneIndex index)
        {
            var childrenOf = new Dictionary<long, List<SceneDocument>>();
            void Add(long parent, SceneDocument d)
            {
                if (!childrenOf.TryGetValue(parent, out List<SceneDocument> list)) childrenOf[parent] = list = new List<SceneDocument>();
                list.Add(d);
            }

            foreach (SceneDocument go in index.GameObjects)
            {
                SceneDocument t = index.TransformOf(go);
                if (t != null) Add(Yaml.RefOf(t, "m_Father"), go);
            }
            foreach (SceneDocument instance in index.Instances)
            {
                PrefabBlock b = index.BlockOf(instance);
                if (b != null) Add(b.TransformParent, instance);
            }

            SceneObject Build(SceneDocument d, long parent)
            {
                SceneDocument transform = d.ClassId == UnityClass.PrefabInstance ? d : index.TransformOf(d);
                var o = new SceneObject
                {
                    Doc = d,
                    Kind = index.KindOf(d),
                    World = index.WorldOf(transform.FileId).P,
                    ParentTransform = parent,
                    IsPrefab = d.ClassId == UnityClass.PrefabInstance,
                };
                if (o.IsPrefab)
                {
                    o.IsProtected = index.IsProtected(parent);
                }
                else
                {
                    o.HasMesh = index.HasComponent(d, UnityClass.MeshFilter) || index.HasComponent(d, 137);
                    o.HasLight = index.HasComponent(d, UnityClass.Light);
                    o.HasScript = index.HasComponent(d, UnityClass.MonoBehaviour);
                    o.IsProtected = index.IsProtected(transform.FileId);
                }
                All.Add(o);

                if (!o.IsPrefab && !o.HasMesh && !o.HasLight && childrenOf.TryGetValue(transform.FileId, out List<SceneDocument> kids))
                    foreach (SceneDocument kid in kids) o.Children.Add(Build(kid, transform.FileId));
                return o;
            }

            if (childrenOf.TryGetValue(0, out List<SceneDocument> roots))
                foreach (SceneDocument d in roots) Top.Add(Build(d, 0));
        }
    }

    /// <summary>One shift that lines up part of the other scene with the base scene.</summary>
    internal sealed class Section
    {
        public V3 Shift;
        public readonly List<SceneObject> Members = new List<SceneObject>();
        public readonly List<KeyValuePair<SceneObject, SceneObject>> NewPairs = new List<KeyValuePair<SceneObject, SceneObject>>();
        public int DressingMoved;

    }

    /// <summary>
    /// Finds how rooms moved between the two scenes. Names can't be trusted, since "Wall (2)" in one scene may be a
    /// different wall from "Wall (2)" in the other. So each object votes for every shift that would put it on top of
    /// a base object of the same kind. A real room move collects many votes from different kinds of object, while a
    /// coincidence, such as walls on a repeating grid, collects few votes from one kind.
    /// </summary>
    internal sealed class LayoutAligner
    {
        /// <summary>How far from a lined-up object something can be and still count as part of its room.</summary>
        public const double RoomReach = 18;

        /// <summary>A hand-adjusted object can shift a little without its room having moved.</summary>
        const double BarelyMoved = 2.5;

        /// <summary>How strict one search is. A room moved as a block lines up exactly. One rebuilt by hand only roughly.</summary>
        sealed class Search
        {
            public double BinSize;
            public double Tolerance;
            public int MinimumVotes;
            public int MinimumKinds;
        }

        static readonly Search[] Searches =
        {
            new Search { BinSize = 1.0, Tolerance = 0.3, MinimumVotes = 4, MinimumKinds = 2 },
            new Search { Tolerance = 1.25, MinimumVotes = 4, MinimumKinds = 3 },
        };

        Search search;

        public readonly List<Section> Sections = new List<Section>();

        readonly List<SceneObject> baseSolids;
        readonly List<SceneObject> otherSolids;
        readonly Dictionary<long, long> pairs;
        readonly Dictionary<long, SceneObject> baseById;

        public LayoutAligner(SceneObjects baseObjects, SceneObjects otherObjects, Dictionary<long, long> pairs)
        {
            this.pairs = pairs;
            baseSolids = baseObjects.All.Where(o => o.IsSolid && !o.IsProtected).ToList();
            otherSolids = otherObjects.All.Where(o => o.IsSolid && !o.IsProtected).ToList();
            baseById = baseObjects.All.ToDictionary(o => o.Id);
        }

        public void Run()
        {
            var usedBase = new HashSet<long>(pairs.Values);
            var pool = new List<SceneObject>(otherSolids);
            foreach (Search s in Searches)
            {
                search = s;
                FindSections(pool, usedBase);
            }
            AddRoomsThatStayedPut(pool);
        }

        /// <summary>
        /// An object with the same ID that has barely moved shows that its room is still where it was, even when too
        /// few of them agree to count as a move. Dressing near one stays where it is.
        /// </summary>
        void AddRoomsThatStayedPut(List<SceneObject> pool)
        {
            List<SceneObject> stayed = pool.Where(o => pairs.TryGetValue(o.Id, out long partner)
                && baseById.TryGetValue(partner, out SceneObject b) && (b.World - o.World).Length <= BarelyMoved).ToList();
            if (stayed.Count == 0) return;

            Section still = Sections.FirstOrDefault(s => s.Shift.Length == 0);
            if (still == null)
            {
                still = new Section { Shift = new V3() };
                Sections.Add(still);
            }
            still.Members.AddRange(stayed);
        }

        void FindSections(List<SceneObject> pool, HashSet<long> usedBase)
        {
            while (true)
            {
                Dictionary<string, List<SceneObject>> freeByKind = baseSolids.Where(b => !usedBase.Contains(b.Id)).GroupBy(b => b.Kind).ToDictionary(g => g.Key, g => g.ToList());

                // A candidate with many votes from one kind can lose to a smaller one with several kinds, so keep looking.
                Section section = null;
                foreach (V3 shift in CandidateShifts(pool, freeByKind))
                {
                    section = Collect(shift, pool, freeByKind);
                    if (section != null) break;
                }
                if (section == null) break;

                // The looser search can find more of a move the strict one already found. It's still one move.
                V3 found = section.Shift;
                Section same = Sections.FirstOrDefault(s => s.Shift.Near(found, 0.01));
                if (same != null)
                {
                    same.Members.AddRange(section.Members);
                    same.NewPairs.AddRange(section.NewPairs);
                }
                else
                {
                    Sections.Add(section);
                }
                var members = new HashSet<long>(section.Members.Select(m => m.Id));
                pool.RemoveAll(o => members.Contains(o.Id));
                foreach (KeyValuePair<SceneObject, SceneObject> pair in section.NewPairs) usedBase.Add(pair.Value.Id);
            }
        }

        /// <summary>Possible shifts, most votes first. Ties go to the smallest shift, so the same scenes always merge the same way.</summary>
        List<V3> CandidateShifts(List<SceneObject> pool, Dictionary<string, List<SceneObject>> freeByKind)
        {
            return search.BinSize > 0 ? BinnedShifts(pool, freeByKind) : ClusteredShifts(pool, freeByKind);
        }

        /// <summary>
        /// For rooms rebuilt by hand, where shifts only roughly agree. Fixed bins would split them at a boundary, so
        /// this counts how many objects agree with each vote, within the tolerance.
        /// </summary>
        List<V3> ClusteredShifts(List<SceneObject> pool, Dictionary<string, List<SceneObject>> freeByKind)
        {
            var votes = new List<KeyValuePair<long, V3>>();
            foreach (SceneObject o in pool)
            {
                if (pairs.TryGetValue(o.Id, out long partner))
                {
                    if (baseById.TryGetValue(partner, out SceneObject b)) votes.Add(new KeyValuePair<long, V3>(o.Id, b.World - o.World));
                }
                else if (freeByKind.TryGetValue(o.Kind, out List<SceneObject> sameKind))
                {
                    foreach (SceneObject b in sameKind) votes.Add(new KeyValuePair<long, V3>(o.Id, b.World - o.World));
                }
            }

            var candidates = new List<KeyValuePair<int, V3>>();
            foreach (KeyValuePair<long, V3> seed in votes)
            {
                var agreeing = new List<V3>();
                var voters = new HashSet<long>();
                foreach (KeyValuePair<long, V3> vote in votes)
                    if (vote.Value.Near(seed.Value, search.Tolerance) && voters.Add(vote.Key)) agreeing.Add(vote.Value);
                if (agreeing.Count >= search.MinimumVotes)
                    candidates.Add(new KeyValuePair<int, V3>(agreeing.Count, new V3(Median(agreeing, s => s.X), Median(agreeing, s => s.Y), Median(agreeing, s => s.Z))));
            }

            return candidates.OrderByDescending(c => c.Key)
                .ThenBy(c => Rank(c.Value, c.Value.ToString()), StringComparer.Ordinal)
                .Select(c => c.Value)
                .ToList();
        }

        List<V3> BinnedShifts(List<SceneObject> pool, Dictionary<string, List<SceneObject>> freeByKind)
        {
            var bins = new Dictionary<string, List<V3>>();
            var voters = new Dictionary<string, HashSet<long>>();
            void Vote(SceneObject o, V3 shift)
            {
                string key = Math.Round(shift.X / search.BinSize) + "," + Math.Round(shift.Y / search.BinSize) + "," + Math.Round(shift.Z / search.BinSize);
                if (!bins.TryGetValue(key, out List<V3> list))
                {
                    bins[key] = list = new List<V3>();
                    voters[key] = new HashSet<long>();
                }
                if (voters[key].Add(o.Id)) list.Add(shift);
            }

            foreach (SceneObject o in pool)
            {
                if (pairs.TryGetValue(o.Id, out long partner))
                {
                    if (baseById.TryGetValue(partner, out SceneObject b)) Vote(o, b.World - o.World);
                }
                else if (freeByKind.TryGetValue(o.Kind, out List<SceneObject> sameKind))
                {
                    foreach (SceneObject b in sameKind) Vote(o, b.World - o.World);
                }
            }

            return bins.Where(b => b.Value.Count >= search.MinimumVotes)
                .OrderByDescending(b => b.Value.Count)
                .ThenBy(b => Rank(b.Value[0], b.Key), StringComparer.Ordinal)
                .Select(b => new V3(Median(b.Value, s => s.X), Median(b.Value, s => s.Y), Median(b.Value, s => s.Z)))
                .ToList();
        }

        static string Rank(V3 shift, string key)
        {
            return ((long)(shift.Length * 100)).ToString("D12") + key;
        }

        static double Median(List<V3> values, Func<V3, double> axis)
        {
            List<double> sorted = values.Select(axis).OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        Section Collect(V3 shift, List<SceneObject> pool, Dictionary<string, List<SceneObject>> freeByKind)
        {
            var section = new Section { Shift = shift };
            var taken = new HashSet<long>();
            foreach (SceneObject o in pool)
            {
                V3 expected = o.World + shift;
                if (pairs.TryGetValue(o.Id, out long partner))
                {
                    if (baseById.TryGetValue(partner, out SceneObject b) && b.World.Near(expected, search.Tolerance)) section.Members.Add(o);
                    continue;
                }
                if (!freeByKind.TryGetValue(o.Kind, out List<SceneObject> sameKind)) continue;

                SceneObject nearest = null;
                double nearestDistance = double.MaxValue;
                foreach (SceneObject b in sameKind)
                {
                    if (taken.Contains(b.Id) || !b.World.Near(expected, search.Tolerance)) continue;
                    double distance = (b.World - expected).Length;
                    if (distance < nearestDistance)
                    {
                        nearest = b;
                        nearestDistance = distance;
                    }
                }
                if (nearest != null)
                {
                    taken.Add(nearest.Id);
                    section.Members.Add(o);
                    section.NewPairs.Add(new KeyValuePair<SceneObject, SceneObject>(o, nearest));
                }
            }

            bool enough = section.Members.Count >= search.MinimumVotes && section.Members.Select(m => m.Kind).Distinct().Count() >= search.MinimumKinds;
            return enough ? section : null;
        }

        /// <summary>The room a position belongs to: the section of the nearest lined-up object, if one is close enough.</summary>
        public Section SectionAt(V3 position)
        {
            Section best = null;
            double bestDistance = RoomReach;
            foreach (Section s in Sections)
                foreach (SceneObject m in s.Members)
                {
                    double distance = (m.World - position).Length;
                    if (distance < bestDistance)
                    {
                        best = s;
                        bestDistance = distance;
                    }
                }
            return best;
        }
    }
}
