using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        static SkinnedMeshRenderer AdjustGankyil(GameObject chosen, string model, string adjustment)
        {
            var cord = chosen.GetComponentInChildren<SkinnedMeshRenderer>();
            cord.transform.localScale = model == "PC" ? new Vector3(.84f, .91f, .76f) : new Vector3(1.24f, 1.09f, 1.31f);
            foreach (string name in new[] { "Width", "Depth", "Rise" })
                if (adjustment == "All" || adjustment == name)
                    cord.SetBlendShapeWeight(cord.sharedMesh.GetBlendShapeIndex(name), model == "PC" ? 65 : 45);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord);
            return cord;
        }

        [Test]
        public void AdjustedGankyilRetainsThePreviewAfterBake([Values("PC", "Mobile")] string model,
            [Values("Width", "Depth", "Rise", "All")] string adjustment)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            if (adjustment == "Width" || adjustment == "Depth")
                asset = SwingPrefab(asset, model, adjustment == "Depth");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            var other = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            var cord = AdjustGankyil(chosen, model, adjustment);
            var original = cord.sharedMesh;
            var controls = Enumerable.Range(0, original.blendShapeCount).Select(cord.GetBlendShapeWeight).ToArray();
            var materials = cord.sharedMaterials;
            var scale = cord.transform.localScale;
            var before = WorldPose(cord);
            var components = GankyilBuildCopy.Components(chosen);
            var pendant = chosen.GetComponentInChildren<MeshFilter>();
            var swing = pendant.name == "Swing" ? pendant.transform : null;
            if (swing)
            {
                swing.parent.localScale = Vector3.one * 1.12f;
                swing.localPosition = Vector3.forward * .00005f;
                PrefabUtility.RecordPrefabInstancePropertyModifications(swing);
                PrefabUtility.RecordPrefabInstancePropertyModifications(swing.parent);
            }
            var prior = (swing ? swing.parent : pendant.transform).localPosition;
            var otherStart = other.GetComponentInChildren<MeshFilter>().transform.position;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var start = pendant.transform.position;
            Fitter.SetFrontDrop(12);
            var preview = Fitter.PreviewEditedFit();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            VerifyGankyilPose(cord, pendant, preview, before, model);
            Assert.That(Fitter.OriginalSetup.Pendant.LocalPosition, Is.EqualTo(prior));
            if (swing)
            {
                Assert.That(Fitter.OriginalSetup.Pivot.Transform, Is.SameAs(swing));
                Assert.That(Fitter.OriginalSetup.Pivot.LocalPosition, Is.EqualTo(swing.localPosition));
                Assert.That(Fitter.OriginalSetup.Overrides.Any(o => o.Target == swing && o.Path == "m_LocalPosition.z"), Is.True);
            }
            var firstMesh = cord.sharedMesh;
            var firstPosition = pendant.transform.position;
            var overrides = PrefabUtility.GetPropertyModifications(chosen);
            Fitter.SetFrontDrop(18);
            var edited = Fitter.PreviewEditedFit();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var secondMesh = cord.sharedMesh;
            var secondPosition = start - Vector3.up * .018f;
            Assert.That(Vector3.Distance(pendant.transform.position, secondPosition), Is.LessThan(.00005f));
            Undo.PerformUndo();
            Assert.That(cord.sharedMesh, Is.EqualTo(firstMesh));
            Assert.That(pendant.transform.position, Is.EqualTo(firstPosition));
            Assert.That(PrefabUtility.GetPropertyModifications(chosen).Select(Change), Is.EquivalentTo(overrides.Select(Change)));
            Undo.PerformRedo();
            Assert.That(cord.sharedMesh, Is.EqualTo(secondMesh));
            Assert.That(Vector3.Distance(pendant.transform.position, secondPosition), Is.LessThan(.00005f));
            VerifyGankyilPose(cord, pendant, edited, before, model);
            Assert.That(GankyilBuildCopy.Components(chosen), Is.EqualTo(components));
            Assert.That(other.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh, Is.SameAs(original));
            Assert.That(other.GetComponentInChildren<MeshFilter>().transform.position, Is.EqualTo(otherStart));
            Assert.That(asset.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh, Is.SameAs(original));
            Assert.That(asset.GetComponentInChildren<MeshFilter>().transform.position, Is.EqualTo(otherStart));

            var id = GlobalObjectId.GetGlobalObjectIdSlow(chosen);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var path = scene.path;
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            chosen = (GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            window.Select(chosen);
            cord = chosen.GetComponentInChildren<SkinnedMeshRenderer>();
            pendant = chosen.GetComponentInChildren<MeshFilter>();
            Assert.That(Fitter.OriginalSetup.Pendant.LocalPosition, Is.EqualTo(prior));
            Assert.That(cord.sharedMesh, Is.SameAs(secondMesh));
            Assert.That(cord.sharedMaterials, Is.EqualTo(materials));
            Assert.That(cord.transform.localScale, Is.EqualTo(scale));
            Assert.That(Fitter.OriginalSetup.BlendShapeWeights, Is.EqualTo(controls));
            VerifyGankyilPose(cord, pendant, edited, before, model);
            CheckAdjustments(cord, original, controls);

            static string Change(PropertyModification change) =>
                $"{change.target.GetInstanceID()}/{change.propertyPath}/{change.value}/{change.objectReference}";
        }

        GameObject SwingPrefab(GameObject model, string platform, bool nested)
        {
            string package = platform == "PC" ? "Pro" : "Mobile";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Assets/Jabulba Gankyil Split {package}/Jabulba Necklace.prefab");
            if (!prefab)
            {
                var root = Object.Instantiate(model);
                var swing = root.GetComponentInChildren<MeshFilter>().transform;
                var parent = new GameObject("Pendant").transform;
                parent.SetParent(root.transform, false);
                parent.localPosition = swing.localPosition;
                swing.name = "Swing";
                swing.SetParent(parent, true);
                prefab = PrefabUtility.SaveAsPrefabAsset(root, folder + "/Gankyil.prefab");
                Object.DestroyImmediate(root);
            }
            if (!nested) return prefab;
            var avatar = new GameObject("Avatar");
            var necklace = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            necklace.transform.SetParent(avatar.transform, false);
            var outer = PrefabUtility.SaveAsPrefabAsset(avatar, folder + "/Avatar.prefab");
            Object.DestroyImmediate(avatar);
            return outer;
        }

        static Vector3[] WorldPose(SkinnedMeshRenderer cord)
        {
            var mesh = new Mesh();
            try
            {
                cord.BakeMesh(mesh, true);
                return mesh.vertices.Select(cord.transform.TransformPoint).ToArray();
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        static void VerifyGankyilPose(SkinnedMeshRenderer cord, MeshFilter pendant, CordFitPreview fit,
            Vector3[] before, string model)
        {
            var positions = WorldPose(cord);
            Assert.That(positions.All(cord.bounds.Contains), Is.True);
            Assert.That((positions.Min(p => p.y) + .5) * 1000, Is.GreaterThanOrEqualTo(fit.RequestedClearanceMm));
            for (int i = 0; i < fit.Vertices.Count; i++)
                Assert.That(Vector3.Distance(fit.Vertices[i], positions[fit.SourceIndices[i]]), Is.LessThan(.00005f));
            for (int i = 0; i < fit.Clasp.Vertices.Count; i++)
            {
                int index = fit.Clasp.SourceIndices[i];
                Assert.That(Vector3.Distance(fit.Clasp.Displacement.MultiplyPoint3x4(before[index]), positions[index]),
                    Is.LessThan(.00005f));
            }
            // Every adjusted polygon lies within 4 mm. Adjacent sections on
            // both models are farther apart. Include every split seam vertex.
            foreach (int a in fit.SourceIndices)
            {
                var ring = fit.SourceIndices.Where(b => Vector3.Distance(before[a], before[b]) < .004f).ToArray();
                Assert.That(ring.Select(b => before[b]).Distinct().Count(), Is.EqualTo(model == "PC" ? 8 : 5));
                foreach (int b in ring)
                    Assert.That(Vector3.Distance(positions[a], positions[b]),
                        Is.EqualTo(Vector3.Distance(before[a], before[b])).Within(.0001f));
            }
            var local = pendant.sharedMesh.vertices;
            var assembly = local.Select(pendant.transform.TransformPoint).ToArray();
            if (pendant.name == "Swing")
            {
                var tube = fit.SourceIndices.Select(i => positions[i]).ToArray();
                foreach (float angle in new[] { -12f, 0f, 12f })
                {
                    var swing = pendant.transform.localToWorldMatrix *
                        Matrix4x4.Rotate(Quaternion.AngleAxis(angle, Vector3.forward));
                    PendantFitTests.CheckThreading(fit, local, swing.inverse, angle, tube);
                }
            }
            Assert.That((assembly.Min(p => p.y) + .5) * 1000, Is.GreaterThanOrEqualTo(fit.Pendant.Clearance.RequestedMm));
            for (int i = 0; i < fit.Pendant.Vertices.Count; i++)
                Assert.That(Vector3.Distance(fit.Pendant.Vertices[i], assembly[fit.Pendant.SourceIndices[i]]), Is.LessThan(.00005f));
        }

        static void CheckAdjustments(SkinnedMeshRenderer renderer, Mesh original, float[] controls)
        {
            var mesh = renderer.sharedMesh;
            Assert.That(mesh.triangles, Is.EqualTo(original.triangles));
            Assert.That(mesh.uv, Is.EqualTo(original.uv));
            Assert.That(mesh.boneWeights, Is.EqualTo(original.boneWeights));
            Assert.That(mesh.bindposes, Is.EqualTo(original.bindposes));
            Assert.That(mesh.blendShapeCount, Is.EqualTo(original.blendShapeCount));
            Assert.That(mesh.normals.All(n => Mathf.Abs(n.magnitude - 1) < .001f), Is.True);
            Assert.That(mesh.tangents.Select(t => t.w), Is.EqualTo(original.tangents.Select(t => t.w)));
            var posed = WorldPose(renderer);
            for (int i = 0; i < controls.Length; ++i)
            {
                Assert.That(renderer.GetBlendShapeWeight(i), Is.EqualTo(controls[i]));
                Assert.That(mesh.GetBlendShapeName(i), Is.EqualTo(original.GetBlendShapeName(i)));
                Assert.That(mesh.GetBlendShapeFrameCount(i), Is.EqualTo(1));
                Assert.That(mesh.GetBlendShapeFrameWeight(i, 0), Is.EqualTo(100));
                var frame = new Vector3[mesh.vertexCount];
                var source = new Vector3[mesh.vertexCount];
                original.GetBlendShapeFrameVertices(i, 0, source, null, null);
                mesh.GetBlendShapeFrameVertices(i, 0, frame, null, null);
                Assert.That(frame, Is.EqualTo(source));
                renderer.SetBlendShapeWeight(i, controls[i] + 10);
                var adjusted = WorldPose(renderer);
                for (int j = 0; j < posed.Length; j++)
                    Assert.That(Vector3.Distance(adjusted[j], posed[j] + renderer.transform.TransformVector(source[j] * .1f)),
                        Is.LessThan(.00005f));
                renderer.SetBlendShapeWeight(i, controls[i]);
            }
        }
    }
}
