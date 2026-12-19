using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class SurfaceSelectionTests
    {
        NecklaceFitterWindow window;
        NecklaceFitter Fitter => window.Workflow;
        Object[] previous;
        readonly List<Object> created = new();

        [SetUp]
        public void StartSelection()
        {
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            previous = Selection.objects;
        }

        [TearDown]
        public void Close()
        {
            Selection.objects = previous;
            Undo.ClearUndo(Fitter);
            Object.DestroyImmediate(window);
            foreach (var item in created)
                if (item) Object.DestroyImmediate(item);
            created.Clear();
        }

        GameObject Surface(string name, params Vector3[] patches)
        {
            var source = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            created.Add(source);
            source.GetComponent<MeshFilter>().sharedMesh = MeshWithPatches(patches);
            return source;
        }

        Mesh MeshWithPatches(params Vector3[] patches)
        {
            var mesh = new Mesh
            {
                vertices = patches.SelectMany(p => new[] { p, p + .1f * Vector3.right, p + .1f * Vector3.up }).ToArray(),
                triangles = Enumerable.Range(0, 3 * patches.Length).ToArray()
            };
            created.Add(mesh);
            mesh.UploadMeshData(true);
            return mesh;
        }

        static readonly Ray Neck = new(new Vector3(.02f, .02f, 0), Vector3.forward);
        static readonly Vector3 Skin = .05f * Vector3.forward;
        static readonly Vector3 Collar = .06f * Vector3.forward;
        static readonly Vector3 Chest = new(0, -.2f, .08f);

        [Test]
        public void ProjectAgainStagesAnAddedMeshAndACollarChangeUntilApply()
        {
            var necklace = new GameObject("Loop", typeof(MeshFilter), typeof(MeshRenderer));
            created.Add(necklace);
            var tube = CordPathTests.PlainLoop(96, 8, .00108f);
            created.Add(tube);
            necklace.GetComponent<MeshFilter>().sharedMesh = tube;
            window.Select(necklace);
            var shirt = Surface("Shirt", Chest, Collar);
            var skin = Surface("Skin", Skin);
            Fitter.AddFittingSurface(shirt);
            var pieces = Fitter.CaptureFittingSurface().Selections[0].Pieces;
            int collar = pieces[0].Bounds.center.y > 0 ? 0 : 1;
            Fitter.SetSurfacePieceIncluded(0, collar, false);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            window.SetAutomaticFitVisible(true);
            window.ProjectAgain();
            Selection.activeGameObject = skin;
            window.AddSelectedFittingSurfaces();
            window.SetSurfacePieceIncluded(0, collar, true);
            var review = window.Projection;
            var current = Fitter.CaptureFittingSurface().Selections;
            Assert.That(current.Single().Source, Is.SameAs(shirt));
            Assert.That(current[0].Pieces[collar].Included, Is.False);
            window.ApplyProjection(review);
            var applied = Fitter.CaptureFittingSurface().Selections;
            Assert.That(applied.Select(choice => choice.Source), Is.EqualTo(new[] { shirt, skin }));
            Assert.That(applied[0].Pieces[collar].Included, Is.True);
            Undo.PerformUndo();
            var restored = Fitter.CaptureFittingSurface().Selections;
            Assert.That(restored.Single().Source, Is.SameAs(shirt));
            Assert.That(restored[0].Pieces[collar].Included, Is.False);
        }

        [Test]
        public void OnlyTheOutermostSelectedLayerSupportsTheCord()
        {
            var shirt = Surface("Shirt", Chest, Collar);
            var body = Surface("Skin", Skin);
            Surface("Unselected coat", .09f * Vector3.forward);
            Selection.objects = new Object[] { shirt, body };
            window.AddSelectedFittingSurfaces();

            var surface = Fitter.CaptureFittingSurface();
            Assert.That(surface.TryGetOutermostPoint(Neck, out var top), Is.True);
            Assert.That(top.z, Is.EqualTo(.06f).Within(.00001f));
            Assert.That(surface.TryGetOutermostPoint(Neck, out var inside, .055f), Is.True);
            Assert.That(inside.z, Is.EqualTo(.05f).Within(.00001f));
            Assert.That(surface.TryGetOutermostPoint(new Ray(Vector3.right, Vector3.forward), out _), Is.False);
        }

        [TestCase("Inactive")]
        [TestCase("Renderer disabled")]
        [TestCase("Scene hidden")]
        public void ExplicitHiddenSelectionIsPreviewedWithoutChangingVisibility(string hiddenBy)
        {
            var shirt = Surface("Shirt", Collar);
            var renderer = shirt.GetComponent<MeshRenderer>();
            if (hiddenBy == "Inactive") shirt.SetActive(false);
            if (hiddenBy == "Renderer disabled") renderer.enabled = false;
            if (hiddenBy == "Scene hidden") SceneVisibilityManager.instance.Hide(shirt, false);

            Selection.activeGameObject = shirt;
            window.AddSelectedFittingSurfaces();
            var preview = Fitter.CaptureFittingSurface();
            Assert.That(preview.Selections.Single().Hidden, Is.True);
            Assert.That(preview.HasUsableSurface, Is.True);
            Assert.That(preview.Triangles, Has.Count.EqualTo(1));
            Assert.That(renderer.enabled, Is.EqualTo(hiddenBy != "Renderer disabled"));
            Assert.That(shirt.activeSelf, Is.EqualTo(hiddenBy != "Inactive"));
            Assert.That(SceneVisibilityManager.instance.IsHidden(shirt), Is.EqualTo(hiddenBy == "Scene hidden"));

            Fitter.RemoveFittingSurface(0);
            Assert.That(Fitter.CaptureFittingSurface().Triangles, Is.Empty);
        }

        [Test]
        public void ExcludingAndReinstatingACollarKeepsTheRestOfTheShirt()
        {
            var shirt = Surface("Shirt", Chest, Collar);
            Fitter.AddFittingSurface(Surface("Skin", Skin));
            Fitter.AddFittingSurface(shirt);
            var before = Fitter.CaptureFittingSurface();
            var pieces = before.Selections[1].Pieces;
            int collar = pieces[0].Bounds.center.y > 0 ? 0 : 1;

            Fitter.SetSurfacePieceIncluded(1, collar, false);
            var under = Fitter.CaptureFittingSurface();
            Assert.That(under.HasUsableSurface, Is.True);
            Assert.That(under.Selections[1].Pieces[collar].Included, Is.False);
            Assert.That(under.TryGetOutermostPoint(Neck, out var skin), Is.True);
            Assert.That(skin.z, Is.EqualTo(.05f).Within(.00001f));
            Assert.That(under.TryGetOutermostPoint(new Ray(new Vector3(.02f, -.18f, 0), Vector3.forward),
                out var chest), Is.True);
            Assert.That(chest.z, Is.EqualTo(.08f).Within(.00001f));

            Fitter.SetSurfacePieceIncluded(1, collar, true);
            var restored = Fitter.CaptureFittingSurface();
            Assert.That(restored.TryGetOutermostPoint(Neck, out var raised), Is.True);
            Assert.That(raised.z, Is.EqualTo(.06f).Within(.00001f));
            Undo.PerformUndo();
            Assert.That(Fitter.CaptureFittingSurface().Selections[1].Pieces[collar].Included, Is.False);
        }

        [Test]
        public void ReplacingAShirtRetainsRecognizableExclusionsAndFlagsEveryLostOrAmbiguousOne()
        {
            var seam = new Vector3(.2f, .1f, .09f);
            var cuff = new Vector3(.3f, .1f, .05f);
            var body = Surface("Skin", Skin);
            Fitter.AddFittingSurface(body);
            Fitter.AddFittingSurface(Surface("Shirt", Chest, Collar, seam, cuff));
            Fitter.SetSurfacePieceIncluded(1, 1, false);
            Fitter.SetSurfacePieceIncluded(1, 2, false);
            Fitter.SetSurfacePieceIncluded(1, 3, false);

            var replacement = Surface("Replacement", cuff, Chest, Collar, Collar);
            Fitter.ReplaceFittingSurface(1, replacement);
            var blocked = Fitter.CaptureFittingSurface();
            Assert.That(blocked.HasUsableSurface, Is.False);
            var selection = blocked.Selections[1];
            Assert.That(selection.Pieces[0].Included, Is.False);
            Assert.That(selection.Unresolved, Has.Count.EqualTo(2));
            Assert.That(selection.Unresolved[0], Does.Contain("Exclude").And.Contain("2").And.Contain("ambiguous"));
            Assert.That(selection.Unresolved[1], Does.Contain("Exclude").And.Contain("3").And.Contain("missing"));

            Fitter.RepairSurfacePiece(1, 0, 2);
            var partial = Fitter.CaptureFittingSurface();
            Assert.That(partial.HasUsableSurface, Is.False);
            Assert.That(partial.Selections[1].Unresolved, Has.Count.EqualTo(1));
            Assert.That(partial.Selections[1].Pieces[2].Included, Is.False);
            Assert.That(partial.Selections[1].Pieces[3].Included, Is.True);

            Fitter.RemoveUnresolvedSurfacePiece(1, 0);
            var repaired = Fitter.CaptureFittingSurface();
            Assert.That(repaired.HasUsableSurface, Is.True);
            Assert.That(repaired.Selections[0].Source, Is.SameAs(body));
            Assert.That(repaired.Triangles, Has.Count.EqualTo(3));
            Undo.PerformUndo();
            Assert.That(Fitter.CaptureFittingSurface().HasUsableSurface, Is.False);
        }

        [Test]
        public void ExplicitlyIncludedPiecesRemainIndependentWhenTheMeshOrObjectDisappears()
        {
            var shirt = Surface("Shirt", Chest, Collar);
            Fitter.AddFittingSurface(shirt);
            Fitter.AddFittingSurface(Surface("Body", Skin, Chest));
            Fitter.SetSurfacePieceIncluded(1, 1, false);
            Fitter.UseOnlySurfacePiece(0, 0);
            var chestOnly = Fitter.CaptureFittingSurface();
            Assert.That(chestOnly.Triangles, Has.Count.EqualTo(2));
            Assert.That(chestOnly.Selections[0].Pieces[1].Included, Is.False);

            shirt.GetComponent<MeshFilter>().sharedMesh = MeshWithPatches(Collar);
            var missing = Fitter.CaptureFittingSurface();
            Assert.That(missing.HasUsableSurface, Is.False);
            Assert.That(missing.Selections[0].Unresolved.Single(), Does.Contain("Include").And.Contain("missing"));
            Assert.That(missing.Triangles, Has.Count.EqualTo(1));

            Fitter.RepairSurfacePiece(0, 0, 0);
            Assert.That(Fitter.CaptureFittingSurface().HasUsableSurface, Is.True);
            Object.DestroyImmediate(shirt);
            var deleted = Fitter.CaptureFittingSurface();
            Assert.That(deleted.HasUsableSurface, Is.False);
            Assert.That(deleted.Selections[0].Label, Is.EqualTo("Shirt"));
            Assert.That(deleted.Selections[0].Problem, Does.Contain("missing"));
            Assert.That(deleted.Selections[0].Unresolved.Single(), Does.Contain("Include"));
            Assert.That(deleted.Triangles, Has.Count.EqualTo(1));

            Fitter.ReplaceFittingSurface(0, Surface("Replacement", Collar, Chest));
            var repaired = Fitter.CaptureFittingSurface();
            Assert.That(repaired.HasUsableSurface, Is.True);
            Assert.That(repaired.Selections[0].Pieces[0].Included, Is.True);
            Assert.That(repaired.Selections[0].Pieces[1].Included, Is.False);

            Fitter.IncludeWholeSurface(0);
            var whole = Fitter.CaptureFittingSurface();
            Assert.That(whole.Selections[0].Pieces.All(piece => piece.Included), Is.True);
            Assert.That(whole.Selections[1].Pieces[1].Included, Is.False);
            Assert.That(whole.Triangles, Has.Count.EqualTo(3));
        }

        [Test]
        public void ACollarSplitAtAUVSeamRemainsOnePieceWhenFacesAreReordered()
        {
            var shirt = Surface("Seamed shirt", Chest);
            var filter = shirt.GetComponent<MeshFilter>();
            Mesh Seamed(bool reorder)
            {
                var a = Collar;
                var b = Collar + Vector3.right * .1f;
                var c = Collar + Vector3.up * .1f;
                var d = b + Vector3.up * .1f;
                var mesh = new Mesh
                {
                    vertices = new[] { a, b, c, c, b, d, Chest, Chest + Vector3.right, Chest + Vector3.up },
                    uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.zero, Vector2.down,
                        Vector2.one, Vector2.zero, Vector2.right, Vector2.up },
                    triangles = reorder ? new[] { 6,7,8, 3,4,5, 0,1,2 } : new[] { 0,1,2, 3,4,5, 6,7,8 }
                };
                created.Add(mesh);
                return mesh;
            }

            filter.sharedMesh = Seamed(false);
            Fitter.AddFittingSurface(shirt);
            Fitter.SetSurfacePieceIncluded(0, 0, false);
            var initial = Fitter.CaptureFittingSurface();
            Assert.That(initial.Selections[0].Pieces, Has.Count.EqualTo(2));
            Assert.That(initial.Triangles, Has.Count.EqualTo(1));
            filter.sharedMesh = Seamed(true);
            var reordered = Fitter.CaptureFittingSurface();
            Assert.That(reordered.HasUsableSurface, Is.True);
            Assert.That(reordered.Selections[0].Pieces[1].Included, Is.False);
            Assert.That(reordered.Triangles, Has.Count.EqualTo(1));
        }

        [Test]
        public void ATemporarilyUnusableShirtIdentifiesEachChoiceAndRecoversWithThePose()
        {
            var shirt = Surface("Shirt", Chest, Collar);
            Fitter.AddFittingSurface(shirt);
            Fitter.AddFittingSurface(Surface("Body", Skin));
            Fitter.SetSurfacePieceIncluded(0, 1, false);
            shirt.transform.localScale = new Vector3(1, 1, 0);
            var blocked = Fitter.CaptureFittingSurface();
            Assert.That(blocked.HasUsableSurface, Is.False);
            Assert.That(blocked.Selections[0].Problem, Does.Contain("scale"));
            Assert.That(blocked.Selections[0].Unresolved.Single(), Does.Contain("Exclude").And.Contain("unusable"));
            Assert.That(blocked.Triangles, Has.Count.EqualTo(1));

            shirt.transform.localScale = Vector3.one;
            var recovered = Fitter.CaptureFittingSurface();
            Assert.That(recovered.HasUsableSurface, Is.True);
            Assert.That(recovered.Selections[0].Pieces[1].Included, Is.False);
            Assert.That(recovered.Triangles, Has.Count.EqualTo(2));
        }

        [Test]
        public void ChangingTheStartingCornerKeepsAnExclusionButAnEquivalentCopyIsAmbiguous()
        {
            var shirt = Surface("Shirt", Chest, Collar);
            Fitter.AddFittingSurface(shirt);
            Fitter.SetSurfacePieceIncluded(0, 1, false);

            var replacement = new Mesh
            {
                vertices = new[] { Chest, Chest + .1f * Vector3.right, Chest + .1f * Vector3.up,
                    Collar, Collar + .1f * Vector3.right, Collar + .1f * Vector3.up,
                    Collar, Collar + .1f * Vector3.right, Collar + .1f * Vector3.up },
                triangles = new[] { 0, 1, 2, 4, 5, 3 }
            };
            created.Add(replacement);
            shirt.GetComponent<MeshFilter>().sharedMesh = replacement;
            var same = Fitter.CaptureFittingSurface();
            Assert.That(same.HasUsableSurface, Is.True);
            Assert.That(same.Triangles.Single().A, Is.EqualTo(Chest));

            replacement.triangles = new[] { 0, 1, 2, 4, 5, 3, 6, 7, 8 };
            var ambiguous = Fitter.CaptureFittingSurface();
            Assert.That(ambiguous.HasUsableSurface, Is.False);
            Assert.That(ambiguous.Selections[0].Unresolved.Single(), Does.Contain("ambiguous"));
        }

        [Test]
        public void InterleavedCopiesOfAQuadRemainSeparatelySelectable()
        {
            var shirt = Surface("Shirt", Chest);
            var quad = new[] { Collar, Collar + Vector3.right, Collar + Vector3.up, Collar + Vector3.one };
            var mesh = new Mesh
            {
                vertices = quad.Concat(quad).ToArray(),
                triangles = new[] { 0, 1, 2, 4, 5, 6, 2, 1, 3, 6, 5, 7 }
            };
            created.Add(mesh);
            shirt.GetComponent<MeshFilter>().sharedMesh = mesh;
            Fitter.AddFittingSurface(shirt);
            Fitter.SetSurfacePieceIncluded(0, 0, false);
            var preview = Fitter.CaptureFittingSurface();
            Assert.That(preview.HasUsableSurface, Is.True);
            Assert.That(preview.Selections.Single().Pieces, Has.Count.EqualTo(2));
            Assert.That(preview.Triangles, Has.Count.EqualTo(2));
        }

        SkinnedMeshRenderer SkinnedSurface(Vector3[] positions, bool separateBones, Vector3[] deltas = null)
        {
            var shirt = new GameObject("Skinned shirt").AddComponent<SkinnedMeshRenderer>();
            created.Add(shirt.gameObject);
            var collar = new GameObject("Collar bone").transform;
            collar.SetParent(shirt.transform, false);
            var fixedWeight = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
            var movingWeight = new BoneWeight { boneIndex0 = separateBones ? 1 : 0, weight0 = 1 };
            var mesh = new Mesh
            {
                vertices = positions,
                triangles = new[] { 0, 1, 2, 3, 4, 5 },
                bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity },
                boneWeights = new[] { fixedWeight, fixedWeight, fixedWeight, movingWeight, movingWeight, movingWeight }
            };
            created.Add(mesh);
            if (deltas != null)
                mesh.AddBlendShapeFrame("Raise collar", 100, deltas, null, null);
            shirt.sharedMesh = mesh;
            shirt.rootBone = shirt.transform;
            shirt.bones = new[] { shirt.transform, collar };
            return shirt;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SeparatelyMovingPiecesSharingAnEdgeAtRestStayIndependent(bool useBones)
        {
            var a = Collar;
            var b = a + .1f * Vector3.right;
            var c = a + .1f * Vector3.up;
            var d = b + .1f * Vector3.up;
            var lift = .02f * Vector3.forward;
            var shirt = SkinnedSurface(new[] { a, b, c, c, b, d }, useBones, useBones ? null
                : new[] { Vector3.zero, Vector3.zero, Vector3.zero, lift, lift, lift });
            shirt.sharedMesh.UploadMeshData(true);
            Fitter.AddFittingSurface(shirt.gameObject);
            Assert.That(Fitter.CaptureFittingSurface().Selections[0].Pieces, Has.Count.EqualTo(2));
            Fitter.SetSurfacePieceIncluded(0, 1, false);

            if (useBones) shirt.bones[1].localPosition = lift;
            else shirt.SetBlendShapeWeight(0, 100);
            var raised = Fitter.CaptureFittingSurface();
            Assert.That(raised.HasUsableSurface, Is.True);
            Assert.That(raised.Triangles.Single().A.z, Is.EqualTo(.06f).Within(.00001f));
            Assert.That(raised.Selections[0].Pieces[1].Bounds.center.z, Is.EqualTo(.08f).Within(.00001f));
        }

        [Test]
        public void ReorderingCoincidentPiecesPreservesTheExclusionOnTheMovingCollar()
        {
            var patch = new[] { Collar, Collar + .1f * Vector3.right, Collar + .1f * Vector3.up };
            var shirt = SkinnedSurface(patch.Concat(patch).ToArray(), true);
            shirt.bones[1].localPosition = .02f * Vector3.forward;
            Fitter.AddFittingSurface(shirt.gameObject);
            Fitter.SetSurfacePieceIncluded(0, 1, false);
            Assert.That(Fitter.CaptureFittingSurface().Triangles.Single().A.z, Is.EqualTo(.06f).Within(.00001f));

            shirt.sharedMesh.triangles = new[] { 3, 4, 5, 0, 1, 2 };
            var reordered = Fitter.CaptureFittingSurface();
            Assert.That(reordered.HasUsableSurface, Is.True);
            Assert.That(reordered.Triangles.Single().A.z, Is.EqualTo(.06f).Within(.00001f));
            Assert.That(reordered.Selections[0].Pieces[0].Included, Is.False);
        }

        [Test]
        public void EditingACollapsedPieceCannotDuplicateItsExclusionOrReplaceOtherChoices()
        {
            var shirt = SkinnedSurface(new[] { Chest, Chest + Vector3.right, Chest + Vector3.up,
                Collar, Collar + Vector3.right, Collar + Vector3.up }, false,
                new[] { Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero, Vector3.left, Vector3.down });
            Fitter.AddFittingSurface(shirt.gameObject);
            Fitter.SetSurfacePieceIncluded(0, 1, false);
            shirt.SetBlendShapeWeight(0, 100);
            var collapsed = Fitter.CaptureFittingSurface();
            Assert.That(collapsed.HasUsableSurface, Is.False);
            Assert.That(collapsed.Selections.Single().Unresolved.Single(), Does.Contain("unusable"));
            Assert.That(collapsed.Triangles.Single().A, Is.EqualTo(Chest));

            Fitter.SetSurfacePieceIncluded(0, 1, false);
            Fitter.SetSurfacePieceIncluded(0, 1, true);
            Fitter.UseOnlySurfacePiece(0, 1);
            shirt.SetBlendShapeWeight(0, 0);
            var restored = Fitter.CaptureFittingSurface();
            Assert.That(restored.HasUsableSurface, Is.True);
            Assert.That(restored.Selections.Single().Pieces[1].Included, Is.False);
            Assert.That(restored.Triangles.Single().A, Is.EqualTo(Chest));
            Assert.That(collapsed.Selections.Single().Pieces[1].Included, Is.False);
        }
    }
}
