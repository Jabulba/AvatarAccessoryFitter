using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed class CordBakeTests
    {
        NecklaceFitterWindow window;
        NecklaceFitter Fitter => window.Workflow;
        Scene scene, previous;
        string folder;
        Mesh source;
        GameObject prefab, first, second, support;
        string[] existingFiles;

        [SetUp]
        public void SetUp()
        {
            previous = SceneManager.GetActiveScene();
            if (previous.path == "" && !Application.isBatchMode) Assert.Ignore("Save your scene before running bake tests.");
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                previous.path == "" ? NewSceneMode.Single : NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "CordBakeTests"));
            source = CordPathTests.PlainLoop(96, 8, .00108f);
            source.uv = source.vertices.Select(v => new Vector2(v.x, v.z)).ToArray();
            AssetDatabase.CreateAsset(source, folder + "/Cord.asset");
            var loop = new GameObject("Loop", typeof(MeshFilter), typeof(MeshRenderer));
            loop.GetComponent<MeshFilter>().sharedMesh = source;
            loop.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
            prefab = PrefabUtility.SaveAsPrefabAsset(loop, folder + "/Loop.prefab");
            Object.DestroyImmediate(loop);
            first = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            second = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            first.transform.localScale = new Vector3(1.1f, .95f, 1);
            PrefabUtility.RecordPrefabInstancePropertyModifications(first.transform);
            support = new GameObject("Shirt", typeof(MeshFilter), typeof(MeshRenderer));
            var shirt = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1),
                    new Vector3(1, -.5f, 1), new Vector3(1, -.5f, -1)
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            AssetDatabase.CreateAsset(shirt, folder + "/Shirt.asset");
            support.GetComponent<MeshFilter>().sharedMesh = shirt;
            Assert.That(EditorSceneManager.SaveScene(scene, folder + "/Scene.unity"), Is.True);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(first);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            existingFiles = AssetDatabase.GetAllAssetPaths();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(window);
            if (previous.isLoaded) SceneManager.SetActiveScene(previous);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            if (existingFiles != null)
                foreach (var path in AssetDatabase.GetAllAssetPaths().Except(existingFiles)
                    .Where(path => path.StartsWith("Assets/AvatarAccessoryFitter/") && path.EndsWith(".asset")))
                    AssetDatabase.DeleteAsset(path);
            AssetDatabase.DeleteAsset(folder);
        }

        [Test]
        public void PassingPreviewBecomesAStandaloneMeshOnlyOnTheChosenInstance()
        {
            Assert.That(window.ConfirmCounterpart(second), Is.True);
            var preview = Fitter.PreviewAutomaticFit();
            Assert.That(preview.Clearance.Passes, Is.True, preview.Clearance.Label);
            var before = source.vertices;
            var materials = first.GetComponent<MeshRenderer>().sharedMaterials;
            int components = scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Component>(true).Length);

            window.SetAutomaticFitVisible(true);
            var version = window.Bake();
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            var filter = first.GetComponent<MeshFilter>();
            var baked = filter.sharedMesh;
            Assert.That(baked, Is.Not.EqualTo(source));
            Assert.That(AssetDatabase.IsMainAsset(baked), Is.True);
            Assert.That(AssetDatabase.GetAssetPath(baked), Does.EndWith(".asset"));
            Assert.That(new SerializedObject(filter).FindProperty("m_Mesh").prefabOverride, Is.True);
            Assert.That(baked.triangles, Is.EqualTo(source.triangles));
            Assert.That(baked.uv, Is.EqualTo(source.uv));
            Assert.That(first.GetComponent<MeshRenderer>().sharedMaterials, Is.EqualTo(materials));
            var positions = baked.vertices.Select(first.transform.TransformPoint).ToArray();
            for (int i = 0; i < preview.Vertices.Count; i++)
                Assert.That(Vector3.Distance(preview.Vertices[i], positions[preview.SourceIndices[i]]),
                    Is.LessThanOrEqualTo(.0001f));
            Assert.That((positions.Min(v => v.y) + .5) * 1000, Is.GreaterThanOrEqualTo(preview.RequestedClearanceMm));
            Assert.That(version.MeasuredClearanceMm, Is.EqualTo((positions.Min(v => v.y) + .5) * 1000).Within(.00001));
            Assert.That(positions.Where((v, i) => Vector3.Distance(v, first.transform.TransformPoint(before[i])) > .0001f),
                Is.Not.Empty, "Check a real deformation.");
            for (int i = 0; i < positions.Length; i++)
            for (int j = i - i % 8; j < i; j++)
            {
                var originalWidth = first.transform.TransformVector(before[i] - before[j]).magnitude;
                Assert.That(Vector3.Distance(positions[i], positions[j]), Is.EqualTo(originalWidth).Within(.0001f));
            }
            Assert.That(source.vertices, Is.EqualTo(before));
            Assert.That(prefab.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(second.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Component>(true).Length),
                Is.EqualTo(components));
            window.Select(second);
            Assert.That(Fitter.FitVersions, Is.Empty);
        }

        [Test]
        public void SecondBakeUndoesAsOneChangeAndBothVersionsRetainTheirOwnChoicesAfterReopening()
        {
            Fitter.SetCordClearance(2);
            var filter = first.GetComponent<MeshFilter>();
            var initialScale = first.transform.localScale;
            var one = Fitter.Bake();
            Assert.That(one, Is.Not.Null, Fitter.LastBakeError);
            var firstMesh = filter.sharedMesh;
            first.transform.localScale = Vector3.one;
            PrefabUtility.RecordPrefabInstancePropertyModifications(first.transform);
            Fitter.SetCordClearance(3);
            var two = Fitter.Bake();
            Assert.That(two, Is.Not.Null, Fitter.LastBakeError);
            var secondMesh = filter.sharedMesh;
            Assert.That(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(firstMesh)),
                Is.Not.EqualTo(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(secondMesh))));
            Undo.PerformUndo();
            Assert.That(filter.sharedMesh, Is.EqualTo(firstMesh));
            Assert.That(new SerializedObject(filter).FindProperty("m_Mesh").prefabOverride, Is.True);
            Assert.That(Fitter.RequestedClearanceMm, Is.EqualTo(3));
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            Undo.PerformRedo();
            Assert.That(filter.sharedMesh, Is.EqualTo(secondMesh));
            Assert.That(new SerializedObject(filter).FindProperty("m_Mesh").prefabOverride, Is.True);

            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var id = GlobalObjectId.GetGlobalObjectIdSlow(first);
            Object.DestroyImmediate(window);
            var path = scene.path;
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select((GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id));
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(source));
            Assert.That(Fitter.OriginalSetup.LocalScale, Is.EqualTo(initialScale));
            Assert.That(Fitter.OriginalSetup.MeshOverride, Is.False);
            Assert.That(Fitter.FitVersions.Select(v => v.Mesh), Is.EqualTo(new[] { firstMesh, secondMesh }));
            Assert.That(Fitter.FitVersions.Select(v => v.RequestedClearanceMm), Is.EqualTo(new[] { 2, 3 }));
            Assert.That(Fitter.FitVersions[0].SurfaceObjects.Single().name, Is.EqualTo("Shirt"));
            Assert.That(Fitter.FitVersions[1].Roles, Is.EqualTo(new[] { PieceRole.Cord }));
            Assert.That(Fitter.FitVersions[1].Landmarks.Count, Is.EqualTo(4));
        }


        [Test]
        public void UnconfirmedPathFailedClearanceOrUnrecoverableSourceLeavesNoFilesOrAssignments()
        {
            var filter = first.GetComponent<MeshFilter>();
            Fitter.Mark(CordLandmark.Front, Fitter.CordPath[0]);
            Assert.That(Fitter.Bake(), Is.Null);
            Assert.That(Fitter.BakeProblem, Does.Contain("onfirm"));
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            first.transform.localScale = Vector3.one;
            var shirt = support.GetComponent<MeshFilter>().sharedMesh;
            shirt.triangles = new[] { 0, 1, 2 };
            shirt.vertices = new[]
            {
                new Vector3(.002f, -.00204f, .07f), new Vector3(.002f, -.00204f, .09f),
                new Vector3(.003f, -.003f, .08f)
            };
            Assert.That(Fitter.PreviewAutomaticFit().Clearance.MeasuredMm, Is.EqualTo(.96).Within(.0001));
            Assert.That(Fitter.Bake(), Is.Null);
            Assert.That(Fitter.BakeProblem, Does.Contain("0.96"));
            Assert.That(filter.sharedMesh, Is.EqualTo(source));

            var transient = Object.Instantiate(source);
            try
            {
                filter.sharedMesh = transient;
                Fitter.SetCordClearance(.5f);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                Assert.That(Fitter.Bake(), Is.Null);
                Assert.That(Fitter.BakeProblem, Does.Contain("original"));
                Assert.That(filter.sharedMesh, Is.EqualTo(transient));
                Assert.That(Fitter.OriginalSetup, Is.Null);
                Assert.That(AssetDatabase.GetAllAssetPaths().Except(existingFiles)
                    .Where(path => path.EndsWith(".asset")), Is.Empty);
            }
            finally { Object.DestroyImmediate(transient); }
        }

        [Test]
        public void ActiveShapeAndPosedBonesAreAppliedOnceAndRemainEditable()
        {
            var skinned = new GameObject("Custom cord").AddComponent<SkinnedMeshRenderer>();
            var bone = new GameObject("Support").transform;
            bone.SetParent(skinned.transform, false);
            bone.localRotation = Quaternion.Euler(2, 4, 0);
            skinned.transform.localScale = new Vector3(1.15f, .9f, 1.1f);
            var mesh = Object.Instantiate(source);
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight
            {
                boneIndex0 = 0, weight0 = .6f, boneIndex1 = 1, weight1 = .4f
            }, mesh.vertexCount).ToArray();
            var deltas = Enumerable.Repeat(Vector3.up * .012f, source.vertexCount).ToArray();
            mesh.AddBlendShapeFrame("Lift", 50, deltas, null, null);
            mesh.AddBlendShapeFrame("Lift", 100, deltas.Select(v => 2 * v).ToArray(), null, null);
            AssetDatabase.CreateAsset(mesh, folder + "/Skinned.asset");
            skinned.sharedMesh = mesh;
            skinned.bones = new[] { skinned.transform, bone };
            skinned.rootBone = skinned.transform;
            skinned.SetBlendShapeWeight(0, 35);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(skinned.gameObject);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var fit = Fitter.PreviewAutomaticFit();
            Assert.That(Fitter.Bake(), Is.Not.Null, Fitter.LastBakeError);
            var baked = skinned.sharedMesh;
            Assert.That(Fitter.OriginalSetup.BlendShapeWeights, Is.EqualTo(new[] { 35f }));
            Assert.That(skinned.GetBlendShapeWeight(0), Is.EqualTo(35));
            Assert.That(baked, Is.Not.EqualTo(mesh));
            Assert.That(baked.boneWeights, Is.EqualTo(mesh.boneWeights));
            Assert.That(baked.bindposes, Is.EqualTo(mesh.bindposes));
            Assert.That(baked.GetBlendShapeName(0), Is.EqualTo("Lift"));
            Assert.That(baked.GetBlendShapeFrameCount(0), Is.EqualTo(2));
            Assert.That(baked.GetBlendShapeFrameWeight(0, 0), Is.EqualTo(50));
            var frame = new Vector3[baked.vertexCount];
            baked.GetBlendShapeFrameVertices(0, 0, frame, null, null);
            Assert.That(frame, Is.EqualTo(deltas));
            var pose = new Mesh();
            try
            {
                skinned.BakeMesh(pose, true);
                var positions = pose.vertices.Select(skinned.transform.TransformPoint).ToArray();
                for (int i = 0; i < fit.Vertices.Count; i++)
                    Assert.That(Vector3.Distance(positions[fit.SourceIndices[i]], fit.Vertices[i]),
                        Is.LessThanOrEqualTo(.0001f));
                skinned.SetBlendShapeWeight(0, 85);
                skinned.BakeMesh(pose, true);
                Assert.That(skinned.transform.TransformPoint(pose.vertices[0]).y - positions[0].y,
                    Is.EqualTo(.0108f).Within(.0001f));
                Object.DestroyImmediate(window);
                window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                window.Select(skinned.gameObject);
                Fitter.AddFittingSurface(support);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                var original = Fitter.Pieces.Single();
                var vertices = mesh.vertices;
                for (int i = 0; i < original.Vertices.Count; i++)
                {
                    var local = vertices[original.SourceIndices[i]] + Vector3.up * .0204f;
                    var adjusted = .6f * local + .4f * (bone.localRotation * local);
                    Assert.That(Vector3.Distance(original.Vertices[i], adjusted), Is.LessThanOrEqualTo(.0001f));
                }
                Assert.That(Fitter.Bake(), Is.Not.Null, Fitter.LastBakeError);
                Assert.That(Fitter.FitVersions.Select(v => v.Setup.BlendShapeWeights[0]), Is.EqualTo(new[] { 35f, 85f }));
            }
            finally { Object.DestroyImmediate(pose); }
        }

        [Test]
        public void ExistingMeshAndTransformOverridesSurviveTheFirstBakeAndLossOfItsFile()
        {
            var replacement = Object.Instantiate(source);
            AssetDatabase.CreateAsset(replacement, folder + "/Creator.asset");
            var owner = first.GetComponent<MeshFilter>();
            owner.sharedMesh = replacement;
            PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var version = Fitter.Bake();
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(replacement));
            Assert.That(Fitter.OriginalSetup.MeshOverride, Is.True);
            Assert.That(Fitter.OriginalSetup.TransformOverrides, Does.Contain("m_LocalScale.x"));
            Undo.PerformUndo();
            Assert.That(owner.sharedMesh, Is.EqualTo(replacement));
            Assert.That(new SerializedObject(owner).FindProperty("m_Mesh").prefabOverride, Is.True);
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(version.Mesh)), Is.True);
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(replacement));
            Assert.That(Fitter.FitVersions.Single().MeshGuid, Is.Not.Empty);
            var newFit = Fitter.Bake();
            Assert.That(newFit, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(newFit.Mesh)), Is.True);
            window.Select(second);
            window.Select(first);
            Assert.That(Fitter.PathConfirmed, Is.False);
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(replacement));
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
        }

        [Test]
        public void AnUnsavedFittingSurfaceExplainsHowToPreserveTheChoice()
        {
            var unsaved = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.MoveGameObjectToScene(support, unsaved);
                Assert.That(Fitter.Bake(), Is.Null);
                Assert.That(Fitter.BakeProblem, Does.Contain("Save").And.Contain("scene"));
                Assert.That(Fitter.OriginalSetup, Is.Null);
                Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            }
            finally { EditorSceneManager.CloseScene(unsaved, true); }
        }

        [Test]
        public void CollapsedScaleCannotProduceAnEditableCord()
        {
            first.transform.localScale = new Vector3(1, 0, 1);
            Assert.That(Fitter.Bake(), Is.Null);
            Assert.That(Fitter.BakeProblem, Does.Contain("scale"));
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(Fitter.FitVersions, Is.Empty);
        }
    }
}
