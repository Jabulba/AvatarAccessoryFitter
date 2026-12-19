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
            return root.GetComponentInChildren<SkinnedMeshRenderer>();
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
            Vector3 expected = renderer.transform.TransformPoint(new Vector3(0, .16839f, -.214f));
            Assert.That(fitter.CordPath.Min(p => Vector3.Distance(p, expected)), Is.LessThan(.0001f));
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
        }
    }
}
