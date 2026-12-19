using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        static SkinnedMeshRenderer AdjustGankyil(GameObject chosen, string model, string adjustment)
        {
            var cord = chosen.GetComponentInChildren<SkinnedMeshRenderer>();
            cord.transform.localScale = model == "PC" ? new Vector3(.84f, .91f, .76f) : new Vector3(1.24f, 1.09f, 1.31f);
            foreach (string name in new[] { "Width", "Depth", "Rise" })
                if (adjustment == "All" || adjustment == name)
                    cord.SetBlendShapeWeight(cord.sharedMesh.GetBlendShapeIndex(name), model == "PC" ? 65 : 45);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord);
            return cord;
        }

        [TestCaseSource(nameof(GankyilModels))]
        public void AdjustedBarrelTravelsWithTheSupportedBackRing(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            var cord = AdjustGankyil(chosen, model, "All");
            var original = WorldPose(cord);
            var triangles = cord.sharedMesh.triangles;
            var tube = SourceRings(original, triangles, model).SelectMany(r => r);
            var barrel = triangles.Distinct().Except(tube).ToArray();
            window.Select(chosen);
            var back = Fitter.Landmark(CordLandmark.Back).Value;
            // A narrow raised tab moves only the back span. Its face also
            // supplies an independent signed distance across the barrel.
            var wall = back + Vector3.back * .012f;
            support.GetComponent<MeshFilter>().sharedMesh.vertices = new[]
            {
                wall + new Vector3(-.00005f, -.004f, 0), wall + new Vector3(-.00005f, .004f, 0),
                wall + new Vector3(.00005f, .004f, 0), wall + new Vector3(.00005f, -.004f, 0)
            };
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetClaspClearance(0);
            var preview = Fitter.PreviewEditedFit();
            var target = preview.Path[preview.Path.Count / 2];
            Assert.That(back.z - target.z, Is.GreaterThan(.012f));
            var shortfall = (float)preview.Clasp.Clearance.MeasuredMm + .0001f;
            Fitter.SetClaspClearance(shortfall);
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.BakeProblem, Does.Contain("Clasp"));
            Assert.That(Fitter.FitVersions, Is.Empty);
            Assert.That(WorldPose(cord), Is.EqualTo(original));
            Fitter.SetClaspClearance(0);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var actual = WorldPose(cord);
            Assert.That(preview.Clasp.SourceIndices, Is.EquivalentTo(barrel));
            foreach (int i in barrel)
                Assert.That(Vector3.Distance(actual[i], original[i] + target - back), Is.LessThan(.0001f));
            var gap = (wall.z - barrel.Max(i => actual[i].z)) * 1000;
            Assert.That(gap, Is.GreaterThanOrEqualTo(0));
        }

        [TestCaseSource(nameof(GankyilModels))]
        public void IgnoringAndReinstatingAPendantNeverAccumulatesEarlierDrops(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(SwingPrefab(asset, model, false));
            AdjustGankyil(chosen, model, "All");
            var swing = chosen.GetComponentInChildren<MeshFilter>().transform;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            var start = swing.position;
            var expected = start;
            foreach (int drop in new[] { 0, 12, 0, 18 })
            {
                for (int i = 0; i < Fitter.Pieces.Count; ++i)
                {
                    if (Fitter.Pieces[i].Renderer.transform != swing) continue;
                    Fitter.SelectPiece(i);
                    Fitter.AssignRole(drop == 0 ? PieceRole.Ignore : PieceRole.Pendant);
                }
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                Fitter.SetFrontDrop(drop);
                if (drop != 0) expected = start - Vector3.up * (drop * .001f);
                Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
                Assert.That(Vector3.Distance(swing.position, expected), Is.LessThan(.00005f));
            }
            Assert.That(window.SwitchToFit(Fitter.FitVersions[2]), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.Pieces.Where(p => p.Renderer.transform == swing).Select(p => p.Role),
                Is.Not.Empty.And.All.EqualTo(PieceRole.Ignore));
            CheckPosition(swing.position, start - Vector3.up * .012f);
            Assert.That(window.SwitchToFit(Fitter.FitVersions[1]), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.Pieces.Where(p => p.Renderer.transform == swing).Select(p => p.Role),
                Is.Not.Empty.And.All.EqualTo(PieceRole.Pendant));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            CheckPosition(swing.position, start);
        }

        [TestCase(true)]
        [TestCase(false)]
        [NUnit.Framework.Property("GankyilModel", "PC")]
        public void AnIgnoredIslandOrChildOnTheSwingMustBeSeparatedBeforeConfirmation(bool island)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/AAFTestFixtures/PC/Jabulba.fbx");
            if (!asset) Assert.Ignore("Install the split Gankyil PC fixture.");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(SwingPrefab(asset, "PC", false));
            var swing = chosen.GetComponentInChildren<MeshFilter>().transform;
            if (!island)
            {
                var detail = GameObject.CreatePrimitive(PrimitiveType.Cube);
                detail.name = "Ignore";
                detail.transform.SetParent(swing, false);
            }
            window.Select(chosen);
            if (island)
            {
                var index = Fitter.Pieces.ToList().FindLastIndex(piece => piece.Renderer.transform == swing);
                Fitter.SelectPiece(index);
                Fitter.AssignRole(PieceRole.Ignore);
            }
            Assert.That(Fitter.ConfirmPath(), Is.False);
            Assert.That(Fitter.PathProblem, Does.Contain("Ignore").And.Contain("Separate"));
            Assert.That(Fitter.PreviewEditedFit(), Is.Null);
        }

        [Test]
        [NUnit.Framework.Property("GankyilModel", "Mobile")]
        public void ReparentingAnIgnoredGroupUnderSwingInvalidatesAPreviouslyConfirmedFit()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/AAFTestFixtures/Mobile/Jabulba.fbx");
            if (!asset) Assert.Ignore("Install the split Gankyil Mobile fixture.");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(SwingPrefab(asset, "Mobile", false));
            var swing = chosen.GetComponentInChildren<MeshFilter>().transform;
            var group = new GameObject("DetailGroup").transform;
            group.SetParent(swing.parent, false);
            var detail = GameObject.CreatePrimitive(PrimitiveType.Cube);
            detail.name = "Ignore";
            detail.transform.SetParent(group, false);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(12);
            Assert.That(Fitter.BakeProblem, Is.Null);
            group.SetParent(swing, true);
            var before = detail.transform.localToWorldMatrix;
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.PathProblem, Does.Contain("Ignore").And.Contain("Separate"));
            Assert.That(detail.transform.localToWorldMatrix, Is.EqualTo(before));
            Assert.That(Fitter.FitVersions, Is.Empty);
            group.SetParent(swing.parent, true);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
        }

        [Test]
        [NUnit.Framework.Property("GankyilModel", "PC")]
        public void AHiddenDetailBesideTheSwingStaysFixedWhenThePivotFollowsTheDrop()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/AAFTestFixtures/PC/Jabulba.fbx");
            if (!asset) Assert.Ignore("Install the split Gankyil PC fixture.");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(SwingPrefab(asset, "PC", false));
            var swing = chosen.GetComponentInChildren<MeshFilter>().transform;
            var detail = GameObject.CreatePrimitive(PrimitiveType.Cube);
            detail.name = "Ignore";
            detail.transform.SetParent(swing.parent, false);
            detail.SetActive(false);
            var fixedDetail = detail.transform.localToWorldMatrix;
            var start = swing.position;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(12);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Vector3.Distance(swing.position, start - Vector3.up * .012f), Is.LessThan(.00005f));
            Assert.That(detail.transform.localToWorldMatrix, Is.EqualTo(fixedDetail));
            Undo.PerformUndo();
            Assert.That(swing.position, Is.EqualTo(start));
        }

        [TestCaseSource(nameof(AdjustedGankyilModels))]
        public void AdjustedGankyilRetainsThePreviewAfterBake(string model, string adjustment)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            if (adjustment == "Width" || adjustment == "Depth")
                asset = SwingPrefab(asset, model, adjustment == "Depth");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            var other = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            var cord = AdjustGankyil(chosen, model, adjustment);
            var original = cord.sharedMesh;
            var baseline = Object.Instantiate(original);
            AssetDatabase.CreateAsset(baseline, folder + "/Original.asset");
            var assetBefore = Snapshot(asset);
            var otherBefore = Snapshot(other);
            var controls = Enumerable.Range(0, original.blendShapeCount).Select(cord.GetBlendShapeWeight).ToArray();
            var materials = cord.sharedMaterials;
            var scale = cord.transform.localScale;
            var before = WorldPose(cord);
            var rings = SourceRings(before, baseline.triangles, model);
            var components = GankyilBuildCopy.Components(chosen);
            var pendant = chosen.GetComponentInChildren<MeshFilter>();
            var swing = pendant.name == "Swing" ? pendant.transform : null;
            if (swing)
            {
                swing.parent.localScale = Vector3.one * 1.12f;
                swing.localPosition = Vector3.forward * .00005f;
                PrefabUtility.RecordPrefabInstancePropertyModifications(swing);
                PrefabUtility.RecordPrefabInstancePropertyModifications(swing.parent);
            }
            var prior = (swing ? swing.parent : pendant.transform).localPosition;
            var pivotPosition = pendant.transform.localPosition;
            var pivotRotation = pendant.transform.localRotation;
            var pivotScale = pendant.transform.localScale;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var start = pendant.transform.position;
            Fitter.SetFrontDrop(12);
            var preview = Fitter.PreviewEditedFit();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            VerifyGankyilPose(cord, pendant, preview, before, rings);
            Assert.That(Fitter.OriginalSetup.Pendant.LocalPosition, Is.EqualTo(prior));
            if (swing)
            {
                Assert.That(Fitter.OriginalSetup.Pivot.Transform, Is.SameAs(swing));
                Assert.That(Fitter.OriginalSetup.Pivot.LocalPosition, Is.EqualTo(pivotPosition));
                Assert.That(Fitter.OriginalSetup.Pivot.LocalRotation, Is.EqualTo(pivotRotation));
                Assert.That(Fitter.OriginalSetup.Pivot.LocalScale, Is.EqualTo(pivotScale));
                Assert.That(Fitter.OriginalSetup.Overrides.Any(o => o.Target == swing && o.Path == "m_LocalPosition.z"), Is.True);
            }
            var firstMesh = cord.sharedMesh;
            var firstPosition = pendant.transform.position;
            var overrides = PrefabUtility.GetPropertyModifications(chosen);
            Fitter.SetFrontDrop(18);
            var edited = Fitter.PreviewEditedFit();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var secondMesh = cord.sharedMesh;
            var secondOverrides = PrefabUtility.GetPropertyModifications(chosen).Select(Change).ToArray();
            var secondPosition = start - Vector3.up * .018f;
            Assert.That(Vector3.Distance(pendant.transform.position, secondPosition), Is.LessThan(.00005f));
            Undo.PerformUndo();
            Assert.That(cord.sharedMesh, Is.EqualTo(firstMesh));
            Assert.That(pendant.transform.position, Is.EqualTo(firstPosition));
            Assert.That(PrefabUtility.GetPropertyModifications(chosen).Select(Change), Is.EquivalentTo(overrides.Select(Change)));
            Undo.PerformRedo();
            Assert.That(cord.sharedMesh, Is.EqualTo(secondMesh));
            Assert.That(PrefabUtility.GetPropertyModifications(chosen).Select(Change), Is.EquivalentTo(secondOverrides));
            Assert.That(Vector3.Distance(pendant.transform.position, secondPosition), Is.LessThan(.00005f));
            VerifyGankyilPose(cord, pendant, edited, before, rings);
            Assert.That(GankyilBuildCopy.Components(chosen), Is.EqualTo(components));
            Assert.That(Snapshot(other), Is.EqualTo(otherBefore));
            Assert.That(Snapshot(asset), Is.EqualTo(assetBefore));
            Assert.That(original.vertices, Is.EqualTo(baseline.vertices));
            Assert.That(original.normals, Is.EqualTo(baseline.normals));
            Assert.That(original.tangents, Is.EqualTo(baseline.tangents));
            CheckMeshData(original, baseline);

            var id = GlobalObjectId.GetGlobalObjectIdSlow(chosen);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var path = scene.path;
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            Object.DestroyImmediate(window);
            EditorSceneManager.CloseScene(scene, true);
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            chosen = (GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(chosen);
            Assert.That(Fitter.FitVersions.Select(v => v.Mesh), Is.EqualTo(new[] { firstMesh, secondMesh }));
            Assert.That(Fitter.FitVersions.Select(v => v.Setup.Pendant.LocalPosition.y),
                Is.EqualTo(new[] { prior.y - .012f, prior.y - .018f }).Within(.00005f));
            cord = chosen.GetComponentInChildren<SkinnedMeshRenderer>();
            pendant = chosen.GetComponentInChildren<MeshFilter>();
            Assert.That(Fitter.OriginalSetup.Pendant.LocalPosition, Is.EqualTo(prior));
            Assert.That(cord.sharedMesh, Is.SameAs(secondMesh));
            Assert.That(cord.sharedMaterials, Is.EqualTo(materials));
            Assert.That(cord.transform.localScale, Is.EqualTo(scale));
            Assert.That(Fitter.OriginalSetup.BlendShapeWeights, Is.EqualTo(controls));
            VerifyGankyilPose(cord, pendant, edited, before, rings);
            CheckAdjustments(cord, baseline, controls);

            static string[] Snapshot(GameObject root) =>
                root.GetComponentsInChildren<Component>(true).Select(EditorJsonUtility.ToJson).ToArray();

            static string Change(PropertyModification change) =>
                $"{change.target.GetInstanceID()}/{change.propertyPath}/{change.value}/{change.objectReference}";
        }

        GameObject SwingPrefab(GameObject model, string platform, bool nested)
        {
            string package = platform == "PC" ? "Pro" : "Mobile";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Assets/Jabulba Gankyil Split {package}/Jabulba Necklace.prefab");
            if (!prefab)
            {
                var root = Object.Instantiate(model);
                var swing = root.GetComponentInChildren<MeshFilter>().transform;
                var parent = new GameObject("Pendant").transform;
                parent.SetParent(root.transform, false);
                parent.localPosition = swing.localPosition;
                swing.name = "Swing";
                swing.SetParent(parent, true);
                prefab = PrefabUtility.SaveAsPrefabAsset(root, folder + "/Gankyil.prefab");
                Object.DestroyImmediate(root);
            }
            if (!nested) return prefab;
            var avatar = new GameObject("Avatar");
            var necklace = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            necklace.transform.SetParent(avatar.transform, false);
            var outer = PrefabUtility.SaveAsPrefabAsset(avatar, folder + "/Avatar.prefab");
            Object.DestroyImmediate(avatar);
            return outer;
        }

        internal static Vector3[] WorldPose(SkinnedMeshRenderer cord)
        {
            var mesh = new Mesh();
            try
            {
                cord.BakeMesh(mesh, true);
                return mesh.vertices.Select(cord.transform.TransformPoint).ToArray();
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        static int[][] SourceRings(Vector3[] before, int[] triangles, string model) =>
            GankyilClearanceTests.SourceRings(before, triangles, model == "PC" ? 60 : 40, model == "PC" ? 8 : 5);

        static void VerifyGankyilPose(SkinnedMeshRenderer cord, MeshFilter pendant, CordFitPreview fit,
            Vector3[] before, int[][] rings)
        {
            var positions = WorldPose(cord);
            Assert.That(positions.All(cord.bounds.Contains), Is.True);
            Assert.That((positions.Min(p => p.y) + .5) * 1000, Is.GreaterThanOrEqualTo(fit.RequestedClearanceMm));
            for (int i = 0; i < fit.Vertices.Count; i++)
                Assert.That(Vector3.Distance(fit.Vertices[i], positions[fit.SourceIndices[i]]), Is.LessThan(.00005f));
            var indices = rings.SelectMany(r => r).ToArray();
            Assert.That(fit.SourceIndices, Is.EquivalentTo(indices));
            Assert.That(fit.Clasp.SourceIndices, Is.EquivalentTo(cord.sharedMesh.triangles.Distinct().Except(indices)));
            // A distant floor and a front-only drop leave the barrel fixed.
            foreach (int index in fit.Clasp.SourceIndices)
                Assert.That(Vector3.Distance(before[index], positions[index]), Is.LessThan(.00005f));
            foreach (var ring in rings)
            foreach (int a in ring)
            foreach (int b in ring)
                Assert.That(Vector3.Distance(positions[a], positions[b]),
                    Is.EqualTo(Vector3.Distance(before[a], before[b])).Within(.0001f));
            var local = pendant.sharedMesh.vertices;
            var assembly = local.Select(pendant.transform.TransformPoint).ToArray();
            if (pendant.name == "Swing")
            {
                var tube = fit.SourceIndices.Select(i => positions[i]).ToArray();
                foreach (float angle in new[] { -12f, 0f, 12f })
                {
                    var swing = pendant.transform.localToWorldMatrix *
                        Matrix4x4.Rotate(Quaternion.AngleAxis(angle, Vector3.forward));
                    PendantFitTests.CheckThreading(fit, local, swing.inverse, angle, tube);
                }
            }
            Assert.That((assembly.Min(p => p.y) + .5) * 1000, Is.GreaterThanOrEqualTo(fit.Pendant.Clearance.RequestedMm));
            for (int i = 0; i < fit.Pendant.Vertices.Count; i++)
                Assert.That(Vector3.Distance(fit.Pendant.Vertices[i], assembly[fit.Pendant.SourceIndices[i]]), Is.LessThan(.00005f));
        }

        static void CheckMeshData(Mesh mesh, Mesh original)
        {
            Assert.That(mesh.subMeshCount, Is.EqualTo(original.subMeshCount));
            for (int i = 0; i < original.subMeshCount; i++)
            {
                Assert.That(mesh.GetTopology(i), Is.EqualTo(original.GetTopology(i)));
                Assert.That(mesh.GetIndices(i), Is.EqualTo(original.GetIndices(i)));
            }
            for (int channel = 0; channel < 8; ++channel)
            {
                var actual = new System.Collections.Generic.List<Vector4>();
                var expected = new System.Collections.Generic.List<Vector4>();
                original.GetUVs(channel, expected);
                mesh.GetUVs(channel, actual);
                Assert.That(actual, Is.EqualTo(expected));
            }
            Assert.That(mesh.boneWeights, Is.EqualTo(original.boneWeights));
            Assert.That(mesh.bindposes, Is.EqualTo(original.bindposes));
            Assert.That(mesh.blendShapeCount, Is.EqualTo(original.blendShapeCount));
            for (int shape = 0; shape < original.blendShapeCount; ++shape)
            {
                var actual = new Vector3[3][] { new Vector3[mesh.vertexCount], new Vector3[mesh.vertexCount], new Vector3[mesh.vertexCount] };
                var expected = new Vector3[3][] { new Vector3[mesh.vertexCount], new Vector3[mesh.vertexCount], new Vector3[mesh.vertexCount] };
                original.GetBlendShapeFrameVertices(shape, 0, expected[0], expected[1], expected[2]);
                mesh.GetBlendShapeFrameVertices(shape, 0, actual[0], actual[1], actual[2]);
                Assert.That(actual, Is.EqualTo(expected));
            }
        }

        static void CheckAdjustments(SkinnedMeshRenderer renderer, Mesh original, float[] controls)
        {
            var mesh = renderer.sharedMesh;
            CheckMeshData(mesh, original);
            Assert.That(mesh.normals.All(n => Mathf.Abs(n.magnitude - 1) < .001f), Is.True);
            Assert.That(mesh.tangents.Select(t => t.w), Is.EqualTo(original.tangents.Select(t => t.w)));
            var posed = WorldPose(renderer);
            for (int i = 0; i < controls.Length; ++i)
            {
                Assert.That(renderer.GetBlendShapeWeight(i), Is.EqualTo(controls[i]));
                Assert.That(mesh.GetBlendShapeName(i), Is.EqualTo(original.GetBlendShapeName(i)));
                Assert.That(mesh.GetBlendShapeFrameCount(i), Is.EqualTo(1));
                Assert.That(mesh.GetBlendShapeFrameWeight(i, 0), Is.EqualTo(100));
                var source = new Vector3[mesh.vertexCount];
                original.GetBlendShapeFrameVertices(i, 0, source, null, null);
                renderer.SetBlendShapeWeight(i, controls[i] + 10);
                var adjusted = WorldPose(renderer);
                for (int j = 0; j < posed.Length; j++)
                    Assert.That(Vector3.Distance(adjusted[j], posed[j] + renderer.transform.TransformVector(source[j] * .1f)),
                        Is.LessThan(.00005f));
                renderer.SetBlendShapeWeight(i, controls[i]);
            }
        }
    }
}
