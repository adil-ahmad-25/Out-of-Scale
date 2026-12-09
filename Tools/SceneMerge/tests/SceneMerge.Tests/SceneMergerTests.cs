using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OutOfScale.SceneMerge;
using Xunit;

namespace SceneMerge.Tests
{
    /// <summary>Builds small scenes in Unity's YAML format.</summary>
    internal static class S
    {
        const string Head = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n";

        public static string Go(long id, string name, params long[] comps)
        {
            return GoTagged(id, name, "Untagged", comps);
        }

        public static string GoTagged(long id, string name, string tag, params long[] comps)
        {
            var sb = new StringBuilder($"--- !u!1 &{id}\nGameObject:\n  m_ObjectHideFlags: 0\n  serializedVersion: 6\n  m_Component:\n");
            foreach (long c in comps) sb.Append($"  - component: {{fileID: {c}}}\n");
            sb.Append($"  m_Layer: 0\n  m_Name: {name}\n  m_TagString: {tag}\n  m_IsActive: 1\n");
            return sb.ToString();
        }

        public static string Pos(double x, double y = 0, double z = 0)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{{x: {0}, y: {1}, z: {2}}}", x, y, z);
        }

        public static string Tr(long id, long go, long father = 0, string pos = "{x: 0, y: 0, z: 0}", params long[] children)
        {
            var sb = new StringBuilder($"--- !u!4 &{id}\nTransform:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_LocalRotation: {{x: 0, y: 0, z: 0, w: 1}}\n  m_LocalPosition: {pos}\n  m_LocalScale: {{x: 1, y: 1, z: 1}}\n");
            if (children.Length == 0) sb.Append("  m_Children: []\n");
            else
            {
                sb.Append("  m_Children:\n");
                foreach (long c in children) sb.Append($"  - {{fileID: {c}}}\n");
            }
            sb.Append($"  m_Father: {{fileID: {father}}}\n");
            return sb.ToString();
        }

        public static string Renderer(long id, long go, string material = "aaa")
        {
            return $"--- !u!23 &{id}\nMeshRenderer:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_LightmapIndex: 1\n  m_Materials:\n  - {{fileID: 2100000, guid: {material}, type: 2}}\n";
        }

