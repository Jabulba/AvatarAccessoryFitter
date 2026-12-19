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
        public void SuggestionUsesTheMeasuredShortfallAndRemeasuresTheEditedCord()
        {
            var fitter = window.Workflow;
            var freeDrape = fitter.PreviewAutomaticFit();
            // The bottom edge runs between the lowest corner of these
            // two polygonal rings. Place a seam above its interior, away
            // from the shoulder mark's projection ray.
            var indices = freeDrape.SourceIndices.ToList();
            var a = freeDrape.Vertices[indices.IndexOf(24 * 8 + 6)];
            var b = freeDrape.Vertices[indices.IndexOf(25 * 8 + 6)];
            var seam = Vector3.Lerp(a, b, .29f) + Vector3.up * .0008f;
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
                window.SetAutomaticOutlineVisible(false);
                Assert.That(window.FitComparisonVisible, Is.True);
                Assert.That(window.AutomaticOutlineVisible, Is.False);
                Assert.That(Selection.activeGameObject, Is.SameAs(surface));
                Assert.That(window.VisibleSceneClearance.Value.OutsidePoint, Is.EqualTo(section));
                Assert.That(fitter.PreviewEditedFit().Path, Is.EqualTo(both.Path));
                Assert.That(fitter.PreviewAutomaticFit().Path, Is.EqualTo(baseline.Path));

                window.SetFitComparisonVisible(false);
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
