using System.Collections.Generic;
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
        public void AnOffCenterHangingLoopSuggestsTheThreadedSectionAndAllowsManualCorrection()
        {
            var original = fitter.CordPath.ToArray();
            var eye = original[1];
            pendant.position = eye;
            fitter.SelectNecklace(necklace);
            Assert.That(Vector3.Distance(fitter.Landmark(CordLandmark.Front).Value, eye), Is.LessThan(.0001f));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var preview = fitter.PreviewAutomaticFit();
            Assert.That(Vector3.Distance(preview.Path[0], eye), Is.LessThan(.0001f));
            Assert.That(Vector3.Distance(preview.Pendant.RendererToWorld.MultiplyPoint3x4(Vector3.zero), eye),
                Is.LessThan(.0001f));
            fitter.Mark(CordLandmark.Front, original[0]);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(Vector3.Distance(fitter.PreviewAutomaticFit().Path[0], original[0]), Is.LessThan(.0001f));

            // A model that faces backwards has its pendant where the back would be.
            pendant.position = eye = original[original.Length / 2];
            fitter.SelectNecklace(necklace);
            Assert.That(Vector3.Distance(fitter.Landmark(CordLandmark.Front).Value, eye), Is.LessThan(.0001f));
            Assert.That(fitter.Landmark(CordLandmark.Back).Value.z, Is.GreaterThan(eye.z));
            Assert.That(fitter.Landmark(CordLandmark.RightShoulder).Value.x, Is.LessThan(fitter.Landmark(CordLandmark.LeftShoulder).Value.x));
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
            Assert.That(fit.SwingPivot, Is.Null);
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

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void PreserveSwingAxisPivotAndSettingsAsTheAttachmentMoves(bool resized, bool offset)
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

            var swing = pendant;
            if (offset)
            {
                // Move the pivot while holding the visible ornament fixed.
                var child = new GameObject("Ornament", typeof(MeshFilter), typeof(MeshRenderer));
                child.GetComponent<MeshFilter>().sharedMesh = swing.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(swing.GetComponent<MeshRenderer>());
                Object.DestroyImmediate(swing.GetComponent<MeshFilter>());
                pendant = child.transform;
                pendant.SetParent(swing, false);
                swing.localPosition = new Vector3(.0001f, -.0004f, .0002f);
                pendant.localPosition = -swing.localPosition;
                swing.name = asset ? "Hinge" : "swing";
            }
            fitter.SelectNecklace(necklace);
            fitter.AddFittingSurface(shirt);
            for (int i = 0; i < fitter.Pieces.Count; i++)
            {
                if (fitter.Pieces[i].Renderer.transform != pendant) continue;
                fitter.SelectPiece(i);
                fitter.AssignRole(PieceRole.Pendant);
            }
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var rest = fitter.PreviewAutomaticFit();
            if (resized) swing.parent.localScale = Vector3.one * 1.25f;
            var pivot = swing.localToWorldMatrix;
            var mesh = pendant.GetComponent<MeshFilter>().sharedMesh;
            using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
            using var vertices = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
            data[0].GetVertices(vertices);
            var local = vertices.ToArray();
            var current = fitter.PreviewAutomaticFit();
            if (resized)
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
            Assert.That(fit.SwingPivot, Is.SameAs(swing));
            var target = fit.SwingPivotToWorld.Value;
            Assert.That(Vector3.Distance(target.MultiplyPoint3x4(Vector3.zero), swing.position + expected),
                Is.LessThan(.0001f));
            fitter.SetShoulderLift(CordLandmark.RightShoulder, .3f);
            var edited = fitter.PreviewEditedFit();
            Assert.That(edited.Path, Is.Not.EqualTo(fit.Path));
            Assert.That(edited.SwingPivotToWorld, Is.EqualTo(fit.SwingPivotToWorld));
            Assert.That(edited.Pendant.Vertices, Is.EqualTo(fit.Pendant.Vertices));

            var restRotation = swing.localRotation;
            var offsetMatrix = swing.worldToLocalMatrix * pendant.localToWorldMatrix;
            var fixedCord = CaptureCord();
            foreach (float angle in new[] { -12f, 0f, 12f })
            {
                var rotation = Quaternion.AngleAxis(angle, Vector3.forward);
                swing.localRotation = restRotation * rotation;
                var posed = target * Matrix4x4.Rotate(rotation) * offsetMatrix;
                CheckThreading(fit, local, posed.inverse, angle);
                for (int i = 0; i < fit.Pendant.SourceIndices.Count; i++)
                {
                    var point = local[fit.Pendant.SourceIndices[i]];
                    var actual = angle == 0 ? fit.Pendant.Vertices[i] : posed.MultiplyPoint3x4(point);
                    Assert.That(Vector3.Distance(actual, pendant.TransformPoint(point) + expected), Is.LessThan(.0001f));
                }
                Assert.That(CaptureCord(), Is.EqualTo(fixedCord));
            }
            swing.localRotation = restRotation;
            Assert.That(swing.localToWorldMatrix, Is.EqualTo(pivot));
            if (asset) Assert.That(EditorJsonUtility.ToJson(driver), Is.EqualTo(settings));
        }

        Vector3[] CaptureCord()
        {
            var mesh = new Mesh();
            try
            {
                cord.BakeMesh(mesh, true);
                return mesh.vertices.Select(cord.transform.TransformPoint).ToArray();
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        internal static void CheckThreading(CordFitPreview fit, Vector3[] local, Matrix4x4 toLoop, float angle,
            IReadOnlyList<Vector3> posedCord = null)
        {
            // Work in the authored loop frame in millimeters. At the outer
            // edge of the faceted loop the aperture widens.
            var cord = (posedCord ?? fit.Vertices).Select(p => toLoop.MultiplyPoint3x4(p) * 1000).ToArray();
            var pendant = fit.Pendant.SourceIndices.Select(i => local[i] * 1000).ToArray();
            var walls = Faces(pendant, fit.Pendant.Triangles).ToArray();
            var bounds = new Bounds(pendant[0], Vector3.zero);
            foreach (var point in pendant) bounds.Encapsulate(point);
            int crossings = 0;
            foreach (var face in Faces(cord, fit.Triangles))
            {
                if (!bounds.Intersects(face.Box)) continue;
                Assert.That(walls.Any(wall => wall.Intersects(face)), Is.False,
                    $"Cord contacts the pendant at {angle} degrees.");
                // Test every cut of the front tube by the eye plane. Each
                // must see the eye center without passing through metal.
                for (int j = 0; j < 3; j++)
                {
                    var a = face.Points[j];
                    var b = face.Points[(j + 1) % 3];
                    if (a.x * b.x > 0) continue;
                    var cut = a.x == b.x ? a : Vector3.Lerp(a, b, -a.x / (b.x - a.x));
                    var radius = new Face(Vector3.zero, cut, cut);
                    Assert.That(walls.Any(wall => wall.Intersects(radius)), Is.False,
                        $"Cord section leaves the hanging loop at {angle} degrees.");
                    crossings++;
                }
            }
            Assert.That(crossings, Is.Positive, "Cord must pass through the hanging loop.");
        }

        static IEnumerable<Face> Faces(Vector3[] vertices, IReadOnlyList<int> indices)
        {
            for (int i = 0; i < indices.Count; i += 3)
                yield return new Face(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
        }

        sealed class Face
        {
            internal readonly Vector3[] Points;
            internal readonly Bounds Box;
            readonly Vector3 normal;

            internal Face(Vector3 a, Vector3 b, Vector3 c)
            {
                Points = new[] { a, b, c };
                Box = new Bounds(a, Vector3.zero);
                Box.Encapsulate(b);
                Box.Encapsulate(c);
                normal = Vector3.Cross(b - a, c - a);
            }

            // Separating axes include in-plane edge normals to catch
            // coplanar overlap. A zero-width face represents a radius.
            internal bool Intersects(Face other)
            {
                if (!Box.Intersects(other.Box)) return false;
                bool Apart(Vector3 axis)
                {
                    float min = float.PositiveInfinity, max = float.NegativeInfinity;
                    foreach (var p in Points)
                    foreach (var q in other.Points)
                    {
                        float t = Vector3.Dot(axis, p - q);
                        min = Mathf.Min(min, t);
                        max = Mathf.Max(max, t);
                    }
                    return min > 0 || max < 0;
                }

                if (Apart(normal) || Apart(other.normal)) return false;
                for (int i = 0; i < 3; i++)
                {
                    var edge = Points[(i + 1) % 3] - Points[i];
                    if (Apart(Vector3.Cross(normal, edge))) return false;
                    for (int j = 0; j < 3; j++)
                    {
                        var second = other.Points[(j + 1) % 3] - other.Points[j];
                        if (Apart(Vector3.Cross(other.normal, second)) ||
                            Apart(Vector3.Cross(edge, second))) return false;
                    }
                }
                return true;
            }
        }
    }
}