        public static string Light(long id, long go, int type = 2, double intensity = 2)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "--- !u!108 &{0}\nLight:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {1}}}\n  m_Type: {2}\n  m_Intensity: {3}\n", id, go, type, intensity);
        }

        public static string MeshFilter(long id, long go, string mesh)
        {
            return $"--- !u!33 &{id}\nMeshFilter:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_Mesh: {mesh}\n";
        }

        public static string Mesh(long id, string name)
        {
            return $"--- !u!43 &{id}\nMesh:\n  m_ObjectHideFlags: 0\n  m_Name: {name}\n";
        }

        public static string Script(long id, long go, string guid)
        {
            return $"--- !u!114 &{id}\nMonoBehaviour:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_Script: {{fileID: 11500000, guid: {guid}, type: 3}}\n";
        }

        /// <summary>Unity's GUIDs are hex, so readable names like "wall" are turned into hex.</summary>
        static string Hex(string name)
        {
            return string.Concat(Encoding.ASCII.GetBytes(name).Select(b => b.ToString("x2")));
        }

        public static string Instance(long id, long parent, string guid, string mods, string added = "[]")
        {
            guid = Hex(guid);
            string modsText = mods.Length == 0 ? "    m_Modifications: []\n" : "    m_Modifications:\n" + mods;
            string addedText = added == "[]" ? "    m_AddedComponents: []\n" : "    m_AddedComponents:\n" + added;
            return $"--- !u!1001 &{id}\nPrefabInstance:\n  m_ObjectHideFlags: 0\n  serializedVersion: 2\n  m_Modification:\n    serializedVersion: 3\n    m_TransformParent: {{fileID: {parent}}}\n{modsText}    m_RemovedComponents: []\n    m_AddedGameObjects: []\n{addedText}  m_SourcePrefab: {{fileID: 100100000, guid: {guid}, type: 3}}\n";
        }

        public static string Mod(string path, string value)
        {
            return $"    - target: {{fileID: 7, guid: ggg, type: 3}}\n      propertyPath: {path}\n      value: {value}\n      objectReference: {{fileID: 0}}\n";
        }

        public static string At(double x, double y = 0, double z = 0)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return Mod("m_LocalPosition.x", x.ToString(c)) + Mod("m_LocalPosition.y", y.ToString(c)) + Mod("m_LocalPosition.z", z.ToString(c));
        }

        public static string Prefab(long id, string guid, double x, double y = 0, double z = 0, string name = "Thing")
        {
            return Instance(id, 0, guid, At(x, y, z) + Mod("m_Name", name));
        }

        public static string StrippedTr(long id, long instance)
        {
            return $"--- !u!4 &{id} stripped\nTransform:\n  m_CorrespondingSourceObject: {{fileID: 7, guid: ggg, type: 3}}\n  m_PrefabInstance: {{fileID: {instance}}}\n  m_PrefabAsset: {{fileID: 0}}\n";
        }

        public static string Roots(params long[] roots)
        {
            var sb = new StringBuilder("--- !u!1660057539 &9223372036854775807\nSceneRoots:\n  m_ObjectHideFlags: 0\n");
            if (roots.Length == 0) sb.Append("  m_Roots: []\n");
            else
            {
                sb.Append("  m_Roots:\n");
                foreach (long r in roots) sb.Append($"  - {{fileID: {r}}}\n");
            }
            return sb.ToString();
        }

        public static SceneFile Scene(params string[] docs)
        {
            return SceneFile.Parse(Head + string.Concat(docs), "test");
        }

        public static SceneFile Merged(MergeResult r)
        {
            return SceneFile.Parse(r.Text, "merged");
        }

        public static string NameOf(SceneFile scene, long id)
        {
            return scene.ById[id].Find("m_Name").Value;
        }

        /// <summary>A room of walls, doors and floors as prefab instances, shifted as a block.</summary>
        public static List<string> Room(long firstId, double dx, double dy, double dz)
        {
            var docs = new List<string>();
            long id = firstId;
            for (int i = 0; i < 3; i++) docs.Add(Prefab(id++, "wall", dx + i * 5, dy, dz));
            docs.Add(Prefab(id++, "door", dx, dy, dz + 5));
            docs.Add(Prefab(id++, "floor", dx + 2, dy, dz + 2));
            return docs;
        }

        public static long[] RoomRoots(long firstId)
        {
            return Enumerable.Range(0, 5).Select(i => firstId + i).ToArray();
        }

        public static SceneFile SceneOf(IEnumerable<string> docs, params long[] roots)
        {
            return Scene(docs.Concat(new[] { Roots(roots) }).ToArray());
        }
    }

    public class ParsingTests
    {
        [Theory]
        [InlineData("\n")]
        [InlineData("\r\n")]
        public void ParseThenWriteIsByteIdentical(string nl)
        {
            string text = S.Scene(S.Go(1, "A", 2), S.Tr(2, 1), S.Roots(2)).ToText().Replace("\n", nl);
            Assert.Equal(text, SceneFile.Parse(text, "t").ToText());
        }

        [Fact]
        public void FieldsCoverTheWholeDocument()
        {
            SceneDocument d = S.Scene(S.Tr(2, 1, 0, "{x: 1, y: 2, z: 3}", 5, 6)).Documents[0];
            Assert.Equal("{x: 1, y: 2, z: 3}", d.Find("m_LocalPosition").Value);
            Assert.Contains("{fileID: 6}", d.Find("m_Children").Text);
            d.SetField("m_Father", "  m_Father: {fileID: 9}\n");
            Assert.Contains("m_Father: {fileID: 9}", d.Text);
            Assert.Contains("{fileID: 6}", d.Text);
        }

        [Fact]
        public void LfsPointerGivesAClearError()
        {
            byte[] pointer = Encoding.ASCII.GetBytes("version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 3\n");
            var e = Assert.Throws<SceneParseException>(() => SceneFile.FromBytes(pointer, "x.unity"));
            Assert.Contains("git lfs pull", e.Message);
        }

        [Fact]
        public void DuplicateIdIsRejected()
        {
            Assert.Throws<SceneParseException>(() => S.Scene(S.Go(1, "A"), S.Go(1, "B")));
        }
    }

    public class ObjectRuleTests
    {
        [Fact]
        public void MergingASceneWithItselfChangesNothing()
        {
            SceneFile a = S.Scene(S.Go(1, "A", 2), S.Tr(2, 1), S.Roots(2));
            MergeResult r = SceneMerger.Merge(a, S.Scene(S.Go(1, "A", 2), S.Tr(2, 1), S.Roots(2)));
            Assert.Equal(a.ToText(), r.Text);
            Assert.Equal(0, r.ObjectsAdded);
        }

        [Fact]
        public void NewKindOfObjectIsAddedAsARoot()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Prefab(3, "plant", 4), S.Roots(1, 3));
            MergeResult r = SceneMerger.Merge(b, o);
            SceneFile m = S.Merged(r);

            Assert.Equal(1, r.ObjectsAdded);
            Assert.True(m.ById.ContainsKey(3));
            Assert.Contains("{fileID: 3}", m.Documents.Last().Text);
            Assert.Equal(UnityClass.SceneRoots, m.Documents.Last().ClassId);
        }

        [Fact]
        public void EverythingInTheBaseSceneIsKept()
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Go(3, "Door", 4), S.Tr(4, 3), S.Roots(2, 4));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));
            Assert.Equal("Door", S.NameOf(m, 3));
        }

        [Fact]
        public void SameKindAtTheSameSpotIsOneObjectWhateverItsName()
        {
            SceneFile b = S.Scene(S.Prefab(1, "crate", 5, name: "Crate"), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(21, "crate", 5.1, name: "Box (7)"), S.Roots(21));
            MergeResult r = SceneMerger.Merge(b, o);

            Assert.Equal(1, r.MatchedByPlace);
            Assert.Equal(0, r.ObjectsAdded);
            Assert.False(S.Merged(r).ById.ContainsKey(21));
        }

        [Fact]
        public void SameNameFarAwayIsNotTreatedAsTheSameObject()
        {
            // The base scene uses walls but has none here, so the base scene's layout wins and no question is asked.
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0, name: "Wall (2)"), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(21, "wall", 6, name: "Wall (2)"), S.Roots(21));
            MergeResult r = SceneMerger.Merge(b, o);

            Assert.Equal(LeftOutReason.BaseDecidesLayout, r.LeftOut.Single().Reason);
            Assert.False(S.Merged(r).ById.ContainsKey(21));
            Assert.Contains("0", S.Merged(r).ById[1].Text);
        }

        [Fact]
        public void ANewObjectUnderASharedObjectStaysAttached()
        {
            SceneFile b = S.Scene(S.Go(1, "Holder", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Holder", 2), S.Tr(2, 1, 0, S.Pos(0), 4), S.Go(3, "Vase", 4, 5), S.Tr(4, 3, 2), S.MeshFilter(5, 3, "{fileID: 4300000, guid: abc, type: 3}"), S.Roots(2));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));

            Assert.Contains("{fileID: 4}", m.ById[2].Find("m_Children").Text);
            Assert.DoesNotContain("{fileID: 4}", m.Documents.Last().Text);
        }

        [Fact]
        public void NothingIsAddedUnderThePlayer()
        {
            SceneFile b = S.Scene(S.GoTagged(1, "Player", "Player", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.GoTagged(1, "Player", "Player", 2), S.Tr(2, 1, 0, S.Pos(0), 4), S.Go(3, "Second Gun", 4, 5), S.Tr(4, 3, 2), S.MeshFilter(5, 3, "{fileID: 4300000, guid: abc, type: 3}"), S.Roots(2));
            MergeResult r = SceneMerger.Merge(b, o);

            Assert.Equal(LeftOutReason.BaseOwnsIt, r.LeftOut.Single().Reason);
            SceneFile m = S.Merged(r);
            Assert.False(m.ById.ContainsKey(3));
            Assert.False(m.ById.ContainsKey(4));
            Assert.Contains("m_Children: []", m.ById[2].Find("m_Children").Text);
        }

        [Fact]
        public void AComponentAddedInOtherIsAddedToASharedObject()
        {
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1), S.Light(6, 1), S.Roots(2));
            MergeResult r = SceneMerger.Merge(b, o);

            Assert.Equal(1, r.ComponentsAdded);
            Assert.Contains("component: {fileID: 6}", S.Merged(r).ById[1].Find("m_Component").Text);
        }

        [Fact]
        public void ANewComponentIsNotAddedToThePlayer()
        {
            SceneFile b = S.Scene(S.GoTagged(1, "Player", "Player", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.GoTagged(1, "Player", "Player", 2, 6), S.Tr(2, 1), S.Light(6, 1), S.Roots(2));
            MergeResult r = SceneMerger.Merge(b, o);

            Assert.Equal(0, r.ComponentsAdded);
            Assert.False(S.Merged(r).ById.ContainsKey(6));
        }

        [Fact]
        public void AComponentOnlyInTheBaseIsKept()
        {
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1), S.Light(6, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2), S.Tr(2, 1), S.Roots(2));
            Assert.True(S.Merged(SceneMerger.Merge(b, o)).ById.ContainsKey(6));
        }

        [Fact]
        public void AnObjectWithTheOnlyCopyOfAScriptMatchesItsTwin()
        {
            SceneFile b = S.Scene(S.Go(1, "GameManager", 2, 3), S.Tr(2, 1), S.Script(3, 1, "manager"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(11, "Game Manager New", 12, 13), S.Tr(12, 11), S.Script(13, 11, "manager"), S.Roots(12));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));
            Assert.False(m.ById.ContainsKey(11));
        }

        [Fact]
        public void IdClashIsRenumberedAndReferencesFollow()
        {
            // ID 5 is a Light in the base scene and a different object in the other scene.
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2, 5), S.Tr(2, 1), S.Light(5, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2), S.Tr(2, 1), S.Go(5, "Plant", 6, 7), S.Tr(6, 5), S.MeshFilter(7, 5, "{fileID: 4300000, guid: pp, type: 3}"), S.Roots(2, 6));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));

            Assert.Equal(108, m.ById[5].ClassId);
            SceneDocument plant = m.Documents.Single(d => d.ClassId == 1 && d.Find("m_Name").Value == "Plant");
            Assert.NotEqual(5, plant.FileId);
            Assert.Contains("m_GameObject: {fileID: " + plant.FileId + "}", m.ById[6].Text);
        }

        [Fact]
        public void EmbeddedMeshComesAlongWithAnAddedObject()
        {
            SceneFile b = S.Scene(S.Roots());
            SceneFile o = S.Scene(S.Go(1, "Rock", 2, 3), S.Tr(2, 1), S.MeshFilter(3, 1, "{fileID: 40}"), S.Mesh(40, "RockMesh"), S.Mesh(41, "Unused"), S.Roots(2));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));
            Assert.True(m.ById.ContainsKey(40));
            Assert.False(m.ById.ContainsKey(41));
        }

        [Fact]
        public void APrefabInstanceUnderASharedObjectIsListedByItsStrippedTransform()
        {
            SceneFile b = S.Scene(S.Go(1, "Holder", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Holder", 2), S.Tr(2, 1, 0, S.Pos(0), 11), S.Instance(10, 2, "plant", S.At(1) + S.Mod("m_Name", "Plant")), S.StrippedTr(11, 10), S.Roots(2));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));
            Assert.Contains("{fileID: 11}", m.ById[2].Find("m_Children").Text);
            Assert.DoesNotContain("{fileID: 10}", m.Documents.Last().Text);
        }

        [Fact]
        public void LeaveOutOptionDropsAnObjectAndEverythingOnIt()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Go(3, "Crate", 4, 5), S.Tr(4, 3), S.MeshFilter(5, 3, "{fileID: 40}"), S.Mesh(40, "CrateMesh"), S.Roots(1, 4));

            MergeResult first = SceneMerger.Merge(b, o);
            Assert.Equal(3, first.Added.Single().OtherId);

            var options = new MergeOptions();
            options.LeaveOut[3] = LeftOutReason.InsideBaseObject;
            MergeResult second = SceneMerger.Merge(b, o, options);
            SceneFile m = S.Merged(second);

            Assert.Equal(LeftOutReason.InsideBaseObject, second.LeftOut.Single().Reason);
            Assert.False(m.ById.ContainsKey(3) || m.ById.ContainsKey(4) || m.ById.ContainsKey(5) || m.ById.ContainsKey(40));
            Assert.DoesNotContain("{fileID: 4}", m.Documents.Last().Text);
        }
    }

    public class RoomMoveTests
    {
        static SceneFile Base()
        {
            return S.SceneOf(S.Room(1, 100, 0, 50), S.RoomRoots(1));
        }

        static List<string> OtherRoom()
        {
            return S.Room(101, 0, 0, 0);
        }

        [Fact]
        public void ARoomMovedAsABlockIsFound()
        {
            MergeResult r = SceneMerger.Merge(Base(), S.SceneOf(OtherRoom(), S.RoomRoots(101)));

            RoomMove move = r.RoomMoves.Single();
            Assert.Equal("100, 0, 50", move.Shift);
            Assert.Equal(5, move.ObjectsLinedUp);
            Assert.Equal(5, r.MatchedByPlace);
            Assert.Equal(0, r.ObjectsAdded);
        }

        [Fact]
        public void DressingFollowsItsRoom()
        {
            List<string> docs = OtherRoom();
            docs.Add(S.Prefab(201, "carton", 3, 1, 2, "Carton"));
            MergeResult r = SceneMerger.Merge(Base(), S.SceneOf(docs, S.RoomRoots(101).Concat(new long[] { 201 }).ToArray()));

            Assert.Equal(1, r.ObjectsMovedWithRoom);
            string carton = S.Merged(r).ById[201].Text;
            Assert.Contains("value: 103\n", carton);
            Assert.Contains("value: 52\n", carton);
        }

        [Fact]
        public void APlainObjectFollowsItsRoomToo()
        {
            List<string> docs = OtherRoom();
            docs.Add(S.Go(201, "Lamp", 202, 203));
            docs.Add(S.Tr(202, 201, 0, S.Pos(3, 4, 2)));
            docs.Add(S.Light(203, 201));
            SceneFile m = S.Merged(SceneMerger.Merge(Base(), S.SceneOf(docs, S.RoomRoots(101).Concat(new long[] { 202 }).ToArray())));

            Assert.Contains("{x: 103, y: 4, z: 52}", m.ById[202].Find("m_LocalPosition").Text);
        }

        [Fact]
        public void DressingUnderAHolderMovesRoomByRoomAndTheHolderStays()
        {
            List<string> docs = OtherRoom();
            docs.Add(S.Go(300, "Dressing", 301));
            docs.Add(S.Tr(301, 300, 0, S.Pos(0), 303));
            docs.Add(S.Go(302, "Lamp", 303, 304));
            docs.Add(S.Tr(303, 302, 301, S.Pos(3, 4, 2)));
            docs.Add(S.Light(304, 302));
            SceneFile m = S.Merged(SceneMerger.Merge(Base(), S.SceneOf(docs, S.RoomRoots(101).Concat(new long[] { 301 }).ToArray())));

            Assert.Contains("{x: 0, y: 0, z: 0}", m.ById[301].Find("m_LocalPosition").Text);
            Assert.Contains("{x: 103, y: 4, z: 52}", m.ById[303].Find("m_LocalPosition").Text);
        }

        [Fact]
        public void DressingFarFromEveryRoomIsLeftOut()
        {
            List<string> docs = OtherRoom();
            docs.Add(S.Prefab(201, "carton", 500, 0, 500, "Carton"));
            MergeResult r = SceneMerger.Merge(Base(), S.SceneOf(docs, S.RoomRoots(101).Concat(new long[] { 201 }).ToArray()));

            Assert.Equal(LeftOutReason.NothingNearby, r.LeftOut.Single().Reason);
            Assert.False(S.Merged(r).ById.ContainsKey(201));
        }

        [Fact]
        public void AWallTheBaseDoesNotHaveInAMovedRoomIsLeftOut()
        {
            List<string> docs = OtherRoom();
            docs.Add(S.Prefab(201, "wall", 2, 0, 3, "Extra Wall"));
            MergeResult r = SceneMerger.Merge(Base(), S.SceneOf(docs, S.RoomRoots(101).Concat(new long[] { 201 }).ToArray()));
            Assert.Equal(LeftOutReason.BaseDecidesLayout, r.LeftOut.Single().Reason);
        }

        [Fact]
        public void OneKindOfObjectOnAGridIsNotARoomMove()
        {
            // Walls on a repeating grid line up by coincidence. It takes several kinds of object to show a real move.
            var baseDocs = Enumerable.Range(0, 6).Select(i => S.Prefab(1 + i, "wall", 100 + i * 5)).ToList();
            var otherDocs = Enumerable.Range(0, 6).Select(i => S.Prefab(101 + i, "wall", i * 5, 0, 40)).ToList();
            MergeResult r = SceneMerger.Merge(S.SceneOf(baseDocs, 1, 2, 3, 4, 5, 6), S.SceneOf(otherDocs, 101, 102, 103, 104, 105, 106));
            Assert.Empty(r.RoomMoves);
        }

        [Fact]
        public void ARoomRebuiltByHandIsFoundByTheLooserSearch()
        {
            var baseDocs = new List<string>
            {
                S.Prefab(1, "door", 10, 0, 10), S.Prefab(2, "door", 20.5, 0, 9.5), S.Prefab(3, "floor", 15, 0, 10.8),
                S.Prefab(4, "case", 11, 0, 20), S.Prefab(5, "container", 12.5, 0, 19.6),
            };
            var otherDocs = new List<string>
            {
                S.Prefab(101, "door", 0, 0, 0), S.Prefab(102, "door", 10, 0, 0), S.Prefab(103, "floor", 5, 0, 0),
                S.Prefab(104, "case", 0, 0, 10), S.Prefab(105, "container", 2, 0, 10),
                S.Prefab(201, "carton", 5, 0, 5, "Carton"),
            };
            MergeResult r = SceneMerger.Merge(S.SceneOf(baseDocs, 1, 2, 3, 4, 5), S.SceneOf(otherDocs, 101, 102, 103, 104, 105, 201));

            Assert.Single(r.RoomMoves);
            Assert.Equal(1, r.ObjectsMovedWithRoom);
        }

        [Fact]
        public void SameInputsAlwaysGiveTheSameScene()
        {
            List<string> docs = OtherRoom();
            docs.Add(S.Prefab(201, "carton", 3, 1, 2, "Carton"));
            long[] roots = S.RoomRoots(101).Concat(new long[] { 201 }).ToArray();
            Assert.Equal(SceneMerger.Merge(Base(), S.SceneOf(docs, roots)).Text, SceneMerger.Merge(Base(), S.SceneOf(docs, roots)).Text);
        }
    }

    public class LookRuleTests
    {
        const string BaseMesh = "{fileID: 4300000, guid: basemesh, type: 3}";
        const string OtherMesh = "{fileID: 4300000, guid: othermesh, type: 3}";

        [Fact]
        public void MaterialsComeFromOtherAndTheMeshAndPlaceFromBase()
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2, 5, 6), S.Tr(2, 1, 0, S.Pos(1)), S.Renderer(5, 1, "basemat"), S.MeshFilter(6, 1, BaseMesh), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2, 5, 6), S.Tr(2, 1, 0, S.Pos(9)), S.Renderer(5, 1, "envmat"), S.MeshFilter(6, 1, OtherMesh), S.Roots(2));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));

            Assert.Contains("envmat", m.ById[5].Text);
            Assert.Contains("x: 1,", m.ById[2].Find("m_LocalPosition").Text);
            Assert.Contains("basemesh", m.ById[6].Text);
        }

        [Fact]
        public void ASolidObjectOfTheBaseKeepsItsMaterial()
        {
            string Box(long id, long go) => $"--- !u!65 &{id}\nBoxCollider:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n";
            SceneFile b = S.Scene(S.Go(1, "Stairs", 2, 5, 7), S.Tr(2, 1), S.Renderer(5, 1, "concrete"), Box(7, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Stairs", 2, 5, 7), S.Tr(2, 1), S.Renderer(5, 1, "white"), Box(7, 1), S.Roots(2));
            Assert.Contains("concrete", S.Merged(SceneMerger.Merge(b, o)).ById[5].Text);
        }

        [Fact]
        public void AMaterialListOfAnotherLengthStaysWithTheBase()
        {
            string Two(long id) => $"--- !u!23 &{id}\nMeshRenderer:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: 1}}\n  m_Materials:\n  - {{fileID: 2100000, guid: one, type: 2}}\n  - {{fileID: 2100000, guid: two, type: 2}}\n";
            SceneFile b = S.Scene(S.Go(1, "Wall", 2, 5), S.Tr(2, 1), S.Renderer(5, 1, "basemat"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2, 5), S.Tr(2, 1), Two(5), S.Roots(2));
            Assert.Contains("basemat", S.Merged(SceneMerger.Merge(b, o)).ById[5].Text);
        }

        [Fact]
        public void ASharedLightTakesItsSettingsAndPlaceFromOther()
        {
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1, 0, S.Pos(1)), S.Light(6, 1, 2, 1), S.Go(3, "Wall", 4), S.Tr(4, 3, 0, S.Pos(1)), S.Roots(2, 4));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1, 0, S.Pos(9)), S.Light(6, 1, 2, 5), S.Go(3, "Wall", 4), S.Tr(4, 3, 0, S.Pos(9)), S.Roots(2, 4));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));

            Assert.Contains("x: 9,", m.ById[2].Find("m_LocalPosition").Text);
            Assert.Contains("m_Intensity: 5", m.ById[6].Text);
            Assert.Contains("x: 1,", m.ById[4].Find("m_LocalPosition").Text);
        }

        [Fact]
        public void TheSunStaysWithTheBaseUnlessAsked()
        {
            SceneFile b = S.Scene(S.Go(1, "Sun", 2, 6), S.Tr(2, 1, 0, S.Pos(1)), S.Light(6, 1, 1, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Sun", 2, 6), S.Tr(2, 1, 0, S.Pos(9)), S.Light(6, 1, 1, 5), S.Roots(2));

            SceneFile kept = S.Merged(SceneMerger.Merge(b, o));
            Assert.Contains("m_Intensity: 1", kept.ById[6].Text);
            Assert.Contains("x: 1,", kept.ById[2].Find("m_LocalPosition").Text);

            SceneFile asked = S.Merged(SceneMerger.Merge(b, o, new MergeOptions { UseOtherLighting = true }));
            Assert.Contains("m_Intensity: 5", asked.ById[6].Text);
        }

        [Fact]
        public void ASecondSunIsNotAdded()
        {
            SceneFile b = S.Scene(S.Go(1, "Sun", 2, 6), S.Tr(2, 1), S.Light(6, 1, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(11, "Other Sun", 12, 16), S.Tr(12, 11), S.Light(16, 11, 1), S.Roots(12));
            MergeResult r = SceneMerger.Merge(b, o);
            Assert.Equal(LeftOutReason.BaseOwnsIt, r.LeftOut.Single().Reason);
        }

        [Fact]
        public void PrefabOverridesTakeTheLookAndKeepTheRest()
        {
            string common = S.At(1, 2, 3) + S.Mod("m_Name", "Wall");
            SceneFile b = S.Scene(S.Instance(1, 0, "ggg", common), S.Roots(1));
            SceneFile o = S.Scene(S.Instance(1, 0, "ggg", common + S.Mod("m_Materials.Array.data[0]", "env") + S.Mod("m_IsActive", "0") + S.Mod("m_Mesh", "other")), S.Roots(1));
            string text = S.Merged(SceneMerger.Merge(b, o)).ById[1].Text;

            Assert.Contains("m_Materials.Array.data[0]", text);
            Assert.DoesNotContain("m_IsActive", text);
            Assert.DoesNotContain("m_Mesh", text);
        }

        [Fact]
        public void ABaseOnlyPrefabOverrideStays()
        {
            SceneFile b = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall") + S.Mod("m_IsActive", "0")), S.Roots(1));
            SceneFile o = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall")), S.Roots(1));
            Assert.Contains("m_IsActive", S.Merged(SceneMerger.Merge(b, o)).ById[1].Text);
        }

        [Fact]
        public void ComponentAddedToAPrefabInstanceIsCarriedOver()
        {
            string added = "    - targetCorrespondingSourceObject: {fileID: 7, guid: ggg, type: 3}\n      insertIndex: -1\n      addedObject: {fileID: 30}\n";
            SceneFile b = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall")), S.Roots(1));
            string goStripped = "--- !u!1 &31 stripped\nGameObject:\n  m_CorrespondingSourceObject: {fileID: 8, guid: ggg, type: 3}\n  m_PrefabInstance: {fileID: 1}\n  m_PrefabAsset: {fileID: 0}\n";
            SceneFile o = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall"), added), goStripped, S.Light(30, 31), S.Roots(1));
            SceneFile m = S.Merged(SceneMerger.Merge(b, o));

            Assert.True(m.ById.ContainsKey(30));
            Assert.Contains("addedObject: {fileID: 30}", m.ById[1].Text);
        }

        [Fact]
        public void LightingComesFromBaseUnlessAsked()
        {
            string Sky(string name) => $"--- !u!104 &2\nRenderSettings:\n  m_Fog: {name}\n";
            SceneFile b = S.Scene(Sky("basefog"), S.Roots());
            SceneFile o = S.Scene(Sky("envfog"), S.Roots());

            Assert.Contains("basefog", SceneMerger.Merge(b, o).Text);
            string withOption = SceneMerger.Merge(b, o, new MergeOptions { UseOtherLighting = true }).Text;
            Assert.Contains("envfog", withOption);
            Assert.DoesNotContain("basefog", withOption);
        }

        [Fact]
        public void WindowsLineEndingsAreKept()
        {
            string Crlf(SceneFile s) => s.ToText().Replace("\n", "\r\n");
            SceneFile b = SceneFile.Parse(Crlf(S.Scene(S.Go(1, "Lamp", 2), S.Tr(2, 1), S.Roots(2))), "b");
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1), S.Light(6, 1), S.Go(7, "Plant", 8, 9), S.Tr(8, 7), S.MeshFilter(9, 7, BaseMesh), S.Roots(2, 8));
            string text = SceneMerger.Merge(b, o).Text;
            Assert.Equal(text.Count(c => c == '\n'), text.Count(c => c == '\r'));
            Assert.Contains("Plant", text);
        }

        [Fact]
        public void ReportListsWhatHappened()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Prefab(3, "plant", 4, name: "Plant"), S.Prefab(5, "wall", 6, name: "Extra"), S.Roots(1, 3, 5));
            string report = SceneMerger.Merge(b, o).Report;
            Assert.Contains("Objects added: 1", report);
            Assert.Contains("Objects left out: 1", report);
            Assert.Contains("Plant", report);
            Assert.Contains("Nothing in this scene is baked", report);
        }

        [Fact]
        public void BakedDataInTheBaseAsksForARebake()
        {
            string Baked(string asset) => $"--- !u!157 &3\nLightmapSettings:\n  m_ObjectHideFlags: 0\n  m_LightingDataAsset: {asset}\n";
            SceneFile plain = S.Scene(Baked("{fileID: 0}"), S.Roots());
            SceneFile baked = S.Scene(Baked("{fileID: 112000000, guid: abc, type: 2}"), S.Roots());

            Assert.False(SceneMerger.Merge(plain, plain).NeedsRebake);
            Assert.True(SceneMerger.Merge(baked, plain).NeedsRebake);
        }

        [Fact]
        public void AnAddedRendererLosesItsLightmapIndex()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Go(3, "Rock", 4, 5, 6), S.Tr(4, 3), S.Renderer(5, 3), S.MeshFilter(6, 3, BaseMesh), S.Roots(1, 4));
            Assert.Contains("m_LightmapIndex: 65535", S.Merged(SceneMerger.Merge(b, o)).ById[5].Text);
        }

        [Fact]
        public void AnObjectWithAScriptAndChildrenIsOneThing()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0),
                S.Go(3, "CrossPipe", 4, 5), S.Tr(4, 3, 0, S.Pos(1), 7), S.Script(5, 3, "abc"),
                S.Go(6, "PipePart", 7, 8), S.Tr(7, 6, 4), S.MeshFilter(8, 6, BaseMesh),
                S.Roots(1, 4));
            MergeResult r = SceneMerger.Merge(b, o);

            AddedObject whole = r.Added.Single();
            Assert.Equal(3, whole.OtherId);

            var options = new MergeOptions();
            options.LeaveOut[3] = LeftOutReason.GameplayObject;
            SceneFile m = S.Merged(SceneMerger.Merge(b, o, options));
            Assert.False(m.ById.ContainsKey(3) || m.ById.ContainsKey(6));
        }

        [Fact]
        public void ANudgeMovesAnAddedObject()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Go(3, "Rock", 4, 6), S.Tr(4, 3, 0, S.Pos(2, 1, 3)), S.MeshFilter(6, 3, BaseMesh), S.Roots(1, 4));
            var options = new MergeOptions();
            options.Nudges[3] = new[] { 0.5, -1.0, 0.0 };
            Assert.Contains("{x: 2.5, y: 0, z: 3}", S.Merged(SceneMerger.Merge(b, o, options)).ById[4].Find("m_LocalPosition").Text);
        }

        [Fact]
        public void ANudgeMovesAPrefabInstanceToo()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Prefab(3, "plant", 2, 1, 3), S.Roots(1, 3));
            var options = new MergeOptions();
            options.Nudges[3] = new[] { 0.5, -1.0, 0.0 };
            string text = S.Merged(SceneMerger.Merge(b, o, options)).ById[3].Text;
            Assert.Contains("value: 2.5\n", text);
            Assert.Contains("value: 0\n", text);
        }

        [Fact]
        public void AScriptPointingAtSomethingLeftOutGoesToo()
        {
            string Link(long id, long go, long target) => $"--- !u!114 &{id}\nMonoBehaviour:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_Script: {{fileID: 11500000, guid: abc, type: 3}}\n  target: {{fileID: {target}}}\n";
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0),
                S.Go(3, "Crate", 4, 5), S.Tr(4, 3), S.MeshFilter(5, 3, BaseMesh),
                S.Go(6, "Switch", 7, 8, 9), S.Tr(7, 6), S.MeshFilter(8, 6, OtherMesh), Link(9, 6, 3),
                S.Roots(1, 4, 7));

            var options = new MergeOptions();
            options.LeaveOut[3] = LeftOutReason.InsideBaseObject;
            MergeResult r = SceneMerger.Merge(b, o, options);
            SceneFile m = S.Merged(r);

            Assert.False(m.ById.ContainsKey(6));
            Assert.False(m.ById.ContainsKey(9));
            Assert.Contains(r.LeftOut, l => l.Reason == LeftOutReason.BrokenLinks);
            Assert.DoesNotContain(r.Added, a => a.OtherId == 6);
        }

        [Fact]
        public void PrefabPartRemovedInOneSceneKeepsTheBaseListAndIsReported()
        {
            string plain = S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall"));
            string removed = plain.Replace("    m_RemovedComponents: []\n", "    m_RemovedComponents:\n    - {fileID: 5, guid: ggg, type: 3}\n");

            MergeResult keptPart = SceneMerger.Merge(S.Scene(plain, S.Roots(1)), S.Scene(removed, S.Roots(1)));
            Assert.Contains("Wall: m_RemovedComponents base removes 0, other removes 1", keptPart.Report);

            MergeResult removedPart = SceneMerger.Merge(S.Scene(removed, S.Roots(1)), S.Scene(plain, S.Roots(1)));
            Assert.Contains("{fileID: 5, guid: ggg, type: 3}", S.Merged(removedPart).ById[1].Text);
        }

        [Fact]
        public void SaveRefusesToOverwriteAnInput()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".unity");
            var r = new MergeResult { Text = "x", Report = "y" };
            Assert.Throws<InvalidOperationException>(() => r.Save(path, path));
            Assert.False(File.Exists(path));
        }
    }

    public class RoomFitTests
    {
        const string BaseMesh = "{fileID: 4300000, guid: abc, type: 3}";

        static string Box(long id, long go)
        {
            return $"--- !u!65 &{id}\nBoxCollider:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_Size: {{x: 1, y: 1, z: 1}}\n";
        }

        static string Link(long id, long go, long target)
        {
            return $"--- !u!114 &{id}\nMonoBehaviour:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_Script: {{fileID: 11500000, guid: abc, type: 3}}\n  target: {{fileID: {target}}}\n";
        }

        /// <summary>A wall that is a scene root (20) and a wall inside a parent's child list (30, under 10).</summary>
        static SceneFile BaseWithWalls(params string[] extra)
        {
            var docs = new List<string>
            {
                S.Go(10, "Room", 11), S.Tr(11, 10, 0, S.Pos(10), 31),
                S.Go(20, "WallRoot", 21, 22, 23), S.Tr(21, 20, 0, S.Pos(1, 2, 3)), S.Renderer(22, 20), Box(23, 20),
                S.Go(30, "WallChild", 31, 32), S.Tr(31, 30, 11, S.Pos(2)), S.Renderer(32, 30),
            };
            docs.AddRange(extra);
            return S.Scene(docs.Concat(new[] { S.Roots(11, 21) }).ToArray());
        }

        static SceneFile KitScene()
        {
            return S.Scene(S.Prefab(101, "kit", 0, 0, 0, "WallHigher"), S.Roots(101));
        }

        static MergeOptions Swap(long wall)
        {
            var options = new MergeOptions();
            options.LeaveOut[101] = LeftOutReason.ReplacedBaseWall;
            options.WallSwaps.Add(new WallSwap
            {
                BaseWall = wall,
                KitInstance = 101,
                Name = "WallHigher (1)",
                Position = new[] { 1.0, 2.0, 3.0 },
                Rotation = new[] { 0.0, 0.0, 0.7071, 0.7071 },
                Scale = new[] { 4.0, 3.0, 0.2 },
            });
            return options;
        }

        static SceneDocument NewKitCopy(SceneFile merged)
        {
            return merged.Documents.Single(d => d.ClassId == UnityClass.PrefabInstance);
        }

        static List<long> RootList(SceneFile scene)
        {
            return System.Text.RegularExpressions.Regex.Matches(scene.Documents.Single(d => d.ClassId == UnityClass.SceneRoots).Text, @"\{fileID: (-?\d+)\}").Select(m => long.Parse(m.Groups[1].Value)).ToList();
        }

        static void GoldenScenes(out SceneFile b, out SceneFile o)
        {
            string lookOverride = "    - target: {fileID: 7, guid: ggg, type: 3}\n      propertyPath: m_Materials.Array.data[0]\n      value: \n      objectReference: {fileID: 2100000, guid: bbb, type: 2}\n";
            // Base: a prefab wall and floor, a crate, a box, a parent with a child (Rig/Panel) and a room at (100, 0, 50).
            var baseDocs = new List<string>
            {
                S.Instance(1, 0, "wall", S.At(0, 0, 0) + S.Mod("m_Name", "Wall (1)")),
                S.Instance(2, 0, "floor", S.At(2, 0, 2) + S.Mod("m_Name", "Floor")),
                S.Go(40, "Crate", 41, 42), S.Tr(41, 40, 0, S.Pos(5)), S.Renderer(42, 40, "aaa"),
                S.Go(70, "Box", 71), S.Tr(71, 70, 0, S.Pos(-4, 0, 1)),
                S.Go(80, "Rig", 81), S.Tr(81, 80, 0, S.Pos(-10), 83),
                S.Go(82, "Panel", 83), S.Tr(83, 82, 81, S.Pos(1)),
            };
            baseDocs.AddRange(S.Room(300, 100, 0, 50));
            baseDocs.Add(S.Roots(new long[] { 1, 2, 41, 71, 81 }.Concat(S.RoomRoots(300)).ToArray()));
            b = S.Scene(baseDocs.ToArray());

            // Other: the same room at the origin (so it is shifted when merged), a carton in it, a lamp, a rock whose transform
            // clashes with the box's ID, a left-out wall, and a shelf with a child and a nested prefab (Pot) under it.
            var otherDocs = new List<string>
            {
                S.Instance(1, 0, "wall", S.At(0, 0, 0) + S.Mod("m_Name", "Wall (1)")),
                S.Instance(2, 0, "floor", S.At(2, 0, 2) + S.Mod("m_Name", "Floor") + lookOverride),
                S.Go(40, "Crate", 41, 42), S.Tr(41, 40, 0, S.Pos(5)), S.Renderer(42, 40, "bbb"),
                S.Go(50, "Lamp", 51, 52), S.Tr(51, 50, 0, S.Pos(1, 3, 1)), S.Light(52, 50),
                S.Go(60, "Rock", 70, 62), S.Tr(70, 60, 0, S.Pos(3, 0, 3)), S.MeshFilter(62, 60, BaseMesh),
                S.Instance(3, 0, "wall", S.At(9, 0, 9) + S.Mod("m_Name", "Wall (7)")),
                S.Prefab(450, "carton", 3, 1, 2, "Carton"),
                S.Go(90, "Shelf", 91), S.Tr(91, 90, 0, S.Pos(2, 0, 6), 93, 501),
                S.Go(92, "Board", 93, 94), S.Tr(93, 92, 91, S.Pos(0, 1, 0)), S.MeshFilter(94, 92, BaseMesh),
                S.Instance(500, 91, "pot", S.At(0, 2, 0) + S.Mod("m_Name", "Pot")), S.StrippedTr(501, 500),
            };
            otherDocs.AddRange(S.Room(400, 0, 0, 0));
            otherDocs.Add(S.Roots(new long[] { 1, 2, 41, 51, 70, 3, 450, 91 }.Concat(S.RoomRoots(400)).ToArray()));
            o = S.Scene(otherDocs.ToArray());
        }

        [Fact]
        public void EmptyOptionsGiveTheCheckedInGoldenScene()
        {
            // Shared objects with a look change, added dressing, an ID clash that gets a fresh ID, and a left-out object.
            GoldenScenes(out SceneFile b, out SceneFile o);
            MergeResult plain = SceneMerger.Merge(b, o);
            MergeResult empty = SceneMerger.Merge(b, o, new MergeOptions());

            Assert.Equal(GoldenScene.Text, empty.Text);
            Assert.Equal(GoldenScene.Report, empty.Report.Replace("\r\n", "\n"));
            Assert.Equal(plain.Text, empty.Text);
            Assert.Equal(plain.Report, empty.Report);
            Assert.Equal(0, empty.RoomsFitted);
            Assert.Equal(0, empty.WallsReplaced);
            Assert.DoesNotContain("Rooms fitted", empty.Report);
            Assert.DoesNotContain("Base walls replaced", empty.Report);
            Assert.DoesNotContain("Skipped changes", empty.Report);
            Assert.DoesNotContain(LeftOutText.For(LeftOutReason.ReplacedBaseWall), empty.Report);
            Assert.Single(empty.LeftOut);
        }

        [Fact]
        public void AFitMovesAndRescalesAGameObject()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Go(3, "Rock", 4, 6), S.Tr(4, 3, 0, S.Pos(2, 1, 3)), S.MeshFilter(6, 3, BaseMesh), S.Roots(1, 4));
            var options = new MergeOptions();
            options.Fits[3] = new ObjectFit { Place = new[] { 4.0, 0.5, 6.0 }, Scale = new[] { 2.0, 3.0, 4.0 } };
            MergeResult r = SceneMerger.Merge(b, o, options);
            SceneDocument t = S.Merged(r).ById[4];

            Assert.Contains("{x: 4, y: 0.5, z: 6}", t.Find("m_LocalPosition").Text);
            Assert.Contains("{x: 2, y: 3, z: 4}", t.Find("m_LocalScale").Text);
            Assert.Equal(1, r.RoomsFitted);
        }

        [Fact]
        public void AFitWithNoScaleKeepsTheScale()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Go(3, "Rock", 4, 6), S.Tr(4, 3, 0, S.Pos(2, 1, 3)), S.MeshFilter(6, 3, BaseMesh), S.Roots(1, 4));
            var options = new MergeOptions();
            options.Fits[3] = new ObjectFit { Place = new[] { 4.0, 0.5, 6.0 } };
            SceneDocument t = S.Merged(SceneMerger.Merge(b, o, options)).ById[4];
            Assert.Contains("{x: 1, y: 1, z: 1}", t.Find("m_LocalScale").Text);
        }

        [Fact]
        public void AFitMovesAPrefabInstanceAndAddsTheScaleOverridesItLacks()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Prefab(3, "plant", 2, 1, 3), S.Roots(1, 3));
            var options = new MergeOptions();
            options.Fits[3] = new ObjectFit { Place = new[] { 5.0, 0.0, 6.0 }, Scale = new[] { 2.0, 3.0, 4.0 } };
            MergeResult r = SceneMerger.Merge(b, o, options);
            string text = S.Merged(r).ById[3].Text;

            Assert.Contains("propertyPath: m_LocalPosition.x\n      value: 5\n", text);
            Assert.Contains("propertyPath: m_LocalPosition.z\n      value: 6\n", text);
            Assert.Contains("propertyPath: m_LocalScale.x\n      value: 2\n", text);
            Assert.Contains("propertyPath: m_LocalScale.y\n      value: 3\n", text);
            Assert.Contains("propertyPath: m_LocalScale.z\n      value: 4\n", text);
            Assert.Equal(1, r.RoomsFitted);
        }

        [Fact]
        public void AFitChangesAnExistingScaleOverrideInsteadOfAddingAnother()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            string plant = S.Instance(3, 0, "plant", S.At(2, 1, 3) + S.Mod("m_LocalScale.x", "1") + S.Mod("m_Name", "Plant"));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), plant, S.Roots(1, 3));
            var options = new MergeOptions();
            options.Fits[3] = new ObjectFit { Scale = new[] { 7.0, 8.0, 9.0 } };
            string text = S.Merged(SceneMerger.Merge(b, o, options)).ById[3].Text;

            Assert.Contains("propertyPath: m_LocalScale.x\n      value: 7\n", text);
            Assert.Equal(1, text.Split("propertyPath: m_LocalScale.x").Length - 1);
        }

        [Fact]
        public void AFitedObjectIsNeverLeftOutAsNothingNearby()
        {
            List<string> docs = S.Room(101, 0, 0, 0);
            docs.Add(S.Prefab(201, "carton", 500, 0, 500, "Carton"));
            SceneFile b = S.SceneOf(S.Room(1, 100, 0, 50), S.RoomRoots(1));
            SceneFile o = S.SceneOf(docs, S.RoomRoots(101).Concat(new long[] { 201 }).ToArray());

            Assert.Equal(LeftOutReason.NothingNearby, SceneMerger.Merge(b, o).LeftOut.Single().Reason);

            var options = new MergeOptions();
            options.Fits[201] = new ObjectFit { Place = new[] { 103.0, 0.0, 52.0 } };
            MergeResult r = SceneMerger.Merge(b, o, options);
            Assert.Empty(r.LeftOut);
            Assert.Contains("value: 103\n", S.Merged(r).ById[201].Text);
        }

        [Fact]
        public void ANudgeAddsOnTopOfAFit()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Prefab(3, "plant", 2, 1, 3), S.Roots(1, 3));
            var options = new MergeOptions();
            options.Fits[3] = new ObjectFit { Place = new[] { 5.0, 0.0, 6.0 } };
            options.Nudges[3] = new[] { 0.5, 0.0, -1.0 };
            string text = S.Merged(SceneMerger.Merge(b, o, options)).ById[3].Text;
            Assert.Contains("propertyPath: m_LocalPosition.x\n      value: 5.5\n", text);
            Assert.Contains("propertyPath: m_LocalPosition.z\n      value: 5\n", text);
        }

        [Fact]
        public void KeepOverridesTheBaseDecidesLayoutRule()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0, name: "Wall (2)"), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(21, "wall", 6, name: "Wall (2)"), S.Roots(21));
            Assert.Equal(LeftOutReason.BaseDecidesLayout, SceneMerger.Merge(b, o).LeftOut.Single().Reason);

            var options = new MergeOptions();
            options.Keep.Add(21);
            MergeResult r = SceneMerger.Merge(b, o, options);
            Assert.Empty(r.LeftOut);
            Assert.True(S.Merged(r).ById.ContainsKey(21));
        }

        [Fact]
        public void KeepOverridesTheNothingNearbyRule()
        {
            List<string> docs = S.Room(101, 0, 0, 0);
            docs.Add(S.Prefab(201, "carton", 500, 0, 500, "Carton"));
            SceneFile b = S.SceneOf(S.Room(1, 100, 0, 50), S.RoomRoots(1));
            SceneFile o = S.SceneOf(docs, S.RoomRoots(101).Concat(new long[] { 201 }).ToArray());

            var options = new MergeOptions();
            options.Keep.Add(201);
            MergeResult r = SceneMerger.Merge(b, o, options);
            Assert.Empty(r.LeftOut);
            Assert.True(S.Merged(r).ById.ContainsKey(201));
        }

        [Fact]
        public void RoomMovesCarryTheirShiftAsNumbersAndPairedBaseObjectsAreListed()
        {
            SceneFile b = S.SceneOf(S.Room(1, 100, 0, 50), S.RoomRoots(1));
            MergeResult r = SceneMerger.Merge(b, S.SceneOf(S.Room(101, 0, 0, 0), S.RoomRoots(101)));

            Assert.Equal(new[] { 100.0, 0.0, 50.0 }, r.RoomMoves.Single().ShiftValues);
            Assert.True(r.PairedBase.IsSupersetOf(new long[] { 1, 2, 3, 4, 5 }));
        }

        [Fact]
