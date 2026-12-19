using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        [TestCase("PC")]
        [TestCase("Mobile")]
        public void AdjustedGankyilRetainsThePreviewAfterBake(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            var cord = chosen.GetComponentInChildren<SkinnedMeshRenderer>();
            var pendant = chosen.GetComponentInChildren<MeshFilter>();
            cord.transform.localScale = model == "PC" ? new Vector3(.84f, .91f, .76f) : new Vector3(1.24f, 1.09f, 1.31f);
            foreach (string name in new[] { "Width", "Depth", "Rise" })
                cord.SetBlendShapeWeight(cord.sharedMesh.GetBlendShapeIndex(name), model == "PC" ? 65 : 45);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var start = pendant.transform.position;
            Fitter.SetFrontDrop(12);
            var preview = Fitter.PreviewEditedFit();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var mesh = new Mesh();
            cord.BakeMesh(mesh, true);
            var positions = mesh.vertices.Select(cord.transform.TransformPoint).ToArray();
            Object.DestroyImmediate(mesh);
            for (int i = 0; i < preview.Vertices.Count; i++)
                Assert.That(Vector3.Distance(preview.Vertices[i], positions[preview.SourceIndices[i]]), Is.LessThan(.00005f));
            for (int i = 0; i < preview.Clasp.Vertices.Count; i++)
                Assert.That(Vector3.Distance(preview.Clasp.Vertices[i], positions[preview.Clasp.SourceIndices[i]]), Is.LessThan(.00005f));
            Assert.That(Vector3.Distance(preview.Pendant.RendererToWorld.MultiplyPoint3x4(Vector3.zero),
                pendant.transform.position), Is.LessThan(.00005f));
            var firstMesh = cord.sharedMesh;
            var firstPosition = pendant.transform.position;
            Fitter.SetFrontDrop(18);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var secondMesh = cord.sharedMesh;
            var secondPosition = start - Vector3.up * .018f;
            Assert.That(Vector3.Distance(pendant.transform.position, secondPosition), Is.LessThan(.00005f));
            Undo.PerformUndo();
            Assert.That(cord.sharedMesh, Is.EqualTo(firstMesh));
            Assert.That(pendant.transform.position, Is.EqualTo(firstPosition));
            Undo.PerformRedo();
            Assert.That(cord.sharedMesh, Is.EqualTo(secondMesh));
            Assert.That(Vector3.Distance(pendant.transform.position, secondPosition), Is.LessThan(.00005f));
        }
    }
}
