using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed class ShoulderCorrectionTests
    {
        NecklaceFitterWindow window;
        GameObject necklace, surface;
        Mesh tube, patch;

        [SetUp]
        public void SetUp()
        {
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            necklace = new GameObject("Plain cord", typeof(MeshFilter), typeof(MeshRenderer));
            necklace.GetComponent<MeshFilter>().sharedMesh = tube = CordPathTests.PlainLoop(96, 8, .00108f);
            surface = new GameObject("Shirt", typeof(MeshFilter), typeof(MeshRenderer));
            surface.GetComponent<MeshFilter>().sharedMesh = patch = new Mesh
            {
                vertices = new[] { new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1), new Vector3(1, -.5f, 1) },
                triangles = new[] { 0, 1, 2 }
            };
            window.Select(necklace);
            window.Workflow.AddFittingSurface(surface);
            Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
            window.SetAutomaticFitVisible(true);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(window);
            Object.DestroyImmediate(necklace);
            Object.DestroyImmediate(surface);
            Object.DestroyImmediate(tube);
            Object.DestroyImmediate(patch);
        }

        [Test]
        public void WideningAPlainULeavesTheBottomRoundedAndPreservesEachRing()
        {
            window.RequestFrontDrop(20);
            var fitter = window.Workflow;
            var start = fitter.PreviewAutomaticFit();
            window.BeginFrontDrag(FrontHandle.Width);
            window.UpdateFrontDrag(8);
            window.EndFrontDrag();
            var fit = fitter.PreviewEditedFit();
            Assert.That(fit.Front, Is.EqualTo(start.Front));
            foreach (int i in new[] { 12, 84 })
            {
                // At 70% or more of the way out, the U rises about half
                // the 20 mm drop and stays well below a straight V.
                Assert.That(Mathf.Abs(fit.Path[i].x), Is.GreaterThan(.056f));
                Assert.That(fit.Path[i].y - fit.Front.y, Is.InRange(.009f, .011f));
            }
            var original = tube.vertices;
            var bySource = fit.SourceIndices.Select((index, i) => (index, i))
                .ToDictionary(item => item.index, item => fit.Vertices[item.i]);
            for (int ring = 0; ring < 96; ring++)
            for (int a = ring * 8; a < ring * 8 + 8; a++)
            for (int b = ring * 8; b < a; b++)
                Assert.That(Vector3.Distance(bySource[a], bySource[b]),
                    Is.EqualTo(Vector3.Distance(original[a], original[b])).Within(.0001));
        }

        [Test]
        public void ALocalShelfChangesDropWhileLockedAndOffersASideStepWhenUnlocked()
        {
            var fitter = window.Workflow;
            var front = fitter.PreviewEditedFit().Front;
            var ledge = front + Vector3.down * .0195f;
            var x = Vector3.right * .001f;
            var z = Vector3.forward * .001f;
            patch.vertices = new[] { ledge - x - z, ledge - x + z, ledge + x + z, ledge + x - z };
            patch.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            window.RequestFrontDrop(20);
            var locked = window.ProposedPlacement;
            Assert.That(locked.Front.x, Is.EqualTo(front.x).Within(.00001));
            Assert.That(locked.Front.y, Is.EqualTo(front.y - .01742f).Within(.00001));
            Assert.That(locked.Clearance.Passes, Is.True);
            fitter.SetLockHorizontalPosition(false);
            window.AcceptPlacement();
            Assert.That(window.ProposedPlacement, Is.Null);
            Assert.That(fitter.FrontDropMm, Is.Zero, "The lock change invalidated the proposal.");
            window.RequestFrontDrop(20);
            var side = window.ProposedPlacement;
            Assert.That(side.Front.y, Is.EqualTo(front.y - .02f).Within(.00001));
            Assert.That(Mathf.Abs(side.HorizontalShiftMm), Is.GreaterThan(1));
            Assert.That(side.Clearance.Passes, Is.True);
            Assert.That(fitter.PreviewEditedFit().Front, Is.EqualTo(front));
            window.AcceptPlacement();
            Assert.That(fitter.PreviewEditedFit().Vertices, Is.EqualTo(side.Vertices));
            Undo.PerformUndo();
            Assert.That(fitter.FrontDropMm, Is.Zero);
            Assert.That(fitter.HorizontalShiftMm, Is.Zero);
            Assert.That(fitter.LockHorizontalPosition, Is.False);
        }

        [Test]
        public void DropFollowsTheMarkedFrontAndLateralDragRequiresUnlocking()
        {
            var fitter = window.Workflow;
            var marked = fitter.CordPath[2];
            fitter.Mark(CordLandmark.Front, marked);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(Mathf.Abs(marked.x), Is.GreaterThan(.005f));
            window.BeginFrontDrag(FrontHandle.Drop);
            window.UpdateFrontDrag(10);
            window.UpdateFrontDrag(20);
            window.EndFrontDrag();
            var dropped = fitter.PreviewEditedFit();
            Assert.That(dropped.LockHorizontalPosition, Is.True);
            Assert.That(Vector3.Distance(dropped.Front, marked + Vector3.down * .02f), Is.LessThan(.00001f));
            fitter.SetHorizontalShift(6);
            Assert.That(fitter.PreviewEditedFit().Front, Is.EqualTo(dropped.Front));
            fitter.SetLockHorizontalPosition(false);
            window.BeginFrontDrag(FrontHandle.Horizontal);
            window.UpdateFrontDrag(6);
            window.EndFrontDrag();
            var shifted = fitter.PreviewEditedFit();
            Assert.That(shifted.LockHorizontalPosition, Is.False);
            Assert.That(shifted.Front.x - marked.x, Is.EqualTo(.006f).Within(.00001));
            Assert.That(shifted.HorizontalShiftMm, Is.EqualTo(6).Within(.001));
            fitter.SetLockHorizontalPosition(true);
            Assert.That(fitter.PreviewEditedFit().Front, Is.EqualTo(shifted.Front));
            Undo.PerformUndo();
            Undo.PerformUndo();
            Assert.That(fitter.PreviewEditedFit().Vertices, Is.EqualTo(dropped.Vertices));
            Undo.PerformUndo();
            Undo.PerformUndo();
            Assert.That(fitter.FrontDropMm, Is.Zero);
        }

        [Test]
        public void SpreadSurvivesDraggingAcrossZeroUntilResetAndStopsAtTheAvailableSpan()
        {
            var shoulder = CordLandmark.RightShoulder;
            var fitter = window.Workflow;
            window.CommitShoulderLift(shoulder, 10);
            var local = fitter.PreviewEditedFit();
            window.PreviewCorrection(shoulder);
            window.AcceptCorrection();
            window.BeginShoulderDrag(shoulder);
            window.UpdateShoulderDrag(-10);
            window.UpdateShoulderDrag(-10.1f);
            window.EndShoulderDrag();
            Assert.That(fitter.ShoulderSpan(shoulder), Is.EqualTo(LiftSpan.Spread));
            window.ResetShoulderLift(shoulder);
            window.CommitShoulderLift(shoulder, 10);
            Assert.That(fitter.PreviewEditedFit().Vertices, Is.EqualTo(local.Vertices));

            necklace.transform.localScale = Vector3.one * .1f;
            Assert.That(window.PreviewCorrection(shoulder), Is.Null);
            Assert.That(window.CorrectionProblem, Does.Contain("limit"));
            window.AcceptCorrection();
            Assert.That(fitter.ShoulderSpan(shoulder), Is.EqualTo(LiftSpan.Local));
        }

        [Test]
        public void NonIncidentFacesAcrossTheSameRingCanPierce()
        {
            Object.DestroyImmediate(tube);
            necklace.GetComponent<MeshFilter>().sharedMesh = tube = CordPathTests.PlainLoop(120, 8, .002f);
            necklace.transform.localScale = new Vector3(1, 1, .5f);
            var fitter = window.Workflow;
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var side = CordLandmark.RightShoulder;
            fitter.SetLiftSpan(side, LiftSpan.Narrow);
            window.CommitShoulderLift(side, 30);
            var fit = fitter.PreviewEditedFit();
            Assert.That(fit.PathFindings.Any(f => f.Kind == CordPathIssue.SelfIntersection && fit.Path[f.Section].x > .07f), Is.True);
        }

        [Test]
        public void ChangedPoseClosesTheSpreadPreviewAndCannotApplyAnUnseenCorrection()
        {
            var shoulder = CordLandmark.LeftShoulder;
            window.CommitShoulderLift(shoulder, 9);
            window.Workflow.SetLiftSpan(shoulder, LiftSpan.Narrow);
            window.SetFitComparisonVisible(true);
            var proposal = window.PreviewCorrection(shoulder);
            Assert.That(window.VisibleCorrection, Is.SameAs(proposal));
            Assert.That(window.FitComparisonVisible, Is.False);
            necklace.transform.position = Vector3.up * .01f;
            window.AcceptCorrection();
            Assert.That(window.VisibleCorrection, Is.Null);
            Assert.That(window.Workflow.ShoulderSpan(shoulder), Is.EqualTo(LiftSpan.Narrow));
            Assert.That(window.FitComparisonVisible, Is.True);
        }

        [TestCase(87, false)]
        [TestCase(89.5f, true)]
        public void AProjectedCrossingOnlyFailsWhereTheCordFacesIntersect(float tilt, bool intersects)
        {
            // Viewed along X these two shoulders coincide. With a radius of
            // 1.08 mm each, the faces overlap at 1.40 mm but miss at 8.37 mm.
            necklace.transform.rotation = Quaternion.Euler(0, 0, tilt);
            var fitter = window.Workflow;
            var right = CordLandmark.RightShoulder;
            var left = CordLandmark.LeftShoulder;
            var baseline = fitter.PreviewAutomaticFit();
            int a = Nearest(baseline, fitter.Landmark(right).Value);
            int b = Nearest(baseline, fitter.Landmark(left).Value);
            window.CommitShoulderLift(right, (baseline.Path[b].y - baseline.Path[a].y) * 1000);
            var fit = fitter.PreviewEditedFit();
            var separation = fit.Path[a] - fit.Path[b];
            Assert.That(Vector3.ProjectOnPlane(separation, Vector3.right).magnitude, Is.LessThan(.00001f));
            Assert.That(separation.x * 1000, Is.EqualTo(intersects ? 1.4 : 8.37).Within(.01));
            var hits = fit.PathFindings.Where(f => f.Kind == CordPathIssue.SelfIntersection).ToArray();
            Assert.That(hits.Length > 0, Is.EqualTo(intersects));
            Assert.That(hits.All(f => f.IsFailure), Is.True);
        }

        [Test]
        public void FoldBackIsAFailureWithoutAnIntersection()
        {
            var fitter = window.Workflow;
            window.CommitShoulderLift(CordLandmark.LeftShoulder, 30);
            fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
            var folded = fitter.PreviewEditedFit();
            Assert.That(folded.Clearance.Passes, Is.True);
            Assert.That(folded.PathFindings.Any(f => f.Kind == CordPathIssue.Reversal &&
                f.IsFailure && folded.Path[f.Section].x < -.07f), Is.True);
            Assert.That(folded.PathFindings.Select(f => f.Kind), Has.No.Member(CordPathIssue.SelfIntersection));
        }

        [Test]
        public void SmoothFreeSpanIsClearButASharpNewBendIsAdvisoryEvenWithExtraGap()
        {
            var fitter = window.Workflow;
            var baseline = fitter.PreviewEditedFit();
            Assert.That(baseline.Clearance.Passes, Is.True);
            Assert.That(baseline.PathFindings, Is.Empty);

            window.CommitShoulderLift(CordLandmark.RightShoulder, 35);
            var edited = fitter.PreviewEditedFit();
            Assert.That(edited.Clearance.Passes, Is.True);
            Assert.That(edited.PathFindings, Is.Not.Empty);
            foreach (var finding in edited.PathFindings)
            {
                Assert.That(finding.Kind, Is.EqualTo(CordPathIssue.Kink));
                Assert.That(finding.IsFailure, Is.False);
                Assert.That(finding.Explanation, Does.Contain("bend"));
                Assert.That(edited.Path[finding.Section].x, Is.GreaterThan(.06f));
            }
        }

        [Test]
        public void ReplacingTheCordStartsAReviewWithoutOldLifts()
        {
            var fitter = window.Workflow;
            window.CommitShoulderLift(CordLandmark.RightShoulder, .3f);
            window.CommitShoulderLift(CordLandmark.LeftShoulder, -.2f);
            var replacement = CordPathTests.PlainLoop(64, 5, .0015f);
            try
            {
                necklace.GetComponent<MeshFilter>().sharedMesh = replacement;
                Assert.That(fitter.PathConfirmed, Is.False);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                Assert.That(fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.Zero);
                Assert.That(fitter.ShoulderLiftMm(CordLandmark.LeftShoulder), Is.Zero);
                Assert.That(fitter.PreviewEditedFit().Vertices, Is.EqualTo(fitter.PreviewAutomaticFit().Vertices));
            }
            finally { Object.DestroyImmediate(replacement); }
        }

        [TestCase(.29f)]
        [TestCase(.72f)]
        public void SuggestionUsesTheMeasuredShortfallAndRemeasuresTheEditedCord(float alongEdge)
        {
            var fitter = window.Workflow;
            var freeDrape = fitter.PreviewAutomaticFit();
            // The bottom edge runs between the lowest corner of these
            // two polygonal rings. Place a seam above its interior, away
            // from the shoulder mark's projection ray.
            var indices = freeDrape.SourceIndices.ToList();
            var a = freeDrape.Vertices[indices.IndexOf(24 * 8 + 6)];
            var b = freeDrape.Vertices[indices.IndexOf(25 * 8 + 6)];
            var seam = Vector3.Lerp(a, b, alongEdge) + Vector3.up * .0008f;
            var across = Vector3.right * .00005f;
            var along = Vector3.forward * .00005f;
            patch.vertices = new[] { seam - across - along, seam - across + along, seam + across + along, seam + across - along };
            patch.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            window.CommitCordClearance(-.5f);
            Assert.That(window.VisibleSceneClearance.Value.MeasuredMm, Is.EqualTo(-.8).Within(.0001));
            Assert.That(window.SuggestedShoulderLift(CordLandmark.RightShoulder), Is.EqualTo("Lift 0.3 mm"));
            Assert.That(window.SuggestedShoulderLift(CordLandmark.LeftShoulder), Is.Null);
            window.ApplySuggestedShoulderLift(CordLandmark.RightShoulder);
            Assert.That(fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.EqualTo(.3).Within(.0001));
            window.ShowMinimumClearance();
            Assert.That(window.VisibleSceneClearance.Value.MeasuredMm, Is.EqualTo(-.5).Within(.0001));
            Assert.That(fitter.PreviewAutomaticFit().Clearance.MeasuredMm, Is.EqualTo(-.8).Within(.0001));
            Undo.PerformUndo();
            Assert.That(window.VisibleSceneClearance.Value.MeasuredMm, Is.EqualTo(-.8).Within(.0001));
        }

        [Test]
        public void DragRelativelyFromAnOffGridLiftAndUndoAllUpdatesAtOnce()
        {
            var fitter = window.Workflow;
            var shoulder = CordLandmark.RightShoulder;
            window.CommitShoulderLift(shoulder, .06f);
            var start = fitter.PreviewEditedFit();
            int section = Nearest(start, fitter.Landmark(shoulder).Value);

            window.BeginShoulderDrag(shoulder);
            window.UpdateShoulderDrag(-.001f);
            Assert.That(fitter.ShoulderLiftMm(shoulder), Is.EqualTo(.06f));
            window.UpdateShoulderDrag(-.11f);
            Assert.That(fitter.ShoulderLiftMm(shoulder), Is.EqualTo(-.04f).Within(.00001f));
            Assert.That(fitter.PreviewEditedFit().Path[section].y, Is.LessThan(start.Path[section].y));
            window.UpdateShoulderDrag(-.21f);
            Assert.That(fitter.ShoulderLiftMm(shoulder), Is.EqualTo(-.14f).Within(.00001f));
            Assert.That(fitter.PreviewEditedFit().Path[section].y,
                Is.EqualTo(start.Path[section].y - .0002f).Within(.000001f));
            window.EndShoulderDrag();

            Undo.PerformUndo();
            Assert.That(fitter.ShoulderLiftMm(shoulder), Is.EqualTo(.06f));
            Assert.That(fitter.PreviewEditedFit().Vertices, Is.EqualTo(start.Vertices));
        }

        [Test]
        public void CompareAndOutlinePreserveSelectionAndIndependentUndoableLifts()
        {
            var fitter = window.Workflow;
            var baseline = fitter.PreviewAutomaticFit();
            int right = Nearest(baseline, fitter.Landmark(CordLandmark.RightShoulder).Value);
            int left = Nearest(baseline, fitter.Landmark(CordLandmark.LeftShoulder).Value);
            int front = Nearest(baseline, fitter.Landmark(CordLandmark.Front).Value);
            Assert.That(window.AutomaticOutlineVisible, Is.True);
            Assert.That(window.FitComparisonVisible, Is.False);

            window.SelectAutomaticFitSection(right);
            var previousSelection = Selection.objects;
            Selection.activeGameObject = surface;
            try
            {
                window.CommitShoulderLift(CordLandmark.RightShoulder, .3f);
                var rightLift = fitter.PreviewEditedFit();
                AssertLift(rightLift, right, .3f, baseline);
                AssertLift(rightLift, left, 0, baseline);
                AssertLift(rightLift, front, 0, baseline);

                window.StepShoulderLift(CordLandmark.LeftShoulder, -1);
                var both = fitter.PreviewEditedFit();
                AssertLift(both, right, .3f, baseline);
                AssertLift(both, left, -.1f, baseline);
                var section = window.VisibleSceneClearance.Value.OutsidePoint;

                window.SetFitComparisonVisible(true);
                AssertView(true, true);
                window.SetAutomaticOutlineVisible(false);
                AssertView(true, false);
                window.SetAutomaticOutlineVisible(true);
                AssertView(true, true);
                window.SetFitComparisonVisible(false);
                AssertView(false, true);
                Undo.PerformUndo();
                Assert.That(fitter.PreviewEditedFit().Path, Is.EqualTo(rightLift.Path));
                window.CommitShoulderLift(CordLandmark.LeftShoulder, .3f);
                var raised = fitter.PreviewEditedFit();
                AssertLift(raised, right, .3f, baseline);
                AssertLift(raised, left, .3f, baseline);

                window.CommitShoulderLift(CordLandmark.RightShoulder, 0);
                var leftLift = fitter.PreviewEditedFit();
                AssertLift(leftLift, right, 0, baseline);
                AssertLift(leftLift, left, .3f, baseline);
                window.CommitShoulderLift(CordLandmark.LeftShoulder, 0);
                Assert.That(fitter.PreviewEditedFit().Vertices, Is.EqualTo(baseline.Vertices));
                Undo.PerformUndo();
                Assert.That(fitter.PreviewEditedFit().Path, Is.EqualTo(leftLift.Path));

                void AssertView(bool compare, bool outline)
                {
                    Assert.That(window.FitComparisonVisible, Is.EqualTo(compare));
                    Assert.That(window.AutomaticOutlineVisible, Is.EqualTo(outline));
                    Assert.That(Selection.activeGameObject, Is.SameAs(surface));
                    Assert.That(window.VisibleSceneClearance.Value.OutsidePoint, Is.EqualTo(section));
                    Assert.That(fitter.PreviewEditedFit().Path, Is.EqualTo(both.Path));
                    Assert.That(fitter.PreviewAutomaticFit().Path, Is.EqualTo(baseline.Path));
                }
            }
            finally { Selection.objects = previousSelection; }
        }

        static int Nearest(CordFitPreview fit, Vector3 mark) =>
            Enumerable.Range(0, fit.Path.Count).OrderBy(i => (fit.Path[i] - mark).sqrMagnitude).First();

        static void AssertLift(CordFitPreview fit, int section, float liftMm, CordFitPreview baseline)
        {
            var expected = baseline.Path[section] + Vector3.up * (liftMm * .001f);
            Assert.That(Vector3.Distance(fit.Path[section], expected), Is.LessThan(.0001f));
        }
    }
}