<<<<<<< HEAD
        public void AWallCopyIsTheWholePrefabEvenIfThePieceItCameFromHadPartsRemoved()
        {
            // The other scene's piece drops an end post it shares with its neighbour and moves a child: a wall on its own needs both as the prefab has them.
            string childMod = "    - target: {fileID: 99, guid: ggg, type: 3}\n      propertyPath: m_LocalPosition.x\n      value: 5\n      objectReference: {fileID: 0}\n";
            string kit = S.Instance(101, 0, "kit", S.At(0, 0, 0) + S.Mod("m_Name", "WallHigher") + childMod)
                .Replace("    m_RemovedComponents: []\n", "    m_RemovedComponents:\n    - {fileID: 55, guid: ggg, type: 3}\n    m_RemovedGameObjects:\n    - {fileID: 66, guid: ggg, type: 3}\n");
            MergeResult r = SceneMerger.Merge(BaseWithWalls(), S.Scene(kit, S.Roots(101)), Swap(20));
            SceneDocument copy = NewKitCopy(S.Merged(r));

            Assert.Contains("m_RemovedGameObjects: []", copy.Text);
            Assert.Contains("m_RemovedComponents: []", copy.Text);
            Assert.DoesNotContain("fileID: 66", copy.Text);
            Assert.DoesNotContain("fileID: 99", copy.Text);
            Assert.Contains("propertyPath: m_Name\n      value: WallHigher (1)\n", copy.Text);
        }

        [Fact]
