using System.IO;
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
        public void AScriptReloadKeepsTheAdjustmentsOfABakedFit()
        {
            Fitter.SetFrontDrop(4);
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 2);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            // A copy keeps exactly what a script reload keeps.
            var reloaded = Object.Instantiate(Fitter);
            try
            {
                Assert.That(reloaded.PreviewEditedFit(), Is.Not.Null, reloaded.PathProblem);
                Assert.That(reloaded.FrontDropMm, Is.EqualTo(4));
                Assert.That(reloaded.ShoulderLiftMm(CordLandmark.LeftShoulder), Is.EqualTo(2));
            }
            finally { Object.DestroyImmediate(reloaded); }
        }

        [Test]
        public void TheWindowAsksToAttachAnAppliedNecklaceUntilTheUserDoesItAnotherWay()
        {
            // This avatar has no humanoid rig.
            var avatar = new GameObject("Avatar", typeof(Animator));
            support.transform.SetParent(avatar.transform, true);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.AttachmentAvatar, Is.EqualTo(avatar));
            if (NecklaceFitter.HasPhysBones)
            {
                Assert.That(window.Step, Is.EqualTo(FitStep.Swing));
                // Without a pendant and with a still cord, nothing is left to swing. That must not get in the way of another fit.
                Assert.That(window.SetUpSwing(new SwingSettings { on = true, ownCordDegrees = true }), Is.False);
                Assert.That(Fitter.Swing.on, Is.False);
                window.SkipSwing();
            }
            Assert.That(window.Step, Is.EqualTo(FitStep.Attach));

            window.AttachByHand();
            Assert.That(window.Step, Is.EqualTo(FitStep.Done));
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(first);
            Assert.That(window.Step, Is.EqualTo(FitStep.Done), "The answer is saved with the necklace.");

            Fitter.SetAttachesByHand(false);
            window.Select(first);
            Assert.That(window.Step, Is.EqualTo(FitStep.Attach));
            window.ChangeFit();
            Assert.That(window.Step, Is.EqualTo(FitStep.Adjust));
            Fitter.SetFrontDrop(4);
            window.AcceptFit();
            Assert.That(window.Step, Is.EqualTo(FitStep.Apply), "The new shape still has to be applied.");
        }

        [Test]
        public void MovingTheWholeAvatarDoesNotAskToApplyAgain()
        {
            var avatar = new GameObject("Avatar", typeof(Animator));
            support.transform.SetParent(avatar.transform, true);
            first.transform.SetParent(avatar.transform, true);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            window.AttachByHand();

            avatar.transform.SetPositionAndRotation(new Vector3(1.3f, 0, .7f), Quaternion.Euler(0, 35, 0));
            Assert.That(window.Step, Is.EqualTo(FitStep.Done));
            Fitter.SetFrontDrop(1);
            Assert.That(window.Step, Is.EqualTo(FitStep.Apply), "The user asked for another shape.");
            Fitter.SetFrontDrop(0);
            Assert.That(window.Step, Is.EqualTo(FitStep.Done));
            first.transform.position += Vector3.up * .05f;
            Assert.That(window.Step, Is.EqualTo(FitStep.Apply), "The necklace no longer lies where it was applied.");
        }

        [Test]
        public void ABakedNecklaceIsOnlyCalledBakedWhileItStillFits()
        {
            Fitter.SetFrontDrop(4);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(window.ShowsWornFit, Is.True);
            Assert.That(window.SwitchToFit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            Assert.That(window.ShowsWornFit, Is.True, "Nothing changed.");

            first.transform.position += Vector3.right * .1f;
            Assert.That(window.ShowsWornFit, Is.False, "The necklace moved.");
            first.transform.position -= Vector3.right * .1f;
            Assert.That(window.ShowsWornFit, Is.True, "The necklace is back.");

            // The surface lies half a meter below the cord. Push it into the cord.
            support.transform.position += Vector3.up * .512f;
            Assert.That(window.SwitchToFit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            Assert.That(window.ShowsWornFit, Is.False, "The surface moved.");
        }

        [Test]
        public void ABakedNecklaceThatLostABoneCanStillBeRestored()
        {
            var skinned = Object.Instantiate(source);
            skinned.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 1, weight0 = 1 }, skinned.vertexCount).ToArray();
            skinned.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            AssetDatabase.CreateAsset(skinned, folder + "/Skinned.asset");
            var root = new GameObject("Skinned necklace");
            var bone = new GameObject("Bone").transform;
            bone.SetParent(root.transform, false);
            var cord = new GameObject("Cord").AddComponent<SkinnedMeshRenderer>();
            cord.transform.SetParent(root.transform, false);
            cord.sharedMesh = skinned;
            cord.bones = new[] { cord.transform, bone };
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(root);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);

            Object.DestroyImmediate(bone.gameObject);
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(root);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.sharedMesh, Is.EqualTo(skinned));
        }

        [Test]
        public void ANecklaceMovedUnderABoneKeepsItsFits()
        {
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            var bone = new GameObject("Chest").transform;
            try
            {
                SceneManager.MoveGameObjectToScene(bone.gameObject, first.scene);
                bone.SetPositionAndRotation(new Vector3(.3f, 1, -.2f), Quaternion.Euler(20, 50, 0));
                bone.localScale = Vector3.one * .5f;
                // Dragging in the Hierarchy does the same. It also records the new position on a prefab.
                Undo.SetTransformParent(first.transform, bone, true, "Attach");
                var position = first.transform.position;
                var size = first.transform.lossyScale;

                Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
                Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
                Assert.That(window.SwitchToFit(fit), Is.True, Fitter.HistoryProblem);
                Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(fit.Mesh));
                Assert.That(first.transform.parent, Is.EqualTo(bone));
                Assert.That(Vector3.Distance(first.transform.position, position), Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(first.transform.lossyScale, size), Is.LessThan(1e-5f));
            }
            finally
            {
                first.transform.SetParent(null, true);
                Object.DestroyImmediate(bone.gameObject);
            }
        }

        [Test]
        public void AStaticPendantDoesNotRequireThePivotOfALaterReplacement()
        {
            var original = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            original.SetParent(first.transform, false);
            original.name = "Pendant";
            original.position = Fitter.Landmark(CordLandmark.Front).Value;
            original.localScale = Vector3.one * .006f;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var saved = Bake();
            Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);
            original.name = "Ignore";
            var replacement = new GameObject("Pendant").transform;
            replacement.SetParent(first.transform, false);
            replacement.position = original.position;
            var swing = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            swing.SetParent(replacement, false);
            swing.name = "Swing";
            swing.localScale = original.localScale;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Object.DestroyImmediate(replacement.gameObject);
            Assert.That(window.SwitchToFit(saved), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.Pieces.Single(p => p.Role == PieceRole.Pendant).Renderer.transform, Is.SameAs(original));
            Assert.That(Fitter.PreviewEditedFit().SwingPivot, Is.Null);
        }

        [TestCase(72)]
        [TestCase(112)]
        public void AReimportedSkinnedCordWithNewTopologyNeedsFreshReviewButKeepsHistory(int rings)
        {
            var cord = new GameObject("Cord").AddComponent<SkinnedMeshRenderer>();
            cord.sharedMesh = source;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(cord.gameObject);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var saved = Bake();
            Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);

            var revised = CordPathTests.PlainLoop(rings, 8);
            EditorUtility.CopySerialized(revised, source);
            Object.DestroyImmediate(revised);
            AssetDatabase.SaveAssetIfDirty(source);
            Reopen(cord.gameObject);
            Assert.That(Fitter.PathProblem, Does.Contain("topology"));
            Assert.That(Fitter.PathConfirmed, Is.False);
            ExpectNoOverride();
            Assert.That(Fitter.FitVersions.Single().MeshGuid, Is.EqualTo(saved.MeshGuid));
            Assert.That(window.Refit(Fitter.FitVersions.Single()), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.PathConfirmed, Is.False);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Fitter.PreviewEditedFit().Vertices.Count, Is.EqualTo(rings * 8));
        }

        [Test]
        public void SelectingANestedCordAfterReopeningRecoversTheSavedRoot()
        {
            var root = new GameObject("Necklace");
            var holder = new GameObject("Holder").transform;
            holder.SetParent(root.transform, false);
            var nested = new GameObject("Cord", typeof(MeshFilter), typeof(MeshRenderer));
            nested.transform.SetParent(holder, false);
            nested.GetComponent<MeshFilter>().sharedMesh = source;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(root);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Reopen(nested);
            Assert.That(Fitter.Necklace.name, Is.EqualTo("Necklace"));
            Assert.That(window.Refit(Fitter.FitVersions.Single()), Is.True, Fitter.HistoryProblem);
            Fitter.SetFrontDrop(10);
            var next = Bake();
            Assert.That(next, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(window.SwitchToFit(next), Is.True, Fitter.HistoryProblem);
            support = Fitter.CaptureFittingSurface().Selections.Single().Source;
            Fitter.SelectNecklace(Fitter.CordRenderer.transform.parent.gameObject);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Fitter.ReviewBake().HardStop, Does.Contain("root"));
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
        }

        [System.Serializable]
        sealed class SavedScene
        {
            public string path, modelPath, rootId;
            public string[] overrides, meshIds;
            public Vector3 pivot, pendant;
            public Vector3[] original, first, second, ornament;
        }

        bool keepSceneForRestart;
        string restartRecord;

        [Test]
        public void MissingOriginalBlocksRefitButTheRetainedOutputCanStillBeSelected()
        {
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            Fitter.SetFrontDrop(12);
            var later = Bake();
            Assert.That(later, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(source)), Is.True);
            Assert.That(window.Refit(fit), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("original mesh"));
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(later.Mesh));
            Assert.That(window.SwitchToFit(fit), Is.True, Fitter.HistoryProblem);
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(fit.Mesh));
        }

        [Test]
        public void RefitRecoversTheInheritedMeshAndSlidersAfterThePrefabChanges()
        {
            var template = new GameObject("Cord").AddComponent<SkinnedMeshRenderer>();
            var mesh = Object.Instantiate(source);
            mesh.AddBlendShapeFrame("Height", 100, Enumerable.Repeat(.01f * Vector3.up, mesh.vertexCount).ToArray(), null, null);
            AssetDatabase.CreateAsset(mesh, folder + "/Initial.asset");
            template.sharedMesh = mesh;
            template.SetBlendShapeWeight(0, 40);
            var path = folder + "/Cord.prefab";
            var model = PrefabUtility.SaveAsPrefabAsset(template.gameObject, path);
            Object.DestroyImmediate(template.gameObject);
            var cord = ((GameObject)PrefabUtility.InstantiatePrefab(model)).GetComponent<SkinnedMeshRenderer>();
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(cord.gameObject);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var initial = WorldPose(cord);
            var saved = Bake();
            Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);
            var replacement = Object.Instantiate(mesh);
            AssetDatabase.CreateAsset(replacement, folder + "/Replacement.asset");
            using (var edit = new PrefabUtility.EditPrefabContentsScope(path))
            {
                var revised = edit.prefabContentsRoot.GetComponent<SkinnedMeshRenderer>();
                revised.sharedMesh = replacement;
                revised.SetBlendShapeWeight(0, 70);
            }
            Assert.That(window.SwitchToFit(saved, overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.sharedMesh, Is.EqualTo(saved.Mesh));
            Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(40));
            Assert.That(model.GetComponent<SkinnedMeshRenderer>().GetBlendShapeWeight(0), Is.EqualTo(70));
            Assert.That(window.Refit(saved), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.sharedMesh, Is.EqualTo(mesh));
            Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(40));
            CheckPose(cord, initial);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(model.GetComponent<SkinnedMeshRenderer>().sharedMesh, Is.EqualTo(replacement));
        }

        [Test]
        public void RefitLetsTheCreatorDropAMissingPendantAndKeepsOtherChoices()
        {
            var plain = Bake();
            Assert.That(plain, Is.Not.Null, Fitter.LastBakeError);
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pendant.name = "Pendant";
            pendant.transform.SetParent(first.transform, false);
            pendant.transform.position = Fitter.Landmark(CordLandmark.Front).Value;
            pendant.transform.localScale = Vector3.one * .006f;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetDrapeWidth(8);
            var ornamented = Bake();
            Assert.That(ornamented, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(ornamented.Roles, Has.Some.EqualTo(PieceRole.Pendant));
            Object.DestroyImmediate(pendant);
            Assert.That(window.Refit(plain), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            Assert.That(window.Refit(ornamented), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.PathProblem, Does.Contain("Pendant").And.Contain("missing"));
            Assert.That(Fitter.DrapeWidthMm, Is.EqualTo(8));
            Assert.That(Fitter.PreviewEditedFit(), Is.Null);
            ExpectNoOverride();
            Fitter.RemoveMissingRole(PieceRole.Pendant);
            Assert.That(Fitter.PreviewEditedFit(), Is.Not.Null, Fitter.PathProblem);
            var revision = Bake();
            Assert.That(revision, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(revision.DrapeWidthMm, Is.EqualTo(8));
            Assert.That(revision.Roles, Has.None.EqualTo(PieceRole.Pendant));

            Reopen(first);
            var filter = Fitter.Necklace.GetComponent<MeshFilter>();
            var versions = Fitter.FitVersions;
            Assert.That(window.SwitchToFit(versions[1]), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("Pendant"));
            foreach (var fit in new[] { versions[0], versions[2] })
            {
                Assert.That(window.SwitchToFit(fit), Is.True, Fitter.HistoryProblem);
                Assert.That(filter.sharedMesh, Is.EqualTo(fit.Mesh));
            }
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(filter.sharedMesh, Is.EqualTo(source));
            Undo.PerformUndo();
            Assert.That(filter.sharedMesh, Is.EqualTo(versions[2].Mesh));
        }

        void Reopen(GameObject root)
        {
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var rootId = GlobalObjectId.GetGlobalObjectIdSlow(root);
            var path = scene.path;
            Object.DestroyImmediate(window);
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            foreach (var history in FixtureHistories()) Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(history));
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select((GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(rootId));
        }

        [TestCase(96)]
        [TestCase(640)]
        public void RefitFollowsSavedMarksWhenTheBonePoseChangesBeforeReopening(int rings)
        {
            var cord = new GameObject("Posed cord").AddComponent<SkinnedMeshRenderer>();
            var bone = new GameObject("Bone").transform;
            bone.SetParent(cord.transform, false);
            var mesh = CordPathTests.PlainLoop(rings);
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, mesh.vertexCount).ToArray();
            AssetDatabase.CreateAsset(mesh, folder + "/Posed.asset");
            cord.sharedMesh = mesh;
            cord.bones = new[] { bone };
            cord.rootBone = cord.transform;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(cord.gameObject);
            Fitter.AddFittingSurface(support);
            Fitter.ClearPath();
            Fitter.Mark(CordLandmark.Front, Vector3.forward * .08f);
            Fitter.Mark(CordLandmark.Back, Vector3.back * .08f);
            Fitter.Mark(CordLandmark.RightShoulder, Vector3.right * .08f);
            Fitter.Mark(CordLandmark.LeftShoulder, Vector3.left * .08f);
            var guide = new Vector3(1, 0, 1).normalized * .08f;
            Fitter.AddGuide(guide);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            bone.localPosition = .008f * Vector3.up;
            Reopen(cord.gameObject);
            Assert.That(window.Refit(Fitter.FitVersions.Single()), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("Bone position"));
            Assert.That(window.Refit(Fitter.FitVersions.Single(), true), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            CheckPosition(Fitter.Landmark(CordLandmark.Front).Value, new Vector3(0, 0, .08f));
            bone = ((SkinnedMeshRenderer)Fitter.CordRenderer).bones[0];
            bone.localPosition += Vector3.left * .004f;
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            CheckPosition(Fitter.Landmark(CordLandmark.RightShoulder).Value, new Vector3(.076f, 0, 0));
            var moved = bone.localPosition;
            var revision = Bake();
            Assert.That(revision, Is.Not.Null, Fitter.LastBakeError);
            CheckPosition(revision.Guides.Single(), guide + moved);
        }

        [Test]
        [NUnit.Framework.Property("GankyilModel", "PC")]
        public void StartingAnotherRefitDistinguishesRestoredSlidersFromLaterHandEdits()
        {
            BakeBothVersions("PC");
            var cord = Fitter.Necklace.GetComponentInChildren<SkinnedMeshRenderer>();
            var one = Fitter.FitVersions[0];
            var two = Fitter.FitVersions[1];
            Assert.That(window.Refit(two), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(75));
            Assert.That(window.Refit(one), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(65));
            Assert.That(window.Refit(two), Is.True, Fitter.HistoryProblem);
            cord.SetBlendShapeWeight(0, 65);
            Assert.That(window.Refit(one), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("adjustment"));
        }

        [Test]
        public void RefitRestoresTheFailedCorrectionButLeavesApprovalWithItsVersion()
        {
            Fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 30);
            var accepted = window.BakeAnyway(review => review.Failures.Any(f => f.Contains("doubles back")));
            Assert.That(accepted, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(accepted.MeshGuid);
            var failures = accepted.Failures.ToArray();
            Assert.That(failures, Has.Some.Contains("doubles back"));
            Fitter.ResetShoulderLift(CordLandmark.LeftShoulder);
            Assert.That(window.Refit(accepted), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.LeftShoulder), Is.EqualTo(30));
            Assert.That(Bake(), Is.Null);
            bool prompted = false;
            Assert.That(window.BakeAnyway(review =>
            {
                prompted = true;
                Assert.That(review.Failures, Is.EqualTo(failures));
                return false;
            }), Is.Null);
            Assert.That(prompted, Is.True);
            Fitter.ResetShoulderLift(CordLandmark.LeftShoulder);
            var repaired = Bake();
            Assert.That(repaired, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(repaired.Failures, Is.Empty);
            Assert.That(Fitter.FitVersions[0].Failures, Is.EqualTo(failures));
            Assert.That(accepted.Mesh, Is.Not.EqualTo(repaired.Mesh));
        }

        [Test]
        public void ReopenedRefitKeepsTheBodyAndNeedsEachLostShirtChoiceRepairedOrRemoved()
        {
            GameObject Shirt(string name, params float[] heights)
            {
                var garment = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
                var patches = new Mesh
                {
                    vertices = heights.SelectMany(y => new[]
                    {
                        new Vector3(0, y, 0), new Vector3(0, y, .1f), new Vector3(.1f, y, 0)
                    }).ToArray(),
                    triangles = Enumerable.Range(0, heights.Length * 3).ToArray()
                };
                AssetDatabase.CreateAsset(patches, folder + "/Patches-" + name + ".asset");
                garment.GetComponent<MeshFilter>().sharedMesh = patches;
                return garment;
            }

            support.name = "Body";
            var shirt = Shirt("Shirt", -.4f, -.3f, -.2f, -.1f);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Fitter.UseOnlySurfacePiece(0, 0);
            Fitter.AddFittingSurface(shirt);
            for (int i = 1; i <= 3; i++) window.Workflow.SetSurfacePieceIncluded(1, i, false);
            Fitter.SetFrontDrop(6);
            Fitter.SetShoulderLift(CordLandmark.RightShoulder, .3f);
            Fitter.SetDrapeWidth(8);
            Fitter.SetFur(.25f);
            Fitter.SetPendantFur(.75f);
            Fitter.SetFurAtBack(true);
            Fitter.SetFurOn(shirt, .5f);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var id = GlobalObjectId.GetGlobalObjectIdSlow(first);
            var path = scene.path;
            Object.DestroyImmediate(shirt);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Object.DestroyImmediate(window);
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            foreach (var history in FixtureHistories()) Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(history));
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            first = (GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            window.Select(first);
            Assert.That(window.Refit(Fitter.FitVersions.Single()), Is.True, Fitter.HistoryProblem);
            var missing = Fitter.CaptureFittingSurface().Selections;
            Assert.That(missing[1].Label, Is.EqualTo("Shirt"));
            Assert.That(missing[1].Problem, Does.Contain("missing"));
            Assert.That(missing[1].Unresolved, Has.Count.EqualTo(3));
            Assert.That(Fitter.PreviewEditedFit(), Is.Null);
            Assert.That(Bake(), Is.Null);
            ExpectNoOverride();

            var replacement = Shirt("Mane", -.1f, -.4f, -.3f, -.3f);
            replacement.transform.localScale = Vector3.zero;
            window.ReplaceFittingSurface(1, replacement);
            var unusable = Fitter.CaptureFittingSurface().Selections[1].Unresolved;
            Assert.That(unusable, Has.Count.EqualTo(3));
            Assert.That(unusable, Has.All.Contains("unusable"));
            Assert.That(Bake(), Is.Null);
            ExpectNoOverride();
            replacement.transform.localScale = Vector3.one;
            var changed = Fitter.CaptureFittingSurface().Selections[1];
            Assert.That(changed.Unresolved, Has.Count.EqualTo(2));
            Assert.That(changed.Unresolved[0], Does.Contain("Exclude").And.Contain("ambiguous"));
            Assert.That(changed.Unresolved[1], Does.Contain("Exclude").And.Contain("missing"));
            Assert.That(changed.Pieces[0].Included, Is.False);
            Assert.That(Bake(), Is.Null);
            ExpectNoOverride();
            Fitter.RepairSurfacePiece(1, 0, 2);
            Assert.That(Fitter.PreviewEditedFit(), Is.Null);
            Fitter.RemoveUnresolvedSurfacePiece(1, 0);
            var repaired = Fitter.CaptureFittingSurface().Selections;
            Assert.That(repaired[0].Source.name, Is.EqualTo("Body"));
            Assert.That(repaired[0].Pieces.Single().Included, Is.True);
            Assert.That(repaired[1].Pieces.Select(p => p.Included), Is.EqualTo(new[] { false, true, false, true }));
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(6));
            Assert.That(Fitter.DrapeWidthMm, Is.EqualTo(8));
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.EqualTo(.3f));
            Assert.That((Fitter.Fur, Fitter.PendantFur, Fitter.FurAtBack, Fitter.FurOn(replacement)), Is.EqualTo((.25f, .75f, true, .5f)));
            // Fits from before the necklace could lie on fur did not save this. They keep sinking in.
            Assert.That(JsonUtility.ToJson(JsonUtility.FromJson<FitVersion>("{}")), Does.Contain("\"fur\":0.0"));
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var revision = Bake();
            Assert.That(revision, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(window.Refit(revision), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.CaptureFittingSurface().Selections[1].Pieces.Select(p => p.Included),
                Is.EqualTo(new[] { false, true, false, true }));
        }

        [TestCaseSource(nameof(GankyilModels))]
        public void ValidRefitUpdatesTheCordForSliderChangesWithoutRepeatingConfirmation(string model)
        {
            BakeBothVersions(model);
            var cord = Fitter.Necklace.GetComponentInChildren<SkinnedMeshRenderer>();
            Assert.That(window.Refit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            var guide = Fitter.CordPath[Fitter.CordPath.Count / 2 - 1];
            var handPicked = Fitter.CordPath[Fitter.CordPath.Count / 4 - 1];
            Fitter.AddGuide(guide);
            Fitter.Mark(CordLandmark.RightShoulder, handPicked);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var markedFit = Bake();
            Assert.That(markedFit, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(window.Refit(markedFit), Is.True, Fitter.HistoryProblem);
            CheckPosition(Fitter.Landmark(CordLandmark.RightShoulder).Value, handPicked);
            var before = Fitter.Landmark(CordLandmark.Back).Value;
            int rise = cord.sharedMesh.GetBlendShapeIndex("Rise");
            cord.SetBlendShapeWeight(rise, cord.GetBlendShapeWeight(rise) + 10);
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            CheckPosition(Fitter.Landmark(CordLandmark.Back).Value, before + cord.transform.TransformVector(.003f * Vector3.up));
            var shoulder = Fitter.Landmark(CordLandmark.RightShoulder).Value;
            Assert.That(shoulder.z, Is.EqualTo(handPicked.z).Within(.0001f));
            Assert.That(Fitter.PreviewEditedFit(), Is.Not.Null);
            var updated = Bake();
            Assert.That(updated, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(updated.Guides.Count, Is.EqualTo(1));
            Assert.That(cord.transform.TransformPoint(updated.Guides[0]).y, Is.GreaterThan(guide.y + .002f));
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.EqualTo(.3f));
        }

        [TestCaseSource(nameof(GankyilModels))]
        public void RefitProtectsHandEditsAndStartsEachRevisionFromTheAdjustedOriginal(string model)
        {
            var saved = BakeBothVersions(model);
            var root = Fitter.Necklace;
            var cord = root.GetComponentInChildren<SkinnedMeshRenderer>();
            var pivot = root.GetComponentInChildren<MeshFilter>().transform;
            var pendant = pivot.parent;
            var one = Fitter.FitVersions[0];
            var two = Fitter.FitVersions[1];
            pendant.position += .008f * Vector3.right;
            cord.sortingOrder = 42;
            PrefabUtility.RecordPrefabInstancePropertyModifications(pendant);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord);
            var moved = pendant.position;
            var changes = Overrides(root);

            Assert.That(window.Refit(one), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("Pendant position"));
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            Assert.That(pendant.position, Is.EqualTo(moved));
            Assert.That(Overrides(root), Is.EquivalentTo(changes));
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(18));
            Assert.That(window.Refit(one, overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(AssetDatabase.GetAssetPath(cord.sharedMesh), Is.EqualTo(saved.modelPath));
            CheckPose(cord, saved.original);
            CheckPosition(pendant.position, saved.pendant);
            CheckPosition(pivot.position, saved.pivot);
            Assert.That(cord.sortingOrder, Is.EqualTo(42));
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(12));
            Assert.That(Fitter.HorizontalShiftMm, Is.EqualTo(2));
            Assert.That(Fitter.DrapeWidthMm, Is.EqualTo(8));
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.EqualTo(.3f));
            var revised = Bake();
            Assert.That(revised, Is.Not.Null, Fitter.LastBakeError);
            CheckPose(cord, saved.first);
            CheckParts(saved, model, cord, pivot, new Vector3(.002f, -.012f, 0), 2, -.5f, 1.5f);
            foreach (var fit in new[] { two, revised, two })
            {
                Assert.That(window.Refit(fit), Is.True, Fitter.HistoryProblem);
                Assert.That(cord.sharedMesh, Is.EqualTo(Fitter.OriginalSetup.Mesh));
                Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(fit.Setup.BlendShapeWeights[0]));
                Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
                CheckPose(cord, fit == two ? saved.second : saved.first);
                CheckPosition(pivot.position, saved.pivot + (fit == two ? -.018f * Vector3.up : new Vector3(.002f, -.012f, 0)));
            }
            Assert.That(Fitter.FitVersions.Select(v => v.MeshGuid).Distinct().Count(), Is.EqualTo(6));
            Assert.That(Fitter.FitVersions.All(v => v.Mesh), Is.True);
            Assert.That(one.FrontDropMm, Is.EqualTo(12));
            Assert.That(two.FrontDropMm, Is.EqualTo(18));
        }

        [TestCaseSource(nameof(GankyilModels))]
        public void GankyilHistorySurvivesSourceReimportAndProtectsLaterHandEdits(string model)
        {
            // In a disposable project the same test can run across two Editor processes.
            // Otherwise close the scene, unload history and create a fresh window.
            var phase = System.Environment.GetEnvironmentVariable("AAF_HISTORY_RESTART");
            string file = $"Library/GankyilHistory-{model}.json";
            var saved = phase == "reopen" ? JsonUtility.FromJson<SavedScene>(File.ReadAllText(file)) :
                BakeBothVersions(model);
            if (phase == "save")
            {
                saved.meshIds = generatedIds.ToArray();
                File.WriteAllText(file, JsonUtility.ToJson(saved));
                keepSceneForRestart = true;
                return;
            }

            Assert.That(GlobalObjectId.TryParse(saved.rootId, out var id), Is.True);
            if (phase == "reopen")
            {
                // A stale record must never claim a replacement scene or an
                // unrelated folder. Validate ownership before closing SetUp.
                Assert.That(saved.path, Does.Match(@"^Assets/CordBakeTests( [0-9]+)?/Scene\.unity$"));
                Assert.That(AssetDatabase.AssetPathToGUID(saved.path), Is.EqualTo(id.assetGUID.ToString()));
                Assert.That(saved.meshIds, Has.Length.EqualTo(2));
                foreach (var meshId in saved.meshIds)
                    Assert.That(AssetDatabase.GUIDToAssetPath(meshId),
                        Does.Match(@"^Assets/AvatarAccessoryFitter/Cord( [0-9]+)?\.asset$"));
            }

            Object.DestroyImmediate(window);
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            if (phase == "reopen")
            {
                // Release the fresh SetUp assets and adopt the previous
                // process's fixture for TearDown, even if a check fails.
                DeleteFixture();
                folder = Path.GetDirectoryName(saved.path).Replace('\\', '/');
                generatedIds.UnionWith(saved.meshIds);
                restartRecord = file;
            }
            foreach (string path in FixtureHistories()) Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(path));
            AssetDatabase.ImportAsset(saved.modelPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            scene = EditorSceneManager.OpenScene(saved.path, OpenSceneMode.Additive);
            var root = (GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(root);
            var cord = root.GetComponentInChildren<SkinnedMeshRenderer>();
            var pivot = root.GetComponentInChildren<MeshFilter>().transform;
            var pendant = pivot.parent;
            float initial = model == "PC" ? 65 : 45;
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            var one = Fitter.FitVersions[0];
            var two = Fitter.FitVersions[1];
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            CheckPose(cord, saved.second);
            Assert.That(window.SwitchToFit(one), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.sharedMesh, Is.EqualTo(one.Mesh));
            CheckPose(cord, saved.first);
            CheckParts(saved, model, cord, pivot, new Vector3(.002f, -.012f, 0), 2, -.5f, 1.5f);
            Assert.That(Fitter.HorizontalShiftMm, Is.EqualTo(2));
            Assert.That(Fitter.DrapeWidthMm, Is.EqualTo(8));
            CheckPosition(pivot.position, saved.pivot - .012f * Vector3.up + .002f * Vector3.right);
            CheckPosition(pendant.position, saved.pendant - .012f * Vector3.up + .002f * Vector3.right);
            Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(initial));
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(12));
            Assert.That(Fitter.PendantClearanceOverrideMm, Is.EqualTo(1.5f));
            Assert.That(Fitter.ClaspClearanceOverrideMm, Is.EqualTo(-.5f));
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.EqualTo(.3f));
            Assert.That(Fitter.Pieces.Single(p => p.Role == PieceRole.Cord).Renderer, Is.SameAs(cord));
            Assert.That(Fitter.Pieces.Single(p => p.Role == PieceRole.Clasp).Renderer, Is.SameAs(cord));
            Assert.That(Fitter.Pieces.Where(p => p.Renderer.transform == pivot).Select(p => p.Role),
                Is.Not.Empty.And.All.EqualTo(PieceRole.Pendant));
            Assert.That(Fitter.CaptureFittingSurface().Selections.Single().Source.name, Is.EqualTo("Shirt"));
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            Assert.That(window.SwitchToFit(two), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            CheckPose(cord, saved.second);
            CheckPosition(pivot.position, saved.pivot - .018f * Vector3.up);
            CheckParts(saved, model, cord, pivot, -.018f * Vector3.up, 3, 3, 3);
            Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(initial + 10));
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(18));
            Assert.That(Fitter.HorizontalShiftMm, Is.Zero);
            Assert.That(Fitter.DrapeWidthMm, Is.Zero);
            Assert.That(Fitter.PendantClearanceOverrideMm, Is.Null);
            Assert.That(Fitter.ClaspClearanceOverrideMm, Is.Null);
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.Zero);

            pendant.position += Vector3.right * .008f;
            pivot.localPosition += Vector3.forward * .002f;
            cord.sortingOrder = 42;
            foreach (var target in new Component[] { pendant, pivot, cord })
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            var moved = pivot.position;
            var handEdits = Overrides(root);
            var sorting = PrefabUtility.GetPropertyModifications(root).Single(o => o.propertyPath == "m_SortingOrder");
            var expectedOverrides = saved.overrides.Append(Modification(sorting)).ToArray();
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("Pendant").And.Contain("pivot"));
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            Assert.That(pivot.position, Is.EqualTo(moved));
            Assert.That(Overrides(root), Is.EquivalentTo(handEdits));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(AssetDatabase.GetAssetPath(cord.sharedMesh), Is.EqualTo(saved.modelPath));
            CheckPose(cord, saved.original);
            CheckPosition(pendant.position, saved.pendant);
            CheckPosition(pivot.position, saved.pivot);
            CheckParts(saved, model, cord, pivot, Vector3.zero, 1, 1, 1);
            Assert.That(cord.sortingOrder, Is.EqualTo(42));
            Assert.That(Overrides(root), Is.EquivalentTo(expectedOverrides));
            Undo.PerformUndo();
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            Assert.That(pivot.position, Is.EqualTo(moved));
            Assert.That(Overrides(root), Is.EquivalentTo(handEdits));
            CheckPose(cord, saved.second);
            Undo.PerformRedo();
            CheckPose(cord, saved.original);
            Assert.That(Overrides(root), Is.EquivalentTo(expectedOverrides));
            Assert.That(window.Refit(one), Is.True, Fitter.HistoryProblem);
            CheckPose(cord, saved.original);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            CheckPose(cord, saved.first);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(3));
            Assert.That(one.Mesh && two.Mesh, Is.True);
            Assert.That(one.FrontDropMm, Is.EqualTo(12));
            Assert.That(two.FrontDropMm, Is.EqualTo(18));
        }

        [Test]
        [NUnit.Framework.Property("GankyilModel", "PC")]
        public void ADeletedFitLeavesTheOriginalCordRecoverableBesideTheRemainingPendant()
        {
            var saved = BakeBothVersions("PC");
            var root = Fitter.Necklace;
            var cord = root.GetComponentInChildren<SkinnedMeshRenderer>();
            var swing = root.GetComponentInChildren<MeshFilter>().transform;
            string missing = Fitter.FitVersions[1].MeshGuid;
            Object.DestroyImmediate(window);
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(missing)), Is.True);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(root);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            Assert.That(window.SwitchToFit(Fitter.FitVersions[1]), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("missing"));
            Assert.That(!cord.sharedMesh, Is.True);
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("missing").And.Contain("mesh"));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            CheckPose(cord, saved.original);
            CheckPosition(swing.position, saved.pivot);
            Assert.That(Fitter.FitVersions[1].MeshGuid, Is.EqualTo(missing));
            Assert.That(Fitter.FitVersions[0].Mesh, Is.Not.Null);
        }

        SavedScene BakeBothVersions(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            var root = (GameObject)PrefabUtility.InstantiatePrefab(SwingPrefab(asset, model, model == "Mobile"));
            var cord = AdjustGankyil(root, model, "All");
            var pivot = root.GetComponentInChildren<MeshFilter>().transform;
            pivot.localPosition += Vector3.forward * .00005f;
            pivot.parent.localScale = Vector3.one * 1.12f;
            PrefabUtility.RecordPrefabInstancePropertyModifications(pivot);
            PrefabUtility.RecordPrefabInstancePropertyModifications(pivot.parent);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(root);
            var saved = new SavedScene
            {
                path = scene.path, modelPath = AssetDatabase.GetAssetPath(cord.sharedMesh),
                rootId = GlobalObjectId.GetGlobalObjectIdSlow(root).ToString(),
                pivot = pivot.position, pendant = pivot.parent.position,
                original = WorldPose(cord), overrides = Overrides(root),
                ornament = pivot.GetComponent<MeshFilter>().sharedMesh.vertices.Select(pivot.TransformPoint).ToArray()
            };
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetCordClearance(2);
            Fitter.SetFrontDrop(12);
            Fitter.SetHorizontalShift(2);
            Fitter.SetDrapeWidth(8);
            Fitter.SetPendantClearance(1.5f);
            Fitter.SetClaspClearance(-.5f);
            Fitter.SetShoulderLift(CordLandmark.RightShoulder, .3f);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            saved.first = WorldPose(cord);
            cord.SetBlendShapeWeight(0, cord.GetBlendShapeWeight(0) + 10);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetCordClearance(3);
            Fitter.SetFrontDrop(18);
            Fitter.SetHorizontalShift(0);
            Fitter.SetDrapeWidth(0);
            Fitter.SetPendantClearance(null);
            Fitter.SetClaspClearance(null);
            Fitter.ResetShoulderLift(CordLandmark.RightShoulder);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            saved.second = WorldPose(cord);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            return saved;
        }

        static string[] Overrides(GameObject root) => PrefabUtility.GetPropertyModifications(root)
            .Select(Modification).ToArray();

        static string Modification(PropertyModification change)
        {
            string Id(Object target) => target ? GlobalObjectId.GetGlobalObjectIdSlow(target).ToString() : "";
            return $"{Id(change.target)}/{change.propertyPath}/{change.value}/{Id(change.objectReference)}";
        }

        static void CheckPosition(Vector3 actual, Vector3 expected) =>
            Assert.That(Vector3.Distance(actual, expected), Is.LessThanOrEqualTo(.0001f));

        static void CheckPose(SkinnedMeshRenderer cord, Vector3[] expected)
        {
            var pose = WorldPose(cord);
            Assert.That(pose.Length, Is.EqualTo(expected.Length));
            for (int i = 0; i < pose.Length; i++) CheckPosition(pose[i], expected[i]);
        }

        void CheckParts(SavedScene saved, string model, SkinnedMeshRenderer cord, Transform pivot,
            Vector3 movement, float cordMm, float claspMm, float pendantMm)
        {
            if (movement != Vector3.zero)
            {
                Assert.That(Fitter.RequestedClearanceMm, Is.EqualTo(cordMm));
                Assert.That(Fitter.RequestedClaspClearanceMm, Is.EqualTo(claspMm));
                Assert.That(Fitter.RequestedPendantClearanceMm, Is.EqualTo(pendantMm));
            }
            var posed = WorldPose(cord);
            var triangles = cord.sharedMesh.triangles;
            var tube = SourceRings(saved.original, triangles, model).SelectMany(r => r).ToArray();
            var barrel = triangles.Distinct().Except(tube);
            // For this horizontal plane the lowest vertex gives the exact minimum.
            Assert.That((tube.Min(i => posed[i].y) + .5) * 1000, Is.GreaterThanOrEqualTo(cordMm));
            Assert.That((barrel.Min(i => posed[i].y) + .5) * 1000, Is.GreaterThanOrEqualTo(claspMm));
            var ornament = pivot.GetComponent<MeshFilter>().sharedMesh.vertices.Select(pivot.TransformPoint).ToArray();
            Assert.That((ornament.Min(v => v.y) + .5) * 1000, Is.GreaterThanOrEqualTo(pendantMm));
            Assert.That(ornament.Length, Is.EqualTo(saved.ornament.Length));
            for (int i = 0; i < ornament.Length; i++) CheckPosition(ornament[i], saved.ornament[i] + movement);
        }
    }
}
