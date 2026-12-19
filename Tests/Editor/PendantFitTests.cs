using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    [TestFixture("PC")]
    [TestFixture("Mobile")]
    public class PendantFitTests
    {
        readonly string model;
        GameObject necklace, shirt;
        Mesh surface;
        NecklaceFitter fitter;
        Transform pendant;
        SkinnedMeshRenderer cord;

        public PendantFitTests(string model) => this.model = model;

        [SetUp]
        public void SetUp()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            necklace = Object.Instantiate(asset);
            pendant = necklace.GetComponentInChildren<MeshFilter>().transform;
            cord = necklace.GetComponentInChildren<SkinnedMeshRenderer>();
            cord.transform.localScale = model == "PC"
                ? new Vector3(.84f, .91f, .76f) : new Vector3(1.24f, 1.09f, 1.31f);
            foreach (string control in new[] { "Width", "Depth", "Rise" })
                cord.SetBlendShapeWeight(cord.sharedMesh.GetBlendShapeIndex(control), model == "PC" ? 65 : 45);

            shirt = new GameObject("Shirt", typeof(MeshRenderer), typeof(MeshFilter));
            shirt.GetComponent<MeshFilter>().sharedMesh = surface = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1),
                    new Vector3(1, -.5f, 1), new Vector3(1, -.5f, -1)
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            fitter = ScriptableObject.CreateInstance<NecklaceFitter>();
            fitter.SelectNecklace(necklace);
            fitter.AddFittingSurface(shirt);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [TearDown]
        public void TearDown()
        {
            if (fitter) Undo.ClearUndo(fitter);
            Object.DestroyImmediate(fitter);
            Object.DestroyImmediate(surface);
            Object.DestroyImmediate(shirt);
            Object.DestroyImmediate(necklace);
        }

        [Test]
        public void ThePendantPullsBothFreeSpansIntoASoftVAtTheOriginalAttachment()
        {
            var attachment = fitter.Landmark(CordLandmark.Front).Value;
            var loaded = fitter.PreviewAutomaticFit().Path;
            for (int i = 0; i < fitter.Pieces.Count; i++)
            {
                if (fitter.Pieces[i].Role != PieceRole.Pendant) continue;
                fitter.SelectPiece(i);
                fitter.AssignRole(PieceRole.Ignore);
            }
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var plain = fitter.PreviewAutomaticFit().Path;
            Assert.That(Vector3.Distance(loaded[0], attachment), Is.LessThan(.0001f));
            Assert.That(Vector3.Distance(plain[0], attachment), Is.LessThan(.0001f));
            // At the same lateral distance, the loaded spans rise toward
            // their shoulders earlier than the rounded bottom of a plain U.
            foreach (int index in new[] { 3, loaded.Count - 3 })
            {
                Assert.That(loaded[index].x, Is.EqualTo(plain[index].x).Within(.0001f));
                Assert.That(loaded[index].y, Is.GreaterThan(plain[index].y + .005f));
            }
        }

        [Test]
        public void AStaticPendantAndEveryIslandFollowTheAttachmentWithoutChangingTheSource()
        {
            var rest = pendant.localToWorldMatrix;
            var mesh = pendant.GetComponent<MeshFilter>().sharedMesh;
            using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
            using var source = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
            data[0].GetVertices(source);
            var world = source.ToArray().Select(pendant.TransformPoint).ToArray();
            var front = fitter.Landmark(CordLandmark.Front).Value;
            // A flat chest where the rearmost pendant point needs 10 mm
            // of forward travel to meet a 1 mm request.
            float z = world.Min(p => p.z) + .009f;
            surface.vertices = new[]
            {
                new Vector3(-.2f, -.2f, z), new Vector3(.2f, -.2f, z),
                new Vector3(.2f, .2f, z), new Vector3(-.2f, .2f, z)
            };
            fitter.SetFrontDrop(20);
            var fit = fitter.PreviewAutomaticFit();
            var expected = new Vector3(0, -.020f, .010f);
            Assert.That(Vector3.Distance(fit.Path[0], front + expected), Is.LessThan(.0001f));
            Assert.That(fit.Pendant.SourceIndices, Is.EquivalentTo(Enumerable.Range(0, world.Length)));
            for (int i = 0; i < world.Length; i++)
            {
                var original = world[fit.Pendant.SourceIndices[i]];
                Assert.That(Vector3.Distance(fit.Pendant.Vertices[i], original + expected), Is.LessThan(.0001f));
            }
            Assert.That(fit.Pendant.Clearance.MeasuredMm, Is.InRange(1, 1.01));
            Assert.That(fit.Pendant.Clearance.Passes, Is.True);
            Assert.That(pendant.localToWorldMatrix, Is.EqualTo(rest));
            Assert.That(pendant.GetComponents<MonoBehaviour>(), Is.Empty);
        }

        [Test]
        public void AFixedAttachmentReportsThePendantsOwnShortfallAndCanRestoreInheritance()
        {
            var attachment = fitter.Landmark(CordLandmark.Front).Value;
            var low = fitter.PreviewAutomaticFit().Pendant.Vertices.Min(p => p.y);
            // No amount of forward motion clears this horizontal shelf.
            shirt.transform.position = Vector3.up * (low - .0004f + .5f);
            fitter.SetCordClearance(-.5f);
            var inherited = fitter.PreviewAutomaticFit();
            Assert.That(inherited.Pendant.Clearance.RequestedMm, Is.EqualTo(-.5f));
            Assert.That(inherited.Pendant.Clearance.Passes, Is.True);

            fitter.SetPendantClearance(1);
            var overridden = fitter.PreviewAutomaticFit();
            Assert.That(overridden.RequestedClearanceMm, Is.EqualTo(-.5f));
            Assert.That(overridden.Pendant.Clearance.RequestedMm, Is.EqualTo(1));
            Assert.That(overridden.Pendant.Clearance.Label, Does.Contain("+0.4 mm").And.Contain("0.6 mm short"));
            Assert.That(overridden.Pendant.Clearance.ShortfallMm, Is.EqualTo(.6).Within(.0001));
            Assert.That(overridden.Pendant.Clearance.Passes, Is.False);
            Assert.That(overridden.Pendant.Vertices, Is.EqualTo(inherited.Pendant.Vertices));
            Assert.That(Vector3.Distance(overridden.Path[0], attachment), Is.LessThan(.0001f));

            fitter.SetCordClearance(-1);
            Assert.That(fitter.PreviewAutomaticFit().Pendant.Clearance.RequestedMm, Is.EqualTo(1));
            fitter.SetPendantClearance(null);
            Assert.That(fitter.PreviewAutomaticFit().Pendant.Clearance.RequestedMm, Is.EqualTo(-1));
            Undo.PerformUndo();
            Assert.That(fitter.PreviewAutomaticFit().Pendant.Clearance.RequestedMm, Is.EqualTo(1));
        }
    }
}
