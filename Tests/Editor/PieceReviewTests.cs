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
        Mesh tube, ornament;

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
            Object.DestroyImmediate(tube);
            Object.DestroyImmediate(ornament);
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

        // Two solid blocks and a small ring in one mesh, hanging from a plain cord.
        void BuildTrimmedPendant(Vector3 ring)
        {
            root = new GameObject("Necklace");
            var cord = new GameObject("Cord", typeof(MeshFilter), typeof(MeshRenderer));
            cord.transform.SetParent(root.transform, false);
            cord.GetComponent<MeshFilter>().sharedMesh = tube = CordPathTests.PlainLoop();
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var cube = pendant.GetComponent<MeshFilter>().sharedMesh;
            pendant.name = "Pendant";
            pendant.transform.SetParent(root.transform, false);
            pendant.transform.localPosition = Vector3.forward * .08f;
            ornament = new Mesh();
            CombineInstance Part(Mesh mesh, Vector3 position, Vector3 scale) =>
                new() { mesh = mesh, transform = Matrix4x4.TRS(position, Quaternion.identity, scale) };
            ornament.CombineMeshes(new[]
            {
                Part(cube, Vector3.down * .02f, new Vector3(.03f, .01f, .03f)),
                Part(cube, Vector3.zero, new Vector3(.004f, .012f, .004f)),
                Part(tube, ring, Vector3.one * .1f)
            });
            pendant.GetComponent<MeshFilter>().sharedMesh = ornament;
            fitter.SelectNecklace(root);
            Assert.That(fitter.Pieces.Count, Is.EqualTo(4));
        }

        [Test]
        public void AThinRingOnTheOrnamentIsTrimButALooseOneIsAnExtraStrand()
        {
            BuildTrimmedPendant(Vector3.down * .015f);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(tube);
            Object.DestroyImmediate(ornament);
            BuildTrimmedPendant(Vector3.right * .1f);
            Assert.That(fitter.ConfirmPath(), Is.False);
            Assert.That(fitter.PathProblem, Does.Contain("strand"));
        }

        [Test]
        public void SeveralPiecesChangeRoleInOneUndoStep()
        {
            BuildTrimmedPendant(Vector3.down * .015f);
            PieceRole[] Roles() => fitter.Pieces.Select(piece => piece.Role).ToArray();
            int[] Selected() => Enumerable.Range(0, 4).Where(fitter.IsSelected).ToArray();
            var before = Roles();
            fitter.SelectPiece(1);
            fitter.SelectPiecesTo(3);
            Assert.That(Selected(), Is.EqualTo(new[] { 1, 2, 3 }));
            fitter.TogglePiece(2);
            Assert.That(Selected(), Is.EqualTo(new[] { 1, 3 }));
            fitter.AssignRole(PieceRole.Ignore);
            Assert.That(Roles(), Is.EqualTo(new[] { PieceRole.Cord, PieceRole.Ignore, PieceRole.Pendant, PieceRole.Ignore }));
            Undo.PerformUndo();
            Assert.That(Roles(), Is.EqualTo(before));

            fitter.SelectPiece(2);
            fitter.TogglePiece(2);
            Assert.That(Selected(), Is.EqualTo(new[] { 2 }), "One piece always stays selected.");
        }

        // Blender's usual export for Unity stores the mesh lying on its back and turns the object upright.
        [Test]
        public void NecklacesFromBlenderHangTheRightWayRoundWithTheirPendantInFront(
            [Values("PlainSplit", "PlainMerged", "GoodRig", "OpenCord", "PlainCord")] string model)
        {
            root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Packages/com.jabulba.avatar-accessory-fitter/Tests/Editor/Necklaces/{model}.fbx"));
            fitter.SelectNecklace(root);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Vector3 At(CordLandmark mark) => fitter.Landmark(mark).Value;
            Assert.That(At(CordLandmark.Front).z, Is.GreaterThan(At(CordLandmark.Back).z + .1f));
            Assert.That(At(CordLandmark.RightShoulder).x, Is.GreaterThan(At(CordLandmark.LeftShoulder).x + .1f));
            var pendants = fitter.Pieces.Where(piece => piece.Role == PieceRole.Pendant);
            Assert.That(pendants.Count(), Is.EqualTo(model == "PlainCord" ? 0 : 1));
            Assert.That(fitter.Pieces.Count(piece => piece.Role == PieceRole.Clasp), Is.EqualTo(model == "OpenCord" ? 1 : 0));
        }

        [Test]
        public void AnOffCenterHangingLoopSuggestsTheThreadedSectionAndAllowsManualCorrection()
        {
            root = new GameObject("Necklace");
            var cord = new GameObject("Cord", typeof(MeshFilter), typeof(MeshRenderer));
            cord.transform.SetParent(root.transform, false);
            cord.GetComponent<MeshFilter>().sharedMesh = tube = CordPathTests.PlainLoop();
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pendant.name = "Pendant";
            pendant.transform.SetParent(root.transform, false);
            // A block below a ring of 4 mm around the cord.
            var ring = CordPathTests.PlainLoop(24, 6, .01f);
            ornament = new Mesh();
            ornament.CombineMeshes(new[]
            {
                new CombineInstance { mesh = ring, transform = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 0, 90), Vector3.one * .05f) },
                new CombineInstance { mesh = pendant.GetComponent<MeshFilter>().sharedMesh,
                    transform = Matrix4x4.TRS(Vector3.down * .014f, Quaternion.identity, new Vector3(.02f, .02f, .004f)) }
            });
            Object.DestroyImmediate(ring);
            pendant.GetComponent<MeshFilter>().sharedMesh = ornament;
            fitter.SelectNecklace(root);
            var original = fitter.CordPath.ToArray();
            void HangAt(Vector3 eye)
            {
                pendant.transform.position = eye;
                fitter.SelectNecklace(root);
                Assert.That(Vector3.Distance(fitter.Landmark(CordLandmark.Front).Value, eye), Is.LessThan(.0001f));
                Assert.That(Vector3.Distance(fitter.CordPath[0], eye), Is.LessThan(.0001f));
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            }
            HangAt(original[1]);
            fitter.Mark(CordLandmark.Front, original[0]);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(Vector3.Distance(fitter.CordPath[0], original[0]), Is.LessThan(.0001f));

            // A model that faces backwards has its pendant where the back would be.
            var back = original[original.Length / 2];
            HangAt(back);
            Assert.That(fitter.Landmark(CordLandmark.Back).Value.z, Is.GreaterThan(back.z));
            Assert.That(fitter.Landmark(CordLandmark.RightShoulder).Value.x, Is.LessThan(fitter.Landmark(CordLandmark.LeftShoulder).Value.x));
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
            var ornament = Enumerable.Range(0, fitter.Pieces.Count).Where(i => fitter.Pieces[i].Role == PieceRole.Pendant).ToArray();
            fitter.SelectPiece(ornament[0]);
            foreach (int i in ornament.Skip(1)) fitter.TogglePiece(i);
            fitter.AssignRole(PieceRole.Ignore);
            int selected = fitter.SelectedPiece;
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            renderer.SetBlendShapeWeight(renderer.sharedMesh.GetBlendShapeIndex("Rise"), 100);
            Vector3 expected = renderer.transform.TransformPoint(new Vector3(0, .16837f, -.17889f));
            Assert.That(Vector3.Distance(GankyilClearanceTests.BetweenEnds(fitter.CordPath), expected), Is.LessThan(.0001f));
            Assert.That(ornament.Select(i => fitter.Pieces[i].Role), Has.All.EqualTo(PieceRole.Ignore));
            Assert.That(fitter.SelectedPiece, Is.EqualTo(selected));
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

        [TestCase("PC", 81, .080445f)]
        [TestCase("Mobile", 45, .080156f)]
        public void TheProposedPathFollowsTheAdjustedTubeThroughTheBarrel(string model, int rings, float widest)
        {
            var renderer = Load(model);
            var mesh = renderer.sharedMesh;
            renderer.transform.localScale = new Vector3(.84f, .91f, .76f);
            foreach (string control in new[] { "Width", "Depth", "Rise" })
                renderer.SetBlendShapeWeight(mesh.GetBlendShapeIndex(control), 100);
            fitter.SelectNecklace(root);
            Assert.That(fitter.CordRenderer, Is.EqualTo(renderer));
            Assert.That(fitter.CordPath.Count, Is.EqualTo(rings), fitter.PathProblem);
            // Width adds 20% to the widest section.
            Assert.That(fitter.CordPath.Max(p => renderer.transform.InverseTransformPoint(p).x), Is.EqualTo(widest * 1.2f).Within(.0001f));
            Vector3 expected = renderer.transform.TransformPoint(new Vector3(0, .16837f, -.21389f));
            Assert.That(Vector3.Distance(GankyilClearanceTests.BetweenEnds(fitter.CordPath), expected), Is.LessThan(.0001f));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void TheCordRunsThroughItsClaspAndRoleEditsUndo(string model)
        {
            var renderer = Load(model);
            var mesh = renderer.sharedMesh;
            root.transform.SetPositionAndRotation(Vector3.one, Quaternion.Euler(15, 65, 4));
            renderer.transform.localScale = new Vector3(.84f, .91f, .76f);
            renderer.SetBlendShapeWeight(mesh.GetBlendShapeIndex("Width"), 100);
            fitter.SelectNecklace(root);
            int tube = fitter.SelectedPiece;
            var barrelCenter = renderer.transform.TransformPoint(new Vector3(0, .13839f, -.179f));
            Assert.That(fitter.SelectPiece(new Ray(barrelCenter - renderer.transform.forward * .02f,
                renderer.transform.forward)), Is.True);
            int barrel = fitter.SelectedPiece;
            Assert.That(barrel, Is.Not.EqualTo(tube));
            fitter.AssignRole(PieceRole.Cord);
            Assert.That(fitter.ConfirmPath(), Is.False);
            fitter.AssignRole(PieceRole.Clasp);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var path = fitter.CordPath;
            Assert.That(Vector3.Distance(GankyilClearanceTests.BetweenEnds(path), renderer.transform.TransformPoint(new Vector3(0, .13837f, -.17889f))),
                Is.LessThan(.0001f));

            Undo.PerformUndo();
            Assert.That(fitter.Pieces[barrel].Role, Is.EqualTo(PieceRole.Cord));
            Undo.PerformRedo();
            Assert.That(fitter.Pieces[barrel].Role, Is.EqualTo(PieceRole.Clasp));
            Assert.That(fitter.Pieces[tube].Role, Is.EqualTo(PieceRole.Cord));
            Assert.That(fitter.CordPath, Is.EqualTo(path));
            Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
            Assert.That(EditorUtility.IsDirty(mesh), Is.False);
        }
    }
}
