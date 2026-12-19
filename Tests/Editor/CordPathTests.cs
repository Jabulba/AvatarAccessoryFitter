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
            AssertSingleCircuit();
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
            other.transform.position += Vector3.left;
            var selectedTransform = loop.transform.localToWorldMatrix;
            var otherTransform = other.transform.localToWorldMatrix;
            var triangles = mesh.triangles;
            string asset = AssetDatabase.GenerateUniqueAssetPath("Assets/Plain loop.asset");
            try
            {
                AssetDatabase.CreateAsset(mesh, asset);
                var saved = System.IO.File.ReadAllBytes(asset);
                void CheckPreview(float rise)
                {
                    AssertSingleCircuit();
                    foreach (var point in fitter.CordPath)
                    {
                        Vector3 p = loop.transform.InverseTransformPoint(point);
                        float angle = Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg;
                        float expected = rise * Mathf.Max(0, 1 - Mathf.Abs(angle - 45) / 45);
                        Assert.That(p.y, Is.EqualTo(expected).Within(.0001f), $"Height at {angle} degrees");
                    }
                    Assert.That(loop.transform.localToWorldMatrix, Is.EqualTo(selectedTransform));
                    Assert.That(other.transform.localToWorldMatrix, Is.EqualTo(otherTransform));
                    Assert.That(other.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                    Assert.That(loop.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                    Assert.That(mesh.vertices, Is.EqualTo(vertices));
                    Assert.That(mesh.triangles, Is.EqualTo(triangles));
                    Assert.That(System.IO.File.ReadAllBytes(asset), Is.EqualTo(saved));
                }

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
                // The four-mark proposal misses the 4 mm rise. The path must
                // visibly follow that rise after adding a guide and after Redo.
                CheckPreview(0);
                var guide = center + .08f * (Vector3.forward + Vector3.right).normalized + .004f * Vector3.up;
                fitter.AddGuide(guide);
                Assert.That(fitter.PathProblem, Is.Null);
                Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, guide)), Is.LessThan(.0001f));
                Assert.That(fitter.PathConfirmed, Is.False);
                CheckPreview(.004f);
                Undo.PerformUndo();
                CheckPreview(0);
                Assert.That(fitter.ConfirmPath(), Is.False);
                Assert.That(fitter.PathProblem, Does.Contain("guide"));
                Undo.PerformRedo();
                CheckPreview(.004f);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            }
            finally
            {
                Object.DestroyImmediate(other);
                AssetDatabase.DeleteAsset(asset);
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
            Assert.That(fitter.CordPath, Is.Empty);
            Assert.That(fitter.ConfirmPath(), Is.False);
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
            Vector3 center = loop.transform.position;
            fitter.Mark(CordLandmark.Front, center + .08f * Vector3.forward);
            fitter.Mark(CordLandmark.Back, center + .08f * Vector3.back);
            fitter.Mark(CordLandmark.RightShoulder, center + .08f * Vector3.right);
            fitter.Mark(CordLandmark.LeftShoulder, center + .08f * Vector3.left);
            Assert.That(fitter.CordPath, Is.Not.Empty);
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

        [Test]
        public void MovingTheShoulderAlongAnUnevenlySampledCordStillFollowsTheWholeLoop()
        {
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; ++i)
            {
                int ring = i / 6;
                float angle = ring < 18 ? ring * 5 : 90 + (ring - 18) * 9;
                vertices[i] = Quaternion.AngleAxis(angle - ring * 7.5f, Vector3.up) * vertices[i];
            }
            mesh.vertices = vertices;
            fitter.SelectNecklace(loop);
            var shoulder = loop.transform.position + Vector3.right * .08f;
            fitter.Mark(CordLandmark.RightShoulder, shoulder);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, shoulder)), Is.LessThan(.0001f));
            AssertSingleCircuit();
        }

        void AssertSingleCircuit()
        {
            var path = fitter.CordPath;
            float distance = 0;
            for (int i = 0; i < path.Count; i++)
            {
                var a = path[i] - loop.transform.position;
                var b = path[(i + 1) % path.Count] - loop.transform.position;
                Assert.That(Vector3.Cross(a, b).y, Is.GreaterThan(0), $"Reversal at {i}");
                Assert.That(new Vector2(a.x, a.z).magnitude, Is.EqualTo(.08f).Within(.0001f));
                distance += Vector3.Distance(a, b);
            }
            Assert.That(distance, Is.EqualTo(.16f * Mathf.PI).Within(.001f));
        }

        [Test]
        public void TwoGuidesCannotRetraceTheCordAtTheFront()
        {
            fitter.SelectNecklace(loop);
            var front = fitter.Landmark(CordLandmark.Front).Value;
            fitter.AddGuide(front + Vector3.up * .0001f);
            fitter.AddGuide(front - Vector3.up * .0001f);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("guide"));
        }

        [Test]
        public void AChangeInTubeRadiusKeepsTheTrueCenterlineValid()
        {
            var vertices = mesh.vertices;
            for (int i = 0; i < 60; ++i)
            {
                var center = Quaternion.AngleAxis(7.5f * (i / 6), Vector3.up) * Vector3.forward * .08f;
                vertices[i] += vertices[i] - center;
            }
            mesh.vertices = vertices;
            fitter.SelectNecklace(loop);
            AssertSingleCircuit();
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [Test]
        public void ReplacingOrEditingTheCordMeshRequiresReviewOfTheNewGeometry()
        {
            fitter.SelectNecklace(loop);
            Assert.That(fitter.ConfirmPath(), Is.True);
            var replacement = PlainLoop();
            try
            {
                replacement.vertices = replacement.vertices.Select(p => p + Vector3.up * .03f).ToArray();
                loop.GetComponent<MeshFilter>().sharedMesh = replacement;
                Assert.That(fitter.PathConfirmed, Is.False);
                Assert.That(fitter.CordPath.First().y, Is.EqualTo(loop.transform.position.y + .03f).Within(.0001f));
                Assert.That(fitter.ConfirmPath(), Is.True);
                replacement.triangles = replacement.triangles.Concat(new[] { 0, 1, 8 }).ToArray();
                Assert.That(fitter.PathConfirmed, Is.False);
                Assert.That(fitter.CordPath, Is.Empty);
                Assert.That(fitter.ConfirmPath(), Is.False);
                Assert.That(fitter.PathProblem, Does.Contain("unbranched"));
            }
            finally
            {
                Object.DestroyImmediate(replacement);
            }
        }

        [Test]
        public void OpeningTheFitterReviewsTheSelectedNecklaceBeforeConfirmation()
        {
            var previous = Selection.activeObject;
            NecklaceFitterWindow window = null;
            bool separateWindow = SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null ||
                EditorWindow.HasOpenInstances<NecklaceFitterWindow>();
            try
            {
                Selection.activeGameObject = loop;
                if (separateWindow)
                {
                    // Exercise the menu action without displaying a native window
                    // on a headless runner or replacing a creator's open draft.
                    window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                    window.ReviewSelection();
                }
                else
                {
                    Assert.That(EditorApplication.ExecuteMenuItem("Tools/Avatar Accessory Fitter/Necklace"), Is.True);
                    window = EditorWindow.GetWindow<NecklaceFitterWindow>();
                }
                var review = window.Workflow;
                Assert.That(review.Necklace, Is.SameAs(loop));
                Assert.That(review.PathConfirmed, Is.False);
                Assert.That(review.CordPath, Is.Not.Empty);
                Assert.That(review.ConfirmPath(), Is.True, review.PathProblem);
            }
            finally
            {
                if (separateWindow) Object.DestroyImmediate(window);
                else if (window) window.Close();
                Selection.activeObject = previous;
            }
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
