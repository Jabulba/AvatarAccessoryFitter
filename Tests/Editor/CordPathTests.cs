using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class CordPathTests
    {
        NecklaceFitter fitter;
        GameObject loop;
        Mesh mesh;

        [SetUp]
        public void SetUp()
        {
            fitter = ScriptableObject.CreateInstance<NecklaceFitter>();
            loop = new GameObject("Object", typeof(MeshFilter), typeof(MeshRenderer));
            loop.transform.position = new Vector3(1f, 1.3f, -2f);
            mesh = PlainLoop();
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearUndo(fitter);
            Object.DestroyImmediate(fitter);
            Object.DestroyImmediate(loop);
            Object.DestroyImmediate(mesh);
        }

        [Test]
        public void APlainLoopAloneShowsItsCenterlineAndWaitsForConfirmation()
        {
            fitter.SelectNecklace(loop);
            Assert.That(fitter.Necklace, Is.EqualTo(loop));
            Assert.That(fitter.PathConfirmed, Is.False);
            Assert.That(fitter.CordPath, Is.Not.Empty);
            foreach (var direction in new[] { Vector3.forward, Vector3.right, Vector3.back, Vector3.left })
            {
                Vector3 center = loop.transform.TransformPoint(direction * .08f);
                Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, center)), Is.LessThan(.0001f));
            }
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.PathConfirmed, Is.True);
        }

        [Test]
        public void AGuideRepairsTheMarkedPathAndUndoRecoversTheDisagreement()
        {
            var vertices = mesh.vertices;
            // A small rise between the front and right shoulder.
            for (int i = 0; i < 12; i++)
                for (int j = 0; j < 6; j++)
                    vertices[i * 6 + j].y += .004f * (1 - Mathf.Abs(i - 6) / 6f);
            mesh.vertices = vertices;
            var other = Object.Instantiate(loop);
            try
            {
                fitter.SelectNecklace(loop);
                fitter.ClearPath();
                Vector3 center = loop.transform.position;
                fitter.Mark(CordLandmark.Front, center + .08f * Vector3.forward);
                fitter.Mark(CordLandmark.RightShoulder, center + .08f * Vector3.right);
                fitter.Mark(CordLandmark.Back, center + .08f * Vector3.back);
                Assert.That(fitter.ConfirmPath(), Is.False);
                Assert.That(fitter.PathProblem, Does.Contain("Left Shoulder"));
                fitter.Mark(CordLandmark.LeftShoulder, center + .08f * Vector3.left);
                Assert.That(fitter.ConfirmPath(), Is.False);
                Assert.That(fitter.PathProblem, Does.Contain("guide"));
                var before = fitter.CordPath.ToArray();
                var guide = center + .08f * (Vector3.forward + Vector3.right).normalized + .004f * Vector3.up;
                fitter.AddGuide(guide);
                Assert.That(fitter.PathProblem, Is.Null);
                Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, guide)), Is.LessThan(.0001f));
                Assert.That(fitter.PathConfirmed, Is.False);
                Undo.PerformUndo();
                Assert.That(fitter.CordPath, Is.EqualTo(before));
                Assert.That(fitter.ConfirmPath(), Is.False);
                Undo.PerformRedo();
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                Assert.That(other.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(loop.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(mesh.vertices, Is.EqualTo(vertices));
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void AnUntracedTubeCanBeMarkedFromScratchAndRejectsAPathOutsideTheTube()
        {
            // Closely spaced sections on this tube leave no obvious transverse edges.
            Object.DestroyImmediate(mesh);
            mesh = PlainLoop(640);
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
            fitter.SelectNecklace(loop);
            Assert.That(fitter.PathConfirmed, Is.False);
            Vector3 center = loop.transform.position;
            fitter.Mark(CordLandmark.Front, center + .08f * Vector3.forward);
            fitter.Mark(CordLandmark.Back, center + .08f * Vector3.back);
            fitter.Mark(CordLandmark.RightShoulder, center + .08f * Vector3.right);
            fitter.Mark(CordLandmark.LeftShoulder, center + .08f * Vector3.left);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            fitter.Mark(CordLandmark.Front, center);
            Assert.That(fitter.PathConfirmed, Is.False);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("guide"));
        }

        [Test]
        public void ABranchCannotBeConfirmedEvenWithACompleteCenterline()
        {
            // A third face leaves an existing edge and joins another section.
            mesh.triangles = mesh.triangles.Concat(new[] { 0, 1, 8 }).ToArray();
            fitter.SelectNecklace(loop);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("unbranched"));
        }

        [Test]
        public void AGuideNearTheFrontCannotSilentlyReplaceTheFrontMark()
        {
            fitter.SelectNecklace(loop);
            Vector3 front = fitter.Landmark(CordLandmark.Front).Value;
            fitter.AddGuide(front + Vector3.right * .003f);
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, front)), Is.LessThan(.0001f));
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, front + Vector3.right * .003f)),
                Is.LessThan(.0001f));
        }

        static Mesh PlainLoop(int rings = 48)
        {
            const int sides = 6;
            Vector3[] vertices = new Vector3[rings * sides];
            int[] triangles = new int[vertices.Length * 6];
            for (int ring = 0; ring < rings; ++ring)
            {
                var radial = Quaternion.AngleAxis(360f * ring / rings, Vector3.up) * Vector3.forward;
                for (int side = 0; side < sides; ++side)
                {
                    int a = ring * sides + side;
                    int b = ring * sides + (side + 1) % sides;
                    int c = (a + sides) % vertices.Length;
                    int d = (b + sides) % vertices.Length;
                    float angle = 2 * Mathf.PI * side / sides;
                    vertices[a] = radial * (.08f + .001f * Mathf.Cos(angle))
                        + Vector3.up * (.001f * Mathf.Sin(angle));
                    new[] { a, c, b, b, c, d }.CopyTo(triangles, a * 6);
                }
            }
            return new Mesh { vertices = vertices, triangles = triangles };
        }
    }
}
