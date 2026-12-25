using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class FittingSurfaceTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void AnUnreadableSelectedSurfaceMatchesThePosedGeometryAndKeepsItsOutside(bool mirrored)
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var root = new GameObject("Fit pose");
            var mesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, 2 * Vector3.up },
                triangles = new[] { 0, 1, 2 }
            };
            try
            {
                mesh.UploadMeshData(true);
                root.transform.SetPositionAndRotation(new Vector3(2, 3, 4), Quaternion.Euler(0, 90, 0));
                root.transform.localScale = new Vector3(mirrored ? -2 : 2, 3, 4);
                var shirt = CreateSurface(root, mesh, "Shirt");
                shirt.transform.localRotation = Quaternion.Euler(0, 0, 45);
                CreateSurface(root, mesh, "Unselected body");
                var necklace = new GameObject("Necklace");
                necklace.transform.SetParent(root.transform, false);
                necklace.transform.localPosition = new Vector3(0, 0, .001f);
                var fitter = window.Workflow;
                fitter.SelectNecklace(necklace);
                window.Workflow.AddFittingSurface(shirt);

                var preview = fitter.CaptureFittingSurface();
                Assert.That(preview.HasUsableSurface, Is.True);
                Assert.That(preview.Triangles, Has.Count.EqualTo(1));
                var triangle = preview.Triangles[0];
                const float diagonal = .70710678f;
                float side = mirrored ? -1 : 1;
                AssertPoint(triangle.A, new Vector3(2, 3, 4));
                Assert.That(new[] { triangle.B, triangle.C }, Has.Some.Matches<Vector3>(point =>
                    Vector3.Distance(point, new Vector3(2, 3 + 3 * diagonal, 4 - 2 * diagonal * side)) < .00001f));
                Assert.That(new[] { triangle.B, triangle.C }, Has.Some.Matches<Vector3>(point =>
                    Vector3.Distance(point, new Vector3(2, 3 + 6 * diagonal, 4 + 4 * diagonal * side)) < .00001f));
                var woundNormal = Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A).normalized;
                AssertPoint(woundNormal, Vector3.right);
                Assert.That(Vector3.Dot(necklace.transform.position - triangle.A, triangle.Normal),
                    Is.EqualTo(.004f).Within(.00001f));
                Assert.That(mesh.isReadable, Is.False);
                Assert.That(shirt.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
            }
            finally
            {
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
            }
        }

        // The corners of this part are all outside. Only the middle of it goes through the surface.
        [Test]
        public void APartThatGoesThroughASurfaceBetweenItsCornersClips()
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var root = new GameObject("Fit pose");
            var mesh = new Mesh { vertices = new[] { Vector3.zero, new Vector3(8, 0, 0) / 1024, new Vector3(8, 8, 5) / 1024 }, triangles = new[] { 0, 1, 2 } };
            try
            {
                var necklace = new GameObject("Necklace");
                necklace.transform.SetParent(root.transform, false);
                window.Workflow.SelectNecklace(necklace);
                window.Workflow.AddFittingSurface(CreateSurface(root, mesh, "Body"));
                var part = new[] { new Vector3(10, 1, 8) / 1024, new Vector3(4, -1, 2) / 1024, new Vector3(9, 2, -2) / 1024 };
                var gap = window.Workflow.CaptureFittingSurface().Measure(part, new[] { 0, 1, 2 }, 0);
                Assert.That(gap.Passes, Is.False);
                Assert.That(gap.MeasuredMm, Is.EqualTo(-1.718355938).Within(.000001));
            }
            finally
            {
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void QuadsAreCapturedWithOrWithoutATriangleSubmesh(bool mixed)
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var root = new GameObject("Fit pose");
            var corners = new[]
            {
                new Vector3(0, 0, 1), new Vector3(2, 0, 1),
                new Vector3(2, 1, 2), new Vector3(0, 1, 1)
            };
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    corners[0], corners[1], corners[2], corners[3],
                    Vector3.zero, Vector3.right, Vector3.up
                },
                subMeshCount = mixed ? 2 : 1
            };
            try
            {
                mesh.SetIndices(new[] { 0, 1, 2, 3 }, MeshTopology.Quads, 0);
                if (mixed) mesh.SetIndices(new[] { 4, 5, 6 }, MeshTopology.Triangles, 1);
                mesh.UploadMeshData(true);
                window.Workflow.AddFittingSurface(CreateSurface(root, mesh, "Selected surface"));

                var preview = window.Workflow.CaptureFittingSurface();
                Assert.That(preview.HasUsableSurface, Is.True);
                Assert.That(preview.Triangles, Has.Count.EqualTo(mixed ? 3 : 2));
                Assert.That(preview.Triangles, Has.Some.Matches<FittingSurfaceTriangle>(triangle =>
                    Includes(triangle, corners[0]) && Includes(triangle, corners[1]) && Includes(triangle, corners[2])));
                Assert.That(preview.Triangles, Has.Some.Matches<FittingSurfaceTriangle>(triangle =>
                    Includes(triangle, corners[0]) && Includes(triangle, corners[2]) && Includes(triangle, corners[3])));
                Assert.That(mesh.GetTopology(0), Is.EqualTo(MeshTopology.Quads));
                Assert.That(mesh.isReadable, Is.False);
            }
            finally
            {
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void ChangingPoseRefreshesAnImportedSurfaceAndSwitchingNecklacesStartsANewSelection()
        {
            string modelPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Fitting Surface Import Test.obj");
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var root = new GameObject("Fit pose");
            try
            {
                File.WriteAllText(modelPath, "v 0 0 0\nv 0 1 0\nv 1 0 0\nf 1 2 3\n");
                AssetDatabase.ImportAsset(modelPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
                importer.isReadable = false;
                importer.SaveAndReimport();
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
                var mesh = model.GetComponentInChildren<MeshFilter>().sharedMesh;
                var settings = File.ReadAllBytes(modelPath + ".meta");
                Assert.That(mesh.isReadable, Is.False);
                var shirt = CreateSurface(root, mesh, "Shirt");

                var necklace = new GameObject("Necklace");
                necklace.transform.SetParent(root.transform, false);
                var fitter = window.Workflow;
                fitter.SelectNecklace(necklace);
                window.Workflow.AddFittingSurface(shirt);
                var before = fitter.CaptureFittingSurface();
                Assert.That(before.HasUsableSurface, Is.True);
                Assert.That(before.Triangles, Has.Count.EqualTo(1));

                var shift = new Vector3(.025f, .050f, -.100f);
                root.transform.position += shift;
                var after = fitter.CaptureFittingSurface();
                Assert.That(after.HasUsableSurface, Is.True);
                Assert.That(after.Selections[0].Source, Is.SameAs(shirt));
                AssertPoint(after.Triangles[0].A, before.Triangles[0].A + shift);
                AssertPoint(after.Triangles[0].B, before.Triangles[0].B + shift);
                AssertPoint(after.Triangles[0].C, before.Triangles[0].C + shift);
                Assert.That(mesh.isReadable, Is.False);
                Assert.That(shirt.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(File.ReadAllBytes(modelPath + ".meta"), Is.EqualTo(settings));

                var secondNecklace = new GameObject("Other necklace");
                secondNecklace.transform.SetParent(root.transform, false);
                fitter.SelectNecklace(secondNecklace);
                Assert.That(fitter.CaptureFittingSurface().Selections, Is.Empty);
            }
            finally
            {
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(modelPath);
            }
        }

        [Test]
        public void AnEmptySelectedMeshBlocksFittingAndCanBeReplacedOrRemoved()
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var root = new GameObject("Fit pose");
            var emptyMesh = new Mesh();
            var usableMesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 }
            };
            try
            {
                var shirt = CreateSurface(root, usableMesh, "Shirt");
                var badCollar = CreateSurface(root, emptyMesh, "Empty collar");
                var newCollar = CreateSurface(root, usableMesh, "Replacement collar");
                newCollar.transform.localPosition = Vector3.forward;
                var fitter = window.Workflow;
                window.Workflow.AddFittingSurface(shirt);
                window.Workflow.AddFittingSurface(badCollar);

                var blocked = fitter.CaptureFittingSurface();
                Assert.That(blocked.HasUsableSurface, Is.False);
                Assert.That(blocked.Triangles, Has.Count.EqualTo(1));
                int collar = blocked.Selections[0].Source == badCollar ? 0 : 1;
                Assert.That(blocked.Selections[collar].Problem, Does.Contain("Replace").And.Contain("remove"));

                fitter.ReplaceFittingSurface(collar, newCollar);
                var repaired = fitter.CaptureFittingSurface();
                Assert.That(repaired.HasUsableSurface, Is.True);
                Assert.That(repaired.Triangles, Has.Count.EqualTo(2));
                Assert.That(repaired.Triangles, Has.Some.Matches<FittingSurfaceTriangle>(triangle =>
                    triangle.A.z == 0 && triangle.B.z == 0 && triangle.C.z == 0));
                Assert.That(repaired.Triangles, Has.Some.Matches<FittingSurfaceTriangle>(triangle =>
                    triangle.A.z == 1 && triangle.B.z == 1 && triangle.C.z == 1));
                Assert.That(repaired.Selections[1 - collar].Source, Is.SameAs(shirt));

                Undo.PerformUndo();
                Assert.That(fitter.CaptureFittingSurface().HasUsableSurface, Is.False);
                fitter.RemoveFittingSurface(collar);
                var afterRemoval = fitter.CaptureFittingSurface();
                Assert.That(afterRemoval.HasUsableSurface, Is.True);
                Assert.That(afterRemoval.Triangles, Has.Count.EqualTo(1));
                Assert.That(afterRemoval.Selections[0].Source, Is.SameAs(shirt));
            }
            finally
            {
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(usableMesh);
                Object.DestroyImmediate(emptyMesh);
            }
        }

        static GameObject CreateSurface(GameObject root, Mesh mesh, string name)
        {
            var surface = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            surface.transform.SetParent(root.transform, false);
            surface.GetComponent<MeshFilter>().sharedMesh = mesh;
            return surface;
        }

        static void AssertPoint(Vector3 actual, Vector3 expected) =>
            Assert.That(Vector3.Distance(actual, expected), Is.LessThan(.00001f));

        static bool Includes(FittingSurfaceTriangle triangle, Vector3 point) =>
            triangle.A == point || triangle.B == point || triangle.C == point;
    }
}