=======
>>>>>>> ForEnvDes
        public void ASwapRemovesARootWallAndAddsARootCopyOfTheKit()
        {
            SceneFile b = BaseWithWalls();
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(20));
            SceneFile m = S.Merged(r);

            foreach (long gone in new long[] { 20, 21, 22, 23 }) Assert.False(m.ById.ContainsKey(gone));
            Assert.DoesNotContain(21, RootList(m));
            Assert.Contains(11, RootList(m));

            SceneDocument copy = NewKitCopy(m);
            Assert.NotEqual(101, copy.FileId);
            Assert.False(b.ById.ContainsKey(copy.FileId));
            Assert.Contains(copy.FileId, RootList(m));
            Assert.Contains("m_TransformParent: {fileID: 0}", copy.Text);
            Assert.Contains("m_AddedGameObjects: []", copy.Text);
            Assert.Contains("propertyPath: m_Name\n      value: WallHigher (1)\n", copy.Text);
            Assert.Contains("propertyPath: m_LocalPosition.y\n      value: 2\n", copy.Text);
            Assert.Contains("propertyPath: m_LocalRotation.w\n      value: 0.7071\n", copy.Text);
            Assert.Contains("propertyPath: m_LocalScale.x\n      value: 4\n", copy.Text);
            Assert.Equal(1, r.WallsReplaced);
            Assert.Contains("Base walls replaced or refused:", r.Report);
            Assert.Contains("WallRoot", r.Report);
            Assert.Equal(LeftOutReason.ReplacedBaseWall, r.LeftOut.Single().Reason);
            Assert.Equal(101, r.LeftOut.Single().OtherId);
        }

        [Fact]
        public void ASwapRemovesAWallFromItsParentsChildList()
        {
            MergeResult r = SceneMerger.Merge(BaseWithWalls(), KitScene(), Swap(30));
            SceneFile m = S.Merged(r);

            foreach (long gone in new long[] { 30, 31, 32 }) Assert.False(m.ById.ContainsKey(gone));
            Assert.DoesNotContain("{fileID: 31}", m.ById[11].Find("m_Children").Text);
            Assert.True(m.ById.ContainsKey(20));
            Assert.Contains(NewKitCopy(m).FileId, RootList(m));
            Assert.Equal(1, r.WallsReplaced);
        }

        [Fact]
        public void AWallThatSomethingReferstoIsNotSwapped()
        {
            SceneFile b = BaseWithWalls(S.Go(40, "Switch", 41, 42), S.Tr(41, 40), Link(42, 40, 20));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(20));
            SceneFile m = S.Merged(r);

            Assert.True(m.ById.ContainsKey(20) && m.ById.ContainsKey(21) && m.ById.ContainsKey(23));
            Assert.DoesNotContain(m.Documents, d => d.ClassId == UnityClass.PrefabInstance);
            Assert.Equal(0, r.WallsReplaced);
            Assert.Equal(20, r.WallsKept.Single());
            Assert.Contains("Walls kept because something refers to them:", r.Report);
            Assert.Contains("WallRoot", r.Report);
        }

        [Fact]
        public void AWallWhoseTransformHasChildrenIsNotSwapped()
        {
            // The child's parent link counts as something referring to the wall.
            SceneFile b = S.Scene(
                S.Go(20, "WallRoot", 21), S.Tr(21, 20, 0, S.Pos(0), 31),
                S.Go(30, "Trim", 31), S.Tr(31, 30, 21),
                S.Roots(21));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(20));
            Assert.Equal(0, r.WallsReplaced);
            Assert.True(S.Merged(r).ById.ContainsKey(20));
        }

        [Fact]
        public void ASwapWithAMissingKitLeavesTheWallAlone()
        {
            var options = Swap(20);
            options.WallSwaps[0].KitInstance = 999;
            MergeResult r = SceneMerger.Merge(BaseWithWalls(), KitScene(), options);
            Assert.True(S.Merged(r).ById.ContainsKey(20));
            Assert.Equal(0, r.WallsReplaced);
            Assert.Contains("skipped", r.Report);
        }

        [Fact]
        public void APlainStripCopiesOnlyTheMeshPartsUnderFreshIds()
        {
            SceneFile b = BaseWithWalls(Link(24, 20, 21).Replace("target: {fileID: 21}", "other: 1"));
            // Put the script on the wall's component list too.
            b = S.Scene(b.Documents.Select(d => d.FileId == 20 ? d.Text.Replace("  - component: {fileID: 23}\n", "  - component: {fileID: 23}\n  - component: {fileID: 24}\n") : d.Text).ToArray());

            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 20, Name = "Strip", Position = new[] { 7.0, 8.0, 9.0 }, Scale = new[] { 5.0, 0.5, 0.2 } });
            MergeResult r = SceneMerger.Merge(b, S.Scene(S.Roots()), options);
            SceneFile m = S.Merged(r);

            List<SceneDocument> fresh = m.Documents.Where(d => !b.ById.ContainsKey(d.FileId)).ToList();
            SceneDocument go = fresh.Single(d => d.ClassId == UnityClass.GameObject);
            Assert.Equal("Strip", go.Find("m_Name").Value);
            Assert.Equal(new[] { 4, 23, 65 }, fresh.Where(d => d.ClassId != UnityClass.GameObject).Select(d => d.ClassId).OrderBy(c => c).ToArray());
            Assert.DoesNotContain(fresh, d => d.ClassId == UnityClass.MonoBehaviour);
            Assert.DoesNotContain("fileID: 24", go.Text);
            Assert.All(fresh.Where(d => d.ClassId != UnityClass.GameObject), d => Assert.Contains("m_GameObject: {fileID: " + go.FileId + "}", d.Text));

            SceneDocument t = fresh.Single(d => d.ClassId == 4);
            Assert.Contains("{x: 7, y: 8, z: 9}", t.Find("m_LocalPosition").Text);
            Assert.Contains("{x: 5, y: 0.5, z: 0.2}", t.Find("m_LocalScale").Text);
            Assert.Contains("{fileID: 0}", t.Find("m_Father").Text);
            Assert.Contains("[]", t.Find("m_Children").Text);
            Assert.Contains(t.FileId, RootList(m));
            Assert.Equal(b.ById[21].Text, m.ById[21].Text);
        }

        [Fact]
        public void AStripCanBeCopiedFromAWallThatASwapRemoved()
        {
            var options = Swap(20);
            options.PlainStrips.Add(new PlainStrip { CopyOf = 20, Name = "Strip", Position = new[] { 1.0, 5.0, 3.0 }, Scale = new[] { 1.0, 1.0, 1.0 } });
            SceneFile b = BaseWithWalls();
            SceneFile m = S.Merged(SceneMerger.Merge(b, KitScene(), options));

            Assert.False(m.ById.ContainsKey(20));
            Assert.Single(m.Documents, d => d.ClassId == UnityClass.GameObject && d.Find("m_Name").Value == "Strip");
            Assert.Single(m.Documents, d => d.ClassId == UnityClass.PrefabInstance);
            Assert.Equal(m.Documents.Count, m.ById.Count);
        }

        [Fact]
        public void ABaseResizeMovesAndScalesTheObject()
        {
            // Object 30 sits under a parent at x = 10, so world x 15 is local x 5.
            var options = new MergeOptions();
            options.BaseResizes.Add(new BaseResize { BaseObject = 30, Position = new[] { 15.0, 4.0, 6.0 }, Scale = new[] { 1.0, 3.0, 0.5 } });
            SceneDocument t = S.Merged(SceneMerger.Merge(BaseWithWalls(), S.Scene(S.Roots()), options)).ById[31];

            Assert.Contains("{x: 5, y: 4, z: 6}", t.Find("m_LocalPosition").Text);
            Assert.Contains("{x: 1, y: 3, z: 0.5}", t.Find("m_LocalScale").Text);
        }

        [Fact]
        public void AHiddenRendererIsSwitchedOffAndTheColliderStays()
        {
            SceneFile b = BaseWithWalls();
            var options = new MergeOptions();
            options.HideRenderers.Add(new HideRenderer { BaseObject = 20 });
            SceneFile m = S.Merged(SceneMerger.Merge(b, S.Scene(S.Roots()), options));

            Assert.Contains("m_Enabled: 0", m.ById[22].Text);
            Assert.Equal(b.ById[23].Text, m.ById[23].Text);
            Assert.DoesNotContain("m_Enabled", m.ById[32].Text);
        }

        [Fact]
        public void LeftOutNamesInTheReportMatchTheLeftOutCount()
        {
            var options = Swap(20);
            options.LeaveOut[202] = LeftOutReason.GameplayObject;
            SceneFile b = BaseWithWalls(S.Prefab(50, "wall", 0, name: "Wall (2)"));
            b = S.Scene(b.Documents.Select(d => d.ClassId == UnityClass.SceneRoots ? S.Roots(11, 21, 50) : d.Text).ToArray());
            SceneFile o = S.Scene(S.Prefab(101, "kit", 0, 0, 0, "WallHigher"), S.Prefab(201, "wall", 6, name: "Wall (3)"), S.Prefab(202, "crate", 3, name: "Crate"), S.Roots(101, 201, 202));

            MergeResult r = SceneMerger.Merge(b, o, options);
            Assert.True(r.LeftOut.Count >= 3);

            int listed = 0;
            bool inLeftOut = false;
            foreach (string line in r.Report.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                if (line.StartsWith("Left out:", StringComparison.Ordinal)) inLeftOut = true;
                else if (!line.StartsWith("  ", StringComparison.Ordinal)) inLeftOut = false;
                else if (inLeftOut && line.Trim() != "(none)") listed++;
            }
            Assert.Equal(r.LeftOut.Count, listed);
            Assert.Contains("Objects left out: " + r.LeftOut.Count, r.Report);
        }

        [Fact]
        public void RoomNotesGetTheirOwnSectionInTheReport()
        {
            var options = new MergeOptions();
            options.RoomNotes.Add("Corridor: 6 x 3 m matched to 6 x 3.4 m");
            string report = SceneMerger.Merge(BaseWithWalls(), S.Scene(S.Roots()), options).Report;
            Assert.Contains("Rooms fitted:", report);
            Assert.Contains("Corridor: 6 x 3 m matched to 6 x 3.4 m", report);
        }

        // ---------------------------------------------------------------- prefab-instance walls, like the real scene's

        const string WallRootTarget = "{fileID: 4353, guid: 77616c6c, type: 3}";
        const string WallNameTarget = "{fileID: 2122, guid: 77616c6c, type: 3}";
        const string WallFilterTarget = "{fileID: 3230, guid: 77616c6c, type: 3}";
        const string WallColliderTarget = "{fileID: 8641, guid: 77616c6c, type: 3}";
        const string WallRendererTarget = "{fileID: 777, guid: 77616c6c77616c6c77616c6c77616c6c, type: 3}";

        static string Entry(string target, string path, string value, string reference = "{fileID: 0}")
        {
            return $"    - target: {target}\n      propertyPath: {path}\n      value: {value}\n      objectReference: {reference}\n";
        }

        /// <summary>A wall like Final's: an instance of a wall prefab with its mesh overrides pointing at an embedded mesh.</summary>
        static string WallInstance(long id, long parent, double x, double y, double z, long mesh, string name, string added = "[]")
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            string mods = Entry(WallFilterTarget, "m_Mesh", "", $"{{fileID: {mesh}}}")
                + Entry(WallNameTarget, "m_Name", name)
                + Entry(WallRootTarget, "m_LocalPosition.x", x.ToString(c))
                + Entry(WallRootTarget, "m_LocalPosition.y", y.ToString(c))
                + Entry(WallRootTarget, "m_LocalPosition.z", z.ToString(c))
                + Entry(WallRootTarget, "m_LocalRotation.w", "1")
                + Entry(WallColliderTarget, "m_Mesh", "", $"{{fileID: {mesh}}}");
            return S.Instance(id, parent, "wall", mods, added);
        }

        static string StrippedGo(long id, long instance)
        {
            return $"--- !u!1 &{id} stripped\nGameObject:\n  m_CorrespondingSourceObject: {WallNameTarget}\n  m_PrefabInstance: {{fileID: {instance}}}\n  m_PrefabAsset: {{fileID: 0}}\n";
        }

        /// <summary>
        /// A root wall instance 50 (stripped transform 51, stripped object 52, mesh 90) and a wall instance 60 under the
        /// room 10/11 (stripped transform 61 in the room's child list, mesh 91, or 90 if shared).
        /// </summary>
        static SceneFile BaseWithPrefabWalls(bool sharedMesh = false, params string[] extra)
        {
            var docs = new List<string>
            {
                S.Go(10, "Room", 11), S.Tr(11, 10, 0, S.Pos(10), 61),
                WallInstance(50, 0, 1, 2, 3, 90, "Wall (50)"), S.StrippedTr(51, 50), StrippedGo(52, 50),
                WallInstance(60, 11, 2, 0, 0, sharedMesh ? 90 : 91, "Wall (60)"), S.StrippedTr(61, 60),
                S.Mesh(90, "Mesh A"),
            };
            if (!sharedMesh) docs.Add(S.Mesh(91, "Mesh B"));
            docs.AddRange(extra);
            docs.Add(S.Roots(11, 50));
            return S.Scene(docs.ToArray());
        }

        static SceneFile Crlf(SceneFile scene)
        {
            return SceneFile.Parse(scene.ToText().Replace("\n", "\r\n"), "crlf");
        }

        static void AssertAllCrlf(string text)
        {
            Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex("(?<!\r)\n"), text);
        }

        static void AssertSound(SceneFile merged)
        {
            Assert.Equal(merged.Documents.Count, merged.ById.Count);
            foreach (SceneDocument d in merged.Documents)
                foreach (long id in System.Text.RegularExpressions.Regex.Matches(d.Text, @"\{fileID: (-?\d+)\}").Select(m => long.Parse(m.Groups[1].Value)))
                    Assert.True(id == 0 || merged.ById.ContainsKey(id), d.FileId + " points at missing " + id);
        }

        static List<SceneDocument> Instances(SceneFile scene)
        {
            return scene.Documents.Where(d => d.ClassId == UnityClass.PrefabInstance).ToList();
        }

        [Fact]
        public void ASwapRemovesARootPrefabInstanceWallItsStrippedDocumentsAndItsMesh()
        {
            SceneFile b = BaseWithPrefabWalls();
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(50));
            SceneFile m = S.Merged(r);

            foreach (long gone in new long[] { 50, 51, 52, 90 }) Assert.False(m.ById.ContainsKey(gone), "still there: " + gone);
            Assert.True(m.ById.ContainsKey(60) && m.ById.ContainsKey(61) && m.ById.ContainsKey(91));
            Assert.DoesNotContain(50, RootList(m));
            Assert.Contains(11, RootList(m));

            SceneDocument copy = Instances(m).Single(d => d.FileId != 60);
            Assert.False(b.ById.ContainsKey(copy.FileId));
            Assert.Contains(copy.FileId, RootList(m));
            Assert.Contains("propertyPath: m_Name\n      value: WallHigher (1)\n", copy.Text);
            Assert.Equal(1, r.WallsReplaced);
            Assert.Empty(r.WallsKept);
            Assert.Contains("Wall (50)", r.Report);
            AssertSound(m);
        }

        [Fact]
        public void ASwapRemovesAChildPrefabInstanceWallFromItsParentsChildList()
        {
            SceneFile b = BaseWithPrefabWalls();
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(60));
            SceneFile m = S.Merged(r);

            foreach (long gone in new long[] { 60, 61, 91 }) Assert.False(m.ById.ContainsKey(gone), "still there: " + gone);
            Assert.DoesNotContain("{fileID: 61}", m.ById[11].Find("m_Children").Text);
            Assert.Contains("[]", m.ById[11].Find("m_Children").Text);
            Assert.True(m.ById.ContainsKey(50) && m.ById.ContainsKey(51) && m.ById.ContainsKey(52) && m.ById.ContainsKey(90));
            Assert.Contains(11, RootList(m));
            Assert.Contains(50, RootList(m));
            Assert.Contains("m_TransformParent: {fileID: 0}", Instances(m).Single(d => d.FileId != 50).Text);
            Assert.Equal(1, r.WallsReplaced);
            AssertSound(m);
        }

        [Fact]
        public void AMeshThatAnotherWallStillUsesIsKept()
        {
            SceneFile b = BaseWithPrefabWalls(true);
            SceneFile m = S.Merged(SceneMerger.Merge(b, KitScene(), Swap(50)));

            Assert.False(m.ById.ContainsKey(50));
            Assert.True(m.ById.ContainsKey(90));
            AssertSound(m);
        }

        [Fact]
        public void APlainWallsMeshIsRemovedWithIt()
        {
            SceneFile b = S.Scene(
                S.Go(20, "WallRoot", 21, 22, 23), S.Tr(21, 20, 0, S.Pos(1, 2, 3)), S.MeshFilter(22, 20, "{fileID: 90}"), Box(23, 20),
                S.Mesh(90, "Embedded"), S.Mesh(91, "Unrelated"), S.Roots(21));
            SceneFile m = S.Merged(SceneMerger.Merge(b, KitScene(), Swap(20)));

            Assert.False(m.ById.ContainsKey(90));
            Assert.True(m.ById.ContainsKey(91));
            AssertSound(m);
        }

        [Theory]
        [InlineData(52)]
        [InlineData(51)]
        [InlineData(50)]
        public void APrefabWallThatAnotherInstancesOverrideRefersToIsKept(long target)
        {
            string user = S.Instance(70, 0, "lamp", S.At(0) + Entry("{fileID: 9, guid: 6c616d70, type: 3}", "target", "", $"{{fileID: {target}}}"));
            SceneFile b = BaseWithPrefabWalls(false, user);
            b = S.Scene(b.Documents.Select(d => d.ClassId == UnityClass.SceneRoots ? S.Roots(11, 50, 70) : d.Text).ToArray());

            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(50));
            SceneFile m = S.Merged(r);

            Assert.True(m.ById.ContainsKey(50) && m.ById.ContainsKey(51) && m.ById.ContainsKey(52) && m.ById.ContainsKey(90));
            Assert.Equal(50, r.WallsKept.Single());
            Assert.Equal(0, r.WallsReplaced);
            Assert.Single(Instances(m), d => d.Text.Contains("Wall (50)"));
        }

        [Fact]
        public void APrefabWallThatAScriptReferstoIsKept()
        {
            SceneFile b = BaseWithPrefabWalls(false, S.Go(40, "Switch", 41, 42), S.Tr(41, 40), Link(42, 40, 51));
            b = S.Scene(b.Documents.Select(d => d.ClassId == UnityClass.SceneRoots ? S.Roots(11, 50, 41) : d.Text).ToArray());
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(50));
            Assert.Equal(50, r.WallsKept.Single());
            Assert.True(S.Merged(r).ById.ContainsKey(50));
        }

        [Fact]
        public void ATwoSwapRunGivesUniqueIdsAndTheSameTextEveryTime()
        {
            MergeOptions Options()
            {
                MergeOptions o = Swap(50);
                o.WallSwaps.Add(new WallSwap { BaseWall = 60, KitInstance = 101, Name = "WallHigher (2)", Position = new[] { 5.0, 2.0, 3.0 }, Scale = new[] { 4.0, 3.0, 0.2 } });
                o.PlainStrips.Add(new PlainStrip { CopyOf = 50, Name = "Strip", Position = new[] { 1.0, 5.0, 3.0 }, Scale = new[] { 1.0, 1.0, 1.0 } });
                return o;
            }
            SceneFile b = BaseWithPrefabWalls();

            MergeResult first = SceneMerger.Merge(b, KitScene(), Options());
            MergeResult second = SceneMerger.Merge(b, KitScene(), Options());
            Assert.Equal(first.Text, second.Text);
            Assert.Equal(first.Report, second.Report);

            SceneFile m = S.Merged(first);
            List<SceneDocument> copies = Instances(m);
            Assert.Equal(3, copies.Count);
            Assert.Equal(3, copies.Select(d => d.FileId).Distinct().Count());
            Assert.All(copies, d => Assert.False(b.ById.ContainsKey(d.FileId)));
            Assert.Equal(2, first.WallsReplaced);
            foreach (long gone in new long[] { 50, 51, 52, 60, 61 }) Assert.False(m.ById.ContainsKey(gone));
            Assert.Equal(m.Documents.Count, m.Documents.Select(d => d.FileId).Distinct().Count());
            AssertSound(m);
        }

        [Fact]
        public void AWallWithAnotherKindOfComponentIsRefused()
        {
            SceneFile b = S.Scene(
                S.Go(20, "WallRoot", 21, 22, 25), S.Tr(21, 20, 0, S.Pos(1, 2, 3)), S.Renderer(22, 20),
                "--- !u!54 &25\nRigidbody:\n  m_ObjectHideFlags: 0\n  m_GameObject: {fileID: 20}\n", S.Roots(21));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(20));

            Assert.True(S.Merged(r).ById.ContainsKey(20));
            Assert.Equal(0, r.WallsReplaced);
            Assert.Contains("Rigidbody", r.Report);
            Assert.Empty(r.WallsKept);
        }

        [Fact]
        public void AWallScriptMustBeOnTheAllowedList()
        {
            SceneFile b = S.Scene(
                S.Go(20, "WallRoot", 21, 22, 24), S.Tr(21, 20, 0, S.Pos(1, 2, 3)), S.Renderer(22, 20), S.Script(24, 20, "abc"), S.Roots(21));

            MergeResult refused = SceneMerger.Merge(b, KitScene(), Swap(20));
            Assert.True(S.Merged(refused).ById.ContainsKey(20));
            Assert.Equal(0, refused.WallsReplaced);
            Assert.Contains("allowed wall script", refused.Report);

            MergeOptions options = Swap(20);
            options.AllowedWallScripts.Add("ABC");
            MergeResult allowed = SceneMerger.Merge(b, KitScene(), options);
            SceneFile m = S.Merged(allowed);
            Assert.False(m.ById.ContainsKey(20) || m.ById.ContainsKey(24));
            Assert.Equal(1, allowed.WallsReplaced);

            MergeOptions other = Swap(20);
            other.AllowedWallScripts.Add("def");
            Assert.Equal(0, SceneMerger.Merge(b, KitScene(), other).WallsReplaced);
        }

        [Fact]
        public void APrefabWallWithAddedComponentsIsRefused()
        {
            string added = "    - targetCorrespondingSourceObject: " + WallNameTarget + "\n      insertIndex: -1\n      addedObject: {fileID: 95}\n";
            SceneFile b = S.Scene(
                S.Go(40, "Holder", 41), S.Tr(41, 40),
                WallInstance(50, 0, 1, 2, 3, 90, "Wall (50)", added), StrippedGo(52, 50), S.Script(95, 52, "abc"), S.Mesh(90, "Mesh A"), S.Roots(41, 50));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(50));

            Assert.True(S.Merged(r).ById.ContainsKey(50));
            Assert.Equal(0, r.WallsReplaced);
            Assert.Contains("parts were added", r.Report);
        }

        [Theory]
        [InlineData("script")]
        [InlineData("animator")]
        [InlineData("rigidbody")]
        public void AWallUnderAParentWithGameplayComponentsIsRefused(string kind)
        {
            string comp = kind == "script" ? S.Script(12, 10, "abc")
                : kind == "animator" ? "--- !u!95 &12\nAnimator:\n  m_ObjectHideFlags: 0\n  m_GameObject: {fileID: 10}\n"
                : "--- !u!54 &12\nRigidbody:\n  m_ObjectHideFlags: 0\n  m_GameObject: {fileID: 10}\n";
            SceneFile b = S.Scene(
                S.Go(10, "Room", 11, 12), S.Tr(11, 10, 0, S.Pos(10), 31), comp,
                S.Go(30, "WallChild", 31, 32), S.Tr(31, 30, 11, S.Pos(2)), S.Renderer(32, 30), S.Roots(11));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(30));

            Assert.True(S.Merged(r).ById.ContainsKey(30));
            Assert.Equal(0, r.WallsReplaced);
            Assert.Contains("its parent Room", r.Report);
        }

        [Fact]
        public void ABaseResizeOnAPrefabInstanceSetsItsRootOverrides()
        {
            SceneFile b = BaseWithPrefabWalls();
            var options = new MergeOptions();
            options.BaseResizes.Add(new BaseResize { BaseObject = 50, Position = new[] { 4.0, 5.0, 6.0 }, Scale = new[] { 1.0, 3.0, 0.5 } });
            // Instance 60 sits under the room at x = 10, so world x 15 is local x 5.
            options.BaseResizes.Add(new BaseResize { BaseObject = 60, Position = new[] { 15.0, 0.0, 0.0 } });
            SceneFile m = S.Merged(SceneMerger.Merge(b, S.Scene(S.Roots()), options));

            string text = m.ById[50].Text;
            Assert.Contains($"target: {WallRootTarget}\n      propertyPath: m_LocalPosition.x\n      value: 4\n", text);
            Assert.Contains("propertyPath: m_LocalPosition.y\n      value: 5\n", text);
            Assert.Contains("propertyPath: m_LocalPosition.z\n      value: 6\n", text);
            Assert.Contains($"target: {WallRootTarget}\n      propertyPath: m_LocalScale.y\n      value: 3\n", text);
            Assert.Contains("propertyPath: m_LocalScale.z\n      value: 0.5\n", text);
            Assert.Equal(1, text.Split("propertyPath: m_LocalPosition.x").Length - 1);
            Assert.Contains("propertyPath: m_LocalPosition.x\n      value: 5\n", m.ById[60].Text);
            Assert.DoesNotContain("m_LocalScale", m.ById[60].Text);
            Assert.Equal(b.ById[51].Text, m.ById[51].Text);
        }

        [Fact]
        public void HidingARendererOnAPrefabInstanceAddsAnEnabledOverride()
        {
            SceneFile b = BaseWithPrefabWalls();
            var options = new MergeOptions();
            options.HideRenderers.Add(new HideRenderer { BaseObject = 50, RendererTarget = WallRendererTarget });
            options.HideRenderers.Add(new HideRenderer { BaseObject = 50, RendererTarget = WallRendererTarget });
            SceneFile m = S.Merged(SceneMerger.Merge(b, S.Scene(S.Roots()), options));

            string text = m.ById[50].Text;
            Assert.Contains($"    - target: {WallRendererTarget}\n      propertyPath: m_Enabled\n      value: 0\n      objectReference: {{fileID: 0}}\n", text);
            Assert.Equal(1, text.Split("propertyPath: m_Enabled").Length - 1);
            Assert.Equal(b.ById[60].Text, m.ById[60].Text);
        }

        [Fact]
        public void HidingARendererReplacesAnExistingEnabledOverride()
        {
            string existing = Entry(WallRendererTarget, "m_Enabled", "1");
            SceneFile b = S.Scene(
                S.Instance(50, 0, "wall", S.At(1, 2, 3) + existing + S.Mod("m_Name", "Wall")), S.Roots(50));
            var options = new MergeOptions();
            options.HideRenderers.Add(new HideRenderer { BaseObject = 50, RendererTarget = " " + WallRendererTarget });
            string text = S.Merged(SceneMerger.Merge(b, S.Scene(S.Roots()), options)).ById[50].Text;

            Assert.Contains("propertyPath: m_Enabled\n      value: 0\n", text);
            Assert.DoesNotContain("propertyPath: m_Enabled\n      value: 1\n", text);
            Assert.Equal(1, text.Split("propertyPath: m_Enabled").Length - 1);
        }

        [Fact]
        public void AStripCopiedFromAPrefabInstanceKeepsTheSharedMeshAndUsesTheGivenPlace()
        {
            SceneFile b = BaseWithPrefabWalls();
            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 50, Name = "Strip", Position = new[] { 7.0, 8.0, 9.0 }, Scale = new[] { 5.0, 0.5, 0.2 } });
            MergeResult r = SceneMerger.Merge(b, S.Scene(S.Roots()), options);
            SceneFile m = S.Merged(r);

            SceneDocument copy = Instances(m).Single(d => !b.ById.ContainsKey(d.FileId));
            Assert.Contains(copy.FileId, RootList(m));
            Assert.Contains("m_TransformParent: {fileID: 0}", copy.Text);
            Assert.Contains("propertyPath: m_Name\n      value: Strip\n", copy.Text);
            Assert.Contains("propertyPath: m_LocalPosition.x\n      value: 7\n", copy.Text);
            Assert.Contains("propertyPath: m_LocalScale.y\n      value: 0.5\n", copy.Text);
            Assert.Equal(2, copy.Text.Split("objectReference: {fileID: 90}").Length - 1);
            Assert.True(m.ById.ContainsKey(90));
            Assert.Equal(b.ById[50].Text, m.ById[50].Text);
            Assert.Empty(r.SkippedNotes);
            AssertSound(m);
        }

        [Fact]
        public void AStripFromAPrefabInstanceDropsOverridesThatPointAtOtherObjects()
        {
            string user = Entry(WallRootTarget, "m_Whatever", "", "{fileID: 40}");
            SceneFile b = S.Scene(
                S.Go(40, "Thing", 41), S.Tr(41, 40),
                S.Instance(50, 0, "wall", S.At(1, 2, 3) + S.Mod("m_Name", "Wall") + user), S.Roots(41, 50));
            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 50, Name = "Strip", Position = new[] { 0.0, 0.0, 0.0 } });
            SceneFile m = S.Merged(SceneMerger.Merge(b, S.Scene(S.Roots()), options));

            SceneDocument copy = Instances(m).Single(d => d.FileId != 50);
            Assert.DoesNotContain("m_Whatever", copy.Text);
            Assert.Contains("m_Whatever", m.ById[50].Text);
        }

        [Fact]
        public void AStripFromAPrefabInstanceThatASwapRemovedStillHasItsMesh()
        {
            SceneFile b = BaseWithPrefabWalls();
            MergeOptions options = Swap(50);
            options.PlainStrips.Add(new PlainStrip { CopyOf = 50, Name = "Strip", Position = new[] { 1.0, 5.0, 3.0 }, Scale = new[] { 1.0, 1.0, 1.0 } });
            SceneFile m = S.Merged(SceneMerger.Merge(b, KitScene(), options));

            Assert.False(m.ById.ContainsKey(50));
            Assert.True(m.ById.ContainsKey(90));
            Assert.Equal(3, Instances(m).Count);
            AssertSound(m);
        }

        [Fact]
        public void AStripFromAChildInstanceWithNoPlaceGivenUsesTheWorldPlace()
        {
            // Instance 60 is at local x 2 under the room at x 10, so it is at world x 12.
            SceneFile b = BaseWithPrefabWalls();
            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 60, Name = "Strip" });
            SceneFile m = S.Merged(SceneMerger.Merge(b, S.Scene(S.Roots()), options));

            SceneDocument copy = Instances(m).Single(d => !b.ById.ContainsKey(d.FileId));
            Assert.Contains("propertyPath: m_LocalPosition.x\n      value: 12\n", copy.Text);
            Assert.Contains("m_TransformParent: {fileID: 0}", copy.Text);
            Assert.Contains("propertyPath: m_LocalScale.x\n      value: 1\n", copy.Text);
        }

        [Fact]
        public void AStripFromAParentedObjectWithNoPlaceGivenUsesTheWorldPlaceAndSize()
        {
            // The room is at x 10 and twice the size, so a child at local x 2 is at world x 14 and twice as big.
            SceneFile b = BaseWithWalls();
            b = S.Scene(b.Documents.Select(d => d.FileId == 11 ? d.Text.Replace("m_LocalScale: {x: 1, y: 1, z: 1}", "m_LocalScale: {x: 2, y: 2, z: 2}") : d.Text).ToArray());
            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 30, Name = "Strip" });
            SceneFile m = S.Merged(SceneMerger.Merge(b, S.Scene(S.Roots()), options));

            SceneDocument t = m.Documents.Single(d => d.ClassId == 4 && !b.ById.ContainsKey(d.FileId));
            Assert.Contains("{x: 14, y: 0, z: 0}", t.Find("m_LocalPosition").Text);
            Assert.Contains("{x: 2, y: 2, z: 2}", t.Find("m_LocalScale").Text);
            Assert.Contains("{fileID: 0}", t.Find("m_Father").Text);
        }

        [Fact]
        public void AStripFromAUiObjectIsRefusedWithANote()
        {
            string rect = S.Tr(21, 20, 0, S.Pos(0)).Replace("!u!4 ", "!u!224 ").Replace("Transform:", "RectTransform:");
            SceneFile b = S.Scene(S.Go(20, "Button", 21, 22), rect, S.Renderer(22, 20), S.Roots(21));
            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 20, Name = "Strip" });
            MergeResult r = SceneMerger.Merge(b, S.Scene(S.Roots()), options);

            Assert.Equal(b.Documents.Count, S.Merged(r).Documents.Count);
            Assert.Contains(r.SkippedNotes, n => n.Contains("RectTransform"));
            Assert.Contains("Skipped changes:", r.Report);
        }

        [Fact]
        public void NumberListsOfTheWrongLengthAreSkippedWithNotesInsteadOfThrowing()
        {
            SceneFile b = BaseWithPrefabWalls();
            var options = Swap(50);
            options.WallSwaps[0].Position = new[] { 1.0, 2.0 };
            options.BaseResizes.Add(new BaseResize { BaseObject = 60, Scale = new[] { 1.0 } });
            options.PlainStrips.Add(new PlainStrip { CopyOf = 50, Name = "Strip", Position = new[] { 1.0, 2.0, 3.0, 4.0 } });
            options.Fits[101] = new ObjectFit { Place = new[] { 1.0 } };
            MergeResult r = SceneMerger.Merge(b, KitScene(), options);

            Assert.True(S.Merged(r).ById.ContainsKey(50));
            Assert.Equal(0, r.WallsReplaced);
            Assert.Contains("position needs three numbers", r.Report);
            Assert.Equal(4, r.SkippedNotes.Count(n => n.Contains("three numbers")));
            Assert.Equal(new long[] { 50 }, r.WallsRefused);
            Assert.Contains(r.SkippedNotes, n => n.Contains("fit of object 101"));
        }

        [Fact]
        public void AScaleOnlyFitDoesNotBypassTheNothingNearbyRule()
        {
            List<string> docs = S.Room(101, 0, 0, 0);
            docs.Add(S.Prefab(201, "carton", 500, 0, 500, "Carton"));
            SceneFile b = S.SceneOf(S.Room(1, 100, 0, 50), S.RoomRoots(1));
            SceneFile o = S.SceneOf(docs, S.RoomRoots(101).Concat(new long[] { 201 }).ToArray());

            var options = new MergeOptions();
            options.Fits[201] = new ObjectFit { Scale = new[] { 2.0, 2.0, 2.0 } };
            MergeResult r = SceneMerger.Merge(b, o, options);

            Assert.Equal(LeftOutReason.NothingNearby, r.LeftOut.Single().Reason);
            Assert.False(S.Merged(r).ById.ContainsKey(201));
        }

        [Fact]
        public void AFitOnAPrefabInstanceWithNoStoredPlaceIsReported()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Instance(3, 0, "plant", S.Mod("m_Name", "Plant")), S.Roots(1, 3));
            var options = new MergeOptions();
            options.Fits[3] = new ObjectFit { Place = new[] { 5.0, 0.0, 6.0 }, Scale = new[] { 2.0, 3.0, 4.0 } };
            options.Keep.Add(3);
            MergeResult r = SceneMerger.Merge(b, o, options);

            Assert.Equal(2, r.SkippedNotes.Count(n => n.Contains("Plant") && n.Contains("no stored place")));
            Assert.Equal(0, r.RoomsFitted);
            Assert.Contains("Skipped changes:", r.Report);
        }

        [Fact]
        public void UnknownIdsInResizesStripsHidesAndFitsAreReported()
        {
            var options = new MergeOptions();
            options.BaseResizes.Add(new BaseResize { BaseObject = 9991, Scale = new[] { 1.0, 1.0, 1.0 } });
            options.PlainStrips.Add(new PlainStrip { CopyOf = 9992, Name = "Strip" });
            options.HideRenderers.Add(new HideRenderer { BaseObject = 9993 });
            options.Fits[9994] = new ObjectFit { Place = new[] { 1.0, 2.0, 3.0 } };
            MergeResult r = SceneMerger.Merge(BaseWithWalls(), S.Scene(S.Roots()), options);

            Assert.Equal(4, r.SkippedNotes.Count);
            Assert.Contains(r.SkippedNotes, n => n.Contains("9991"));
            Assert.Contains(r.SkippedNotes, n => n.Contains("9992"));
            Assert.Contains(r.SkippedNotes, n => n.Contains("9993"));
            Assert.Contains(r.SkippedNotes, n => n.Contains("9994"));
            Assert.Contains("Skipped changes:", r.Report);
        }

        [Fact]
        public void HidingAPrefabInstanceWithNoTargetOrAnObjectWithNoRendererIsReported()
        {
            var options = new MergeOptions();
            options.HideRenderers.Add(new HideRenderer { BaseObject = 50 });
            options.HideRenderers.Add(new HideRenderer { BaseObject = 40 });
            SceneFile b = BaseWithPrefabWalls(false, S.Go(40, "Empty", 41), S.Tr(41, 40));
            b = S.Scene(b.Documents.Select(d => d.ClassId == UnityClass.SceneRoots ? S.Roots(11, 50, 41) : d.Text).ToArray());
            MergeResult r = SceneMerger.Merge(b, S.Scene(S.Roots()), options);

            Assert.Equal(2, r.SkippedNotes.Count);
            Assert.Equal(b.ById[50].Text, S.Merged(r).ById[50].Text);
        }

        [Theory]
        [InlineData("Wall: 2", "'Wall: 2'")]
        [InlineData("Wall (3)", "Wall (3)")]
        [InlineData("It's", "It's")]
        [InlineData("'Quoted'", "'''Quoted'''")]
        [InlineData("123", "'123'")]
        [InlineData("1.5", "'1.5'")]
        [InlineData("true", "'true'")]
        [InlineData("No", "'No'")]
        [InlineData("#tag", "'#tag'")]
        [InlineData("a #b", "'a #b'")]
        [InlineData(" lead", "' lead'")]
        [InlineData("ends:", "'ends:'")]
        [InlineData("-dash", "'-dash'")]
        [InlineData("[list]", "'[list]'")]
        [InlineData("two  spaces", "two  spaces")]
        public void NamesAreQuotedWhenYamlNeedsIt(string name, string written)
        {
            var options = Swap(20);
            options.WallSwaps[0].Name = name;
            options.PlainStrips.Add(new PlainStrip { CopyOf = 30, Name = name });
            SceneFile b = BaseWithWalls();
            SceneFile m = S.Merged(SceneMerger.Merge(b, KitScene(), options));

            Assert.Contains("propertyPath: m_Name\n      value: " + written + "\n", NewKitCopy(m).Text);
            SceneDocument strip = m.Documents.Single(d => d.ClassId == UnityClass.GameObject && !b.ById.ContainsKey(d.FileId));
            Assert.Equal("  m_Name: " + written + "\n", strip.Find("m_Name").Text);
        }

        // ---------------------------------------------------------------- Windows line endings

        [Fact]
        public void CrlfASwapOfARootPrefabInstanceKeepsEveryLineEnding()
        {
            SceneFile b = Crlf(BaseWithPrefabWalls());
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(50));
            AssertAllCrlf(r.Text);
            SceneFile m = S.Merged(r);
            Assert.False(m.ById.ContainsKey(50) || m.ById.ContainsKey(90));
            Assert.Equal(1, r.WallsReplaced);
            Assert.Contains("propertyPath: m_Name\r\n      value: WallHigher (1)\r\n", Instances(m).Single(d => d.FileId != 60).Text);
            AssertSound(m);
        }

        [Fact]
        public void CrlfASwapOfAChildPrefabInstanceKeepsEveryLineEnding()
        {
            MergeResult r = SceneMerger.Merge(Crlf(BaseWithPrefabWalls()), KitScene(), Swap(60));
            AssertAllCrlf(r.Text);
            SceneFile m = S.Merged(r);
            Assert.False(m.ById.ContainsKey(60));
            Assert.Equal("  m_Children: []\r\n", m.ById[11].Find("m_Children").Text);
            Assert.Equal(1, r.WallsReplaced);
            AssertSound(m);
        }

        [Fact]
        public void CrlfAResizeOfAPrefabInstanceKeepsEveryLineEnding()
        {
            var options = new MergeOptions();
            options.BaseResizes.Add(new BaseResize { BaseObject = 50, Position = new[] { 4.0, 5.0, 6.0 }, Scale = new[] { 1.0, 3.0, 0.5 } });
            MergeResult r = SceneMerger.Merge(Crlf(BaseWithPrefabWalls()), S.Scene(S.Roots()), options);
            AssertAllCrlf(r.Text);
            Assert.Contains("propertyPath: m_LocalScale.y\r\n      value: 3\r\n", S.Merged(r).ById[50].Text);
        }

        [Fact]
        public void CrlfHidingARendererOnAPrefabInstanceKeepsEveryLineEnding()
        {
            var options = new MergeOptions();
            options.HideRenderers.Add(new HideRenderer { BaseObject = 50, RendererTarget = WallRendererTarget });
            MergeResult r = SceneMerger.Merge(Crlf(BaseWithPrefabWalls()), S.Scene(S.Roots()), options);
            AssertAllCrlf(r.Text);
            Assert.Contains("propertyPath: m_Enabled\r\n      value: 0\r\n", S.Merged(r).ById[50].Text);
        }

        [Fact]
        public void CrlfAStripFromAPrefabInstanceKeepsEveryLineEnding()
        {
            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 60, Name = "Strip", Scale = new[] { 2.0, 2.0, 2.0 } });
            MergeResult r = SceneMerger.Merge(Crlf(BaseWithPrefabWalls()), S.Scene(S.Roots()), options);
            AssertAllCrlf(r.Text);
            SceneFile m = S.Merged(r);
            SceneDocument copy = Instances(m).Single(d => d.FileId != 50 && d.FileId != 60);
            Assert.Contains("propertyPath: m_LocalScale.x\r\n      value: 2\r\n", copy.Text);
            AssertSound(m);
        }

        [Fact]
        public void CrlfAStripFromAPlainObjectAndAHideKeepEveryLineEnding()
        {
            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 30, Name = "Strip: one" });
            options.HideRenderers.Add(new HideRenderer { BaseObject = 20 });
            MergeResult r = SceneMerger.Merge(Crlf(BaseWithWalls()), S.Scene(S.Roots()), options);
            AssertAllCrlf(r.Text);
            Assert.Contains("m_Name: 'Strip: one'\r\n", r.Text);
        }

        [Fact]
        public void CrlfASwapOfAPlainWallKeepsEveryLineEnding()
        {
            MergeResult r = SceneMerger.Merge(Crlf(BaseWithWalls()), KitScene(), Swap(20));
            AssertAllCrlf(r.Text);
            Assert.Equal(1, r.WallsReplaced);
        }

        // ---------------------------------------------------------------- second review

        [Fact]
        public void RefusedSwapsAreInTheSkippedNotesAndWallsRefused()
        {
            SceneFile b = S.Scene(
                S.Go(20, "WallRoot", 21, 22, 25), S.Tr(21, 20, 0, S.Pos(1, 2, 3)), S.Renderer(22, 20),
                "--- !u!54 &25\nRigidbody:\n  m_ObjectHideFlags: 0\n  m_GameObject: {fileID: 20}\n",
                S.Go(30, "WallOk", 31, 32), S.Tr(31, 30, 0, S.Pos(5)), S.Renderer(32, 30), S.Roots(21, 31));
            MergeOptions options = Swap(20);
            options.WallSwaps.Add(new WallSwap { BaseWall = 30, KitInstance = 101, Name = "Kit (2)", Position = new[] { 5.0, 2.0, 3.0 } });
            options.WallSwaps.Add(new WallSwap { BaseWall = 9999, KitInstance = 101, Name = "Kit (3)" });
            MergeResult r = SceneMerger.Merge(b, KitScene(), options);

            Assert.Equal(new long[] { 20, 9999 }, r.WallsRefused);
            Assert.Equal(1, r.WallsReplaced);
            Assert.Equal(2, r.SkippedNotes.Count(n => n.StartsWith("wall swap skipped:", StringComparison.Ordinal)));
            Assert.Contains(r.SkippedNotes, n => n.Contains("WallRoot") && n.Contains("Rigidbody"));
            Assert.Contains("Base walls replaced or refused:", r.Report);
            Assert.Contains("Skipped changes:", r.Report);
            Assert.Empty(r.WallsKept);
        }

        [Fact]
        public void AWallThatIsReferredToIsKeptNotRefused()
        {
            SceneFile b = BaseWithWalls(S.Go(40, "Switch", 41, 42), S.Tr(41, 40), Link(42, 40, 20));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(20));
            Assert.Equal(20, r.WallsKept.Single());
            Assert.Empty(r.WallsRefused);
        }

        [Theory]
        [InlineData("m_Layer", "9")]
        [InlineData("m_IsActive", "0")]
        [InlineData("m_IsTrigger", "1")]
        [InlineData("m_Material", "")]
        public void APrefabWallThatOverridesMoreThanItsShapeIsRefused(string path, string value)
        {
            string reference = path == "m_Material" ? "{fileID: 13400000, guid: abc, type: 2}" : "{fileID: 0}";
            SceneFile b = S.Scene(
                S.Instance(50, 0, "wall", S.At(1, 2, 3) + S.Mod("m_Name", "Wall (50)") + Entry(WallColliderTarget, path, value, reference)), S.Roots(50));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(50));

            Assert.True(S.Merged(r).ById.ContainsKey(50));
            Assert.Equal(0, r.WallsReplaced);
            Assert.Equal(50, r.WallsRefused.Single());
            Assert.Contains(path, r.SkippedNotes.Single());
        }

        [Fact]
        public void APrefabWallWithOnlyShapePlaceAndLookOverridesStillSwaps()
        {
            string shape = Entry(WallFilterTarget, "m_Positions.Array.data[0].x", "1.5")
                + Entry(WallFilterTarget, "'m_SelectedVertices.Array.data[0]'", "3")
                + Entry(WallFilterTarget, "m_SelectedEdges.Array.data[0].a", "3")
                + Entry(WallFilterTarget, "m_Textures0.Array.data[2].y", "0.5")
                + Entry(WallFilterTarget, "m_Tangents.Array.data[1].z", "0.5")
                + Entry(WallFilterTarget, "m_VersionIndex", "1200")
                + Entry(WallColliderTarget, "m_Size.z", "2")
                + Entry(WallColliderTarget, "m_Center.y", "1")
                + Entry(WallRendererTarget, "m_Enabled", "1")
                + Entry(WallRendererTarget, "'m_Materials.Array.data[0]'", "", "{fileID: 2100000, guid: abc, type: 2}")
                + Entry(WallRootTarget, "m_LocalScale.z", "1.7")
                + Entry(WallRootTarget, "m_LocalEulerAnglesHint.y", "180");
            SceneFile b = S.Scene(
                S.Instance(50, 0, "wall", S.At(1, 2, 3) + S.Mod("m_Name", "Wall (50)") + shape), S.Roots(50));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(50));

            Assert.False(S.Merged(r).ById.ContainsKey(50));
            Assert.Equal(1, r.WallsReplaced);
            Assert.Empty(r.WallsRefused);
        }

        [Theory]
        [InlineData("inactive")]
        [InlineData("layer")]
        [InlineData("tag")]
        public void APlainWallThatIsInactiveOnALayerOrTaggedIsRefused(string kind)
        {
            string go = S.GoTagged(20, "WallRoot", kind == "tag" ? "Finish" : "Untagged", 21, 22);
            if (kind == "inactive") go = go.Replace("m_IsActive: 1", "m_IsActive: 0");
            if (kind == "layer") go = go.Replace("m_Layer: 0", "m_Layer: 9");
            SceneFile b = S.Scene(go, S.Tr(21, 20, 0, S.Pos(1, 2, 3)), S.Renderer(22, 20), S.Roots(21));
            MergeResult r = SceneMerger.Merge(b, KitScene(), Swap(20));

            Assert.True(S.Merged(r).ById.ContainsKey(20));
            Assert.Equal(20, r.WallsRefused.Single());
            Assert.Equal(0, r.WallsReplaced);
        }

        [Theory]
        [InlineData("{fileID: 777, guid: 77616c6c, type: 3}")]
        [InlineData("{fileID: 777, guid: 77616C6C77616C6C77616C6C77616C6C, type: 3}")]
        [InlineData("{fileID: 777, guid: 77616c6c77616c6c77616c6c77616c6c, type: 2}")]
        [InlineData("{fileID: x, guid: 77616c6c77616c6c77616c6c77616c6c, type: 3}")]
        [InlineData("renderer")]
        public void AMalformedRendererTargetIsSkippedWithANote(string target)
        {
            SceneFile b = BaseWithPrefabWalls();
            var options = new MergeOptions();
            options.HideRenderers.Add(new HideRenderer { BaseObject = 50, RendererTarget = target });
            MergeResult r = SceneMerger.Merge(b, S.Scene(S.Roots()), options);

            Assert.Equal(b.ById[50].Text, S.Merged(r).ById[50].Text);
            Assert.Contains("is not of the form", r.SkippedNotes.Single());
        }

        [Fact]
        public void AWellFormedRendererTargetIsAccepted()
        {
            var options = new MergeOptions();
            options.HideRenderers.Add(new HideRenderer { BaseObject = 50, RendererTarget = "{fileID: -5, guid: 0123456789abcdef0123456789abcdef, type: 3}" });
            MergeResult r = SceneMerger.Merge(BaseWithPrefabWalls(), S.Scene(S.Roots()), options);
            Assert.Empty(r.SkippedNotes);
            Assert.Contains("target: {fileID: -5, guid: 0123456789abcdef0123456789abcdef, type: 3}\n      propertyPath: m_Enabled", S.Merged(r).ById[50].Text);
        }

        [Fact]
        public void AStripCopyOfAPlainObjectBelongsToNoPrefab()
        {
            string link = "  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 77}\n  m_PrefabAsset: {fileID: 0}\n";
            string Linked(string doc) { return doc.Replace("  m_ObjectHideFlags: 0\n", "  m_ObjectHideFlags: 0\n" + link); }
            SceneFile b = S.Scene(
                S.Prefab(77, "holder", 0), Linked(S.Go(30, "Trim", 31, 32)), Linked(S.Tr(31, 30, 0, S.Pos(2))), Linked(S.Renderer(32, 30)), S.Roots(77, 31));
            var options = new MergeOptions();
            options.PlainStrips.Add(new PlainStrip { CopyOf = 30, Name = "Strip", Position = new[] { 1.0, 2.0, 3.0 } });
            SceneFile m = S.Merged(SceneMerger.Merge(b, S.Scene(S.Roots()), options));

            List<SceneDocument> copies = m.Documents.Where(d => !b.ById.ContainsKey(d.FileId) && d.ClassId != UnityClass.SceneRoots).ToList();
            Assert.Equal(3, copies.Count);
            Assert.All(copies, d =>
            {
                Assert.Equal("  m_PrefabInstance: {fileID: 0}\n", d.Find("m_PrefabInstance").Text);
                Assert.Equal("  m_PrefabAsset: {fileID: 0}\n", d.Find("m_PrefabAsset").Text);
            });
            Assert.Contains("fileID: 77", m.ById[30].Text);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void NonFiniteNumbersInAnyOptionArrayAreSkippedWithNotes(double bad)
        {
            SceneFile b = BaseWithPrefabWalls();
            MergeOptions options = Swap(50);
            options.WallSwaps[0].Rotation = new[] { 0.0, bad, 0.0, 1.0 };
            options.BaseResizes.Add(new BaseResize { BaseObject = 60, Scale = new[] { 1.0, bad, 1.0 } });
            options.PlainStrips.Add(new PlainStrip { CopyOf = 60, Name = "Strip", Position = new[] { bad, 0.0, 0.0 } });
            options.Fits[101] = new ObjectFit { Place = new[] { 1.0, 2.0, bad } };
            MergeResult r = SceneMerger.Merge(b, KitScene(), options);
            SceneFile m = S.Merged(r);

            Assert.Equal(b.ById[60].Text, m.ById[60].Text);
            Assert.True(m.ById.ContainsKey(50));
            Assert.Equal(4, r.SkippedNotes.Count(n => n.Contains("not finite")));
            Assert.DoesNotContain("NaN", r.Text);
            Assert.DoesNotContain("Infinity", r.Text);
        }

        [Fact]
        public void ANonFiniteNudgeIsSkippedWithANote()
        {
            SceneFile b = S.Scene(S.Prefab(1, "wall", 0), S.Roots(1));
            SceneFile o = S.Scene(S.Prefab(1, "wall", 0), S.Prefab(3, "plant", 2, 1, 3), S.Roots(1, 3));
            var options = new MergeOptions();
            options.Fits[3] = new ObjectFit { Place = new[] { 5.0, 0.0, 6.0 } };
            options.Nudges[3] = new[] { double.NaN, 0.0, 0.0 };
            MergeResult r = SceneMerger.Merge(b, o, options);
            Assert.Contains("value: 5\n", S.Merged(r).ById[3].Text);
            Assert.Contains(r.SkippedNotes, n => n.Contains("nudge") && n.Contains("finite"));
        }

        const string InnerNameTarget = "{fileID: 2123, guid: 6b6974, type: 3}";

        static SceneFile KitWithTwoNames(bool withStrippedGo)
        {
            string kit = S.Instance(101, 0, "kit", S.At(0, 0, 0) + Entry(WallNameTarget, "m_Name", "Outer") + Entry(InnerNameTarget, "m_Name", "Inner"));
            string stripped = $"--- !u!1 &102 stripped\nGameObject:\n  m_CorrespondingSourceObject: {InnerNameTarget}\n  m_PrefabInstance: {{fileID: 101}}\n  m_PrefabAsset: {{fileID: 0}}\n";
            return withStrippedGo ? S.Scene(kit, stripped, S.Roots(101)) : S.Scene(kit, S.Roots(101));
        }

        [Fact]
        public void TheRenameTakesTheNameOverrideOfTheObjectTheSceneKeepsAStrippedGameObjectFor()
        {
            MergeResult r = SceneMerger.Merge(BaseWithWalls(), KitWithTwoNames(true), Swap(20));
            string text = NewKitCopy(S.Merged(r)).Text;
            Assert.Contains($"target: {WallNameTarget}\n      propertyPath: m_Name\n      value: Outer\n", text);
            Assert.Contains($"target: {InnerNameTarget}\n      propertyPath: m_Name\n      value: WallHigher (1)\n", text);
        }

        [Fact]
        public void TheRenameKeepsTakingTheFirstNameOverrideWhenNothingTellsTheRootObject()
        {
            MergeResult r = SceneMerger.Merge(BaseWithWalls(), KitWithTwoNames(false), Swap(20));
            string text = NewKitCopy(S.Merged(r)).Text;
            Assert.Contains($"target: {WallNameTarget}\n      propertyPath: m_Name\n      value: WallHigher (1)\n", text);
            Assert.Contains($"target: {InnerNameTarget}\n      propertyPath: m_Name\n      value: Inner\n", text);
        }
    }

    /// <summary>Checks against the project's real scenes. Each test passes quietly if the scene is not on this branch.</summary>
    public class RealSceneTests
    {
        static string SceneFolder()
        {
            string dir = AppContext.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "Assets", "Out of Scale")))
                dir = Path.GetDirectoryName(dir);
            return dir == null ? null : Path.Combine(dir, "Assets", "Out of Scale");
        }

        static IEnumerable<string> RealScenes()
        {
            string folder = SceneFolder();
            return folder == null ? Enumerable.Empty<string>() : Directory.GetFiles(folder, "*.unity");
        }

        [Fact]
        public void EveryRealSceneRoundTripsByteForByte()
        {
            foreach (string path in RealScenes())
            {
                byte[] bytes = File.ReadAllBytes(path);
                SceneFile scene;
                try { scene = SceneFile.FromBytes(bytes, path); }
                catch (SceneParseException e) when (e.Message.Contains("LFS")) { continue; }
                Assert.True(bytes.SequenceEqual(new UTF8Encoding(false).GetBytes(scene.ToText())), path);
            }
        }

        [Fact]
        public void MergingARealSceneWithItselfIsByteIdentical()
        {
            foreach (string path in RealScenes())
            {
                if (new FileInfo(path).Length > 50_000_000) continue;
                SceneFile a;
                try { a = SceneFile.Load(path); }
                catch (SceneParseException) { continue; }
                MergeResult r = SceneMerger.Merge(a, SceneFile.Load(path));
                Assert.True(a.ToText() == r.Text, path);
            }
        }
    }
}
