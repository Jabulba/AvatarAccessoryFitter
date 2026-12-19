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

        [TestCase(false)]
        [TestCase(true)]
        public void PreserveSwingAxisPivotAndSettingsAsTheAttachmentMoves(bool customize)
        {
            string package = model == "PC" ? "Pro" : "Mobile";
            string path = $"Assets/Jabulba Gankyil Split {package}/Jabulba Necklace.prefab";
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset)
            {
                Object.DestroyImmediate(necklace);
                necklace = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                pendant = necklace.transform.Find("Pendant/Swing");
                cord = necklace.GetComponentInChildren<SkinnedMeshRenderer>();
            }
            else
            {
                // Reproduce the stock pivot hierarchy from the two FBX nodes
                // when running in a project without the VRChat SDK.
                var control = new GameObject("Pendant").transform;
                control.SetParent(necklace.transform, false);
                control.localPosition = new Vector3(0, .03061f, 0);
                pendant.name = "Swing";
                pendant.SetParent(control, false);
                pendant.localPosition = Vector3.zero;
                pendant.localRotation = Quaternion.identity;
                pendant.localScale = Vector3.one;
                cord.transform.localRotation = Quaternion.identity;
                cord.transform.localPosition = control.localPosition;
            }
            var driver = pendant.GetComponents<MonoBehaviour>().FirstOrDefault(b => b && b.GetType().Name == "VRCPhysBone");
            string settings = null;
            if (asset)
            {
                Assert.That(driver, Is.Not.Null, "Install the VRChat SDK for the shipped prefab.");
                var bone = new SerializedObject(driver);
                Assert.That(bone.FindProperty("maxAngleX").floatValue, Is.EqualTo(12));
                Assert.That(bone.FindProperty("limitRotation").vector3Value, Is.EqualTo(Vector3.zero));
                Assert.That(bone.FindProperty("rootTransform").objectReferenceValue, Is.EqualTo(pendant));
                settings = EditorJsonUtility.ToJson(driver);
            }

            fitter.SelectNecklace(necklace);
            fitter.AddFittingSurface(shirt);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var rest = fitter.PreviewAutomaticFit();
            if (customize)
            {
                pendant.parent.localScale = Vector3.one * 1.25f;
                pendant.localPosition = new Vector3(.0001f, -.0004f, .0002f);
                pendant.localRotation = Quaternion.Euler(3, 1, -2);
            }

            var pivot = pendant.localToWorldMatrix;
            var mesh = pendant.GetComponent<MeshFilter>().sharedMesh;
            using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
            using var vertices = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
            data[0].GetVertices(vertices);
            var local = vertices.ToArray();
            var current = fitter.PreviewAutomaticFit();
            if (customize)
                Assert.That(current.Pendant.Vertices, Is.Not.EqualTo(rest.Pendant.Vertices));
            else
                Assert.That((local.Max(v => v.x) - local.Min(v => v.x)) * 1000,
                    Is.EqualTo(model == "PC" ? 54 : 53.849).Within(.01));

            var source = fitter.Landmark(CordLandmark.Front).Value;
            float z = local.Min(p => pendant.TransformPoint(p).z) + .009f;
            surface.vertices = new[]
            {
                new Vector3(-.2f, -.2f, z), new Vector3(.2f, -.2f, z),
                new Vector3(.2f, .2f, z), new Vector3(-.2f, .2f, z)
            };
            fitter.SetFrontDrop(20);
            var expected = new Vector3(0, -.020f, .010f);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(Vector3.Distance(fit.Path[0], source + expected), Is.LessThan(.0001f));
            var fixedCord = fit.Vertices.ToArray();
            var target = fit.Pendant.RendererToWorld;
            Assert.That(Vector3.Distance(target.MultiplyPoint3x4(Vector3.zero), pendant.position + expected),
                Is.LessThan(.0001f));
            foreach (float angle in new[] { -12f, 0f, 12f })
            {
                var rotation = Quaternion.AngleAxis(angle, Vector3.forward);
                CheckThreading(fit, Matrix4x4.Rotate(Quaternion.Inverse(rotation)) * target.inverse);
                for (int i = 0; i < fit.Pendant.SourceIndices.Count; i++)
                {
                    var point = rotation * local[fit.Pendant.SourceIndices[i]];
                    var actual = angle == 0 ? fit.Pendant.Vertices[i] : target.MultiplyPoint3x4(point);
                    Assert.That(Vector3.Distance(actual, pivot.MultiplyPoint3x4(point) + expected), Is.LessThan(.0001f));
                }
            }
            Assert.That(fitter.PreviewAutomaticFit().Vertices, Is.EqualTo(fixedCord));
            Assert.That(pendant.localToWorldMatrix, Is.EqualTo(pivot));
            if (asset) Assert.That(EditorJsonUtility.ToJson(driver), Is.EqualTo(settings));
        }

        static void CheckThreading(CordFitPreview fit, Matrix4x4 toLoop)
        {
            // In the shipped meshes the loop is under 1.6 mm wide along
            // the cord and the inner wall clears a 2.65 mm radius. Slice
            // the actual triangles at its center and both sides during swing.
            var cord = fit.Vertices.Select(toLoop.MultiplyPoint3x4).ToArray();
            foreach (float x in new[] { -.0008f, 0f, .0008f })
            {
                int crossings = 0;
                for (int face = 0; face < fit.Triangles.Count; face += 3)
                for (int i = 0; i < 3; i++)
                {
                    var a = cord[fit.Triangles[face + i]];
                    var b = cord[fit.Triangles[face + (i + 1) % 3]];
                    if ((a.x < x) == (b.x < x)) continue;
                    var cut = Vector3.Lerp(a, b, (x - a.x) / (b.x - a.x));
                    if (cut.sqrMagnitude > .01f * .01f) continue;
                    crossings++;
                    Assert.That(new Vector2(cut.y, cut.z).magnitude, Is.LessThan(.00265f));
                }
                Assert.That(crossings, Is.Positive, "Cord must pass through the hanging loop.");
            }
        }
    }
}
