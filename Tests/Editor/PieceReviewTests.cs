using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class PieceReviewTests
    {
        NecklaceFitter fitter;
        GameObject root;

        [SetUp]
        public void SetUp()
        {
            fitter = ScriptableObject.CreateInstance<NecklaceFitter>();
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearUndo(fitter);
            Object.DestroyImmediate(fitter);
            Object.DestroyImmediate(root);
        }

        SkinnedMeshRenderer Load(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            root = Object.Instantiate(asset);
            var renderer = root.GetComponentInChildren<SkinnedMeshRenderer>();
            Assert.That(renderer.sharedMesh.isReadable, Is.False);
            foreach (string control in new[] { "Width", "Depth", "Rise" })
                Assert.That(renderer.sharedMesh.GetBlendShapeIndex(control), Is.GreaterThanOrEqualTo(0), control);
            return renderer;
        }

        [Test]
        public void AuthoringGroupsKeepTheSwingAssemblyTogetherAndNamedIgnoredGeometryApart()
        {
            Load("Mobile");
            var swing = root.GetComponentInChildren<MeshFilter>().transform;
            var pendant = new GameObject("Pendant").transform;
            pendant.SetParent(root.transform, false);
            swing.SetParent(pendant);
            swing.name = "Swing";
            var other = GameObject.CreatePrimitive(PrimitiveType.Cube);
            other.name = "Ignore";
            other.transform.SetParent(root.transform, false);
            other.transform.localScale = Vector3.one * .002f;
            fitter.SelectNecklace(root);
            Assert.That(fitter.Pieces.Select(p => p.Role).Distinct(), Is.EquivalentTo(new[]
                { PieceRole.Cord, PieceRole.Clasp, PieceRole.Pendant, PieceRole.Ignore }));
            Assert.That(fitter.Pieces.Select(p => p.Color).Distinct().Count(), Is.EqualTo(4));
            Assert.That(fitter.Pieces.First(p => p.Role == PieceRole.Pendant).Renderer.transform, Is.SameAs(swing));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void ReviewingNewSliderValuesKeepsAssignedRolesAndUsesTheNewTube(string model)
        {
            var renderer = Load(model);
            fitter.SelectNecklace(root);
            int barrel = Enumerable.Range(0, fitter.Pieces.Count)
                .Single(i => fitter.Pieces[i].Role == PieceRole.Clasp);
            fitter.SelectPiece(barrel);
            fitter.AssignRole(PieceRole.Ignore);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            renderer.SetBlendShapeWeight(renderer.sharedMesh.GetBlendShapeIndex("Rise"), 100);
            Vector3 expected = renderer.transform.TransformPoint(new Vector3(0, .16839f, -.179f));
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, expected)), Is.LessThan(.0001f));
            Assert.That(fitter.Pieces[barrel].Role, Is.EqualTo(PieceRole.Ignore));
            Assert.That(fitter.SelectedPiece, Is.EqualTo(barrel));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void PickTheBarrelInFrontOfTheCordOrSelectTheTubeLabel(string model)
        {
            var renderer = Load(model);
            root.transform.SetPositionAndRotation(Vector3.one, Quaternion.Euler(15, 65, 4));
            fitter.SelectNecklace(root);
            var tube = fitter.SelectedPiece;
            var ray = new Ray(renderer.transform.TransformPoint(new Vector3(0, .13839f, -.2f)),
                renderer.transform.forward);
            Assert.That(fitter.SelectPiece(ray), Is.True);
            Assert.That(fitter.Pieces[fitter.SelectedPiece].Role, Is.EqualTo(PieceRole.Clasp));
            Assert.That(fitter.Pieces[fitter.SelectedPiece].Color, Is.Not.EqualTo(fitter.Pieces[tube].Color));
            fitter.SelectPiece(tube);
            Assert.That(fitter.Pieces[fitter.SelectedPiece].Role, Is.EqualTo(PieceRole.Cord));
            Assert.That(fitter.SelectPiece(new Ray(Vector3.zero, Vector3.left)), Is.False);
            Assert.That(fitter.SelectedPiece, Is.EqualTo(tube));
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void CorrectingTheBarrelKeepsTheThreadedPathAndTheWholePendant(string model)
        {
            var renderer = Load(model);
            var mesh = renderer.sharedMesh;
            fitter.SelectNecklace(root);
            var path = fitter.CordPath.ToArray();
            var ray = new Ray(renderer.transform.TransformPoint(new Vector3(0, .13839f, -.2f)),
                renderer.transform.forward);
            Assert.That(fitter.SelectPiece(ray), Is.True);
            int barrel = fitter.SelectedPiece;
            fitter.AssignRole(PieceRole.Cord);
            void Check(PieceRole role)
            {
                Assert.That(fitter.SelectedPiece, Is.EqualTo(barrel));
                Assert.That(fitter.Pieces[barrel].Role, Is.EqualTo(role));
                Assert.That(fitter.Pieces[barrel].Renderer, Is.SameAs(renderer));
                var tube = fitter.Pieces.Single(p => p.Renderer == renderer && p != fitter.Pieces[barrel]);
                Assert.That(tube.Role, Is.EqualTo(PieceRole.Cord));
                Assert.That(tube.Vertices.Max(p => p.x), Is.GreaterThan(.080f));
                var ornament = fitter.Pieces.Where(p => p.Renderer != renderer).ToArray();
                Assert.That(ornament.All(p => p.Role == PieceRole.Pendant), Is.True);
                // The disc spans about 54 mm, and the bail surrounds the pivot.
                var points = ornament.SelectMany(p => p.Vertices).ToArray();
                Assert.That(points.Max(p => p.x) - points.Min(p => p.x), Is.EqualTo(.054f).Within(.0002f));
                Assert.That(points.Min(p => p.magnitude), Is.LessThan(.004f));
                Assert.That(fitter.CordPath, Is.EqualTo(path));
                Assert.That(fitter.ConfirmPath(), Is.EqualTo(role == PieceRole.Clasp), fitter.PathProblem);
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
                Assert.That(EditorUtility.IsDirty(mesh), Is.False);
            }
            Check(PieceRole.Cord);
            fitter.AssignRole(PieceRole.Clasp);
            Check(PieceRole.Clasp);
            Undo.PerformUndo();
            Check(PieceRole.Cord);
            Undo.PerformRedo();
            Check(PieceRole.Clasp);
        }

        [TestCase("PC", 60)]
        [TestCase("Mobile", 40)]
        public void TheProposedPathFollowsTheAdjustedTubeThroughTheBarrel(string model, int rings)
        {
            var renderer = Load(model);
            var mesh = renderer.sharedMesh;
            renderer.transform.localScale = new Vector3(.84f, .91f, .76f);
            foreach (string control in new[] { "Width", "Depth", "Rise" })
                renderer.SetBlendShapeWeight(mesh.GetBlendShapeIndex(control), 100);
            fitter.SelectNecklace(root);
            Assert.That(fitter.CordRenderer, Is.EqualTo(renderer));
            Assert.That(fitter.CordPath.Count, Is.EqualTo(rings), fitter.PathProblem);
            // The stock 74.646 mm quarter-turn widens by 20%.
            var shoulder = renderer.transform.InverseTransformPoint(fitter.CordPath[rings / 4]);
            Assert.That(shoulder.x, Is.EqualTo(.089575f).Within(.0001f));
            Vector3 expected = renderer.transform.TransformPoint(new Vector3(0, .16839f, -.214f));
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, expected)), Is.LessThan(.0001f));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void ClaspViewsKeepBothPathsAndPreserveTheLastRoleEdit(string model)
        {
            var renderer = Load(model);
            var mesh = renderer.sharedMesh;
            root.transform.SetPositionAndRotation(Vector3.one, Quaternion.Euler(15, 65, 4));
            renderer.transform.localScale = new Vector3(.84f, .91f, .76f);
            renderer.SetBlendShapeWeight(mesh.GetBlendShapeIndex("Width"), 100);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                var review = window.Workflow;
                review.SelectNecklace(root);
                var tube = review.SelectedPiece;
                var barrelCenter = renderer.transform.TransformPoint(new Vector3(0, .13839f, -.179f));
                Assert.That(review.SelectPiece(new Ray(barrelCenter - renderer.transform.forward * .02f,
                    renderer.transform.forward)), Is.True);
                int barrel = review.SelectedPiece;
                Assert.That(barrel, Is.Not.EqualTo(tube));
                review.AssignRole(PieceRole.Cord);
                review.AssignRole(PieceRole.Clasp);
                Assert.That(window.ClaspView, Is.EqualTo((ClaspVisibility.XRay, true, false)));

                var originalGeometry = review.Pieces.SelectMany(p => p.Vertices.Select(p.Renderer.transform.TransformPoint)).ToArray();
                var joined = review.PreviewClaspPath(ClaspPathChoice.Join).ToArray();
                Assert.That(joined.Min(p => Vector3.Distance(p, barrelCenter)), Is.LessThan(.0001f));
                foreach (ClaspVisibility visibility in new[] { ClaspVisibility.Solid, ClaspVisibility.XRay })
                foreach (bool path in new[] { false, true })
                foreach (bool explode in new[] { false, true })
                {
                    window.SetClaspView(visibility, path, explode);
                    Assert.That(window.ClaspView, Is.EqualTo((visibility, path, explode)));
                    Assert.That(window.VisibleClaspPath, Is.EqualTo(path ? joined : System.Array.Empty<Vector3>()));
                    Assert.That(window.ClaspPreviewLift.magnitude, explode ? Is.GreaterThan(.003f) : Is.Zero);
                    Assert.That(review.SelectedPiece, Is.EqualTo(barrel));
                    Assert.That(review.ClaspPath, Is.EqualTo(ClaspPathChoice.Join));
                    Assert.That(review.PreviewClaspPath(ClaspPathChoice.Join), Is.EqualTo(joined));
                    var split = review.PreviewClaspPath(ClaspPathChoice.Split);
                    Assert.That(split.Count, Is.GreaterThan(2));
                    foreach (var end in new[] { split[0], split[^1] })
                        Assert.That(Mathf.Abs(renderer.transform.InverseTransformPoint(end).x), Is.GreaterThan(.005f));
                    Assert.That(Vector3.Distance(split[0], split[^1]), Is.GreaterThan(.010f));
                }

                Undo.PerformUndo();
                Assert.That(review.Pieces[barrel].Role, Is.EqualTo(PieceRole.Cord));
                Undo.PerformRedo();
                Assert.That(review.Pieces[barrel].Role, Is.EqualTo(PieceRole.Clasp));
                Assert.That(review.Pieces[tube].Role, Is.EqualTo(PieceRole.Cord));
                review.ChooseClaspPath(ClaspPathChoice.Split);
                Assert.That(review.ConfirmPath(), Is.False);
                Assert.That(review.PathProblem, Does.Contain("continuous tube"));
                Undo.PerformUndo();
                Assert.That(review.ConfirmPath(), Is.True, review.PathProblem);
                Assert.That(review.CordPath, Is.EqualTo(joined));
                Assert.That(review.Pieces.SelectMany(p => p.Vertices.Select(p.Renderer.transform.TransformPoint)),
                    Is.EqualTo(originalGeometry));
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
                Assert.That(EditorUtility.IsDirty(mesh), Is.False);
            }
            finally
            {
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
            }
        }
    }
}
