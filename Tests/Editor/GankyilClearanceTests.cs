using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    [TestFixture("PC", 60, 8, .84f, .91f, .76f, 100, 100, 100)]
    [TestFixture("Mobile", 40, 5, 1.24f, 1.09f, 1.31f, 70, 60, 80)]
    public class GankyilClearanceTests
    {
        const float PositionTolerance = .0000002f;
        const float ThicknessTolerance = .0001f;

        readonly string model;
        readonly int ringCount, sides;
        readonly Vector3 scale;
        readonly float[] adjustments;

        NecklaceFitter fitter;
        GameObject necklace, fittingSurface;
        SkinnedMeshRenderer renderer;
        Mesh surface, sourceMesh;
        int[] blendShapes, sourceTriangles;
        Vector3[] sourceVertices;
        Matrix4x4 cordPlacement, pendantPlacement;
        Transform pendant;

        public GankyilClearanceTests(string model, int ringCount, int sides, float x, float y, float z,
            float width, float depth, float rise)
        {
            this.model = model;
            this.ringCount = ringCount;
            this.sides = sides;
            scale = new Vector3(x, y, z);
            adjustments = new[] { width, depth, rise };
        }

        [SetUp]
        public void LoadAdjustedProfile()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");

            necklace = Object.Instantiate(asset);
            renderer = necklace.GetComponentInChildren<SkinnedMeshRenderer>();
            sourceMesh = renderer.sharedMesh;
            renderer.transform.localScale = scale;
            blendShapes = new[] { "Width", "Depth", "Rise" }.Select(sourceMesh.GetBlendShapeIndex).ToArray();
            Assert.That(blendShapes, Has.All.GreaterThanOrEqualTo(0));
            for (int i = 0; i < blendShapes.Length; i++)
                renderer.SetBlendShapeWeight(blendShapes[i], adjustments[i]);

            cordPlacement = renderer.localToWorldMatrix;
            pendant = necklace.GetComponentInChildren<MeshFilter>().transform;
            pendantPlacement = pendant.localToWorldMatrix;
            sourceVertices = ReadPosedVertices();
            sourceTriangles = ReadSourceTriangles();

            surface = new Mesh();
            fittingSurface = new GameObject("Shirt", typeof(MeshFilter), typeof(MeshRenderer));
            fittingSurface.GetComponent<MeshFilter>().sharedMesh = surface;
            fitter = ScriptableObject.CreateInstance<NecklaceFitter>();
            fitter.SelectNecklace(necklace);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RemarkCordAfterClearingFollowsTheOriginalBends(bool guide)
        {
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var path = fitter.CordPath.ToArray();
            var marks = Enum.GetValues(typeof(CordLandmark)).Cast<CordLandmark>()
                .ToDictionary(k => k, k => fitter.Landmark(k).Value);
            fitter.ClearPath();
            Assert.That(fitter.CordPath, Is.Empty);
            foreach (var pair in marks) fitter.Mark(pair.Key, pair.Value);
            Assert.That(fitter.PathConfirmed, Is.False);
            if (guide) fitter.AddGuide(path[path.Length / 8]);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [TearDown]
        public void CleanUp()
        {
            if (fitter) Undo.ClearUndo(fitter);
            Object.DestroyImmediate(fitter);
            Object.DestroyImmediate(fittingSurface);
            Object.DestroyImmediate(surface);
            Object.DestroyImmediate(necklace);
        }

        NecklaceFitter PreviewOverShirt(NecklaceFitterWindow window)
        {
            SetSurface(new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1),
                new Vector3(1, -.5f, 1), new Vector3(1, -.5f, -1));
            window.Select(necklace);
            var workflow = window.Workflow;
            workflow.AddFittingSurface(fittingSurface);
            Assert.That(workflow.ConfirmPath(), Is.True, workflow.PathProblem);
            window.SetAutomaticFitVisible(true);
            return workflow;
        }

        [Test]
        public void ProjectAgainReportsAReappliedLiftSeparatelyFromTheRaisedSeamsShortfall()
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            GameObject raised = null;
            try
            {
                var workflow = PreviewOverShirt(window);
                window.CommitCordClearance(-.5f);
                window.CommitShoulderLift(CordLandmark.RightShoulder, .3f);
                var automatic = workflow.PreviewAutomaticFit();
                var corrected = workflow.PreviewEditedFit();

                // Place a seam wholly inside the projection of a downward facing
                // shoulder triangle. Its offset along the normal is the true gap.
                var mark = workflow.Landmark(CordLandmark.RightShoulder).Value;
                var points = BySourceIndex(corrected);
                var face = SourceCordFaces(SourceEdges())
                    .Where(t => FaceNormal(points[t.a], points[t.b], points[t.c]).y < -.7f)
                    .OrderBy(t => Vector3.Distance(mark, (points[t.a] + points[t.b] + points[t.c]) / 3)).First();
                var a = points[face.a];
                var b = points[face.b];
                var c = points[face.c];
                var outward = -FaceNormal(a, b, c);
                // Stay on the passing side of -0.5 mm after float rounding.
                var seam = (a + b + c) / 3 + outward * .0004998f;
                var along = (b - a).normalized * .00005f;
                var across = Vector3.Cross(outward, along);
                SetSurface(seam - along - across, seam + along - across, seam + across);
                Assert.That(workflow.PreviewAutomaticFit().Vertices, Is.EqualTo(automatic.Vertices));
                Assert.That(workflow.PreviewEditedFit().Clearance.MeasuredMm, Is.EqualTo(-.5).Within(.0003));
                Assert.That(workflow.PreviewEditedFit().Clearance.Passes, Is.True);
                raised = Object.Instantiate(fittingSurface);
                raised.transform.position += outward * .0004f;

                window.ProjectAgain();
                window.ReplaceFittingSurface(0, raised);
                var review = window.Projection;
                Assert.That(review.Adjustments, Does.Contain("Right shoulder +0.3 mm"));
                Assert.That(review.Current.Clearance.Passes, Is.True);
                Assert.That(review.Current.Clearance.MeasuredMm, Is.EqualTo(-.5).Within(.0003));
                Assert.That(review.Proposed.Vertices, Is.EqualTo(corrected.Vertices));
                Assert.That(review.Proposed.Clearance.Passes, Is.False);
                Assert.That(review.Proposed.Clearance.MeasuredMm, Is.EqualTo(-.9).Within(.0003));
                Assert.That(review.Proposed.Clearance.ShortfallMm, Is.EqualTo(.4).Within(.0003));
                Assert.That(review.RemainingFailures, Does.Contain("Cord").And.Contain("-0.9 mm").And.Contain("0.4 mm short"));
                window.ApplyProjection(review);
                Assert.That(window.ProjectionConfirmation, Does.Contain("Reapplied 1 correction")
                    .And.Contain("Right shoulder +0.3 mm").And.Not.Contain("short"));
                Assert.That(window.ProjectionFailures, Is.EqualTo(review.RemainingFailures));
                Assert.That(workflow.PreviewAutomaticFit().Vertices, Is.EqualTo(automatic.Vertices));
                Assert.That(window.VisibleSceneClearance.Value.ShortfallMm, Is.EqualTo(.4).Within(.0003));
                AssertOriginalSetup();
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(raised);
            }
        }

        [Test]
        public void ProjectAgainCanPreviewCancelAndUndoClearingBothCorrections()
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            GameObject shirt = null;
            try
            {
                var workflow = PreviewOverShirt(window);
                workflow.SetFrontDrop(6);
                const CordLandmark shoulder = CordLandmark.LeftShoulder;
                window.CommitShoulderLift(shoulder, -.3f);
                workflow.SetLiftSpan(shoulder, LiftSpan.Spread);
                workflow.SetDrapeWidth(8);
                var automatic = workflow.PreviewAutomaticFit();
                var current = workflow.PreviewEditedFit();

                shirt = Object.Instantiate(fittingSurface);
                window.ProjectAgain();
                window.ReplaceFittingSurface(0, shirt);
                window.SetKeepCorrections(false);
                var review = window.Projection;
                Assert.That(review.PreviewLabel, Does.Contain("Clear 2 corrections"));
                Assert.That(review.ActionLabel, Does.Contain("Clear 2 corrections"));
                Assert.That(review.Adjustments, Does.Contain("Left shoulder -0.3 mm · Spread").And.Contain("Drape width +8 mm"));
                Assert.That(review.Current.Vertices, Is.EqualTo(current.Vertices));
                Assert.That(review.Proposed.Vertices, Is.EqualTo(automatic.Vertices));
                window.CancelProjection();
                Assert.That(window.Projection, Is.Null);
                Assert.That(window.ProjectionConfirmation, Is.Null);
                Assert.That(workflow.CaptureFittingSurface().Selections.Single().Source, Is.SameAs(fittingSurface));
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(current.Vertices));

                window.ProjectAgain();
                Assert.That(window.Projection.Proposed.Vertices, Is.EqualTo(current.Vertices));
                window.ReplaceFittingSurface(0, shirt);
                window.SetKeepCorrections(false);
                review = window.Projection;
                Assert.That(review.Proposed.Vertices, Is.EqualTo(automatic.Vertices));
                window.ApplyProjection(review);
                Assert.That(workflow.CaptureFittingSurface().Selections.Single().Source, Is.SameAs(shirt));
                Assert.That(window.ProjectionConfirmation, Does.Contain("Cleared 2 corrections")
                    .And.Contain("Left shoulder -0.3 mm · Spread").And.Contain("Drape width +8 mm"));
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(automatic.Vertices));
                Assert.That(workflow.ShoulderLiftMm(shoulder), Is.Zero);
                Assert.That(workflow.ShoulderSpan(shoulder), Is.EqualTo(LiftSpan.Local));
                Assert.That(workflow.DrapeWidthMm, Is.Zero);
                Assert.That(workflow.FrontDropMm, Is.EqualTo(6));
                Assert.That(workflow.LockHorizontalPosition, Is.True);
                Undo.PerformUndo();
                Assert.That(workflow.CaptureFittingSurface().Selections.Single().Source, Is.SameAs(fittingSurface));
                Assert.That(window.ProjectionConfirmation, Is.Null);
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(current.Vertices));
                Assert.That(workflow.ShoulderLiftMm(shoulder), Is.EqualTo(-.3f));
                Assert.That(workflow.ShoulderSpan(shoulder), Is.EqualTo(LiftSpan.Spread));
                Assert.That(workflow.DrapeWidthMm, Is.EqualTo(8));
                AssertOriginalSetup();
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(shirt);
            }
        }

        [Test]
        public void ProjectAgainKeepsEachCorrectionOnceOnTwoNewSurfaces()
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var shirts = new List<GameObject>();
            try
            {
                var workflow = PreviewOverShirt(window);
                workflow.SetFrontDrop(12);
                workflow.SetLockHorizontalPosition(false);
                window.CommitShoulderLift(CordLandmark.RightShoulder, .3f);
                workflow.SetDrapeWidth(8);

                // A separate unedited fit starts from the adjusted FBX each time.
                ConfirmFit();
                fitter.SetFrontDrop(12);
                fitter.SetLockHorizontalPosition(false);
                var front = fitter.Landmark(CordLandmark.Front).Value;
                var mark = fitter.Landmark(CordLandmark.RightShoulder).Value;
                var path = fitter.CordPath;
                int shoulder = Enumerable.Range(0, ringCount).OrderBy(i => (path[i] - mark).sqrMagnitude).First();
                foreach (float height in new[] { .004f, .011f })
                {
                    var shirt = Object.Instantiate(fittingSurface);
                    shirts.Add(shirt);
                    shirt.transform.position = new Vector3(mark.x, mark.y + height + .5f, mark.z);
                    shirt.transform.localScale = new Vector3(.02f, 1, .025f);
                    var current = workflow.PreviewEditedFit();
                    fitter.ReplaceFittingSurface(0, shirt);
                    var automatic = fitter.PreviewAutomaticFit();
                    Assert.That(automatic.Path[shoulder].y, Is.GreaterThan(current.Path[shoulder].y + .001f));

                    window.ProjectAgain();
                    window.ReplaceFittingSurface(0, shirt);
                    var review = window.Projection;
                    Assert.That(review.PreviewLabel, Does.Contain("Keep 2 corrections"));
                    Assert.That(review.ActionLabel, Does.Contain("Keep 2 corrections"));
                    Assert.That(review.Adjustments, Does.Contain("Right shoulder +0.3 mm").And.Contain("Drape width +8 mm"));
                    Assert.That(review.Current.Vertices, Is.EqualTo(current.Vertices));
                    Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(current.Vertices));
                    Assert.That(review.Proposed.LockHorizontalPosition, Is.False);
                    Assert.That(review.Proposed.Front.y, Is.EqualTo(front.y - .012f).Within(PositionTolerance));
                    Assert.That(review.Proposed.Path[shoulder].y, Is.EqualTo(automatic.Path[shoulder].y + .0003f).Within(PositionTolerance));
                    var shifts = review.Proposed.Path.Zip(automatic.Path, (b, a) => b.x - a.x).ToArray();
                    Assert.That(shifts.Max(), Is.EqualTo(.008f).Within(PositionTolerance));
                    Assert.That(shifts.Min(), Is.EqualTo(-.008f).Within(PositionTolerance));

                    window.ApplyProjection(review);
                    Assert.That(window.Projection, Is.Null);
                    Assert.That(window.ProjectionConfirmation, Does.Contain("Reapplied 2 corrections")
                        .And.Contain("Right shoulder +0.3 mm").And.Contain("Drape width +8 mm"));
                    Assert.That(workflow.PreviewAutomaticFit().Vertices, Is.EqualTo(automatic.Vertices));
                    var fit = workflow.PreviewEditedFit();
                    Assert.That(fit.Vertices, Is.EqualTo(review.Proposed.Vertices));
                    AssertRingProfiles(fit);
                    Undo.PerformUndo();
                    Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(current.Vertices));
                    Undo.PerformRedo();
                    Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(fit.Vertices));
                }
            }
            finally
            {
                Object.DestroyImmediate(window);
                foreach (var shirt in shirts) Object.DestroyImmediate(shirt);
            }
        }

        [Test]
        public void PreviewSpreadsASharpLiftWithoutLosingHeightOrReplacingTheCurrentFit()
        {
            SetSurface(new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1),
                new Vector3(1, -.5f, 1), new Vector3(1, -.5f, -1));
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                window.Select(necklace);
                var workflow = window.Workflow;
                workflow.AddFittingSurface(fittingSurface);
                Assert.That(workflow.ConfirmPath(), Is.True, workflow.PathProblem);
                window.SetAutomaticFitVisible(true);
                const CordLandmark shoulder = CordLandmark.RightShoulder;
                var mark = workflow.Landmark(shoulder).Value;
                var path = workflow.CordPath;
                int center = Enumerable.Range(0, path.Count).OrderBy(i => (path[i] - mark).sqrMagnitude).First();
                int neighbor = (center + 1) % path.Count;
                workflow.SetDrapeWidth(8);
                var automatic = workflow.PreviewEditedFit();
                window.CommitShoulderLift(shoulder, 9);
                workflow.SetLiftSpan(shoulder, LiftSpan.Narrow);
                window.SelectAutomaticFitSection(neighbor);
                var current = workflow.PreviewEditedFit();
                Assert.That(current.Clearance.Passes, Is.True);
                Assert.That(HasKink(current), Is.True);
                var gap = window.VisibleSceneClearance.Value.MeasuredMm;

                window.SetFitComparisonVisible(true);
                var proposed = window.PreviewCorrection(shoulder);
                Assert.That(proposed.Path.Select(v => v.x), Is.EqualTo(automatic.Path.Select(v => v.x)));
                Assert.That(proposed.Pendant.Vertices, Is.EqualTo(current.Pendant.Vertices));
                Assert.That(proposed.Clasp.Vertices, Is.EqualTo(current.Clasp.Vertices));
                Assert.That(proposed.Path[center], Is.EqualTo(current.Path[center]));
                Assert.That(proposed.Path[center].y, Is.EqualTo(automatic.Path[center].y + .009f).Within(.00001));
                Assert.That(proposed.Path[neighbor].y, Is.GreaterThan(current.Path[neighbor].y + .001f));
                Assert.That(proposed.PathFindings.Where(f => proposed.Path[f.Section] != automatic.Path[f.Section]), Is.Empty);
                Assert.That(proposed.PathFindings.Where(f => f.IsFailure), Is.Empty);
                Assert.That(proposed.Clearance.Passes, Is.True);
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(current.Vertices));
                Assert.That(window.VisibleSceneClearance.Value.MeasuredMm, Is.EqualTo(gap));
                window.SelectCorrectionSection(neighbor);
                Assert.That(window.VisibleSceneClearance.Value.MeasuredMm,
                    Is.EqualTo(proposed.SectionClearance(neighbor).MeasuredMm).And.GreaterThan(gap + 1));
                window.CancelCorrection();
                Assert.That(window.VisibleCorrection, Is.Null);
                Assert.That(window.FitComparisonVisible, Is.True);
                Assert.That(window.VisibleSceneClearance.Value.MeasuredMm, Is.EqualTo(gap));
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(current.Vertices));

                window.PreviewCorrection(shoulder);
                window.AcceptCorrection();
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(proposed.Vertices));
                Assert.That(HasKink(workflow.PreviewEditedFit()), Is.False);
                Assert.That(window.VisibleSceneClearance.Value.MeasuredMm, Is.GreaterThan(gap + 1));
                Undo.PerformUndo();
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(current.Vertices));
                Assert.That(HasKink(workflow.PreviewEditedFit()), Is.True);
                Assert.That(window.VisibleSceneClearance.Value.MeasuredMm, Is.EqualTo(gap));
                window.StepShoulderLift(shoulder, 1);
                Assert.That(workflow.ShoulderLiftMm(shoulder), Is.EqualTo(9.1f).Within(.00001));
                AssertOriginalSetup();

                bool HasKink(CordFitPreview fit) =>
                    fit.PathFindings.Any(f => f.Kind == CordPathIssue.Kink && f.Section == center);
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void FrontAndRearSupportLeaveRoomForTheAdjustedBarrel()
        {
            var back = fitter.Landmark(CordLandmark.Back).Value;
            var front = fitter.Landmark(CordLandmark.Front).Value;
            var x = Vector3.right * .012f;
            var y = Vector3.up * .012f;
            SetSurface(back - x - y, back - x + y, back + x + y, back + x - y,
                front - x - y, front + x - y, front + x + y, front - x + y);
            surface.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };
            ConfirmFit();
            var baseline = fitter.PreviewAutomaticFit();
            fitter.SetClaspClearance(2);
            var fit = fitter.PreviewAutomaticFit();
            double Gap(CordFitPreview result) => (back.z - result.Clasp.Vertices.Max(p => p.z)) * 1000;
            Assert.That(Gap(baseline), Is.GreaterThanOrEqualTo(1));
            Assert.That(Gap(fit), Is.InRange(2d, 2.1d));
            Assert.That(fit.Clasp.Clearance.MeasuredMm, Is.EqualTo(Gap(fit)).Within(.0001));
            Assert.That(fit.SectionClearance(ringCount / 2).Passes, Is.True);
            Assert.That(fit.Front, Is.EqualTo(baseline.Front));
            Assert.That(fit.HorizontalShiftMm, Is.EqualTo(0).Within(.0001));
            AssertRingProfiles(fit);
            for (int i = 0; i < fit.Clasp.Vertices.Count; i++)
            {
                var expected = sourceVertices[fit.Clasp.SourceIndices[i]] + fit.Path[ringCount / 2] - back;
                Assert.That(Vector3.Distance(fit.Clasp.Vertices[i], expected), Is.LessThanOrEqualTo(ThicknessTolerance));
            }
        }

        [Test]
        public void AdjustedBarrelFollowsTheBackOfTheTubeWithoutChangingShape()
        {
            var back = fitter.Landmark(CordLandmark.Back).Value;
            var wall = back + Vector3.back * .012f;
            SetSurface(wall + new Vector3(-.2f, -.1f, 0), wall + new Vector3(-.2f, .1f, 0),
                wall + new Vector3(.2f, .1f, 0), wall + new Vector3(.2f, -.1f, 0));
            ConfirmFit();
            var fit = fitter.PreviewAutomaticFit();
            var clasp = fit.Clasp;
            var destination = fit.Path[ringCount / 2];
            Assert.That(destination.z, Is.LessThan(wall.z));
            var cordFaces = SourceCordFaces(SourceEdges());
            var tube = cordFaces.SelectMany(face => new[] { face.a, face.b, face.c }).ToHashSet();
            Assert.That(clasp.SourceIndices, Is.EquivalentTo(sourceTriangles.Distinct().Except(tube)));
            // On a symmetric, flat back support the axis still runs horizontally.
            for (int i = 0; i < clasp.Vertices.Count; i++)
            {
                var expected = sourceVertices[clasp.SourceIndices[i]] + destination - back;
                Assert.That(Vector3.Distance(clasp.Vertices[i], expected), Is.LessThanOrEqualTo(ThicknessTolerance));
            }
            Assert.That(clasp.Clearance.MeasuredMm, Is.EqualTo((wall.z - clasp.Vertices.Max(p => p.z)) * 1000).Within(.0001));
            Assert.That(clasp.Clearance.RequestedMm, Is.EqualTo(1));
            var fitted = BySourceIndex(fit);
            for (int ring = ringCount / 2 - 1; ring <= ringCount / 2 + 1; ring++)
            {
                var center = fitter.CordPath[ring];
                var indices = tube.Where(i => Vector3.Distance(sourceVertices[i], center) < .004f).ToArray();
                Assert.That(indices.Select(i => sourceVertices[i]).Distinct().Count(), Is.EqualTo(sides));
                foreach (int i in indices)
                foreach (int j in indices)
                    Assert.That(Vector3.Distance(fitted[i], fitted[j]),
                        Is.EqualTo(Vector3.Distance(sourceVertices[i], sourceVertices[j])).Within(ThicknessTolerance));

                if (ring != ringCount / 2) continue;
                // The wall is parallel to the barrel axis. After translating
                // this ring, its greatest z is its nearest point to the wall.
                float nearest = indices.Max(i => sourceVertices[i].z) + (destination.z - back.z);
                Assert.That(fit.SectionClearance(ring).MeasuredMm, Is.EqualTo((wall.z - nearest) * 1000).Within(.0001));
            }
            AssertOriginalSetup();
        }

        [Test]
        public void ALocalFaceShowsTheGapAndDistinguishesPermittedOverlapFromClipping()
        {
            // First preview the free drape over a distant surface. The test seam
            // replaces this surface at a known downward-facing front face.
            SetSurface(new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1), new Vector3(1, -.5f, 1),
                new Vector3(1, -.5f, -1));
            ConfirmFit();
            var freeDrape = fitter.PreviewAutomaticFit();
            var sourceFace = SourceCordFaces(SourceEdges())
                .Where(face => FaceNormal(sourceVertices[face.a], sourceVertices[face.b], sourceVertices[face.c]).y < -.7f)
                .OrderBy(face => Vector3.Distance(
                    (sourceVertices[face.a] + sourceVertices[face.b] + sourceVertices[face.c]) / 3,
                    new Vector3(.022f, .04f, -.005f)))
                .First();
            var fitted = BySourceIndex(freeDrape);
            var a = fitted[sourceFace.a];
            var b = fitted[sourceFace.b];
            var c = fitted[sourceFace.c];
            var outside = (a + b + c) / 3;
            var normal = FaceNormal(a, b, c);
            var along = (b - a).normalized * .00005f;
            var across = Vector3.Cross(normal, along);

            CheckSeam(.96f, 1, false, "! 0.04 mm short");
            CheckSeam(.96f, .9f, true, "+ Clear");
            CheckSeam(-.8f, -.5f, false, "! 0.3 mm short");
            CheckSeam(-.4998f, -.5f, true, "~ Permitted overlap");
            AssertOriginalSetup();

            void CheckSeam(float gapMm, float requestMm, bool passes, string status)
            {
                // The entire patch is parallel to, and projects into, the
                // interior of this polygonal cord face.
                var patch = outside + normal * (gapMm / 1000);
                SetSurface(patch - along - across, patch + across, patch + along - across);
                fitter.SetCordClearance(requestMm);
                var fit = fitter.PreviewAutomaticFit();
                Assert.That(fit.Vertices, Is.EqualTo(freeDrape.Vertices), "The seam should miss the support rays.");
                var reading = fit.Clearance;
                Assert.That(reading.MeasuredMm, Is.EqualTo(gapMm).Within(.00005),
                    $"Expected a local witness near {outside:F8} but measured {reading.OutsidePoint:F8} to {reading.SurfacePoint:F8}");
                Assert.That(reading.RequestedMm, Is.EqualTo(requestMm));
                Assert.That(reading.Passes, Is.EqualTo(passes));
                Assert.That(reading.Label, Does.Contain(status));
                if (passes && gapMm < 0)
                {
                    Assert.That(reading.Label, Does.Contain("-0.5 mm"));
                    Assert.That(reading.Color, Is.EqualTo(new Color(1, .68f, .1f)));
                }
                if (!passes) Assert.That(reading.Color, Is.EqualTo(Color.red));
                Assert.That(Vector3.Distance(reading.SurfacePoint, patch), Is.LessThan(.000071f));
                Assert.That(Vector3.Distance(reading.SurfacePoint - reading.OutsidePoint, normal * (gapMm / 1000)),
                    Is.LessThan(PositionTolerance));
            }
        }

        [Test]
        public void ABlendShapePoseChangeRetainsAShoulderLift()
        {
            SetSurface(new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1), new Vector3(1, -.5f, 1),
                new Vector3(1, -.5f, -1));
            ConfirmFit();
            var shoulder = CordLandmark.RightShoulder;
            fitter.SetShoulderLift(shoulder, .3f);
            var initial = fitter.PreviewAutomaticFit();

            renderer.SetBlendShapeWeight(blendShapes[0], 30);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var posed = fitter.PreviewAutomaticFit();
            Assert.That(posed.Vertices, Is.Not.EqualTo(initial.Vertices));
            Assert.That(fitter.ShoulderLiftMm(shoulder), Is.EqualTo(.3f));
            var mark = fitter.Landmark(shoulder).Value;
            var path = fitter.CordPath;
            int section = Enumerable.Range(0, path.Count).OrderBy(i => (path[i] - mark).sqrMagnitude).First();
            Assert.That(fitter.PreviewEditedFit().Path[section].y,
                Is.EqualTo(posed.Path[section].y + .0003f).Within(.00001f));
        }

        [Test]
        public void EachShoulderLiftsAndResetsWithoutMovingTheOppositeShoulderOrAttachment()
        {
            SetSurface(new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1), new Vector3(1, -.5f, 1),
                new Vector3(1, -.5f, -1));
            ConfirmFit();
            var baseline = fitter.PreviewAutomaticFit();
            var posedPath = fitter.CordPath;
            var front = fitter.Landmark(CordLandmark.Front).Value;
            foreach (var shoulder in new[] { CordLandmark.LeftShoulder, CordLandmark.RightShoulder })
            {
                var mark = fitter.Landmark(shoulder).Value;
                var opposite = fitter.Landmark(shoulder == CordLandmark.LeftShoulder
                    ? CordLandmark.RightShoulder : CordLandmark.LeftShoulder).Value;
                int index = Enumerable.Range(0, posedPath.Count).OrderBy(i => (posedPath[i] - mark).sqrMagnitude).First();
                fitter.SetShoulderLift(shoulder, .3f);
                var edited = fitter.PreviewEditedFit();
                var expected = baseline.Path[index] + Vector3.up * .0003f;
                Assert.That(Vector3.Distance(edited.Path[index], expected), Is.LessThan(.00001f));
                AssertRingMotion(mark, Vector3.up * .0003f);
                AssertRingMotion(front, Vector3.zero);
                AssertRingMotion(opposite, Vector3.zero);
                AssertOriginalSetup();
                fitter.SetShoulderLift(shoulder, 0);
                Assert.That(fitter.PreviewEditedFit().Vertices, Is.EqualTo(baseline.Vertices));

                void AssertRingMotion(Vector3 center, Vector3 displacement)
                {
                    var indices = Enumerable.Range(0, baseline.SourceIndices.Count)
                        .Where(i => Vector3.Distance(sourceVertices[baseline.SourceIndices[i]], center) < .004f)
                        .ToArray();
                    Assert.That(indices.Length, Is.GreaterThanOrEqualTo(sides));
                    foreach (int vertex in indices)
                        Assert.That(Vector3.Distance(edited.Vertices[vertex], baseline.Vertices[vertex] + displacement),
                            Is.LessThanOrEqualTo(ThicknessTolerance));
                }
            }
        }

        [Test]
        public void BlockedDropNeedsAChoiceBeforeMovingTheCordPendantAndOffsetPivot()
        {
            var control = new GameObject("Pendant").transform;
            control.SetParent(necklace.transform, false);
            var pivot = new GameObject("Swing").transform;
            pivot.SetParent(control, false);
            pivot.position = pendant.position + new Vector3(.002f, -.001f, .003f);
            pendant.SetParent(pivot, true);
            SetSurface(new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1),
                new Vector3(1, -.5f, 1), new Vector3(1, -.5f, -1));
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                window.Select(necklace);
                var workflow = window.Workflow;
                workflow.AddFittingSurface(fittingSurface);
                Assert.That(workflow.ConfirmPath(), Is.True, workflow.PathProblem);
                window.SetAutomaticFitVisible(true);
                workflow.SetCordClearance(-.5f);
                workflow.SetPendantClearance(1);
                workflow.SetClaspClearance(2);
                workflow.SetDrapeWidth(8);
                var free = workflow.PreviewEditedFit();
                // A horizontal shelf lies 12 mm below the pendant. At +1 mm
                // the nearest legal drop is 11 mm, regardless of depth.
                float shelf = free.Pendant.Vertices.Min(v => v.y) - .012f;
                fittingSurface.transform.position = Vector3.up * (shelf + .5f);
                var before = workflow.PreviewEditedFit();
                window.BeginFrontDrag(FrontHandle.Drop);
                window.UpdateFrontDrag(20);
                window.EndFrontDrag();
                Assert.That(window.RequestedPlacement.Front.y, Is.EqualTo(before.Front.y - .020f).Within(.00001));
                Assert.That(window.RequestedPlacement.Pendant.Clearance.Passes, Is.False);
                Assert.That(window.PlacementExplanation, Does.Contain("Pendant"));
                var proposal = window.ProposedPlacement;
                Assert.That(proposal.Front.y, Is.EqualTo(before.Front.y - .011f).Within(.00001));
                Assert.That(proposal.Front.x, Is.EqualTo(before.Front.x).Within(.00001));
                Assert.That(proposal.Pendant.Vertices.Min(v => v.y) - shelf, Is.EqualTo(.001f).Within(.00001f));
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(before.Vertices));
                window.DeclinePlacement();
                Assert.That(window.ProposedPlacement, Is.Null);
                Assert.That(workflow.FrontDropMm, Is.Zero);
                Assert.That(workflow.PreviewEditedFit().Pendant.Vertices, Is.EqualTo(before.Pendant.Vertices));

                window.RequestFrontDrop(20);
                proposal = window.ProposedPlacement;
                window.AcceptPlacement();
                var accepted = workflow.PreviewEditedFit();
                Assert.That(accepted.Vertices, Is.EqualTo(proposal.Vertices));
                Assert.That(accepted.Pendant.Vertices, Is.EqualTo(proposal.Pendant.Vertices));
                Assert.That(accepted.Clasp.Vertices, Is.EqualTo(proposal.Clasp.Vertices));
                Assert.That(accepted.Clearance.Passes && accepted.Clasp.Clearance.Passes && accepted.Pendant.Clearance.Passes, Is.True);
                void CheckShelf(IReadOnlyList<Vector3> outside, ClearanceReading reading, float request)
                {
                    double minimum = ((double)outside.Min(v => v.y) - fittingSurface.transform.TransformPoint(surface.vertices[0]).y) * 1000;
                    Assert.That(minimum, Is.GreaterThanOrEqualTo(request));
                    Assert.That(reading.RequestedMm, Is.EqualTo(request));
                    Assert.That(reading.MeasuredMm, Is.EqualTo(minimum).Within(.0001));
                }
                CheckShelf(accepted.Vertices, accepted.Clearance, -.5f);
                CheckShelf(accepted.Clasp.Vertices, accepted.Clasp.Clearance, 2);
                CheckShelf(accepted.Pendant.Vertices, accepted.Pendant.Clearance, 1);
                Assert.That(accepted.SwingPivot, Is.SameAs(pivot));
                var shift = accepted.Front - before.Front;
                Assert.That(Vector3.Distance(accepted.SwingPivotToWorld.Value.MultiplyPoint3x4(Vector3.zero),
                    pivot.position + shift), Is.LessThan(ThicknessTolerance));
                for (int i = 0; i < accepted.Pendant.Vertices.Count; i++)
                    Assert.That(Vector3.Distance(accepted.Pendant.Vertices[i], before.Pendant.Vertices[i] + shift),
                        Is.LessThan(ThicknessTolerance));
                AssertRingProfiles(accepted);
                Undo.PerformUndo();
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(before.Vertices));
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void WidthDragShapesTheLoadedDrapeWithoutShiftingThePendantOrStretchingAnyRing()
        {
            SetSurface(new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1),
                new Vector3(1, -.5f, 1), new Vector3(1, -.5f, -1));
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                window.Select(necklace);
                var workflow = window.Workflow;
                workflow.AddFittingSurface(fittingSurface);
                Assert.That(workflow.ConfirmPath(), Is.True, workflow.PathProblem);
                window.SetAutomaticFitVisible(true);
                window.BeginFrontDrag(FrontHandle.Drop);
                window.UpdateFrontDrag(20);
                window.EndFrontDrag();
                var automatic = workflow.PreviewAutomaticFit();
                Assert.That(automatic.Front.y, Is.EqualTo(fitter.CordPath[0].y - .02f).Within(.00001));
                window.BeginFrontDrag(FrontHandle.Width);
                window.UpdateFrontDrag(4);
                window.UpdateFrontDrag(8);
                window.EndFrontDrag();
                var wider = workflow.PreviewEditedFit();
                var shifts = wider.Path.Zip(automatic.Path, (b, a) => b.x - a.x).ToArray();
                Assert.That(shifts.Max(), Is.EqualTo(.008f).Within(.00001));
                Assert.That(shifts.Min(), Is.EqualTo(-.008f).Within(.00001));
                for (int i = ringCount / 4; i <= ringCount * 3 / 4; i++)
                    Assert.That(wider.Path[i], Is.EqualTo(automatic.Path[i]));
                Assert.That(wider.Pendant.Vertices, Is.EqualTo(automatic.Pendant.Vertices));
                Assert.That(wider.Clasp.Vertices, Is.EqualTo(automatic.Clasp.Vertices));
                Assert.That(workflow.DrapeWidthMm, Is.EqualTo(8));
                Assert.That(workflow.PreviewAutomaticFit().Vertices, Is.EqualTo(automatic.Vertices));
                AssertRingProfiles(wider);
                Undo.PerformUndo();
                Assert.That(workflow.PreviewEditedFit().Vertices, Is.EqualTo(automatic.Vertices));
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void EverySourceRingKeepsItsAdjustedProfileAfterBending()
        {
            var front = fitter.CordPath[0];
            var chest = front + Vector3.forward * .012f;
            SetSurface(chest + new Vector3(-.2f, -.1f, 0), chest + new Vector3(.2f, -.1f, 0),
                chest + new Vector3(.2f, .1f, 0), chest + new Vector3(-.2f, .1f, 0));
            ConfirmFit();
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Path[0].z - front.z, Is.GreaterThan(.012f));
            AssertRingProfiles(fit);
        }

        void AssertRingProfiles(CordFitPreview fit)
        {
            var ringIndices = SourceRings(sourceVertices, sourceTriangles, ringCount, sides);
            var cordIndices = ringIndices.SelectMany(r => r).ToArray();
            Assert.That(fit.SourceIndices, Is.EquivalentTo(cordIndices));

            var fitted = BySourceIndex(fit);
            foreach (var indices in ringIndices)
            for (int i = 0; i < indices.Length; i++)
            for (int j = 0; j < i; j++)
            {
                int a = indices[i], b = indices[j];
                Assert.That(Vector3.Distance(fitted[a], fitted[b]),
                    Is.EqualTo(Vector3.Distance(sourceVertices[a], sourceVertices[b])).Within(ThicknessTolerance),
                    $"Source ring vertices {a} and {b}");
            }
            AssertOriginalSetup();
        }

        void ConfirmFit()
        {
            fitter.AddFittingSurface(fittingSurface);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        void SetSurface(params Vector3[] vertices)
        {
            surface.Clear();
            surface.vertices = vertices;
            surface.triangles = vertices.Length == 3 ? new[] { 0, 1, 2 } : new[] { 0, 1, 2, 0, 2, 3 };
        }

        Vector3[] ReadPosedVertices()
        {
            var snapshot = new Mesh();
            try
            {
                renderer.BakeMesh(snapshot, useScale: true);
                return snapshot.vertices.Select(renderer.transform.TransformPoint).ToArray();
            }
            finally { Object.DestroyImmediate(snapshot); }
        }

        int[] ReadSourceTriangles()
        {
            using var data = MeshUtility.AcquireReadOnlyMeshData(sourceMesh);
            using var indices = new NativeArray<int>((int)sourceMesh.GetIndexCount(0), Allocator.Temp);
            data[0].GetIndices(indices, 0);
            return indices.ToArray();
        }

        internal static int[][] SourceRings(Vector3[] sourceVertices, int[] sourceTriangles, int ringCount, int sides)
        {
            var edges = SourceEdges(sourceVertices, sourceTriangles);
            var faces = SourceCordFaces(edges, sourceVertices, sourceTriangles, ringCount * sides);
            Assert.That(faces.Length, Is.EqualTo(ringCount * sides * 2));
            var cordIndices = faces.SelectMany(face => new[] { face.a, face.b, face.c }).Distinct().ToArray();
            var sourcePositions = cordIndices.ToLookup(i => sourceVertices[i]);

            // In the adjusted fixtures, ring edges are under 4 mm while
            // edges between rings are longer than 4 mm. Connectivity therefore
            // identifies each polygon directly from the source triangles.
            var rings = ConnectedSets(sourcePositions.Select(group => group.Key), p =>
                edges[p].Where(q => Vector3.Distance(p, q) < .004f)).ToArray();
            Assert.That(rings.Length, Is.EqualTo(ringCount));
            Assert.That(rings.Select(ring => ring.Count), Has.All.EqualTo(sides));
            var ringIndices = rings.Select(ring => ring.SelectMany(p => sourcePositions[p]).ToArray()).ToArray();
            Assert.That(ringIndices.SelectMany(indices => indices), Is.EquivalentTo(cordIndices));

            return ringIndices;
        }

        Dictionary<Vector3, HashSet<Vector3>> SourceEdges() => SourceEdges(sourceVertices, sourceTriangles);

        static Dictionary<Vector3, HashSet<Vector3>> SourceEdges(Vector3[] sourceVertices, int[] sourceTriangles)
        {
            var edges = sourceVertices.Distinct().ToDictionary(p => p, p => new HashSet<Vector3>());
            for (int i = 0; i < sourceTriangles.Length; i += 3)
            for (int j = 0; j < 3; j++)
            {
                var a = sourceVertices[sourceTriangles[i + j]];
                var b = sourceVertices[sourceTriangles[i + (j + 1) % 3]];
                edges[a].Add(b);
                edges[b].Add(a);
            }
            return edges;
        }

        (int a, int b, int c)[] SourceCordFaces(Dictionary<Vector3, HashSet<Vector3>> edges) =>
            SourceCordFaces(edges, sourceVertices, sourceTriangles, ringCount * sides);

        static (int a, int b, int c)[] SourceCordFaces(Dictionary<Vector3, HashSet<Vector3>> edges,
            Vector3[] sourceVertices, int[] sourceTriangles, int positions)
        {
            var tube = ConnectedSets(edges.Keys, p => edges[p]).Single(piece => piece.Count == positions);
            return Enumerable.Range(0, sourceTriangles.Length / 3)
                .Select(i => (a: sourceTriangles[3 * i], b: sourceTriangles[3 * i + 1], c: sourceTriangles[3 * i + 2]))
                .Where(face => tube.Contains(sourceVertices[face.a])).ToArray();
        }

        static IEnumerable<HashSet<Vector3>> ConnectedSets(IEnumerable<Vector3> points,
            Func<Vector3, IEnumerable<Vector3>> neighbors)
        {
            var remaining = new HashSet<Vector3>(points);
            var pending = new Stack<Vector3>();
            while (remaining.Count > 0)
            {
                var start = remaining.First();
                var component = new HashSet<Vector3> { start };
                remaining.Remove(start);
                pending.Push(start);
                while (pending.Count > 0)
                {
                    foreach (var next in neighbors(pending.Pop()))
                    {
                        if (!remaining.Remove(next)) continue;
                        component.Add(next);
                        pending.Push(next);
                    }
                }
                yield return component;
            }
        }

        static Vector3 FaceNormal(Vector3 a, Vector3 b, Vector3 c) =>
            Vector3.Cross((b - a) * 1000, (c - a) * 1000).normalized;

        static Dictionary<int, Vector3> BySourceIndex(CordFitPreview fit) =>
            fit.SourceIndices.Select((index, i) => (index, i)).ToDictionary(pair => pair.index, pair => fit.Vertices[pair.i]);

        void AssertOriginalSetup()
        {
            Assert.That(renderer.sharedMesh, Is.SameAs(sourceMesh));
            Assert.That(ReadSourceTriangles(), Is.EqualTo(sourceTriangles));
            Assert.That(ReadPosedVertices(), Is.EqualTo(sourceVertices));
            Assert.That(renderer.localToWorldMatrix, Is.EqualTo(cordPlacement));
            Assert.That(pendant.localToWorldMatrix, Is.EqualTo(pendantPlacement));
            Assert.That(blendShapes.Select(renderer.GetBlendShapeWeight), Is.EqualTo(adjustments));
        }
    }
}
