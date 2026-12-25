using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    // Applying a fit moves the necklace itself, so that it can be found where it is worn.
    public sealed partial class CordBakeTests
    {
        static readonly Vector3 FarAway = new(0, 1, 3);

        /// <summary>A cord with a pendant and a charm that the tool leaves alone, several meters from an avatar.</summary>
        (GameObject root, Renderer cord, Transform charm) FarFromAvatar(string bones, float yaw = 0, bool fur = false)
        {
            var meshes = new List<Object>();
            var (avatar, _) = AvatarFitTests.BuildAvatar(.06f, meshes);
            // Fur below the cord, right behind a longer pendant.
            if (fur) AvatarFitTests.GrowRuff(avatar, meshes, .065f, .085f, 1.42f, 1.434f);
            avatar.transform.rotation = Quaternion.Euler(0, yaw, 0);
            var root = new GameObject("Necklace");
            var cord = new GameObject("Cord");
            cord.transform.SetParent(root.transform, false);
            if (bones == "None")
            {
                cord.AddComponent<MeshFilter>().sharedMesh = source;
                cord.AddComponent<MeshRenderer>();
            }
            else
            {
                var front = new GameObject("Front bone").transform;
                var back = new GameObject("Back bone").transform;
                front.position = Vector3.forward * .08f;
                back.position = Vector3.back * .08f;
                foreach (var bone in new[] { front, back }) bone.SetParent(root.transform, true);
                var mesh = Object.Instantiate(source);
                mesh.bindposes = new[] { front.worldToLocalMatrix, back.worldToLocalMatrix };
                mesh.boneWeights = mesh.vertices.Select(point => Mathf.InverseLerp(-.08f, .08f, point.z)).Select(share => share >= .5f
                    ? new BoneWeight { boneIndex0 = 0, weight0 = share, boneIndex1 = 1, weight1 = 1 - share }
                    : new BoneWeight { boneIndex0 = 1, weight0 = 1 - share, boneIndex1 = 0, weight1 = share }).ToArray();
                AssetDatabase.CreateAsset(mesh, folder + "/Skinned.asset");
                var skin = cord.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = mesh;
                skin.bones = new[] { front, back };
                skin.rootBone = front;
                var bounds = new Bounds(front.InverseTransformPoint(mesh.bounds.center), mesh.bounds.size);
                bounds.Expand(.04f);
                skin.localBounds = bounds;
            }
            var charm = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            charm.name = "Ignore";
            charm.SetParent(root.transform, false);
            charm.localPosition = new Vector3(.01f, -.03f, .09f);
            charm.localScale = Vector3.one * .003f;
            root.transform.position = FarAway;
            window.Select(root);
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            pendant.name = "Pendant";
            pendant.SetParent(root.transform, false);
            pendant.position = Fitter.Landmark(CordLandmark.Front).Value;
            pendant.localScale = new Vector3(.006f, fur ? .05f : .006f, .006f);
            if (bones == "Outside")
                foreach (var bone in ((SkinnedMeshRenderer)cord.GetComponent<Renderer>()).bones) bone.SetParent(null, true);
            support.SetActive(false);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(root);
            Fitter.SelectAvatar(avatar);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            return (root, cord.GetComponent<Renderer>(), charm);
        }

        static float Apart(Vector3[] a, Vector3[] b)
        {
            Assert.That(a.Length, Is.EqualTo(b.Length), "Something is missing or drawn twice.");
            return a.Zip(b, Vector3.Distance).Max();
        }

        static void AssertWorn(CordFitPreview fit, Renderer cord)
        {
            foreach (var (part, vertices, indices) in new[] { (cord, fit.Vertices, fit.SourceIndices), (fit.Pendant.Renderer, fit.Pendant.Vertices, fit.Pendant.SourceIndices) })
            {
                var drawn = Drawn(part);
                Assert.That(Apart(indices.Select(i => drawn[i]).ToArray(), vertices.ToArray()), Is.LessThan(.00005f), part.name);
            }
        }

        /// <summary>The light falls on the cord as its shape says, also after the necklace turned.</summary>
        static void AssertShaded(Renderer cord)
        {
            var mesh = new Mesh();
            if (cord is SkinnedMeshRenderer skin) skin.BakeMesh(mesh, true);
            else EditorUtility.CopySerialized(cord.GetComponent<MeshFilter>().sharedMesh, mesh);
            var shaded = mesh.normals;
            mesh.RecalculateNormals();
            float worst = shaded.Zip(mesh.normals, Vector3.Angle).Max();
            Object.DestroyImmediate(mesh);
            Assert.That(worst, Is.LessThan(30));
        }

        [TestCase("None", 0)]
        [TestCase("Inside", 0)]
        [TestCase("Inside", 120)]
        public void ApplyingAFitMovesTheWholeNecklaceToTheAvatar(string bones, float yaw)
        {
            var (root, cord, charm) = FarFromAvatar(bones, yaw, bones == "None");
            // The pendant and the cord then rest on different surfaces.
            if (bones == "None") Fitter.SetPendantFur(0);
            var before = Drawn(cord);
            var pendant = root.transform.Find("Pendant");
            var beside = pendant.position - charm.position;
            var fit = Fitter.PreviewEditedFit();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);

            // The front of this cord is .08 m from the middle, where the object is.
            Assert.That(Vector3.Distance(root.transform.position, fit.Front), Is.LessThan(.1f));
            Assert.That(Vector3.Angle(root.transform.forward, Quaternion.Euler(0, yaw, 0) * Vector3.forward), Is.LessThan(5));
            AssertWorn(fit, cord);
            AssertShaded(cord);
            Assert.That(Vector3.Distance(root.transform.rotation * beside, pendant.position - charm.position), Is.LessThan(.0001f),
                "What the tool leaves alone comes along.");

            Undo.PerformUndo();
            Assert.That(root.transform.position, Is.EqualTo(FarAway));
            Assert.That(Apart(Drawn(cord), before), Is.LessThan(.00001f));
            Undo.PerformRedo();
            AssertWorn(fit, cord);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(root.transform.position, Is.EqualTo(FarAway));
            Assert.That(Apart(Drawn(cord), before), Is.LessThan(.00001f));
        }

        [TestCase("Inside")]
        [TestCase("Outside")]
        public void TheBoundsOfAFittedCordLeaveOutItsOldPlace(string bones)
        {
            var (root, renderer, _) = FarFromAvatar(bones);
            var cord = (SkinnedMeshRenderer)renderer;
            foreach (float drop in new[] { 0f, 30f })
            {
                Fitter.SetFrontDrop(drop);
                var fit = Fitter.PreviewEditedFit();
                Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
                if (bones == "Outside") Assert.That(root.transform.position, Is.EqualTo(FarAway), "The cord follows its bones, not the necklace.");
                AssertWorn(fit, cord);
                var drawn = Drawn(cord).Select(cord.rootBone.InverseTransformPoint).ToArray();
                var bounds = cord.localBounds;
                for (int axis = 0; axis < 3; axis++)
                {
                    // The creator left 20 mm on every side.
                    Assert.That(drawn.Min(point => point[axis]) - bounds.min[axis], Is.EqualTo(.02f).Within(.0002f));
                    Assert.That(bounds.max[axis] - drawn.Max(point => point[axis]), Is.EqualTo(.02f).Within(.0002f));
                }
            }
        }

        [Test]
        public void EveryFitOnOneNeckCanBeShownAfterTheNecklaceIsAttached()
        {
            var (root, cord, _) = FarFromAvatar("Inside");
            var first = Fitter.PreviewEditedFit();
            var high = Bake();
            Assert.That(high, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Fitter.SetFrontDrop(30);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.MoveUnderBone(HumanBodyBones.Spine), Is.True);
            Fitter.SetFrontDrop(60);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(window.SwitchToFit(high), Is.True, Fitter.HistoryProblem);
            AssertWorn(first, cord);

            // Its old place is not under the bone.
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Vector3.Distance(root.transform.position, first.Front), Is.LessThan(.1f));
        }

        [Test]
        public void WithoutASkeletonTheNecklaceStaysWhereItWasPut()
        {
            Fitter.SetHorizontalShift(5);
            var place = first.transform.position;
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(first.transform.position, Is.EqualTo(place), "The next fit starts from here.");
            Assert.That(window.Step, Is.Not.EqualTo(FitStep.Adjust));
        }

        [Test]
        public void APrefabMovedByAScriptIsStillRestoredToItsPlace()
        {
            var (root, _, _) = FarFromAvatar("None");
            root = PrefabUtility.SaveAsPrefabAssetAndConnect(root, folder + "/Necklace.prefab", InteractionMode.AutomatedAction);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(root);
            root.transform.position = FarAway + Vector3.right;
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(root.transform.position, Is.EqualTo(FarAway + Vector3.right));
        }
    }
}
