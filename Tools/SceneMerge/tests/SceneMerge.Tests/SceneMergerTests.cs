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
            var sb = new StringBuilder($"--- !u!1 &{id}\nGameObject:\n  m_ObjectHideFlags: 0\n  serializedVersion: 6\n  m_Component:\n");
            foreach (long c in comps) sb.Append($"  - component: {{fileID: {c}}}\n");
            sb.Append($"  m_Layer: 0\n  m_Name: {name}\n  m_IsActive: 1\n");
            return sb.ToString();
        }

        public static string Tr(long id, long go, long father = 0, string pos = "{x: 0, y: 0, z: 0}", params long[] children)
        {
            var sb = new StringBuilder($"--- !u!4 &{id}\nTransform:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_LocalPosition: {pos}\n");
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
            return $"--- !u!23 &{id}\nMeshRenderer:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_Materials:\n  - {{fileID: 2100000, guid: {material}, type: 2}}\n";
        }

        public static string Light(long id, long go)
        {
            return $"--- !u!108 &{id}\nLight:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_Intensity: 2\n";
        }

        public static string MeshFilter(long id, long go, string mesh)
        {
            return $"--- !u!33 &{id}\nMeshFilter:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {go}}}\n  m_Mesh: {mesh}\n";
        }

        public static string Mesh(long id, string name)
        {
            return $"--- !u!43 &{id}\nMesh:\n  m_ObjectHideFlags: 0\n  m_Name: {name}\n";
        }

        public static string Instance(long id, long parent, string guid, string mods, string added = "[]")
        {
            string modsText = mods.Length == 0 ? "    m_Modifications: []\n" : "    m_Modifications:\n" + mods;
            string addedText = added == "[]" ? "    m_AddedComponents: []\n" : "    m_AddedComponents:\n" + added;
            return $"--- !u!1001 &{id}\nPrefabInstance:\n  m_ObjectHideFlags: 0\n  serializedVersion: 2\n  m_Modification:\n    serializedVersion: 3\n    m_TransformParent: {{fileID: {parent}}}\n{modsText}    m_RemovedComponents: []\n    m_AddedGameObjects: []\n{addedText}  m_SourcePrefab: {{fileID: 100100000, guid: {guid}, type: 3}}\n";
        }

        public static string Mod(string path, string value)
        {
            return $"    - target: {{fileID: 7, guid: ggg, type: 3}}\n      propertyPath: {path}\n      value: {value}\n      objectReference: {{fileID: 0}}\n";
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

    public class MergeTests
    {
        static SceneMerger Analyze(SceneFile b, SceneFile o, MergeOptions options = null)
        {
            return SceneMerger.Analyze(b, o, options);
        }

        [Fact]
        public void MergingASceneWithItselfChangesNothing()
        {
            SceneFile a = S.Scene(S.Go(1, "A", 2), S.Tr(2, 1), S.Roots(2));
            MergeResult r = Analyze(a, S.Scene(S.Go(1, "A", 2), S.Tr(2, 1), S.Roots(2))).Merge();
            Assert.Equal(a.ToText(), r.Text);
            Assert.Equal(0, r.ObjectsAdded);
        }

        [Fact]
        public void ObjectOnlyInOtherIsAddedAsARoot()
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Go(3, "Tree", 4), S.Tr(4, 3), S.Roots(2, 4));
            MergeResult r = Analyze(b, o).Merge();
            SceneFile m = S.Merged(r);

            Assert.Equal(1, r.ObjectsAdded);
            Assert.Equal("Tree", S.NameOf(m, 3));
            Assert.Contains("{fileID: 4}", m.Documents.Last().Text);
            Assert.Equal(UnityClass.SceneRoots, m.Documents.Last().ClassId);
        }

        [Fact]
        public void ObjectOnlyInBaseIsKept()
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Go(3, "Door", 4), S.Tr(4, 3), S.Roots(2, 4));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile m = S.Merged(Analyze(b, o).Merge());
            Assert.Equal("Door", S.NameOf(m, 3));
        }

        [Fact]
        public void NewObjectUnderASharedObjectStaysAttached()
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1, 0, "{x: 0, y: 0, z: 0}", 4), S.Go(3, "Vase", 4), S.Tr(4, 3, 2), S.Roots(2));
            SceneFile m = S.Merged(Analyze(b, o).Merge());

            Assert.Contains("{fileID: 4}", m.ById[2].Find("m_Children").Text);
            Assert.DoesNotContain("{fileID: 4}", m.Documents.Last().Text);
        }

        [Fact]
        public void LookComesFromOtherAndTheRestFromBaseByDefault()
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2, 5), S.Tr(2, 1, 0, "{x: 1, y: 0, z: 0}"), S.Renderer(5, 1, "basemat"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2, 5), S.Tr(2, 1, 0, "{x: 9, y: 0, z: 0}"), S.Renderer(5, 1, "envmat"), S.Roots(2));
            MergeResult r = Analyze(b, o).Merge();
            SceneFile m = S.Merged(r);

            Assert.Contains("envmat", m.ById[5].Text);
            Assert.Contains("x: 1,", m.ById[2].Find("m_LocalPosition").Text);
            Assert.Equal(1, r.SettingsFromOther);
            Assert.Equal(1, r.SettingsKeptFromBase);
        }

        [Fact]
        public void EachDifferenceCanBeChangedByHand()
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2, 5), S.Tr(2, 1, 0, "{x: 1, y: 0, z: 0}"), S.Renderer(5, 1, "basemat"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2, 5), S.Tr(2, 1, 0, "{x: 9, y: 0, z: 0}"), S.Renderer(5, 1, "envmat"), S.Roots(2));
            SceneMerger merger = Analyze(b, o);
            merger.ComputeDifferences();

            merger.Differences.Single(d => d.Setting == "m_LocalPosition").Choice = DifferenceChoice.UseOther;
            merger.Differences.Single(d => d.Setting == "m_Materials").Choice = DifferenceChoice.KeepBase;

            SceneFile m = S.Merged(merger.Merge());
            Assert.Contains("x: 9,", m.ById[2].Find("m_LocalPosition").Text);
            Assert.Contains("basemat", m.ById[5].Text);
        }

        [Theory]
        [InlineData(DifferenceDefault.KeepBase, "basemat", "x: 1,")]
        [InlineData(DifferenceDefault.UseOther, "envmat", "x: 9,")]
        public void DifferenceDefaultCanBeChanged(DifferenceDefault setting, string material, string position)
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2, 5), S.Tr(2, 1, 0, "{x: 1, y: 0, z: 0}"), S.Renderer(5, 1, "basemat"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2, 5), S.Tr(2, 1, 0, "{x: 9, y: 0, z: 0}"), S.Renderer(5, 1, "envmat"), S.Roots(2));
            SceneFile m = S.Merged(Analyze(b, o, new MergeOptions { DifferenceDefault = setting }).Merge());
            Assert.Contains(material, m.ById[5].Text);
            Assert.Contains(position, m.ById[2].Find("m_LocalPosition").Text);
        }

        static SceneMerger MovedLamp(MergeOptions options = null)
        {
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1, 0, "{x: 1, y: 0, z: 0}"), S.Light(6, 1), S.Go(3, "Wall", 4), S.Tr(4, 3, 0, "{x: 1, y: 0, z: 0}"), S.Roots(2, 4));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1, 0, "{x: 9, y: 0, z: 0}"), S.Light(6, 1), S.Go(3, "Wall", 4), S.Tr(4, 3, 0, "{x: 9, y: 0, z: 0}"), S.Roots(2, 4));
            return Analyze(b, o, options);
        }

        [Fact]
        public void ALightsPositionComesFromOtherButAWallsDoesNot()
        {
            SceneFile m = S.Merged(MovedLamp().Merge());
            Assert.Contains("x: 9,", m.ById[2].Find("m_LocalPosition").Text);
            Assert.Contains("x: 1,", m.ById[4].Find("m_LocalPosition").Text);
        }

        [Fact]
        public void ALightsPositionCanStillBeKeptByHand()
        {
            SceneMerger merger = MovedLamp();
            merger.ComputeDifferences();
            DifferenceItem lamp = merger.Differences.Single(d => d.ObjectPath == "Lamp");
            Assert.Equal(DifferenceChoice.UseOther, lamp.Choice);
            lamp.Choice = DifferenceChoice.KeepBase;
            Assert.Contains("x: 1,", S.Merged(merger.Merge()).ById[2].Find("m_LocalPosition").Text);
        }

        [Fact]
        public void KeepBaseDefaultAlsoKeepsALightsPosition()
        {
            SceneFile m = S.Merged(MovedLamp(new MergeOptions { DifferenceDefault = DifferenceDefault.KeepBase }).Merge());
            Assert.Contains("x: 1,", m.ById[2].Find("m_LocalPosition").Text);
        }

        [Fact]
        public void ALightMovedToANewParentFollowsThatParent()
        {
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1), S.Light(6, 1), S.Go(3, "Room", 4), S.Tr(4, 3), S.Roots(2, 4));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1, 4), S.Light(6, 1), S.Go(3, "Room", 4), S.Tr(4, 3, 0, "{x: 0, y: 0, z: 0}", 2), S.Roots(4));
            SceneFile m = S.Merged(Analyze(b, o).Merge());

            Assert.Contains("m_Father: {fileID: 4}", m.ById[2].Text);
            Assert.Contains("{fileID: 2}", m.ById[4].Find("m_Children").Text);
            Assert.DoesNotContain("{fileID: 2}", m.Documents.Last().Text);
        }

        [Fact]
        public void ALightsScaleStaysWithTheBase()
        {
            string Scaled(long id, string scale) => $"--- !u!4 &{id}\nTransform:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: 1}}\n  m_LocalScale: {scale}\n  m_Children: []\n  m_Father: {{fileID: 0}}\n";
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2, 6), Scaled(2, "{x: 1, y: 1, z: 1}"), S.Light(6, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2, 6), Scaled(2, "{x: 5, y: 5, z: 5}"), S.Light(6, 1), S.Roots(2));
            Assert.Contains("x: 1,", S.Merged(Analyze(b, o).Merge()).ById[2].Find("m_LocalScale").Text);
        }

        [Fact]
        public void ComponentAddedInOtherIsAddedToTheSharedObject()
        {
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1), S.Light(6, 1), S.Roots(2));
            MergeResult r = Analyze(b, o).Merge();
            SceneFile m = S.Merged(r);

            Assert.Equal(1, r.ComponentsAdded);
            Assert.True(m.ById.ContainsKey(6));
            Assert.Contains("component: {fileID: 6}", m.ById[1].Find("m_Component").Text);
        }

        [Fact]
        public void ComponentRemovedInOtherIsKept()
        {
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1), S.Light(6, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile m = S.Merged(Analyze(b, o).Merge());
            Assert.True(m.ById.ContainsKey(6));
            Assert.Contains("component: {fileID: 6}", m.ById[1].Find("m_Component").Text);
        }

        [Fact]
        public void SameNamePlaceAndComponentsIsAStrongMatch()
        {
            SceneFile b = S.Scene(S.Go(1, "Crate", 2), S.Tr(2, 1, 0, "{x: 5, y: 0, z: 0}"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(11, "Crate", 12), S.Tr(12, 11, 0, "{x: 5.001, y: 0, z: 0}"), S.Roots(12));
            SceneMerger merger = Analyze(b, o);

            Assert.Empty(merger.Unsure);
            Assert.Equal(MatchKind.Strong, merger.Matches.Single().Kind);
            MergeResult r = merger.Merge();
            Assert.Equal(0, r.ObjectsAdded);
            Assert.False(S.Merged(r).ById.ContainsKey(11));
        }

        [Fact]
        public void SameNameButMovedIsUnsureAndBlocksTheMerge()
        {
            SceneFile b = S.Scene(S.Go(1, "Crate", 2), S.Tr(2, 1, 0, "{x: 5, y: 0, z: 0}"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(11, "Crate", 12), S.Tr(12, 11, 0, "{x: 50, y: 0, z: 0}"), S.Roots(12));
            SceneMerger merger = Analyze(b, o);

            Assert.Single(merger.Unsure);
            Assert.Single(merger.DecisionProblems());
            Assert.Throws<InvalidOperationException>(() => merger.Merge());
        }

        static SceneMerger UnsureCrate()
        {
            SceneFile b = S.Scene(S.Go(1, "Crate", 2), S.Tr(2, 1, 0, "{x: 5, y: 0, z: 0}"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(11, "Crate", 12, 13), S.Tr(12, 11, 0, "{x: 50, y: 0, z: 0}"), S.Light(13, 11), S.Roots(12));
            return Analyze(b, o);
        }

        [Fact]
        public void UnsureAddAsNewKeepsBothObjects()
        {
            SceneMerger merger = UnsureCrate();
            merger.Unsure[0].Action = UnsureAction.AddAsNew;
            MergeResult r = merger.Merge();
            SceneFile m = S.Merged(r);

            Assert.Equal(1, r.ObjectsAdded);
            Assert.True(m.ById.ContainsKey(1));
            Assert.True(m.ById.ContainsKey(11));
            Assert.Contains("{fileID: 12}", m.Documents.Last().Text);
        }

        [Fact]
        public void UnsureKeepBaseIgnoresTheOtherCopyEntirely()
        {
            SceneMerger merger = UnsureCrate();
            merger.Unsure[0].Action = UnsureAction.SameObjectKeepBase;
            MergeResult r = merger.Merge();
            SceneFile m = S.Merged(r);

            Assert.Equal(0, r.ObjectsAdded);
            Assert.Equal(0, r.ComponentsAdded);
            Assert.False(m.ById.ContainsKey(11));
            Assert.False(m.ById.ContainsKey(13));
            Assert.Empty(merger.Differences);
        }

        [Fact]
        public void UnsureMergeTreatsItAsOneObject()
        {
            SceneMerger merger = UnsureCrate();
            merger.Unsure[0].Action = UnsureAction.SameObjectMerge;
            merger.ComputeDifferences();
            merger.Differences.Single(d => d.Setting == "m_LocalPosition").Choice = DifferenceChoice.UseOther;
            SceneFile m = S.Merged(merger.Merge());

            Assert.False(m.ById.ContainsKey(11));
            Assert.Contains("x: 50,", m.ById[2].Find("m_LocalPosition").Text);
            Assert.Contains("component: {fileID: 13}", m.ById[1].Find("m_Component").Text);
            Assert.Contains("m_GameObject: {fileID: 1}", m.ById[13].Text);
        }

        [Fact]
        public void TwoUnsureItemsCannotClaimTheSameBaseObject()
        {
            SceneFile b = S.Scene(S.Go(1, "Crate", 2), S.Tr(2, 1, 0, "{x: 5, y: 0, z: 0}"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(11, "Crate", 12), S.Tr(12, 11, 0, "{x: 50, y: 0, z: 0}"), S.Go(21, "Crate", 22), S.Tr(22, 21, 0, "{x: 60, y: 0, z: 0}"), S.Roots(12, 22));
            SceneMerger merger = Analyze(b, o);
            merger.SetRemainingUnsure(UnsureAction.SameObjectMerge);
            Assert.Single(merger.DecisionProblems());
        }

        [Fact]
        public void ReferenceToAMatchedObjectIsRewritten()
        {
            SceneFile b = S.Scene(S.Go(1, "Crate", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(11, "Crate", 12), S.Tr(12, 11, 0, "{x: 0, y: 0, z: 0}", 32), S.Go(31, "Sticker", 32), S.Tr(32, 31, 12), S.Roots(12));
            SceneFile m = S.Merged(Analyze(b, o).Merge());

            Assert.Contains("m_Father: {fileID: 2}", m.ById[32].Text);
            Assert.Contains("{fileID: 32}", m.ById[2].Find("m_Children").Text);
        }

        [Fact]
        public void IdClashIsRenumberedAndReferencesFollow()
        {
            // ID 5 is a Light in the base scene and a different GameObject in the other scene.
            SceneFile b = S.Scene(S.Go(1, "Lamp", 2, 5), S.Tr(2, 1), S.Light(5, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2), S.Tr(2, 1), S.Go(5, "Tree", 6), S.Tr(6, 5), S.Roots(2, 6));
            SceneFile m = S.Merged(Analyze(b, o).Merge());

            Assert.Equal(108, m.ById[5].ClassId);
            SceneDocument tree = m.Documents.Single(d => d.ClassId == 1 && d.Find("m_Name").Value == "Tree");
            Assert.NotEqual(5, tree.FileId);
            Assert.Contains("m_GameObject: {fileID: " + tree.FileId + "}", m.ById[6].Text);
        }

        [Fact]
        public void EmbeddedMeshComesAlongWithAnAddedObject()
        {
            SceneFile b = S.Scene(S.Roots());
            SceneFile o = S.Scene(S.Go(1, "Rock", 2, 3), S.Tr(2, 1), S.MeshFilter(3, 1, "{fileID: 40}"), S.Mesh(40, "RockMesh"), S.Mesh(41, "Unused"), S.Roots(2));
            SceneFile m = S.Merged(Analyze(b, o).Merge());
            Assert.True(m.ById.ContainsKey(40));
            Assert.False(m.ById.ContainsKey(41));
        }

        [Fact]
        public void EmbeddedMeshComesAlongWhenASharedObjectTakesIt()
        {
            SceneFile b = S.Scene(S.Go(1, "Rock", 2, 3), S.Tr(2, 1), S.MeshFilter(3, 1, "{fileID: 0}"), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Rock", 2, 3), S.Tr(2, 1), S.MeshFilter(3, 1, "{fileID: 40}"), S.Mesh(40, "RockMesh"), S.Roots(2));
            SceneFile m = S.Merged(Analyze(b, o).Merge());
            Assert.True(m.ById.ContainsKey(40));
            Assert.Contains("{fileID: 40}", m.ById[3].Text);
        }

        [Fact]
        public void PrefabOverridesMergeOneByOne()
        {
            string common = S.Mod("m_LocalPosition.x", "1") + S.Mod("m_LocalPosition.y", "2") + S.Mod("m_LocalPosition.z", "3");
            SceneFile b = S.Scene(S.Instance(1, 0, "ggg", common + S.Mod("m_Name", "Wall")), S.Roots(1));
            SceneFile o = S.Scene(S.Instance(1, 0, "ggg", common + S.Mod("m_Name", "Wall") + S.Mod("m_Materials.Array.data[0]", "env") + S.Mod("m_IsActive", "0")), S.Roots(1));
            SceneMerger merger = Analyze(b, o);
            merger.ComputeDifferences();

            Assert.Equal(DifferenceChoice.UseOther, merger.Differences.Single(d => d.Setting.StartsWith("m_Materials")).Choice);
            Assert.Equal(DifferenceChoice.KeepBase, merger.Differences.Single(d => d.Setting == "m_IsActive").Choice);

            string text = S.Merged(merger.Merge()).ById[1].Text;
            Assert.Contains("m_Materials.Array.data[0]", text);
            Assert.DoesNotContain("m_IsActive", text);
            Assert.Contains("m_LocalPosition.z", text);
        }

        [Fact]
        public void BaseOnlyOverrideStaysUnlessTheUserRemovesIt()
        {
            SceneFile b = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall") + S.Mod("m_IsActive", "0")), S.Roots(1));
            SceneFile o = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall")), S.Roots(1));

            SceneMerger keep = Analyze(b, o);
            Assert.Contains("m_IsActive", S.Merged(keep.Merge()).ById[1].Text);

            SceneMerger remove = Analyze(b, o);
            remove.ComputeDifferences();
            remove.Differences.Single().Choice = DifferenceChoice.UseOther;
            Assert.DoesNotContain("m_IsActive", S.Merged(remove.Merge()).ById[1].Text);
        }

        [Fact]
        public void PrefabInstanceOnlyInOtherIsAddedToRootsById()
        {
            SceneFile b = S.Scene(S.Roots());
            SceneFile o = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall")), S.StrippedTr(2, 1), S.Roots(1));
            SceneFile m = S.Merged(Analyze(b, o).Merge());
            Assert.Contains("{fileID: 1}", m.Documents.Last().Text);
        }

        [Fact]
        public void PrefabInstanceUnderASharedObjectIsListedByItsStrippedTransform()
        {
            SceneFile b = S.Scene(S.Go(1, "Room", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Room", 2), S.Tr(2, 1, 0, "{x: 0, y: 0, z: 0}", 11), S.Instance(10, 2, "ggg", S.Mod("m_Name", "Wall")), S.StrippedTr(11, 10), S.Roots(2));
            SceneFile m = S.Merged(Analyze(b, o).Merge());
            Assert.Contains("{fileID: 11}", m.ById[2].Find("m_Children").Text);
            Assert.DoesNotContain("{fileID: 10}", m.Documents.Last().Text);
        }

        [Fact]
        public void PrefabInstanceMatchedByGuidAndPosition()
        {
            string mods = S.Mod("m_LocalPosition.x", "1") + S.Mod("m_LocalPosition.y", "2") + S.Mod("m_LocalPosition.z", "3") + S.Mod("m_Name", "Wall");
            SceneFile b = S.Scene(S.Instance(1, 0, "ggg", mods), S.StrippedTr(2, 1), S.Roots(1));
            SceneFile o = S.Scene(S.Instance(21, 0, "ggg", mods), S.StrippedTr(22, 21), S.Roots(21));
            SceneMerger merger = Analyze(b, o);

            Assert.Equal(MatchKind.Strong, merger.Matches.Single().Kind);
            SceneFile m = S.Merged(merger.Merge());
            Assert.False(m.ById.ContainsKey(21));
            Assert.False(m.ById.ContainsKey(22));
        }

        [Fact]
        public void ComponentAddedToAPrefabInstanceIsCarriedOver()
        {
            string added = "    - targetCorrespondingSourceObject: {fileID: 7, guid: ggg, type: 3}\n      insertIndex: -1\n      addedObject: {fileID: 30}\n";
            SceneFile b = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall")), S.Roots(1));
            string goStripped = "--- !u!1 &31 stripped\nGameObject:\n  m_CorrespondingSourceObject: {fileID: 8, guid: ggg, type: 3}\n  m_PrefabInstance: {fileID: 1}\n  m_PrefabAsset: {fileID: 0}\n";
            SceneFile o = S.Scene(S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall"), added), goStripped, S.Light(30, 31), S.Roots(1));
            SceneFile m = S.Merged(Analyze(b, o).Merge());

            Assert.True(m.ById.ContainsKey(30));
            Assert.True(m.ById.ContainsKey(31));
            Assert.Contains("addedObject: {fileID: 30}", m.ById[1].Text);
        }

        [Fact]
        public void ChangingAParentMovesTheChildBetweenLists()
        {
            SceneFile b = S.Scene(S.Go(1, "A", 2), S.Tr(2, 1, 0, "{x: 0, y: 0, z: 0}", 6), S.Go(3, "B", 4), S.Tr(4, 3), S.Go(5, "C", 6), S.Tr(6, 5, 2), S.Roots(2, 4));
            SceneFile o = S.Scene(S.Go(1, "A", 2), S.Tr(2, 1), S.Go(3, "B", 4), S.Tr(4, 3, 0, "{x: 0, y: 0, z: 0}", 6), S.Go(5, "C", 6), S.Tr(6, 5, 4), S.Roots(2, 4));
            SceneMerger merger = Analyze(b, o);
            merger.ComputeDifferences();
            merger.Differences.Single(d => d.Setting == "m_Father").Choice = DifferenceChoice.UseOther;
            SceneFile m = S.Merged(merger.Merge());

            Assert.DoesNotContain("{fileID: 6}", m.ById[2].Find("m_Children").Text);
            Assert.Contains("m_Children: []", m.ById[2].Find("m_Children").Text);
            Assert.Contains("{fileID: 6}", m.ById[4].Find("m_Children").Text);
        }

        [Fact]
        public void LightingComesFromBaseUnlessAsked()
        {
            string Sky(string name) => $"--- !u!104 &2\nRenderSettings:\n  m_Fog: {name}\n";
            SceneFile b = S.Scene(Sky("basefog"), S.Roots());
            SceneFile o = S.Scene(Sky("envfog"), S.Roots());

            Assert.Contains("basefog", Analyze(b, o).Merge().Text);
            string withOption = Analyze(b, o, new MergeOptions { UseOtherLighting = true }).Merge().Text;
            Assert.Contains("envfog", withOption);
            Assert.DoesNotContain("basefog", withOption);
        }

        [Fact]
        public void WindowsLineEndingsAreKept()
        {
            string Crlf(SceneFile s) => s.ToText().Replace("\n", "\r\n");
            SceneFile b = SceneFile.Parse(Crlf(S.Scene(S.Go(1, "Lamp", 2), S.Tr(2, 1), S.Roots(2))), "b");
            SceneFile o = S.Scene(S.Go(1, "Lamp", 2, 6), S.Tr(2, 1), S.Light(6, 1), S.Go(7, "Tree", 8), S.Tr(8, 7), S.Roots(2, 8));
            string text = Analyze(b, o).Merge().Text;
            Assert.Equal(text.Count(c => c == '\n'), text.Count(c => c == '\r'));
            Assert.Contains("Tree", text);
        }

        [Fact]
        public void ReportListsWhatHappened()
        {
            SceneFile b = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Roots(2));
            SceneFile o = S.Scene(S.Go(1, "Wall", 2), S.Tr(2, 1), S.Go(3, "Tree", 4), S.Tr(4, 3), S.Roots(2, 4));
            string report = Analyze(b, o).Merge().Report;
            Assert.Contains("Objects added: 1", report);
            Assert.Contains("Tree", report);
            Assert.Contains("Rebake", report);
        }

        [Fact]
        public void PrefabPartRemovedInOneSceneKeepsTheBaseListAndIsReported()
        {
            string plain = S.Instance(1, 0, "ggg", S.Mod("m_Name", "Wall"));
            string removed = plain.Replace("    m_RemovedComponents: []\n", "    m_RemovedComponents:\n    - {fileID: 5, guid: ggg, type: 3}\n");

            MergeResult keptPart = Analyze(S.Scene(plain, S.Roots(1)), S.Scene(removed, S.Roots(1))).Merge();
            Assert.DoesNotContain("guid: ggg, type: 3}\n    m_AddedGameObjects", S.Merged(keptPart).ById[1].Text);
            Assert.Contains("Wall: m_RemovedComponents base removes 0, other removes 1", keptPart.Report);

            MergeResult removedPart = Analyze(S.Scene(removed, S.Roots(1)), S.Scene(plain, S.Roots(1))).Merge();
            Assert.Contains("{fileID: 5, guid: ggg, type: 3}", S.Merged(removedPart).ById[1].Text);
            Assert.Contains("Wall: m_RemovedComponents base removes 1, other removes 0", removedPart.Report);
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
                MergeResult r = SceneMerger.Analyze(a, SceneFile.Load(path)).Merge();
                Assert.True(a.ToText() == r.Text, path);
            }
        }
    }
}
