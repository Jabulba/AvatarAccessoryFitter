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
        public void ABarrelWeldedAtOneVertexNeedsSeparationInAMeshEditor()
        {
            var barrel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            try
            {
                var cylinder = barrel.GetComponent<MeshFilter>().sharedMesh;
                var vertex = mesh.vertices[24 * 6];
                var points = cylinder.vertices;
                var shared = points[0];
                var offset = mesh.vertexCount;
                mesh.vertices = mesh.vertices.Concat(points.Select(p => vertex +
                    Quaternion.Euler(0, 0, 90) * Vector3.Scale(p - shared, new Vector3(.003f, .007f, .003f))))
                    .ToArray();
                mesh.triangles = mesh.triangles.Concat(cylinder.triangles.Select(i => offset + i)).ToArray();
                fitter.SelectNecklace(loop);
                Assert.That(fitter.ConfirmPath(), Is.False);
                Assert.That(fitter.PathProblem, Does.Contain("Separate"));
                Assert.That(fitter.PathProblem, Does.Contain("mesh editor"));
            }
            finally { Object.DestroyImmediate(barrel); }
        }

        [Test]
        public void IgnoreOneDisconnectedDetailOnThePendantRenderer()
        {
            var item = new GameObject("Pendant", typeof(MeshFilter), typeof(MeshRenderer));
            item.transform.SetParent(loop.transform, false);
            var ornament = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up,
                    Vector3.right * 2, Vector3.right * 3, Vector3.right * 2 + Vector3.up }
                    .Select(v => v * .01f).ToArray(),
                triangles = new[] { 0, 1, 2, 3, 4, 5 }
            };
            var detailMesh = new Mesh();
            try
            {
                item.GetComponent<MeshFilter>().sharedMesh = ornament;
                fitter.SelectNecklace(loop);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                bool Pick(float x) => fitter.SelectPiece(new Ray(item.transform.TransformPoint(
                    new Vector3(x, .002f, -.01f)), item.transform.forward));
                Assert.That(Pick(.022f), Is.True);
                fitter.AssignRole(PieceRole.Ignore);
                Assert.That(Pick(.002f), Is.True);
                Assert.That(fitter.Pieces[fitter.SelectedPiece].Role, Is.EqualTo(PieceRole.Pendant));
                Assert.That(Pick(.022f), Is.True);
                Assert.That(fitter.Pieces[fitter.SelectedPiece].Role, Is.EqualTo(PieceRole.Ignore));
                Assert.That(fitter.ConfirmPath(), Is.False);
                Assert.That(fitter.PathProblem, Does.Contain("Ignore").And.Contain("Pendant").And.Contain("Separate"));
                Assert.That(fitter.Pieces[fitter.SelectedPiece].Problem, Is.EqualTo(fitter.PathProblem));

                // Split the picked triangle onto a sibling so it can stay fixed
                // while the other triangle follows the pendant transform.
                var points = ornament.vertices;
                var original = points.Skip(3).Select(item.transform.TransformPoint).ToArray();
                ornament.triangles = new[] { 0, 1, 2 };
                ornament.vertices = points.Take(3).ToArray();
                var detail = new GameObject("Trim", typeof(MeshFilter), typeof(MeshRenderer));
                detail.transform.SetParent(loop.transform, false);
                detailMesh.vertices = points.Skip(3).ToArray();
                detailMesh.triangles = new[] { 0, 1, 2 };
                detail.GetComponent<MeshFilter>().sharedMesh = detailMesh;
                fitter.SelectNecklace(loop);
                Assert.That(Pick(.022f), Is.True);
                Assert.That(fitter.Pieces[fitter.SelectedPiece].Renderer.gameObject, Is.SameAs(detail));
                fitter.AssignRole(PieceRole.Ignore);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                Assert.That(fitter.Pieces[fitter.SelectedPiece].Role, Is.EqualTo(PieceRole.Ignore));
                Assert.That(detail.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(detailMesh));
                Assert.That(detailMesh.vertices.Select(detail.transform.TransformPoint), Is.EqualTo(original));
                Assert.That(Pick(.002f), Is.True);
                Assert.That(fitter.Pieces[fitter.SelectedPiece].Role, Is.EqualTo(PieceRole.Pendant));
            }
            finally
            {
                Object.DestroyImmediate(detailMesh);
                Object.DestroyImmediate(ornament);
            }
        }

        [Test]
        public void ADetailNeedsACompatibleRoleAndCanBeIgnoredWithoutChangingTheNecklace()
        {
            foreach (string name in new[] { "Clasp", "Pendant" })
            {
                var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
                piece.name = name;
                piece.transform.SetParent(loop.transform, false);
                piece.transform.localScale = Vector3.one * .003f;
            }
            var detail = GameObject.CreatePrimitive(PrimitiveType.Cube);
            detail.transform.SetParent(loop.transform);
            detail.transform.localPosition = Vector3.left * .03f;
            detail.transform.localScale = Vector3.one * .002f;
            var before = detail.transform.localToWorldMatrix;
            var mesh = detail.GetComponent<MeshFilter>().sharedMesh;
            fitter.SelectNecklace(loop);
            var path = fitter.CordPath.ToArray();
            fitter.SelectPiece(Enumerable.Range(0, fitter.Pieces.Count)
                .Single(i => fitter.Pieces[i].Renderer.gameObject == detail));
            foreach (var role in new[] { PieceRole.Unknown, PieceRole.Clasp, PieceRole.Pendant, PieceRole.Cord })
            {
                if (role != PieceRole.Unknown) fitter.AssignRole(role);
                Assert.That(fitter.ConfirmPath(), Is.False);
                Assert.That(fitter.PathProblem, Does.Contain(role.ToString()));
                Assert.That(fitter.Pieces[fitter.SelectedPiece].Problem, Is.Not.Empty);
            }
            fitter.AssignRole(PieceRole.Ignore);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.CordPath, Is.EqualTo(path));
            Assert.That(detail.transform.localToWorldMatrix, Is.EqualTo(before));
            Assert.That(detail.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
        }

        [TestCase(false, PieceRole.Clasp)]
        [TestCase(true, PieceRole.Pendant)]
        public void AnExtraStrandCannotBeCalledARigidPart(bool open, PieceRole role)
        {
            var extra = Object.Instantiate(loop, loop.transform);
            extra.transform.localScale = Vector3.one * .35f;
            var second = PlainLoop();
            try
            {
                if (open) second.triangles = second.triangles.Take(46 * 36).ToArray();
                extra.GetComponent<MeshFilter>().sharedMesh = second;
                fitter.SelectNecklace(loop);
                fitter.SelectPiece(1);
                fitter.AssignRole(role);
                Assert.That(fitter.ConfirmPath(), Is.False, fitter.PathProblem);
                Assert.That(fitter.PathProblem, Does.Contain("strand"));
                fitter.AssignRole(PieceRole.Ignore);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            }
            finally { Object.DestroyImmediate(second); }
        }

        [TestCase(48, true, 3)]
        [TestCase(48, true, 4)]
        [TestCase(48, true, 6)]
        [TestCase(640, true, 4)]
        [TestCase(640, false, 6)]
        [TestCase(64, false, 6)]
        public void PhysicalEndsSurviveDenseSamplingOrEndCaps(int rings, bool capped, int sides)
        {
            Object.DestroyImmediate(mesh);
            mesh = PlainLoop(rings, sides);
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
            int back = rings / 2;
            int left = back - rings / 48, right = back + rings / 48;
            var triangles = WithoutBackSpans(mesh, rings, sides).ToList();
            if (capped)
            {
                // Flat disks triangulated from the first vertex on each rim.
                for (int i = 1; i < sides - 1; ++i)
                {
                    triangles.AddRange(new[] { left * sides, left * sides + i + 1, left * sides + i });
                    triangles.AddRange(new[] { right * sides, right * sides + i, right * sides + i + 1 });
                }
            }
            if (rings == 64)
            {
                // Subdivide just one face. The two rims and tube walls are unchanged.
                int a = triangles[0], b = triangles[1], c = triangles[2], v = mesh.vertexCount;
                var vertices = mesh.vertices;
                mesh.vertices = vertices.Append((vertices[a] + vertices[b] + vertices[c]) / 3).ToArray();
                triangles.RemoveRange(0, 3);
                triangles.AddRange(new[] { a, b, v, b, c, v, c, a, v });
            }
            mesh.triangles = triangles.ToArray();
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(loop.transform, false);
            clasp.transform.localPosition = Vector3.back * .08f;
            clasp.transform.localScale = new Vector3(.024f, .005f, .005f);
            fitter.SelectNecklace(loop);
            Assert.That(fitter.OpenCord, Is.True, fitter.PathProblem);
            if (!fitter.CordPath.Any()) MarkCircle(.08f);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            foreach (var end in new[] { fitter.CordPath[0], fitter.CordPath[^1] })
            {
                var p = loop.transform.InverseTransformPoint(end);
                float angle = 2 * Mathf.PI * (rings / 48) / rings;
                Assert.That(Mathf.Abs(p.x), Is.EqualTo(.08f * Mathf.Sin(angle)).Within(.0001f));
                Assert.That(p.z, Is.EqualTo(-.08f * Mathf.Cos(angle)).Within(.0001f));
            }
        }

        [Test]
        public void TheSameBoreMustSurroundBothEnds()
        {
            mesh.triangles = WithoutBackSpans(mesh);
            var barrel = new GameObject("Clasp", typeof(MeshFilter), typeof(MeshRenderer));
            barrel.transform.SetParent(loop.transform, false);
            barrel.transform.localPosition = Vector3.back * .079316f;
            // Two open ends along X, inside a hollow rectangular sleeve with a 4 mm bore.
            var sleeve = PlainLoop(8, 4);
            try
            {
                var vertices = sleeve.vertices;
                for (int ring = 0; ring < 8; ring++)
                {
                    var radial = Quaternion.AngleAxis(ring * 45, Vector3.right) * Vector3.up;
                    for (int side = 0; side < 4; side++)
                        vertices[ring * 4 + side] = radial * (side < 2 ? .002f : .003f) +
                            Vector3.right * (side == 0 || side == 3 ? -.012f : .012f);
                }
                sleeve.vertices = vertices;
                sleeve.RecalculateBounds();
                barrel.GetComponent<MeshFilter>().sharedMesh = sleeve;
                fitter.SelectNecklace(loop);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                barrel.transform.localPosition += Vector3.right * .01f;
                var other = Object.Instantiate(barrel, loop.transform);
                other.name = "Pendant";
                other.transform.localPosition += Vector3.left * .02f;
                fitter.SelectNecklace(loop);
                Assert.That(fitter.ConfirmPath(), Is.False);
                Assert.That(fitter.PathProblem, Does.Contain("ends"));
            }
            finally { Object.DestroyImmediate(sleeve); }
        }

        [Test]
        public void AToolMustNotPromoteAnExplicitlyIgnoredPiece()
        {
            loop.name = "Ignore";
            fitter.SelectNecklace(loop);
            Assert.That(fitter.Pieces.Single().Role, Is.EqualTo(PieceRole.Ignore));
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("Cord"));
            fitter.AssignRole(PieceRole.Cord);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [Test]
        public void JoinThroughTheClaspKeepsPhysicalEndsAtTheSeparatePendant()
        {
            mesh.triangles = mesh.triangles.Where((_, i) => i / 36 != 47 && i / 36 != 0).ToArray();
            var barrel = AddFastener("Clasp", Vector3.back * .08f);
            AddFastener("Pendant", Vector3.forward * .08f);
            fitter.SelectNecklace(loop);
            Assert.That(fitter.ClaspPath, Is.EqualTo(ClaspPathChoice.Join));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.OpenCord, Is.True);
            Assert.That(fitter.PreviewClaspPath(ClaspPathChoice.Join).Closed, Is.False);
            var points = fitter.CordPath.Select(loop.transform.InverseTransformPoint).ToArray();
            Assert.That(points[0].z, Is.EqualTo(.079316f).Within(.0001f));
            Assert.That(points[^1].z, Is.EqualTo(.079316f).Within(.0001f));
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, barrel.transform.position)), Is.LessThan(.0001f));

            fitter.ChooseClaspPath(ClaspPathChoice.Split);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("continuous tube"));
            var split = fitter.PreviewClaspPath(ClaspPathChoice.Split);
            Assert.That(split.Endpoints.Count(), Is.EqualTo(4));
            Assert.That(split.Segments.Any(segment => Vector3.Distance((segment.start + segment.end) * .5f,
                barrel.transform.position) < .004f), Is.False);
        }

        GameObject AddFastener(string name, Vector3 position)
        {
            var fastener = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fastener.name = name;
            fastener.transform.SetParent(loop.transform, false);
            fastener.transform.localPosition = position;
            fastener.transform.localScale = new Vector3(.023f, .005f, .005f);
            return fastener;
        }

        [Test]
        public void AFalseJoinAcrossTheClaspGapCanBeReplacedWithAnUndoableSplit()
        {
            mesh.triangles = mesh.triangles.Where((_, i) => i / 36 != 23 && i / 36 != 24).ToArray();
            var barrel = AddFastener("Clasp", Vector3.back * .08f);
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            var expected = new[] { new Vector3(-.010442f, 0, -.079316f), new Vector3(.010442f, 0, -.079316f) };

            WithClaspWindow(window =>
            {
                var review = window.Workflow;
                var transforms = new[] { loop.transform.localToWorldMatrix, barrel.transform.localToWorldMatrix };
                int selected = review.SelectedPiece;
                void CheckEndpoints(CordPathPreview preview)
                {
                    Assert.That(preview.Endpoints.Count(), Is.EqualTo(2));
                    foreach (var point in expected.Select(loop.transform.TransformPoint))
                        Assert.That(preview.Endpoints.Min(end => Vector3.Distance(point, end)), Is.LessThan(.0001f));
                }

                review.ChooseClaspPath(ClaspPathChoice.Join);
                Assert.That(review.ConfirmPath(), Is.False);
                Assert.That(review.PathProblem, Does.Contain("gap"));
                Assert.That(window.InspectClasp().Join.Closed, Is.True);
                review.ChooseClaspPath(ClaspPathChoice.Split);
                Assert.That(review.ConfirmPath(), Is.True, review.PathProblem);
                foreach (ClaspVisibility visibility in new[] { ClaspVisibility.Solid, ClaspVisibility.XRay })
                foreach (bool showPath in new[] { false, true })
                foreach (bool explode in new[] { false, true })
                {
                    window.SetClaspView(visibility, showPath, explode);
                    var preview = window.InspectClasp();
                    Assert.That(preview.Choice, Is.EqualTo(ClaspPathChoice.Split));
                    Assert.That(preview.Path.Endpoints.Count(), Is.EqualTo(showPath ? 2 : 0));
                    CheckEndpoints(preview.Split);
                    Assert.That(preview.Barrel.Role, Is.EqualTo(PieceRole.Clasp));
                    Assert.That(preview.Tube.Role, Is.EqualTo(PieceRole.Cord));
                    Assert.That(review.SelectedPiece, Is.EqualTo(selected));
                    Assert.That(new[] { loop.transform.localToWorldMatrix, barrel.transform.localToWorldMatrix }, Is.EqualTo(transforms));
                    Assert.That(mesh.vertices, Is.EqualTo(vertices));
                    Assert.That(mesh.triangles, Is.EqualTo(triangles));
                }

                Undo.PerformUndo();
                Assert.That(review.ClaspPath, Is.EqualTo(ClaspPathChoice.Join));
                Assert.That(review.ConfirmPath(), Is.False);
                Undo.PerformRedo();
                Assert.That(review.ClaspPath, Is.EqualTo(ClaspPathChoice.Split));
                Assert.That(review.ConfirmPath(), Is.True, review.PathProblem);
                CheckEndpoints(window.InspectClasp().Split);
            });
        }

        [Test]
        public void IgnoringClaspsInspectsAnyRemainingClaspAndRestoresTheScenePathWhenNoneRemain()
        {
            var first = AddFastener("Clasp", Vector3.back * .08f);
            var second = AddFastener("Clasp", Vector3.forward * .08f);
            WithClaspWindow(window =>
            {
                var review = window.Workflow;
                var pieces = review.Pieces.ToList();
                review.SelectPiece(pieces.FindIndex(p => p.Renderer.gameObject == second));
                review.AssignRole(PieceRole.Ignore);
                review.AssignRole(PieceRole.Clasp);
                review.AssignRole(PieceRole.Ignore);
                window.SetClaspView(ClaspVisibility.XRay, false, true);
                Assert.That(window.InspectClasp().Barrel.Renderer.gameObject, Is.SameAs(first));
                Assert.That(window.VisibleSceneCordPath.Points, Is.Empty);
                review.SelectPiece(pieces.FindIndex(p => p.Renderer.gameObject == first));
                review.AssignRole(PieceRole.Ignore);
                Assert.That(window.InspectClasp().Barrel, Is.Null);
                Assert.That(window.InspectClasp().BarrelOffset, Is.EqualTo(Vector3.zero));
                Assert.That(window.VisibleSceneCordPath.Points, Is.EqualTo(review.CordPath));
                Assert.That(window.VisibleSceneCordPath.Closed, Is.True);
            });
        }

        [Test]
        public void MakingTheFormerClaspTheNewCordRestoresItsScenePath()
        {
            var second = Object.Instantiate(loop, loop.transform);
            second.transform.localPosition = Vector3.up * .01f;
            second.transform.localScale = Vector3.one * .9f;
            WithClaspWindow(window =>
            {
                var review = window.Workflow;
                var pieces = review.Pieces.ToList();
                int first = pieces.FindIndex(p => p.Renderer.gameObject == loop);
                review.SelectPiece(pieces.FindIndex(p => p.Renderer.gameObject == second));
                review.AssignRole(PieceRole.Clasp);
                window.SetClaspView(ClaspVisibility.XRay, false, true);
                Assert.That(window.VisibleSceneCordPath.Points, Is.Empty);
                review.AssignRole(PieceRole.Cord);
                review.SelectPiece(first);
                review.AssignRole(PieceRole.Ignore);
                Assert.That(window.InspectClasp().Barrel, Is.Null);
                Assert.That(window.VisibleSceneCordPath.Points, Is.EqualTo(review.CordPath));
                Assert.That(window.VisibleSceneCordPath.Closed, Is.True);
                Assert.That(review.ConfirmPath(), Is.True, review.PathProblem);
            });
        }

        void WithClaspWindow(System.Action<NecklaceFitterWindow> exercise)
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                window.Workflow.SelectNecklace(loop);
                exercise(window);
            }
            finally
            {
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
            }
        }

        [TestCase(PieceRole.Clasp)]
        [TestCase(PieceRole.Pendant)]
        public void AnOpenTubeNeedsBothEndsAtTheSameRigidPiece(PieceRole role)
        {
            // Remove the two spans around the back. Both rims sit inside the fastener.
            mesh.triangles = WithoutBackSpans(mesh);
            var fastener = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fastener.transform.SetParent(loop.transform);
            fastener.transform.localPosition = Vector3.back * .08f;
            fastener.transform.localScale = new Vector3(.023f, .005f, .005f);
            fitter.SelectNecklace(loop);
            fitter.SelectPiece(1);
            fitter.AssignRole(PieceRole.Ignore);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("ends"));
            fitter.AssignRole(role);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var path = fitter.CordPath;
            Assert.That(path.Count, Is.EqualTo(47));
            foreach (var end in new[] { path[0], path[^1] })
            {
                var point = loop.transform.InverseTransformPoint(end);
                Assert.That(Mathf.Abs(point.x), Is.EqualTo(.010442f).Within(.0001f));
                Assert.That(point.z, Is.EqualTo(-.079316f).Within(.0001f));
            }
            fastener.transform.localPosition += Vector3.right * .01f;
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("ends"));
        }

        [Test]
        public void ChoosingASingleStrandTracesTheNewCordAndRejectsAnIncompatibleClasp()
        {
            var second = Object.Instantiate(loop, loop.transform);
            second.transform.localPosition = Vector3.up * .01f;
            second.transform.localScale = Vector3.one * .9f;
            fitter.SelectNecklace(loop);
            Assert.That(fitter.ConfirmPath(), Is.False);
            fitter.SelectPiece(1);
            fitter.AssignRole(PieceRole.Cord);
            Assert.That(fitter.PathProblem, Does.Contain("strand"));
            fitter.SelectPiece(0);
            fitter.AssignRole(PieceRole.Clasp);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.Pieces[0].Problem, Does.Contain("Clasp"));
            fitter.AssignRole(PieceRole.Ignore);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.CordRenderer.gameObject, Is.SameAs(second));
            Assert.That(fitter.CordPath[0].y, Is.EqualTo(second.transform.position.y).Within(.0001f));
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
        public void RestoreSuggestedPathRemovesBadGuidesAndUndoRecoversTheProblemSpot()
        {
            fitter.SelectNecklace(loop);
            var original = fitter.CordPath.ToArray();
            fitter.Mark(CordLandmark.Front, original[1]);
            fitter.AddGuide(original[5] + Vector3.up * .005f);
            Assert.That(fitter.ConfirmPath(), Is.False);
            var spot = fitter.PathProblemPoint;
            Assert.That(spot, Is.Not.Null);
            Assert.That(Vector3.Distance(spot.Value, original[5]), Is.LessThan(.015f));

            fitter.RestoreSuggestedPath();
            Assert.That(fitter.CordPath, Is.EqualTo(original));
            Assert.That(fitter.PathConfirmed, Is.False);
            Assert.That(fitter.PathProblemPoint, Is.Null);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Undo.PerformUndo();
            Assert.That(fitter.PathProblemPoint, Is.EqualTo(spot));
            Assert.That(fitter.ConfirmPath(), Is.False);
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
                fitter.SetFollowDetectedCord(false);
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
                Assert.That(fitter.PathProblemPoint, Is.Not.Null);
                fitter.SetFollowDetectedCord(true);
                Assert.That(fitter.PathProblem, Is.Null);
                Assert.That(fitter.PathProblemPoint, Is.Null);
                CheckPreview(.004f);
                Undo.PerformUndo();
                Assert.That(fitter.PathProblemPoint, Is.Not.Null);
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
            Assert.That(fitter.HasDetectedCord, Is.False);
            fitter.SetFollowDetectedCord(true);
            Assert.That(fitter.FollowDetectedCord, Is.False);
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

        [Test]
        public void AManualLoopFourMillimetersInsideTheNeckOpeningMissesTheCord()
        {
            Object.DestroyImmediate(mesh);
            mesh = PlainLoop(640);
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
            fitter.SelectNecklace(loop);
            MarkCircle(.076f);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("guide"));
        }

        void MarkCircle(float radius)
        {
            Vector3 center = loop.transform.position;
            fitter.Mark(CordLandmark.Front, center + radius * Vector3.forward);
            fitter.Mark(CordLandmark.Back, center + radius * Vector3.back);
            fitter.Mark(CordLandmark.RightShoulder, center + radius * Vector3.right);
            fitter.Mark(CordLandmark.LeftShoulder, center + radius * Vector3.left);
        }

        [Test]
        public void SparseTriangleSpansSupportAManuallyTracedCenterline()
        {
            Object.DestroyImmediate(mesh);
            mesh = PlainLoop(49);
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                int ring = i / 6;
                float angle = ring == 0 ? 0 : ring == 1 ? .5f : (ring - 1) * 7.5f;
                vertices[i] = Quaternion.AngleAxis(angle - 360f * ring / 49, Vector3.up) * vertices[i];
            }
            mesh.vertices = vertices;
            fitter.SelectNecklace(loop);
            Assert.That(fitter.CordPath, Is.Empty);
            MarkCircle(.08f);
            AssertSingleCircuit();
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [Test]
        public void ExtraVerticesOnOneSideDoNotPullThePathAwayFromTheCenter()
        {
            Object.DestroyImmediate(mesh);
            const int sides = 32;
            mesh = PlainLoop(48, sides);
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; ++i)
            {
                int side = i % sides;
                float degrees = side < 24 ? 2.5f * side : 60 + 37.5f * (side - 24);
                float t = degrees * Mathf.Deg2Rad;
                Vector3 radial = Quaternion.AngleAxis(7.5f * (i / sides), Vector3.up) * Vector3.forward;
                vertices[i] = radial * (.08f + .001f * Mathf.Cos(t)) + Vector3.up * (.001f * Mathf.Sin(t));
            }
            mesh.vertices = vertices;
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
            fitter.SelectNecklace(loop);
            Assert.That(fitter.CordPath, Is.Not.Empty);
            AssertSingleCircuit();
            Assert.That(fitter.CordPath.Max(p => Mathf.Abs(p.y - loop.transform.position.y)), Is.LessThan(.0001f));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [Test]
        public void AGuideRepairsTheInitialProposalAtAFlutedSectionAndUndoRestoresTheWarning()
        {
            // A patch of shallow fluting along the upper edge lengthens that
            // part of the contour. The tube still surrounds the same circle.
            Object.DestroyImmediate(mesh);
            const int sides = 96;
            mesh = PlainLoop(48, sides);
            var vertices = mesh.vertices;
            Vector3 radial = (Vector3.forward + Vector3.right).normalized;
            for (int side = 0; side < sides; side++)
            {
                float t = (side < 80 ? 75 + 30f * side / 80 : 105 + 330f * (side - 80) / 16) * Mathf.Deg2Rad;
                for (int ring = 0; ring < 48; ring++)
                {
                    Vector3 axis = Quaternion.AngleAxis(7.5f * ring, Vector3.up) * Vector3.forward;
                    float r = ring == 6 && side < 80 && side % 2 != 0 ? .00075f : .001f;
                    vertices[ring * sides + side] = axis * (.08f + r * Mathf.Cos(t)) + Vector3.up * (r * Mathf.Sin(t));
                }
            }
            mesh.vertices = vertices;
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
            fitter.SelectNecklace(loop);
            var center = loop.transform.position + .08f * radial;
            float Miss() => fitter.CordPath.Min(p => Vector3.Distance(p, center));
            Assert.That(fitter.CordPath, Is.Not.Empty);
            Assert.That(Miss(), Is.GreaterThan(.0005f));
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("guide"));
            fitter.AddGuide(center);
            Assert.That(Miss(), Is.LessThan(.0001f));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Undo.PerformUndo();
            Assert.That(Miss(), Is.GreaterThan(.0005f));
            Assert.That(fitter.PathProblem, Does.Contain("guide"));
            Assert.That(fitter.ConfirmPath(), Is.False);
        }

        [Test]
        public void ALocalCircleInsideOneSectionCannotStandInForTheWholeCord()
        {
            fitter.SelectNecklace(loop);
            fitter.ClearPath();
            fitter.SetFollowDetectedCord(false);
            Vector3 front = loop.transform.position + .08f * Vector3.forward;
            const float radius = .00015f;
            fitter.Mark(CordLandmark.Front, front + radius * Vector3.forward);
            fitter.Mark(CordLandmark.RightShoulder, front + radius * Vector3.up);
            fitter.Mark(CordLandmark.Back, front + radius * Vector3.back);
            fitter.Mark(CordLandmark.LeftShoulder, front + radius * Vector3.down);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("whole cord"));
        }

        [TestCase(.005f)]
        [TestCase(-.005f)]
        public void AGuideBesideTheFrontKeepsItsDistinctPosition(float fraction)
        {
            fitter.SelectNecklace(loop);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var path = fitter.CordPath;
            var front = path[0];
            var guide = Vector3.Lerp(front, fraction > 0 ? path[1] : path[^1], Mathf.Abs(fraction));
            fitter.AddGuide(guide);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, front)), Is.LessThan(.000001f));
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, guide)), Is.LessThan(.000001f));
            AssertSingleCircuit();
        }

        [Test]
        public void UnequalSampleSpacingOnEitherSideOfACornerKeepsTheCenteredPathValid()
        {
            // A 2 mm square tube with miters. One extra ring splits the long
            // bottom edge into 10 and 70 mm spans without changing any walls.
            var centers = new[]
            {
                new Vector3(-40, 0, -20), new Vector3(-30, 0, -20), new Vector3(40, 0, -20),
                new Vector3(40, 0, 20), new Vector3(-40, 0, 20)
            };
            Object.DestroyImmediate(mesh);
            mesh = PlainLoop(centers.Length, 4);
            var vertices = mesh.vertices;
            for (int ring = 0; ring < centers.Length; ring++)
            {
                Vector3 center = centers[ring];
                var outward = new Vector3(ring == 1 ? 0 : Mathf.Sign(center.x), 0, Mathf.Sign(center.z));
                vertices[ring * 4] = (center + outward + Vector3.up) * .001f;
                vertices[ring * 4 + 1] = (center - outward + Vector3.up) * .001f;
                vertices[ring * 4 + 2] = (center - outward - Vector3.up) * .001f;
                vertices[ring * 4 + 3] = (center + outward - Vector3.up) * .001f;
            }
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
            fitter.SelectNecklace(loop);
            Assert.That(fitter.CordPath, Is.Not.Empty, fitter.PathProblem);
            foreach (var center in centers)
            {
                var point = loop.transform.TransformPoint(center * .001f);
                Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, point)), Is.LessThan(.0001f));
            }
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [Test]
        public void ClosingSpanCannotLeaveAndReenterTheTubeBetweenCenteredSamples()
        {
            Object.DestroyImmediate(mesh);
            mesh = PlainLoop(256);
            var vertices = mesh.vertices;
            // The final ring is halfway along the closing span. Lift and
            // narrow it so the chord passes under the tube at that point.
            var center = Quaternion.AngleAxis(-360f / 256, Vector3.up) * Vector3.forward * .08f;
            for (int i = vertices.Length - 6; i < vertices.Length; ++i)
                vertices[i] = center + .4f * (vertices[i] - center) + Vector3.up * .00065f;
            mesh.vertices = vertices;
            loop.GetComponent<MeshFilter>().sharedMesh = mesh;
            fitter.SelectNecklace(loop);
            fitter.ClearPath();
            fitter.SetFollowDetectedCord(false);
            MarkCircle(.08f);
            var path = fitter.CordPath;
            Assert.That(path[0].y, Is.EqualTo(loop.transform.position.y).Within(.00001f));
            Assert.That(path[^1].y, Is.EqualTo(loop.transform.position.y).Within(.00001f));
            Vector3 midpoint = loop.transform.InverseTransformPoint((path[0] + path[^1]) * .5f);
            Assert.That(Vector3.Distance(midpoint, center), Is.LessThan(.0001f));
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("guide"));
        }

        [Test]
        public void AGuideNearAnUnmarkedRingCannotReserveThatRingForLaterEdits()
        {
            fitter.SelectNecklace(loop);
            var path = fitter.CordPath;
            var guide = Vector3.Lerp(path[1], path[2], .005f);
            fitter.AddGuide(guide);
            fitter.AddGuide(path[1]);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, path[1])), Is.LessThan(.000001f));
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, guide)), Is.LessThan(.000001f));
        }

        internal static int[] WithoutBackSpans(Mesh mesh, int rings = 48, int sides = 6)
        {
            int back = rings / 2;
            int spansPerSide = rings / 48;
            int indicesPerSpan = 6 * sides;
            return mesh.triangles.Where((_, index) =>
                index / indicesPerSpan < back - spansPerSide ||
                index / indicesPerSpan >= back + spansPerSide).ToArray();
        }

        internal static Mesh PlainLoop(int rings = 48, int sides = 6, float radius = .001f)
        {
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
                    vertices[a] = radial * (.08f + radius * Mathf.Cos(angle))
                        + Vector3.up * (radius * Mathf.Sin(angle));
                    new[] { a, c, b, b, c, d }.CopyTo(triangles, a * 6);
                }
            }
            return new Mesh { vertices = vertices, triangles = triangles };
        }
    }
}
