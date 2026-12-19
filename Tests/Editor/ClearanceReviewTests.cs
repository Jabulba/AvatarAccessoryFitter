using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed class ClearanceReviewTests
    {
        NecklaceFitterWindow window;
        GameObject loop, surface;
        Mesh tube, seam;

        [SetUp]
        public void SetUp()
        {
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            loop = new GameObject("Loop", typeof(MeshFilter), typeof(MeshRenderer));
            loop.GetComponent<MeshFilter>().sharedMesh = tube = CordPathTests.PlainLoop(96, 8, .00108f);
            surface = new GameObject("Shirt seam", typeof(MeshFilter), typeof(MeshRenderer));
            surface.GetComponent<MeshFilter>().sharedMesh = seam = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(.002f, -.00204f, .07f), new Vector3(.002f, -.00204f, .09f),
                    new Vector3(.003f, -.003f, .08f)
                },
                triangles = new[] { 0, 1, 2 }
            };
            window.Select(loop);
            window.Workflow.AddFittingSurface(surface);
            Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearUndo(window.Workflow);
            Object.DestroyImmediate(window);
            Object.DestroyImmediate(loop);
            Object.DestroyImmediate(surface);
            Object.DestroyImmediate(tube);
            Object.DestroyImmediate(seam);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheScenePathTracesTheFittedCordUnderTheClasp(bool split)
        {
            if (split) tube.triangles = CordPathTests.WithoutBackSpans(tube, 96, 8);
            var barrel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barrel.name = "Clasp";
            barrel.transform.SetParent(loop.transform, false);
            barrel.transform.localPosition = Vector3.back * .08f;
            barrel.transform.localScale = new Vector3(.024f, .005f, .005f);
            seam.vertices = new[]
            {
                new Vector3(-.2f, -.1f, -.09f), new Vector3(0, .1f, -.09f), new Vector3(.2f, -.1f, -.09f)
            };
            var review = window.Workflow;
            Assert.That(review.ConfirmPath(), Is.True, review.PathProblem);
            var original = review.CordPath;
            window.SetAutomaticFitVisible(true);
            var fit = review.PreviewAutomaticFit();
            Assert.That(fit.Path.Min(p => p.z), Is.LessThan(-.09f));
            Assert.That(window.VisibleSceneCordPath.Points, Is.EqualTo(fit.Path));
            Assert.That(window.VisibleSceneCordPath.Endpoints.Count(), Is.EqualTo(split ? 2 : 0));
            Assert.That(window.VisibleSceneCordPath.Segments.Count(), Is.EqualTo(fit.Path.Count - (split ? 1 : 0)));
            window.SetClaspView(ClaspVisibility.XRay, false, false);
            Assert.That(window.VisibleSceneCordPath.Points, Is.Empty);
            window.SetClaspView(ClaspVisibility.Solid, true, false);
            window.SetAutomaticFitVisible(false);
            Assert.That(window.VisibleSceneCordPath.Points, Is.EqualTo(original));
        }

        [Test]
        public void BothTiltedRimsUseTheirOwnPlaneAndPolygonForClearance()
        {
            tube.triangles = CordPathTests.WithoutBackSpans(tube, 96, 8);
            var barrel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barrel.name = "Clasp";
            barrel.transform.SetParent(loop.transform, false);
            barrel.transform.localPosition = Vector3.back * .08f;
            barrel.transform.localScale = new Vector3(.024f, .005f, .005f);
            const float rearWall = -.09f;
            seam.vertices = new[]
            {
                new Vector3(-.2f, -.1f, rearWall), new Vector3(0, .1f, rearWall), new Vector3(.2f, -.1f, rearWall),
                new Vector3(.06f, .05f, -.03f), new Vector3(.06f, .05f, .03f), new Vector3(.12f, .05f, 0)
            };
            seam.triangles = new[] { 0, 1, 2, 3, 4, 5 };
            var review = window.Workflow;
            review.Mark(CordLandmark.RightShoulder, Vector3.right * .08f);
            review.Mark(CordLandmark.LeftShoulder, Vector3.left * .08f);
            Assert.That(review.ConfirmPath(), Is.True, review.PathProblem);
            window.SetAutomaticFitVisible(true);
            var fit = review.PreviewAutomaticFit();
            var source = tube.vertices;
            Assert.That(Mathf.Abs(fit.Path[0].y - fit.Path[^1].y), Is.GreaterThan(.0001f));
            foreach (int end in new[] { 0, fit.Path.Count - 1 })
            {
                var start = review.CordPath[end];
                var rim = fit.Vertices.Where((p, i) => Vector3.Distance(source[fit.SourceIndices[i]], start) < .002f).ToArray();
                Assert.That(rim.Length, Is.EqualTo(8));
                var normal = Vector3.Cross((rim[2] - rim[0]) * 1000, (rim[4] - rim[0]) * 1000).normalized;
                Assert.That(normal.magnitude, Is.EqualTo(1).Within(.0001f));
                window.SelectAutomaticFitSection(end);
                var edges = window.VisibleSurfaceCut.ToArray();
                Assert.That(edges, Is.Not.Empty);
                var drift = edges.SelectMany(edge => new[] { edge.Start, edge.End })
                    .Max(p => Mathf.Abs(Vector3.Dot(p - rim[0], normal)));
                Assert.That(drift, Is.LessThan(.0001f), $"Section {end} leaves the rim plane by {drift * 1000} mm");
                var expected = (rearWall - rim.Max(p => p.z)) * 1000;
                Assert.That(window.VisibleSceneClearance.Value.MeasuredMm, Is.EqualTo(expected).Within(.0001));
            }
        }

        [Test]
        public void ASeamInsideOneClaspFaceShowsTheInheritedOrOverriddenShortfall()
        {
            var barrel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barrel.name = "Clasp";
            barrel.transform.SetParent(loop.transform, false);
            barrel.transform.localPosition = Vector3.back * .08f;
            barrel.transform.localScale = new Vector3(.024f, .005f, .005f);
            // A patch under the flat bottom face, far from its corners.
            seam.vertices = new[]
            {
                new Vector3(.004f, -.00346f, -.081f), new Vector3(.004f, -.00346f, -.079f),
                new Vector3(.005f, -.00346f, -.08f)
            };
            var review = window.Workflow;
            Assert.That(review.ConfirmPath(), Is.True, review.PathProblem);
            window.SetAutomaticFitVisible(true);
            window.CommitCordClearance(-.5f);
            var inherited = window.VisibleClaspClearance.Value;
            Assert.That(inherited.Label, Does.Contain("+0.96 mm / minimum -0.5 mm"));
            Assert.That(inherited.Passes, Is.True);
            window.CommitClaspClearance(1);
            Assert.That(window.VisibleClaspClearance.Value.Label, Does.Contain("0.04 mm short"));
            Assert.That(window.VisibleSceneClearance.Value.Passes, Is.True);

            window.CommitCordClearance(0);
            Assert.That(window.VisibleClaspClearance.Value.RequestedMm, Is.EqualTo(1));
            window.CommitClaspClearance(null);
            Assert.That(window.VisibleClaspClearance.Value.RequestedMm, Is.Zero);
            Undo.PerformUndo();
            Assert.That(window.VisibleClaspClearance.Value.RequestedMm, Is.EqualTo(1));

            // A 0.9998 mm gap displays as +1 mm. A front adjustment
            // cannot cure a shortfall beneath this fixed rear clasp.
            surface.transform.position = Vector3.down * .0000398f;
            window.RequestFrontDrop(20);
            var request = window.RequestedPlacement;
            Assert.That(request.Clearance.Passes, Is.True);
            Assert.That(request.Clasp.Clearance.MeasuredMm, Is.EqualTo(.9998).Within(.00005));
            Assert.That(window.PlacementExplanation, Does.Contain("Clasp +1 mm"));
            Assert.That(window.ProposedPlacement, Is.Null);
            window.AcceptPlacement();
            Assert.That(review.FrontDropMm, Is.Zero);
            surface.transform.position = Vector3.zero;

            seam.vertices = System.Array.ConvertAll(seam.vertices, p => p + Vector3.up * .00176f);
            window.CommitClaspClearance(-.5f);
            Assert.That(window.VisibleClaspClearance.Value.Label, Does.Contain("-0.8 mm").And.Contain("0.3 mm short"));
        }

        [Test]
        public void MagnifierShowsOnlyTheSheetUsedForTheClearanceReading()
        {
            seam.vertices = new[]
            {
                new Vector3(-.01f, -.00183f, .07f), new Vector3(-.01f, -.00183f, .09f),
                new Vector3(.01f, -.00183f, .09f), new Vector3(.01f, -.00183f, .07f)
            };
            seam.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            var shirt = Object.Instantiate(surface);
            try
            {
                shirt.transform.position = Vector3.up * .002f;
                window.Workflow.AddFittingSurface(shirt);
                window.SetAutomaticFitVisible(true);
                window.SelectAutomaticFitSection(0);
                var reading = window.VisibleSceneClearance.Value;
                Assert.That(reading.MeasuredMm, Is.EqualTo(-1.25).Within(.00001));
                int count = 0;
                foreach (var edge in window.VisibleSurfaceCut)
                {
                    Assert.That(edge.Start.y, Is.EqualTo(reading.SurfacePoint.y).Within(.0000001f));
                    Assert.That(edge.End.y, Is.EqualTo(reading.SurfacePoint.y).Within(.0000001f));
                    count++;
                }
                Assert.That(count, Is.Positive);
                window.Workflow.RemoveFittingSurface(1);
                foreach (var edge in window.VisibleSurfaceCut)
                    Assert.That(edge.Start.y, Is.EqualTo(-.00183f));
            }
            finally { Object.DestroyImmediate(shirt); }
        }

        [Test]
        public void InspectSectionMeasuresTheSelectedCutEvenWhenTheWorstPointIsBetweenRings()
        {
            var fit = window.Workflow.PreviewAutomaticFit();
            Assert.That(fit.Clearance.MeasuredMm, Is.EqualTo(.96).Within(.0001));
            var front = fit.SectionClearance(0);
            Assert.That(front.OutsidePoint.x, Is.EqualTo(0).Within(.000001));
            Assert.That(front.Passes, Is.True);
        }

        [Test]
        public void ClearanceEntryUndoAndSectionSelectionUpdateTheSceneDiagnostic()
        {
            window.SetAutomaticFitVisible(true);
            var minimum = window.VisibleSceneClearance.Value;
            Assert.That(minimum.Label, Does.Contain("+0.96 mm / minimum +1 mm").And.Contain("0.04 mm short"));
            Assert.That(minimum.Color, Is.EqualTo(Color.red));
            Assert.That(minimum.OutsidePoint.x, Is.EqualTo(.002f).Within(.000001));

            window.CommitCordClearance(-.5f);
            var signed = window.VisibleSceneClearance.Value;
            Assert.That(signed.Label, Does.Contain("minimum -0.5 mm").And.Contain("+ Clear"));
            Assert.That(signed.Color, Is.EqualTo(Color.white));
            Undo.PerformUndo();
            Assert.That(window.VisibleSceneClearance.Value.Label, Is.EqualTo(minimum.Label));

            window.SelectAutomaticFitSection(48);
            var back = window.VisibleSceneClearance.Value;
            Assert.That(back.MeasuredMm, Is.GreaterThan(100));
            Assert.That(back.Label, Does.Contain("+ Clear"));
            Assert.That(back.OutsidePoint.z, Is.LessThan(-.07f));

            window.ShowMinimumClearance();
            var restored = window.VisibleSceneClearance.Value;
            Assert.That(restored.Label, Is.EqualTo(minimum.Label));
            Assert.That(restored.OutsidePoint, Is.EqualTo(minimum.OutsidePoint));
        }

        [Test]
        public void PendantLabelIncludesAHiddenShortfallInsideAFace()
        {
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pendant.name = "Pendant";
            pendant.transform.SetParent(loop.transform, false);
            pendant.transform.localPosition = new Vector3(0, -.01f, .08f);
            pendant.transform.localScale = new Vector3(.016f, .02f, .01f);
            // This narrow shelf extends beyond the reach of the necklace.
            // All pendant corners are more than a millimetre away.
            seam.vertices = new[]
            {
                new Vector3(.002f, -.0204f, .079f), new Vector3(.002f, -.0204f, .5f),
                new Vector3(.003f, -.0204f, .079f)
            };
            Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
            window.SetAutomaticFitVisible(true);
            window.CommitCordClearance(-.5f);
            Assert.That(window.VisiblePendantClearance.Value.Passes, Is.True);
            window.CommitPendantClearance(1);
            Assert.That(window.VisiblePendantClearance.Value.Label, Does.Contain("+0.4 mm").And.Contain("0.6 mm short"));
            Assert.That(window.VisiblePendantClearance.Value.Color, Is.EqualTo(Color.red));
            Assert.That(window.VisibleSceneClearance.Value.RequestedMm, Is.EqualTo(-.5f));
            window.CommitPendantClearance(null);
            surface.transform.position = Vector3.up * .0008f;
            var signed = window.VisiblePendantClearance.Value;
            Assert.That(signed.MeasuredMm, Is.EqualTo(-.4).Within(.00001));
            Assert.That(signed.Passes, Is.True);
            window.CommitPendantClearance(-.39998f);
            var shortfall = window.VisiblePendantClearance.Value;
            Assert.That(shortfall.MeasuredMm, Is.EqualTo(signed.MeasuredMm));
            Assert.That(shortfall.Passes, Is.False);
            Assert.That(shortfall.Label, Does.Contain("-0.4 mm / minimum -0.4 mm"));
            Assert.That(window.VisibleSceneClearance.Value.RequestedMm, Is.EqualTo(-.5f));
            window.SetAutomaticFitVisible(false);
            Assert.That(window.VisiblePendantClearance, Is.Null);
        }

        [TestCase(.125f, .0048f)]
        [TestCase(0f, .0069165f)]
        public void TheFrontMovesPastShallowSupportAndTheEdgeOfAShelf(float incidence, float travel)
        {
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pendant.name = "Pendant";
            pendant.transform.SetParent(loop.transform, false);
            pendant.transform.localPosition = new Vector3(0, -.01f, .08f);
            pendant.transform.localScale = new Vector3(.016f, .02f, .01f);
            var n = new Vector3(0, Mathf.Sqrt(1 - incidence * incidence), incidence);
            var origin = new Vector3(0, -.02f, .075f) - n * .0004f;
            var along = Vector3.Cross(Vector3.right, n);
            var across = Vector3.right * .025f;
            var end = origin + along * (incidence == 0 ? .006f : .025f);
            var start = origin - along * .01f;
            seam.vertices = new[] { start - across, end - across, end + across, start + across };
            seam.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
            window.SetAutomaticFitVisible(true);
            var fit = window.Workflow.PreviewAutomaticFit();
            Assert.That(fit.Pendant.Clearance.Passes, Is.True, fit.Pendant.Clearance.Label);
            Assert.That(fit.Path[0].z, Is.EqualTo(.08f + travel).Within(.00002f));
            Assert.That(fit.Path[0].y, Is.EqualTo(0).Within(.00001f));
        }
    }
}
