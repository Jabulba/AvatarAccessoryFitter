using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class DrapeRegressionTests
    {
        NecklaceFitter fitter;
        GameObject loop, body;
        Mesh tube, support;

        [SetUp]
        public void SetUp()
        {
            fitter = ScriptableObject.CreateInstance<NecklaceFitter>();
            loop = new GameObject("Loop", typeof(MeshFilter), typeof(MeshRenderer));
            loop.GetComponent<MeshFilter>().sharedMesh = tube = CordPathTests.PlainLoop(96, 8, .00108f);
            body = new GameObject("Torso", typeof(MeshFilter), typeof(MeshRenderer));
            body.GetComponent<MeshFilter>().sharedMesh = support = new Mesh();
            fitter.SelectNecklace(loop);
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearUndo(fitter);
            Object.DestroyImmediate(fitter);
            Object.DestroyImmediate(loop);
            Object.DestroyImmediate(body);
            Object.DestroyImmediate(tube);
            Object.DestroyImmediate(support);
        }

        [Test]
        public void AProtrudingSideCannotPushTheLockedFrontTowardTheShoulder()
        {
            var front = fitter.CordPath[12];
            Assert.That(front.x, Is.InRange(.056f, .057f));
            fitter.Mark(CordLandmark.Front, front);
            support.vertices = new[]
            {
                new Vector3(-.2f, -.1f, .115f), new Vector3(.2f, -.1f, .115f), new Vector3(0, .1f, .115f),
                new Vector3(.2f, -.1f, -.065f), new Vector3(-.2f, -.1f, -.065f), new Vector3(0, .1f, -.065f),
                // The side catches the projected front and neighbouring rings.
                new Vector3(.062f, -.02f, .1f), new Vector3(.062f, .02f, .1f), new Vector3(.062f, 0, .13f)
            };
            support.triangles = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 };
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.LockHorizontalPosition, Is.True);
            Assert.That(fit.Path[0].x, Is.EqualTo(front.x).Within(.00001f));
            Assert.That(fit.Path[0].y, Is.EqualTo(front.y).Within(.00001f));
            Assert.That(fit.Path[0].z, Is.EqualTo(.11708f).Within(.00001f));
        }

        [Test]
        public void PermittedOverlapAtAGrazingFoldStopsAtItsInnerEdge()
        {
            // The chest ray passes through the middle of a 20 mm fold
            // with a rise of only two micrometres.
            support.vertices = new[]
            {
                new Vector3(-.02f, -.000001f, .105f), new Vector3(.02f, -.000001f, .105f),
                new Vector3(0, .000001f, .125f)
            };
            support.triangles = new[] { 0, 1, 2 };
            fitter.AddFittingSurface(body);
            fitter.SetCordClearance(-2);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            // At most 0.92 mm of the allowance remains beyond the 1.08 mm radius.
            Assert.That(fit.Path[0].z, Is.EqualTo(.10408f).Within(.00001f));
            Assert.That(fit.Clearance.Passes, Is.True, fit.Clearance.Label);
        }
    }
}
