using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        [Test]
        public void ProjectionKeepsTheHardStopWhenSkinningCannotGenerateAMesh()
        {
            var cord = new GameObject("Cord").AddComponent<SkinnedMeshRenderer>();
            var mesh = Object.Instantiate(source);
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, mesh.vertexCount).ToArray();
            AssetDatabase.CreateAsset(mesh, folder + "/Incomplete.asset");
            cord.sharedMesh = mesh;
            cord.bones = new[] { cord.transform, null };
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(cord.gameObject);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var problem = Fitter.ReviewBake().HardStop;
            Assert.That(problem, Does.Contain("usable mesh"));
            window.SetAutomaticFitVisible(true);
            window.ProjectAgain();
            var proposal = window.Projection;
            Assert.That(proposal.RemainingFailures, Is.EqualTo(problem));
            window.ApplyProjection(proposal);
            Assert.That(window.ProjectionFailures, Is.EqualTo(problem));
            ExpectNoOverride();
        }

        [Test]
        public void AnInvalidatedLayerCannotDisappearBehindAUsableBodyDuringAssignment()
        {
            var pendant = SetUpMovingTab(0);
            var before = pendant.position;
            // Exact powers of two leave no residual sliver after skinning.
            pendant.localScale = Vector3.one / 256;
            Fitter.SetFrontDrop(-7.8125f);
            var patch = Fitter.CaptureFittingSurface().Selections.Single().Source.GetComponent<SkinnedMeshRenderer>();
            var mesh = patch.sharedMesh;
            mesh.vertices = new[] { new Vector3(.3f, 0, 0), new Vector3(.4f, 0, 0), new Vector3(.35f, 1f / 128, 0) };
            mesh.bindposes = new[] { pendant.worldToLocalMatrix, Matrix4x4.identity };
            var moving = new BoneWeight { weight0 = 1 };
            mesh.boneWeights = new[] { moving, moving, new BoneWeight { weight0 = 1, boneIndex0 = 1 } };
            patch.bones = new[] { pendant, first.transform };
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.CaptureFittingSurface().HasUsableSurface, Is.True);
            Assert.That(Fitter.ReviewBake().Failures, Is.Empty);
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.LastBakeError, Does.Contain(patch.name));
            Assert.That(pendant.position, Is.EqualTo(before));
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(Fitter.FitVersions, Is.Empty);
            Assert.That(Fitter.CaptureFittingSurface().Selections.Count, Is.EqualTo(2));
        }

        [Test]
        public void SavedBoundsAndWarningsMeasureTheSkinnedCordAfterPendantPlacement()
        {
            var cord = new GameObject("Cord").AddComponent<SkinnedMeshRenderer>();
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            pendant.name = "Pendant";
            pendant.SetParent(cord.transform, false);
            pendant.position = Vector3.forward * .08f;
            pendant.localScale = Vector3.one * .004f;
            var mesh = Object.Instantiate(source);
            mesh.bindposes = new[] { pendant.worldToLocalMatrix };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, mesh.vertexCount).ToArray();
            AssetDatabase.CreateAsset(mesh, folder + "/Driven.asset");
            cord.sharedMesh = mesh;
            cord.bones = new[] { pendant };
            cord.rootBone = cord.transform;
            cord.localBounds = mesh.bounds;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(cord.gameObject);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(8);
            Assert.That(Bake(), Is.Null);
            var version = window.BakeAnyway(review => review.Failures.Any(f => f.Contains("Cord placement")));
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(version.MeshGuid);
            var pose = WorldPose(cord);
            Assert.That(version.MeasuredClearanceMm, Is.EqualTo((pose.Min(v => v.y) + .5) * 1000).Within(.0001));
            Assert.That(version.FailedChecks.Single(c => c.Part == "Cord" && c.Check == "placement").MeasuredMm,
                Is.EqualTo(8).Within(.0001));
            Assert.That(pose.All(p => version.Setup.LocalBounds.Contains(p)), Is.True);
            Assert.That(cord.localBounds, Is.EqualTo(version.Setup.LocalBounds));
        }

        [Test]
        public void FrontDropOffersOnlyPlacementsThatKeepTheClaspRigid()
        {
            ShearingClasp();
            Fitter.SetFrontDrop(0);
            window.SetAutomaticFitVisible(true);
            window.RequestFrontDrop(22);
            Assert.That(Fitter.FrontDropMm, Is.Zero);
            Assert.That(window.PlacementExplanation, Does.Contain("nonuniform"));
            Assert.That(window.ProposedPlacement, Is.Not.Null);
            window.AcceptPlacement();
            Assert.That(Fitter.FrontDropMm, Is.InRange(0f, 21.999f));
            Assert.That(Fitter.BakeProblem, Is.Null);
        }

        [Test]
        public void AContinuousTubeMustPassThroughTheClasp()
        {
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(first.transform, false);
            clasp.transform.localScale = Vector3.one * .006f;
            clasp.transform.position = Fitter.Landmark(CordLandmark.Back).Value + Vector3.up * .015f;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Fitter.OpenCord, Is.False);
            Assert.That(Bake(), Is.Null);
            var accepted = window.BakeAnyway(review => review.Failures.Any(f => f.Contains("detached")));
            Assert.That(accepted, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(accepted.MeshGuid);
            Assert.That(accepted.FailedChecks.Any(c => c.Part == "Clasp" && c.Check == "attachment"), Is.True);
        }

        void ExpectNoOverride()
        {
            bool prompted = false;
            Assert.That(Fitter.ReviewBake().HardStop, Is.Not.Empty);
            Assert.That(window.BakeAnyway(_ => prompted = true), Is.Null);
            Assert.That(prompted, Is.False);
        }

        Transform SetUpMovingTab(float height)
        {
            first.transform.localScale = Vector3.one;
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            pendant.name = "Pendant";
            pendant.SetParent(first.transform, false);
            pendant.localPosition = Vector3.forward * .08f;
            pendant.localScale = Vector3.one * .004f;
            // The selected skinned tab follows the moving pendant.
            var shirt = new GameObject("Skinned tab").AddComponent<SkinnedMeshRenderer>();
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(.002f, height, -.09f),
                    new Vector3(.002f, height, -.07f), new Vector3(.003f, height, -.08f) },
                triangles = new[] { 0, 1, 2 },
                bindposes = new[] { pendant.worldToLocalMatrix },
                boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 3).ToArray()
            };
            AssetDatabase.CreateAsset(mesh, folder + "/Tab.asset");
            shirt.sharedMesh = mesh;
            shirt.bones = new[] { pendant };
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(first);
            Fitter.ReplaceFittingSurface(0, shirt.gameObject);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(-8);
            return pendant;
        }

        [Test]
        public void ApprovingSmallClippingDoesNotAuthorizeADeeperOverlap()
        {
            var pendant = SetUpMovingTab(-.0008f);
            var start = pendant.position;
            var initial = Fitter.ReviewBake().FailedChecks.Single(c => c.Part == "Cord" && c.Check == "clearance");
            Assert.That(initial.MeasuredMm, Is.InRange(-1d, 0d));
            var result = window.BakeAnyway(_ => true);
            if (result != null) generatedIds.Add(result.MeshGuid);
            Assert.That(result, Is.Null);
            Assert.That(pendant.position, Is.EqualTo(start));
            Assert.That(Fitter.FitVersions, Is.Empty);
            var actual = Fitter.ReviewBake().FailedChecks.Single(c => c.Part == "Cord" && c.Check == "clearance");
            Assert.That(actual.MeasuredMm, Is.LessThan(initial.MeasuredMm - 1));
            result = window.BakeAnyway(review => review.FailedChecks.Contains(actual));
            Assert.That(result, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(result.MeshGuid);
            Assert.That(result.MeasuredClearanceMm, Is.EqualTo(actual.MeasuredMm));
        }

        [Test]
        public void AChangedSurfacePoseDuringAssignmentRollsBackWithoutApprovingTheNewFailure()
        {
            var pendant = SetUpMovingTab(-.006f);
            var before = pendant.position;
            var files = AssetDatabase.GetAllAssetPaths();
            var review = Fitter.ReviewBake();
            Assert.That(review.HardStop, Is.Null);
            Assert.That(review.Failures, Is.Empty);
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.LastBakeError, Does.Contain("Cord clearance"));
            Assert.That(review.Failures, Is.Empty);
            Assert.That(pendant.position, Is.EqualTo(before));
            var owner = first.GetComponent<MeshFilter>();
            Assert.That(owner.sharedMesh, Is.EqualTo(source));
            Assert.That(new SerializedObject(owner).FindProperty("m_Mesh").prefabOverride, Is.False);
            Assert.That(Fitter.FitVersions, Is.Empty);
            Assert.That(AssetDatabase.GetAllAssetPaths().Except(files).Where(path => path.EndsWith(".asset")), Is.Empty);
            var measured = Fitter.ReviewBake();
            Assert.That(measured.Failures, Has.Some.Contains("Cord clearance"));
            Assert.That(window.BakeAnyway(_ => false), Is.Null);
            Assert.That(owner.sharedMesh, Is.EqualTo(source));
            Assert.That(pendant.position, Is.EqualTo(before));
            Undo.PerformUndo();
            Assert.That(Fitter.FrontDropMm, Is.Zero);
            Assert.That(Fitter.ReviewBake().Failures, Is.Empty);
            Undo.PerformRedo();
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.ReviewBake().Failures, Is.EqualTo(measured.Failures));

            // A changed saved choice can leave the automatic geometry identical.
            Assert.That(window.BakeAnyway(_ =>
            {
                Fitter.SetClaspClearance(Fitter.RequestedClearanceMm);
                return true;
            }), Is.Null);
            Assert.That(Fitter.ReviewBake().Failures, Is.Empty);
            Assert.That(Fitter.FitVersions, Is.Empty);
            Assert.That(Bake(), Is.Null);
            var failed = Fitter.ReviewBake().FailedChecks.Single(c => c.Part == "Cord" && c.Check == "clearance");
            Assert.That(failed.MeasuredMm, Is.LessThan(0));
            int prompts = 0;
            foreach (int number in new[] { 1, 2 })
            {
                Assert.That(Bake(), Is.Null);
                var saved = window.BakeAnyway(current =>
                {
                    prompts++;
                    return current.Failures.Any(message => message.Contains("Cord clearance"));
                });
                Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);
                generatedIds.Add(saved.MeshGuid);
                Assert.That(saved.MeasuredClearanceMm, Is.EqualTo(failed.MeasuredMm).Within(.00001));
                Assert.That(prompts, Is.EqualTo(number));
                Assert.That(Fitter.FitVersions.Count, Is.EqualTo(number));
            }
        }

        [TestCase(-1)]
        [TestCase(1)]
        [TestCase(0)]
        public void BothRealEndsMustStaySeatedInTheBakedConnector(int offsetSign)
        {
            first.transform.localScale = Vector3.one;
            source.triangles = CordPathTests.WithoutBackSpans(source, 96, 8);
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            var midpoint = Vector3.back * .079316f;
            Transform pivot = null;
            if (offsetSign != 0)
            {
                var control = new GameObject("Pendant").transform;
                control.SetParent(first.transform, false);
                pivot = new GameObject("Swing").transform;
                pivot.SetParent(control, false);
                pivot.localPosition = midpoint + Vector3.right * .0104f;
            }
            part.name = pivot ? "Pendant" : "Clasp";
            part.SetParent(pivot ? pivot : first.transform, false);
            part.position = midpoint + Vector3.up * (.0009f * offsetSign);
            part.localScale = new Vector3(.024f, .008f, .005f);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Fitter.OpenCord, Is.True);
            var fit = Fitter.PreviewEditedFit();
            var start = part.position;
            var ends = new[] { fit.Path[0], fit.Path[^1] };
            bool Seated(Vector3 point) => part.GetComponent<MeshFilter>().sharedMesh.bounds
                .Contains(part.InverseTransformPoint(point));
            Assert.That(ends.All(Seated), Is.True);
            if (pivot)
            {
                // Rotating about one end takes the other end out of the
                // block on just one side of the 12 degree swing.
                pivot.localRotation = Quaternion.AngleAxis(12 * offsetSign, Vector3.forward);
                bool positive = ends.All(Seated);
                pivot.localRotation = Quaternion.AngleAxis(-12 * offsetSign, Vector3.forward);
                Assert.That(ends.All(Seated), Is.Not.EqualTo(positive));
                pivot.localRotation = Quaternion.identity;
                Assert.That(Fitter.ReviewBake().Failures, Has.Some.Contains("swing pivot"));
                Assert.That(Bake(), Is.Null);
            }
            var saved = pivot ? window.BakeAnyway(_ => true) : Bake();
            Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(saved.MeshGuid);
            var points = saved.Mesh.vertices;
            foreach (int ring in new[] { 46, 50 })
            {
                var center = Enumerable.Range(ring * 8, 8).Select(i => points[i]).Aggregate((a,b) => a+b) / 8;
                Assert.That(Seated(first.transform.TransformPoint(center)), Is.True);
            }
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(part.position, Is.EqualTo(start));
        }

        [Test]
        public void ApprovalAndHistoryUseTheActualClaspEvenWhenItsIdealClearanceDiffers()
        {
            var clasp = ShearingClasp();
            Fitter.SetClaspClearance(700);
            double ideal = Fitter.PreviewEditedFit().Clasp.Clearance.MeasuredMm;
            var review = Fitter.ReviewBake();
            var printed = review.Failures.ToArray();
            var actual = review.FailedChecks.Single(check => check.Part == "Clasp" && check.Check == "clearance");
            Assert.That(actual.MeasuredMm, Is.Not.EqualTo(ideal).Within(.00001));
            Assert.That(actual.Message, Does.Contain("clasp clearance"));
            string[] confirmed = null;
            var saved = window.BakeAnyway(current =>
            {
                confirmed = current.Failures.ToArray();
                return true;
            });
            Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(saved.MeshGuid);
            var local = clasp.GetComponent<MeshFilter>().sharedMesh.vertices;
            var gap = (local.Min(v => clasp.transform.TransformPoint(v).y) + .5) * 1000;
            Assert.That(actual.MeasuredMm, Is.EqualTo(gap).Within(.00001));
            Assert.That(saved.FailedChecks.Single(c => c.Check == "clearance").MeasuredMm, Is.EqualTo(gap).Within(.00001));
            Assert.That(saved.Failures, Is.EqualTo(confirmed));
            Assert.That(review.Failures, Is.EqualTo(printed));

            Fitter.SetClaspClearance((float)((ideal + gap) / 2));
            var next = Fitter.ReviewBake();
            Assert.That(next.FailedChecks.Any(c => c.Check == "clearance"), Is.EqualTo(gap < ideal));
            Assert.That(review.Failures, Is.EqualTo(printed));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApprovalIsLimitedToTheReviewedChoicesEvenWhenGeometryIsIdentical(bool replace)
        {
            var other = Object.Instantiate(support);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 30);
            var result = window.BakeAnyway(_ =>
            {
                if (replace) Fitter.ReplaceFittingSurface(0, other);
                else Fitter.SetClaspClearance(Fitter.RequestedClearanceMm);
                return true;
            });
            if (result != null) generatedIds.Add(result.MeshGuid);
            Assert.That(result, Is.Null);
            Assert.That(Fitter.PathConfirmed, Is.True);
            Assert.That(Fitter.FitVersions, Is.Empty);
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            if (replace)
            {
                Object.DestroyImmediate(other);
                Assert.That(Bake(), Is.Null);
                ExpectNoOverride();
            }
        }

        [Test]
        public void ConfirmationCannotAuthorizeAnEditedOrIncompletePath()
        {
            Fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 30);
            var result = window.BakeAnyway(_ =>
            {
                Fitter.ClearPath();
                return true;
            });
            if (result != null) generatedIds.Add(result.MeshGuid);
            Assert.That(result, Is.Null);
            Assert.That(Fitter.PathConfirmed, Is.False);
            ExpectNoOverride();
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(Fitter.FitVersions, Is.Empty);
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void OffsetSwingCanLoseTheLoopEvenWhenThreadedAtRest(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            var chosen = Object.Instantiate(asset);
            AdjustGankyil(chosen, model, "All");
            var pendant = chosen.GetComponentInChildren<MeshFilter>().transform;
            var control = new GameObject("Pendant").transform;
            control.SetParent(chosen.transform, false);
            control.position = pendant.position;
            var swing = new GameObject("Swing").transform;
            swing.SetParent(control, false);
            // The pivot lies 40 mm behind the loop in the horizontal
            // direction. A 12° swing lifts the loop by more than 8 mm.
            swing.localPosition = .04f * Vector3.right;
            pendant.SetParent(swing, true);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var fit = Fitter.PreviewEditedFit();
            Assert.That(Vector3.Distance(fit.Front, pendant.position), Is.LessThan(.0001f));
            Assert.That(Bake(), Is.Null);
            var review = Fitter.ReviewBake();
            var snapshot = review.Failures.ToArray();
            Assert.That(review.Failures, Has.Some.Contains("swing pivot"));
            Assert.That(review.Failures, Has.None.Contains("hang detached"));
            window.SetAutomaticFitVisible(true);
            window.ProjectAgain();
            var projection = window.Projection;
            Assert.That(projection.RemainingFailures, Does.Contain("swing pivot"));
            Assert.That(window.BakeAnyway(_ => true), Is.Null);
            window.ApplyProjection(projection);
            Assert.That(window.ProjectionFailures, Does.Contain("swing pivot"));
            var accepted = window.BakeAnyway(current => current.Failures.SequenceEqual(snapshot));
            Assert.That(accepted, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(accepted.MeshGuid);
            Assert.That(accepted.Failures, Has.Some.Contains("swing pivot"));
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void ADetachedSwingAndShortRigidClearancesNeedExplicitAcceptance(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(SwingPrefab(asset, model, false));
            var cord = AdjustGankyil(chosen, model, "All");
            var swing = chosen.GetComponentInChildren<MeshFilter>().transform;
            swing.parent.position += Vector3.down * .025f;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(12);
            Fitter.SetClaspClearance(750);
            Fitter.SetPendantClearance(750);
            var before = swing.position;
            var sourceMesh = cord.sharedMesh;
            var review = Fitter.ReviewBake();
            var snapshot = review.Failures.ToArray();
            Assert.That(review.HardStop, Is.Null);
            Assert.That(review.Failures, Has.Some.Contains("attachment"));
            Assert.That(review.Failures, Has.Some.Contains("swing").And.Some.Contains("pivot"));
            Assert.That(review.Failures, Has.Some.Contains("Clasp clearance"));
            Assert.That(review.Failures, Has.Some.Contains("Pendant clearance"));
            Assert.That(Bake(), Is.Null);
            Assert.That(window.BakeAnyway(_ => false), Is.Null);
            Assert.That(swing.position, Is.EqualTo(before));
            Assert.That(cord.sharedMesh, Is.EqualTo(sourceMesh));
            var saved = window.BakeAnyway(current => current.Failures.SequenceEqual(snapshot));
            Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(saved.MeshGuid);
            Assert.That(saved.Failures, Is.EqualTo(snapshot));
            Assert.That(Vector3.Distance(swing.position, before - Vector3.up * .012f), Is.LessThan(.0001f));
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(sourceMesh));
            Assert.That(Bake(), Is.Null);
        }

        [Test]
        public void ClippingAndAReversalStayFailedOnJustTheAcceptedVersionAfterReimport()
        {
            first.transform.localScale = Vector3.one;
            var shirt = support.GetComponent<MeshFilter>().sharedMesh;
            shirt.triangles = new[] { 0, 1, 2 };
            shirt.vertices = new[]
            {
                new Vector3(.002f, -.00028f, .07f), new Vector3(.002f, -.00028f, .09f),
                new Vector3(.003f, -.003f, .08f)
            };
            Fitter.SetCordClearance(-.5f);
            Fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 30);
            var review = Fitter.ReviewBake();
            var snapshot = review.Failures.ToArray();
            Assert.That(review.HardStop, Is.Null);
            Assert.That(review.Failures, Has.Some.Contains("doubles back"));
            Assert.That(review.Failures, Has.Some.Contains("Cord clearance").And.Some.Contains("clip"));
            Assert.That(Bake(), Is.Null);
            var version = window.BakeAnyway(current => current.Failures.SequenceEqual(snapshot));
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(version.MeshGuid);
            Assert.That(version.MeasuredClearanceMm, Is.LessThan(-.5));
            support.transform.position = Vector3.down * .05f;
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 8);
            var corrected = Bake();
            Assert.That(corrected, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(corrected.Failures, Is.Empty);
            Assert.That(corrected.Advisories, Has.Some.Contains("Sharp bend"));

            var path = FixtureHistories().Single();
            Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(path));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            window.Select(first);
            Assert.That(Fitter.FitVersions[0].Failures, Is.EqualTo(snapshot));
            Assert.That(Fitter.FitVersions[1].Failures, Is.Empty);
        }

        [Test]
        public void BakeAnywayRequiresANewDecisionForEveryFailingFit()
        {
            Assert.That(window.ConfirmCounterpart(second), Is.True);
            int prompts = 0;
            foreach (var chosen in new[] { first, second })
            {
                window.Select(chosen);
                Fitter.AddFittingSurface(support);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                Fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
                Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 30);
                var filter = chosen.GetComponent<MeshFilter>();
                for (int i = 0; i < 2; i++)
                {
                    var before = filter.sharedMesh;
                    Assert.That(Bake(), Is.Null);
                    Assert.That(window.BakeAnyway(review => { prompts++; return false; }), Is.Null);
                    Assert.That(Fitter.ShoulderLiftMm(CordLandmark.LeftShoulder), Is.EqualTo(30));
                    Assert.That(Fitter.FitVersions.Count, Is.EqualTo(i));
                    Assert.That(filter.sharedMesh, Is.EqualTo(before));

                    var saved = window.BakeAnyway(review => { prompts++; return true; });
                    Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);
                    generatedIds.Add(saved.MeshGuid);
                    Assert.That(saved.Failures, Has.Some.Contains("doubles back"));
                    Assert.That(filter.sharedMesh, Is.EqualTo(saved.Mesh));
                }
            }
            Assert.That(prompts, Is.EqualTo(8));
        }
    }
}
