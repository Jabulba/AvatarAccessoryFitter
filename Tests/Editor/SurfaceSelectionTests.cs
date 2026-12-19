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
    }
}
