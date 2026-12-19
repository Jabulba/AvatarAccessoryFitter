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
    }
}
