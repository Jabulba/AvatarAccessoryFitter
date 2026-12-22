using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class SkinnedFittingSurfaceTests
    {
        const float MaxPositionError = .0001f;

        [TestCase(false)]
        [TestCase(true)]
        public void AnUnreadableShirtFollowsBoneAndBlendShapeChangesWithoutReselection(bool mirrored)
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var previousSelection = Selection.objects;
            var avatar = new GameObject("Avatar");
            var mesh = new Mesh();
            try
            {
                avatar.transform.SetPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(12, 34, 56));
                avatar.transform.localScale = new Vector3(mirrored ? -2 : 2, 3, 4);
                var shirt = new GameObject("Skinned shirt").AddComponent<SkinnedMeshRenderer>();
                shirt.transform.SetParent(avatar.transform, false);
                shirt.transform.localRotation = Quaternion.Euler(20, 35, 45);
                shirt.transform.localScale = new Vector3(.5f, 1.5f, 2);
                var shoulder = new GameObject("Shoulder").transform;
                shoulder.SetParent(shirt.transform, false);

                mesh.vertices = new[] { Vector3.zero, new Vector3(.2f, 0, 0), new Vector3(0, .3f, 0) };
                mesh.triangles = new[] { 0, 1, 2 };
                mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
                var anchored = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
                var movesWithShoulder = new BoneWeight { boneIndex0 = 1, weight0 = 1 };
                mesh.boneWeights = new[] { anchored, movesWithShoulder, anchored };
                mesh.AddBlendShapeFrame("Raised collar", 100,
                    new[] { Vector3.zero, Vector3.zero, new Vector3(0, .08f, .04f) }, null, null);
                mesh.UploadMeshData(true);
                shirt.sharedMesh = mesh;
                shirt.rootBone = shirt.transform;
                shirt.bones = new[] { shirt.transform, shoulder };

                var necklace = new GameObject("Necklace");
                necklace.transform.SetParent(avatar.transform, false);
                window.Workflow.SelectNecklace(necklace);
                Selection.activeGameObject = shirt.gameObject;
                window.AddSelectedFittingSurfaces();

                AssertPose(window, shirt, new Vector3(.2f, 0, 0), new Vector3(0, .3f, 0));

                shoulder.SetLocalPositionAndRotation(new Vector3(.04f, -.02f, .04f), Quaternion.Euler(0, 0, 90));
                AssertPose(window, shirt, new Vector3(.04f, .18f, .04f), new Vector3(0, .3f, 0));

                shoulder.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                AssertPose(window, shirt, new Vector3(.2f, 0, 0), new Vector3(0, .3f, 0));

                shirt.SetBlendShapeWeight(0, 50);
                AssertPose(window, shirt, new Vector3(.2f, 0, 0), new Vector3(0, .34f, .02f));

                shoulder.SetLocalPositionAndRotation(new Vector3(.04f, -.02f, .04f), Quaternion.Euler(0, 0, 90));
                shirt.SetBlendShapeWeight(0, 75);
                AssertPose(window, shirt, new Vector3(.04f, .18f, .04f), new Vector3(0, .36f, .03f));
                Assert.That(shoulder.localPosition, Is.EqualTo(new Vector3(.04f, -.02f, .04f)));
                Assert.That(Quaternion.Angle(shoulder.localRotation, Quaternion.Euler(0, 0, 90)), Is.LessThan(.01f));
                Assert.That(shirt.GetBlendShapeWeight(0), Is.EqualTo(75));
                Assert.That(shirt.sharedMesh, Is.SameAs(mesh));
                Assert.That(mesh.isReadable, Is.False);
            }
            finally
            {
                Selection.objects = previousSelection;
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(avatar);
                Object.DestroyImmediate(mesh);
            }
        }

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void AnImportedSurfaceKeepsItsSourceMeshImporterAndActivePose(string platform)
        {
            string path = $"Assets/AAFTestFixtures/{platform}/Jabulba.fbx";
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (!importer) Assert.Ignore($"Import the {platform} Gankyil fixture at {path} to run this check.");
            Assert.That(importer.isReadable, Is.False);
            var modelFile = File.ReadAllBytes(path);
            var metadata = File.ReadAllBytes(path + ".meta");
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var previousSelection = Selection.objects;
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            try
            {
                var renderer = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Single(candidate => candidate.name == "Necklace");
                var source = renderer.sharedMesh;
                Assert.That(source.isReadable, Is.False);
                Assert.That(source.blendShapeCount, Is.GreaterThan(0));

                window.Workflow.SelectNecklace(instance);
                Selection.activeGameObject = renderer.gameObject;
                window.AddSelectedFittingSurfaces();
                var original = window.Workflow.CaptureFittingSurface();
                Assert.That(original.HasUsableSurface, Is.True);
                Assert.That(original.Triangles.Count, Is.GreaterThan(1));

                var position = renderer.transform.localPosition + Vector3.up * .01f;
                var rotation = renderer.transform.localRotation * Quaternion.Euler(10, 0, 0);
                renderer.transform.SetLocalPositionAndRotation(position, rotation);
                renderer.SetBlendShapeWeight(0, 70);
                var posed = window.Workflow.CaptureFittingSurface();
                Assert.That(posed.HasUsableSurface, Is.True);
                Assert.That(posed.Selections[0].Source, Is.SameAs(renderer.gameObject));
                Assert.That(posed.Triangles[0].A, Is.Not.EqualTo(original.Triangles[0].A));
                Assert.That(renderer.sharedMesh, Is.SameAs(source));
                Assert.That(source.isReadable, Is.False);
                Assert.That(renderer.GetBlendShapeWeight(0), Is.EqualTo(70));
                Assert.That(renderer.transform.localPosition, Is.EqualTo(position));
                Assert.That(Quaternion.Angle(renderer.transform.localRotation, rotation), Is.LessThan(.001f));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(modelFile));
                Assert.That(File.ReadAllBytes(path + ".meta"), Is.EqualTo(metadata));
                TestContext.WriteLine($"{platform}: captured {posed.Triangles.Count} triangles with " +
                    $"active shape {source.GetBlendShapeName(0)}.");
            }
            finally
            {
                Selection.objects = previousSelection;
                Undo.ClearUndo(window.Workflow);
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(instance);
            }
        }

        static void AssertPose(NecklaceFitterWindow window, SkinnedMeshRenderer shirt, Vector3 posedB, Vector3 posedC)
        {
            var preview = window.Workflow.CaptureFittingSurface();
            Assert.That(preview.HasUsableSurface, Is.True);
            Assert.That(preview.Selections, Has.Count.EqualTo(1));
            Assert.That(preview.Selections[0].Source, Is.SameAs(shirt.gameObject));
            Assert.That(preview.Triangles, Has.Count.EqualTo(1));

            var triangle = preview.Triangles[0];
            var worldB = shirt.transform.TransformPoint(posedB);
            var worldC = shirt.transform.TransformPoint(posedC);
            var otherCorners = new[] { triangle.B, triangle.C };
            Assert.That(Vector3.Distance(triangle.A, shirt.transform.position), Is.LessThan(MaxPositionError));
            Assert.That(otherCorners, Has.Some.Matches<Vector3>(p => Vector3.Distance(p, worldB) < MaxPositionError));
            Assert.That(otherCorners, Has.Some.Matches<Vector3>(p => Vector3.Distance(p, worldC) < MaxPositionError));

            var center = (posedB + posedC) / 3;
            var outside = shirt.transform.TransformPoint(center + .001f * Vector3.forward);
            var inside = shirt.transform.TransformPoint(center - .001f * Vector3.forward);
            Assert.That(Vector3.Dot(outside - triangle.A, triangle.Normal), Is.Positive);
            Assert.That(Vector3.Dot(inside - triangle.A, triangle.Normal), Is.Negative);

            CompareUnitySnapshots(shirt, new[] { shirt.transform.position, worldB, worldC });
        }

        static void CompareUnitySnapshots(SkinnedMeshRenderer renderer, Vector3[] visible)
        {
            var snapshot = new Mesh();
            try
            {
                renderer.BakeMesh(snapshot);
                var defaultVertices = snapshot.vertices;
                renderer.BakeMesh(snapshot, false);
                var explicitFalseVertices = snapshot.vertices;
                renderer.BakeMesh(snapshot, true);
                var compensatedVertices = snapshot.vertices;

                var transform = renderer.transform;
                var positionAndRotation = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
                float doubleScaleError = 0;
                float defaultWorldError = 0;
                float compensatedWorldError = 0;
                for (int i = 0; i < visible.Length; i++)
                {
                    Assert.That(Vector3.Distance(defaultVertices[i], explicitFalseVertices[i]), Is.LessThan(.000001f));
                    doubleScaleError = Mathf.Max(doubleScaleError,
                        Vector3.Distance(transform.TransformPoint(defaultVertices[i]), visible[i]));
                    defaultWorldError = Mathf.Max(defaultWorldError,
                        Vector3.Distance(positionAndRotation.MultiplyPoint3x4(defaultVertices[i]), visible[i]));
                    compensatedWorldError = Mathf.Max(compensatedWorldError,
                        Vector3.Distance(transform.TransformPoint(compensatedVertices[i]), visible[i]));
                }
                Assert.That(doubleScaleError, Is.GreaterThan(MaxPositionError));
                Assert.That(defaultWorldError, Is.LessThan(MaxPositionError));
                Assert.That(compensatedWorldError, Is.LessThan(MaxPositionError));
                TestContext.WriteLine($"Maximum world position error in metres: default/false {defaultWorldError:E4}, " +
                    $"true {compensatedWorldError:E4}, default/false with repeated scale {doubleScaleError:E4}.");
            }
            finally
            {
                Object.DestroyImmediate(snapshot);
            }
        }
    }
}
