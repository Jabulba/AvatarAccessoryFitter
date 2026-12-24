using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public partial class CordBakeTests
    {
        static Component[] PhysBones(GameObject root) =>
            root.GetComponentsInChildren<Component>(true).Where(part => part && part.GetType().Name == "VRCPhysBone").ToArray();

        /// <summary>Every vertex that is drawn, in world space.</summary>
        static Vector3[] Drawn(GameObject root) => root.GetComponentsInChildren<Renderer>().Where(part => part.enabled)
            .OrderBy(part => part.name.Replace(" (swinging)", "")).SelectMany(part => part is SkinnedMeshRenderer skin ? WorldPose(skin)
                : part.GetComponent<MeshFilter>().sharedMesh.vertices.Select(part.transform.TransformPoint)).ToArray();

        /// <summary>A PhysBone turns around x first, then y, then z, which is not Unity's order.</summary>
        static Quaternion LimitTurn(float x, float y, float z) =>
            Quaternion.AngleAxis(z, Vector3.forward) * Quaternion.AngleAxis(y, Vector3.up) * Quaternion.AngleAxis(x, Vector3.right);

        /// <summary>One of the test necklaces from Blender, fitted to an avatar.</summary>
        GameObject Wear(string model, System.Func<GameObject, GameObject> prepare = null)
        {
            var (avatar, _) = AvatarFitTests.BuildAvatar(.06f, new List<Object>());
            var necklace = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Packages/com.jabulba.avatar-accessory-fitter/Tests/Editor/Necklaces/{model}.fbx"));
            if (prepare != null) necklace = prepare(necklace);
            window.ChooseNecklace(necklace);
            window.ChooseAvatar(avatar);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.StartFitting();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            return necklace;
        }

        [Test]
        public void BonesInTheNecklaceFollowTheFit([Values("GoodRig", "OneBone", "PendantBoneOnly")] string model)
        {
            var loose = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Packages/com.jabulba.avatar-accessory-fitter/Tests/Editor/Necklaces/{model}.fbx"));
            var original = Drawn(loose);
            var necklace = Wear(model);
            var bones = necklace.GetComponentsInChildren<SkinnedMeshRenderer>().SelectMany(skin => skin.bones).Distinct().ToArray();
            Transform Before(Transform bone) => loose.GetComponentsInChildren<Transform>().Single(node => node.name == bone.name);
            void AssertFollowed(string when)
            {
                var worn = Drawn(necklace);
                foreach (var bone in bones)
                {
                    float Away(Vector3 point, Vector3[] shape) => shape.Min(vertex => Vector3.Distance(vertex, point));
                    Assert.That(Away(bone.position, worn), Is.EqualTo(Away(Before(bone).position, original)).Within(.002f), bone.name + " " + when);
                }
            }
            AssertFollowed("after the first fit");
            var first = Drawn(necklace);
            var fit = Fitter.FitVersions[^1];

            window.ChangeFit();
            Fitter.SetFrontDrop(15);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            AssertFollowed("after another fit");
            Assert.That(window.SwitchToFit(fit), Is.True, Fitter.HistoryProblem);
            Assert.That(Apart(Drawn(necklace), first), Is.LessThan(.00002f));
            AssertFollowed("back in the first fit");
            var front = Fitter.PreviewEditedFit().Front;
            Assert.That(first.Min(point => Vector3.Distance(point, front)), Is.LessThan(.003f), "Fitting again gives another result.");
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Apart(Drawn(necklace), original), Is.LessThan(.00002f));
            foreach (var bone in bones) Assert.That(bone.localPosition, Is.EqualTo(Before(bone).localPosition), bone.name);
        }

        /// <summary>The PhysBone of a necklace that came with one: which bone it moves, how, and how far.</summary>
        static string OwnBone(GameObject necklace)
        {
            using var values = new SerializedObject(PhysBones(necklace).Single());
            var moves = values.FindProperty("rootTransform").objectReferenceValue as Transform;
            return $"{moves?.name} {moves && moves.IsChildOf(necklace.transform)} {values.FindProperty("pull").floatValue} {values.FindProperty("limitType").intValue} " +
                $"{values.FindProperty("maxAngleX").floatValue} {values.FindProperty("maxAngleZ").floatValue} {values.FindProperty("limitRotation").vector3Value}";
        }

        GameObject WithOwnBone(GameObject loose)
        {
            var type = System.AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone")).First(found => found != null);
            var pendant = loose.GetComponentsInChildren<Transform>().Single(node => node.name == "PendantBone");
            using var values = new SerializedObject(loose.AddComponent(type));
            values.FindProperty("rootTransform").objectReferenceValue = pendant;
            values.FindProperty("endpointPosition").vector3Value = pendant.InverseTransformPoint(pendant.position + Vector3.down * .02f);
            values.FindProperty("pull").floatValue = .33f;
            values.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAssetAndConnect(loose, folder + "/Own.prefab", InteractionMode.AutomatedAction);
            return loose;
        }

        [Test]
        public void OnlyTheLimitsOfAPhysBoneChangeAndComeBack()
        {
            if (!NecklaceFitter.HasPhysBones) Assert.Ignore("Install the VRChat Avatars SDK.");
            var necklace = Wear("GoodRig", WithOwnBone);
            var before = OwnBone(necklace);
            Assert.That(window.Step, Is.EqualTo(FitStep.Swing));
            Assert.That(window.SwingAdvice.Suggested, Is.EqualTo(OwnSwing.FixLimits), window.SwingAdvice.Reason);
            var still = Drawn(necklace);
            Assert.That(window.SetUpSwing(new SwingSettings { on = true, own = OwnSwing.FixLimits }), Is.True, Fitter.SwingError);
            Assert.That(Apart(Drawn(necklace), still), Is.LessThan(.00002f), "The necklace moved.");
            var after = OwnBone(necklace);
            Assert.That(after, Does.StartWith("PendantBone True 0.33 1"));
            Undo.PerformUndo();
            Assert.That(OwnBone(necklace), Is.EqualTo(before));
            Assert.That(Fitter.Swings, Is.False);
            Undo.PerformRedo();
            Assert.That(OwnBone(necklace), Is.EqualTo(after));

            window.ChangeFit();
            Fitter.SetFrontDrop(6);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.Swings, Is.True);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(OwnBone(necklace), Is.EqualTo(before));
        }

        [Test]
        public void AnyPendantSwingsAroundTheCordWithoutGoingIntoTheBody(
            [Values("PlainSplit", "BadWeights", "OpenCord")] string model)
        {
            if (!NecklaceFitter.HasPhysBones) Assert.Ignore("Install the VRChat Avatars SDK.");
            var necklace = Wear(model);
            Assert.That(window.Step, Is.EqualTo(FitStep.Swing));
            Assert.That(PhysBones(necklace), Is.Empty, "Nobody asked for a swing yet.");

            var still = Drawn(necklace);
            window.PlaySwing();
            Assert.That(window.PlaysSwing, Is.True);
            Assert.That(window.SetUpSwing(new SwingSettings { on = true, lightness = 1 }), Is.True, Fitter.SwingError);
            Assert.That(window.PlaysSwing, Is.False);
            Assert.That(window.Step, Is.EqualTo(FitStep.Attach));
            var bone = PhysBones(necklace).Single();
            var resting = Drawn(necklace);
            Assert.That(resting.Select((point, i) => Vector3.Distance(point, still[i])).Max(), Is.LessThan(.00002f), "The necklace moved.");
            var front = Fitter.PreviewEditedFit().Front;
            Assert.That(Vector3.Distance(bone.transform.position, front), Is.LessThan(.003f));

            // Turn the pendant all around its limit, the way a PhysBone does.
            using var values = new SerializedObject(bone);
            var end = values.FindProperty("endpointPosition").vector3Value;
            var axis = Quaternion.FromToRotation(Vector3.up, end) * LimitTurn(values.FindProperty("limitRotation.x").floatValue, values.FindProperty("limitRotation.y").floatValue, values.FindProperty("limitRotation.z").floatValue) * Vector3.up;
            float degrees = values.FindProperty("maxAngleX").floatValue;
            Assert.That(Vector3.Angle(end, axis), Is.LessThanOrEqualTo(degrees + .01f), "The limit has to include the resting pose.");
            var rest = bone.transform.localRotation;
            float Depth(IEnumerable<Vector3> points) => points.Min(point =>
            {
                var chest = point - new Vector3(0, 1.2f, 0);
                return new Vector3(chest.x / .18f, chest.y / .28f, chest.z / .12f).magnitude - 1;
            }) * .12f;
            float before = Depth(resting), farthest = 0;
            for (int i = 0; i < 8; i++)
            {
                var edge = Quaternion.AngleAxis(i * 45, axis) * (Quaternion.AngleAxis(degrees, Vector3.Cross(axis, Vector3.right)) * axis);
                bone.transform.localRotation = rest * Quaternion.FromToRotation(end, edge);
                var turned = Drawn(necklace);
                Assert.That(Depth(turned), Is.GreaterThan(Mathf.Min(before, .001f) - .0015f), "The pendant goes into the body.");
                var moved = Enumerable.Range(0, turned.Length).Where(k => Vector3.Distance(turned[k], resting[k]) > .0001f).ToArray();
                farthest = Mathf.Max(farthest, moved.Select(k => Vector3.Distance(turned[k], resting[k])).DefaultIfEmpty().Max());
                foreach (int k in moved)
                    Assert.That(Vector3.Distance(turned[k], front), Is.EqualTo(Vector3.Distance(resting[k], front)).Within(.004f), "The pendant changed its shape.");
            }
            Assert.That(farthest, Is.GreaterThan(.02f), "The pendant should really swing.");
            bone.transform.localRotation = rest;

            Undo.PerformUndo();
            Assert.That(PhysBones(necklace), Is.Empty);
            Undo.PerformRedo();
            Assert.That(PhysBones(necklace).Length, Is.EqualTo(1));

            // Another fit keeps the chosen feel.
            window.ChangeFit();
            Fitter.SetFrontDrop(6);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            bone = PhysBones(necklace).Single();
            Assert.That(Vector3.Distance(bone.transform.position, Fitter.PreviewEditedFit().Front), Is.LessThan(.003f));
            Assert.That(Fitter.Swing.lightness, Is.EqualTo(1));

            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(PhysBones(necklace), Is.Empty);
            Assert.That(necklace.GetComponentsInChildren<Renderer>(true).All(part => part.enabled && !part.forceRenderingOff && !part.name.Contains("swinging")), Is.True);
        }
    }
}
