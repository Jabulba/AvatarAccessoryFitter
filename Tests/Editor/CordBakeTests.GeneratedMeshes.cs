using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        [Test]
        public void GeneratedMeshesSeparateLiveAssignmentsFromRetainedVersionsAndSavedDependencies()
        {
            var earlier = Bake();
            var active = Bake();
            var other = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var inactive = new GameObject("Spare necklace", typeof(SkinnedMeshRenderer));
                SceneManager.MoveGameObjectToScene(inactive, other);
                inactive.SetActive(false);
                var skin = inactive.GetComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = earlier.Mesh;
                var report = window.ManageGeneratedMeshes();
                var row = report.Versions.Single(v => v.Version == earlier);
                Assert.That(row.RetainedBy, Does.Contain("Loop").And.Contain("Fit 1"));
                Assert.That(row.Active, Is.False);
                Assert.That(row.Assignments.Single(), Does.Contain("Unsaved").And.Contain("Spare necklace")
                    .And.Contain("SkinnedMeshRenderer"));
                var current = report.Versions.Single(v => v.Version == active);
                Assert.That(current.Active, Is.True);
                Assert.That(current.Assignments.Single(), Does.Contain("MeshFilter").And.Contain("Loop"));

                var path = folder + "/Spare.unity";
                Assert.That(EditorSceneManager.SaveScene(other, path), Is.True);
                skin.sharedMesh = source;
                EditorSceneManager.MarkSceneDirty(other);
                row = window.ManageGeneratedMeshes().Versions.Single(v => v.Version == earlier);
                Assert.That(row.Assignments, Is.Empty);
                Assert.That(row.DirectDependencies, Does.Contain(path));
                EditorSceneManager.CloseScene(other, true);
                row = window.ManageGeneratedMeshes().Versions.Single(v => v.Version == earlier);
                Assert.That(row.DirectDependencies, Does.Contain(path));
                Assert.That(row.Assignments, Is.Empty);
            }
            finally
            {
                if (other.isLoaded) EditorSceneManager.CloseScene(other, true);
            }
        }

        [Test]
        public void GeneratedMeshesCheckPrefabModeAndAvoidClaimingAnOverriddenInstanceUsesAnIndirectDependency()
        {
            var version = Bake();
            string prefabPath = folder + "/Shared.prefab";
            var shared = new GameObject("Shared", typeof(MeshFilter), typeof(MeshRenderer));
            shared.GetComponent<MeshFilter>().sharedMesh = version.Mesh;
            var saved = PrefabUtility.SaveAsPrefabAssetAndConnect(shared, prefabPath, InteractionMode.AutomatedAction);
            Assert.That(saved, Is.Not.Null);
            var filter = shared.GetComponent<MeshFilter>();
            filter.sharedMesh = source;
            PrefabUtility.RecordPrefabInstancePropertyModifications(filter);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            try
            {
                var stage = PrefabStageUtility.OpenPrefab(prefabPath);
                Assert.That(stage, Is.Not.Null);
                var row = window.ManageGeneratedMeshes().Versions.Single(v => v.Version == version);
                Assert.That(row.Active, Is.False);
                Assert.That(row.Assignments.Single(), Does.Contain("Prefab Mode").And.Contain("Shared"));
                Assert.That(row.DirectDependencies, Does.Contain(prefabPath).And.Not.Contain(scene.path));
                Assert.That(row.IndirectDependencies, Does.Contain(scene.path));
                stage.prefabContentsRoot.GetComponent<MeshFilter>().sharedMesh = source;
                row = window.ManageGeneratedMeshes().Versions.Single(v => v.Version == version);
                Assert.That(row.Assignments, Is.Empty);
                Assert.That(row.DirectDependencies, Does.Contain(prefabPath));
            }
            finally { StageUtility.GoToMainStage(); }
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void GeneratedMeshesRequireConfirmationAndRestoreTheOriginalAfterDeletingASharedActiveFit(string model)
        {
            var empty = window.ManageGeneratedMeshes();
            Assert.That(empty.Coverage, Does.Contain("Undo").And.Contain("Redo").And.Contain("code"));
            var saved = BakeBothVersions(model);
            var cord = Fitter.Necklace.GetComponentInChildren<SkinnedMeshRenderer>();
            var active = Fitter.FitVersions[1];
            string pathToDelete = AssetDatabase.GetAssetPath(active.Mesh);
            var shared = new GameObject("Shared necklace", typeof(MeshFilter)).GetComponent<MeshFilter>();
            shared.sharedMesh = active.Mesh;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var report = window.ManageGeneratedMeshes();
            Assert.That(report.SelectForDeletion(source), Is.False);
            Assert.That(report.SelectForDeletion(Fitter.OriginalSetup.Mesh), Is.False);
            Assert.That(report.DeleteAnyway(), Is.False);
            Assert.That(report.SelectForDeletion(active.Mesh), Is.True);
            Assert.That(report.Warning, Does.Contain("break").And.Contain("recover").And.Contain("Fit 2"));
            report.Cancel();
            Assert.That(report.DeleteAnyway(), Is.False);
            Assert.That(cord.sharedMesh, Is.EqualTo(active.Mesh));
            Assert.That(shared.sharedMesh, Is.EqualTo(active.Mesh));
            Assert.That(AssetDatabase.Contains(active.Mesh), Is.True);
            Assert.That(report.SelectForDeletion(active.Mesh), Is.True);
            Assert.That(report.DeleteAnyway(), Is.True);
            Assert.That(!cord.sharedMesh && !shared.sharedMesh, Is.True);
            Assert.That(System.IO.File.Exists(pathToDelete), Is.False);
            report = window.ManageGeneratedMeshes();
            Assert.That(report.Versions.Single(v => v.Version == active).Missing, Is.True);
            Assert.That(report.BrokenReferences.Any(r => r.Contains("Shared necklace")), Is.True);
            Assert.That(report.BrokenReferences.Any(r => r.Contains("SkinnedMeshRenderer")), Is.True);
            Object.DestroyImmediate(window);
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            foreach (string path in FixtureHistories()) Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(path));
            scene = EditorSceneManager.OpenScene(saved.path, OpenSceneMode.Additive);
            Assert.That(GlobalObjectId.TryParse(saved.rootId, out var id), Is.True);
            var root = (GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(root);
            cord = root.GetComponentInChildren<SkinnedMeshRenderer>();
            Assert.That(!cord.sharedMesh, Is.True);
            report = window.ManageGeneratedMeshes();
            Assert.That(report.Versions.Single(v => v.Version.MeshGuid == active.MeshGuid).Missing, Is.True);
            Assert.That(report.Versions.Any(v => v.Active), Is.False);
            Assert.That(report.BrokenReferences.Any(r => r.Contains("Shared necklace")), Is.True);
            Assert.That(report.BrokenReferences.Any(r => r.Contains("SkinnedMeshRenderer")), Is.True);
            Assert.That(window.SwitchToFit(Fitter.FitVersions[1]), Is.False);
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("missing"));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(AssetDatabase.GetAssetPath(cord.sharedMesh), Is.EqualTo(saved.modelPath));
            CheckPose(cord, saved.original);
            CheckPosition(root.GetComponentInChildren<MeshFilter>().transform.position, saved.pivot);
            Assert.That(Overrides(root), Is.EquivalentTo(saved.overrides));
            Assert.That(Fitter.FitVersions[0].Mesh, Is.Not.Null);
        }

        [Test]
        public void GeneratedMeshesRecheckStaleSelectionsAndNeverRemoveAFileContainingAnotherAsset()
        {
            var version = Bake();
            var path = AssetDatabase.GetAssetPath(version.Mesh);
            var review = window.ManageGeneratedMeshes();
            Assert.That(review.SelectForDeletion(version.Mesh), Is.True);
            var other = Object.Instantiate(source);
            AssetDatabase.AddObjectToAsset(other, path);
            AssetDatabase.SaveAssetIfDirty(other);
            Assert.That(review.DeleteAnyway(), Is.False);
            Assert.That(review.SelectForDeletion(version.Mesh), Is.False);
            Assert.That(window.ManageGeneratedMeshes().SelectForDeletion(version.Mesh), Is.False);
            CollectionAssert.Contains(AssetDatabase.LoadAllAssetsAtPath(path), other);
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(version.Mesh));
        }

        [Test]
        public void GeneratedMeshesProtectAFormerFitThatHasBecomeAnotherNecklacesOriginal()
        {
            var originalForSecond = Bake().Mesh;
            var review = window.ManageGeneratedMeshes();
            Assert.That(review.SelectForDeletion(originalForSecond), Is.True);
            second.name = "Wedding loop";
            second.GetComponent<MeshFilter>().sharedMesh = originalForSecond;
            PrefabUtility.RecordPrefabInstancePropertyModifications(second.GetComponent<MeshFilter>());
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(second);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(originalForSecond));
            Assert.That(review.DeleteAnyway(), Is.False);
            review = window.ManageGeneratedMeshes();
            Assert.That(review.SelectForDeletion(originalForSecond), Is.False);
            Assert.That(review.Versions.Single(v => v.Mesh == originalForSecond).ProtectedReason,
                Does.Contain("Wedding loop").And.Contain("original"));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(second.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(originalForSecond));
        }
    }
}
