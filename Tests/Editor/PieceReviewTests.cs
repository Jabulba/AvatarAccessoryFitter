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
            Assert.That(fitter.Pieces.Select(p => p.Role), Is.EquivalentTo(new[]
                { PieceRole.Cord, PieceRole.Clasp, PieceRole.Pendant, PieceRole.Ignore }));
            Assert.That(fitter.Pieces.Select(p => p.Color).Distinct().Count(), Is.EqualTo(4));
            Assert.That(fitter.Pieces.Single(p => p.Role == PieceRole.Pendant).Renderer.transform, Is.SameAs(swing));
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

        [Test]
        public void ADetailNeedsACompatibleRoleAndCanBeIgnoredWithoutChangingTheNecklace()
        {
            Load("PC");
            var detail = GameObject.CreatePrimitive(PrimitiveType.Cube);
            detail.transform.SetParent(root.transform);
            detail.transform.localPosition = Vector3.left * .03f;
            detail.transform.localScale = Vector3.one * .002f;
            var before = detail.transform.localToWorldMatrix;
            var mesh = detail.GetComponent<MeshFilter>().sharedMesh;
            fitter.SelectNecklace(root);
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

        [TestCase("PC", 960, 240, 3792)]
        [TestCase("Mobile", 400, 40, 744)]
        public void CorrectingTheBarrelKeepsTheThreadedPathAndTheWholePendant(string model,
            int tubeFaces, int barrelFaces, int pendantFaces)
        {
            var renderer = Load(model);
            var mesh = renderer.sharedMesh;
            fitter.SelectNecklace(root);
            var path = fitter.CordPath.ToArray();
            int barrel = Enumerable.Range(0, fitter.Pieces.Count)
                .Single(i => fitter.Pieces[i].Triangles.Count == barrelFaces * 3);
            fitter.SelectPiece(barrel);
            fitter.AssignRole(PieceRole.Cord);
            void Check(PieceRole role)
            {
                Assert.That(fitter.SelectedPiece, Is.EqualTo(barrel));
                Assert.That(fitter.Pieces.Count, Is.EqualTo(3));
                Assert.That(fitter.Pieces[barrel].Role, Is.EqualTo(role));
                Assert.That(fitter.Pieces[barrel].Renderer, Is.SameAs(renderer));
                Assert.That(fitter.Pieces.Single(p => p.Triangles.Count == tubeFaces * 3).Role,
                    Is.EqualTo(PieceRole.Cord));
                Assert.That(fitter.Pieces.Single(p => p.Role == PieceRole.Pendant).Triangles.Count,
                    Is.EqualTo(pendantFaces * 3));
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
    }
}
