using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class SkinnedFittingSurfaceTests
    {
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
                shirt.SetBlendShapeWeight(0, 50);
                AssertPose(window, shirt, new Vector3(.2f, 0, 0), new Vector3(0, .34f, .02f));

                shoulder.SetLocalPositionAndRotation(new Vector3(.04f, -.02f, .04f), Quaternion.Euler(0, 0, 90));
                AssertPose(window, shirt, new Vector3(.04f, .18f, .04f), new Vector3(0, .34f, .02f));
                Assert.That(shoulder.localPosition, Is.EqualTo(new Vector3(.04f, -.02f, .04f)));
                Assert.That(Quaternion.Angle(shoulder.localRotation, Quaternion.Euler(0, 0, 90)), Is.LessThan(.01f));
                Assert.That(shirt.GetBlendShapeWeight(0), Is.EqualTo(50));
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
            const float maxPositionError = .0001f;
            Assert.That(Vector3.Distance(triangle.A, shirt.transform.position), Is.LessThan(maxPositionError));
            Assert.That(otherCorners, Has.Some.Matches<Vector3>(p => Vector3.Distance(p, worldB) < maxPositionError));
            Assert.That(otherCorners, Has.Some.Matches<Vector3>(p => Vector3.Distance(p, worldC) < maxPositionError));

            var center = (posedB + posedC) / 3;
            var outside = shirt.transform.TransformPoint(center + .001f * Vector3.forward);
            var inside = shirt.transform.TransformPoint(center - .001f * Vector3.forward);
            Assert.That(Vector3.Dot(outside - triangle.A, triangle.Normal), Is.Positive);
            Assert.That(Vector3.Dot(inside - triangle.A, triangle.Normal), Is.Negative);
        }
    }
}
