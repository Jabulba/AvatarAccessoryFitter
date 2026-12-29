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
        static string OwnBone(GameObject necklace) => string.Join("\n", PhysBones(necklace).Select(OwnBone).OrderBy(text => text));

        static string OwnBone(Component bone)
        {
            using var values = new SerializedObject(bone);
            var moves = values.FindProperty("rootTransform").objectReferenceValue as Transform;
            return $"{moves?.name} {moves && moves.IsChildOf(bone.transform)} {values.FindProperty("pull").floatValue} {values.FindProperty("limitType").intValue} " +
                $"{values.FindProperty("maxAngleX").floatValue} {values.FindProperty("maxAngleZ").floatValue} {values.FindProperty("limitRotation").vector3Value}";
        }

        GameObject WithOwnBone(GameObject loose) => WithOwnBones(loose, "PendantBone");

        static void AddPhysBone(GameObject loose, Transform moved)
        {
            var type = System.AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone")).First(found => found != null);
            using var values = new SerializedObject(loose.AddComponent(type));
            values.FindProperty("rootTransform").objectReferenceValue = moved;
            values.FindProperty("endpointPosition").vector3Value = moved.InverseTransformPoint(moved.position + Vector3.down * .02f);
            values.FindProperty("pull").floatValue = .33f;
            values.ApplyModifiedPropertiesWithoutUndo();
        }

        GameObject WithOwnBones(GameObject loose, params string[] names)
        {
            foreach (var moved in loose.GetComponentsInChildren<Transform>().Where(node => names.Contains(node.name)))
                AddPhysBone(loose, moved);
            PrefabUtility.SaveAsPrefabAssetAndConnect(loose, folder + "/Own.prefab", InteractionMode.AutomatedAction);
            return loose;
        }

        [Test]
        public void APendantThatTurnsAtTheCordStaysOnItHoweverWideItSwings()
        {
            if (!NecklaceFitter.HasPhysBones) Assert.Ignore("Install the VRChat Avatars SDK.");
            // Its PhysBone allows 45 degrees. The fit is not applied when there is a warning.
            Wear("OpenCord", loose => WithOwnBones(loose, "Pendant"));
            Assert.That(Fitter.PreviewEditedFit().SwingPivot, Is.Not.Null);
        }

        [Test]
        public void APendantThatTurnsBehindTheCordIsReported()
        {
            if (!NecklaceFitter.HasPhysBones) Assert.Ignore("Install the VRChat Avatars SDK.");
            var pendant = HangPendant().transform;
            var hinge = new GameObject("Hinge").transform;
            hinge.SetParent(first.transform, false);
            hinge.position = pendant.position;
            pendant.SetParent(hinge, true);
            WithOwnBones(first, "Hinge");
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Fitter.ReviewBake().Failures, Has.None.Contains("swing pivot"));
            // It looks the same, but a swing to the side now lifts it off the cord.
            hinge.position += Vector3.back * .02f;
            pendant.position -= Vector3.back * .02f;
            Assert.That(Fitter.ReviewBake().Failures, Has.Some.Contains("swing pivot"));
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
        public void AnyNecklaceSwingsWithoutGoingIntoTheBody(
            [Values("PlainSplit", "BadWeights", "OpenCord")] string model)
        {
            if (!NecklaceFitter.HasPhysBones) Assert.Ignore("Install the VRChat Avatars SDK.");
            if (!Application.isBatchMode) Assert.Ignore("Run this with -batchmode. Otherwise the preview in the Scene view can hide the necklace that is checked here.");
            // A pendant that already turns around the right point needs no bone of its own, unless the cord moves too.
            bool cordStill = model == "OpenCord", cameWithOne = model == "BadWeights", looseSides = cameWithOne;
            var necklace = Wear(model, cameWithOne ? WithOwnBone : null);
            void AssertAsItCame(GameObject root)
            {
                if (cameWithOne) Assert.That(OwnBone(root), Is.EqualTo("PendantBone True 0.33 0 45 45 (0.00, 0.00, 0.00)"));
                else Assert.That(PhysBones(root), Is.Empty);
                Assert.That(root.GetComponentsInChildren<Renderer>(true).All(part => part.enabled && !part.forceRenderingOff && !part.name.Contains("swinging")), Is.True);
            }
            Assert.That(window.Step, Is.EqualTo(FitStep.Swing));
            Assert.That(window.SwingAdvice?.Suggested, Is.EqualTo(cameWithOne ? OwnSwing.Replace : (OwnSwing?)null));
            // Nobody asked for a swing yet.
            AssertAsItCame(necklace);

            var still = Drawn(necklace);
            window.PlaySwing();
            Assert.That(window.PlaysSwing, Is.True);
            var chosen = new SwingSettings { on = true, lightness = 1, ownCordDegrees = cordStill, looseSides = looseSides, own = cameWithOne ? OwnSwing.Replace : OwnSwing.Keep };
            Assert.That(window.SetUpSwing(chosen), Is.True, Fitter.SwingError);
            Assert.That(window.PlaysSwing, Is.False);
            Assert.That(window.Step, Is.EqualTo(FitStep.Attach));
            var physBone = PhysBones(necklace).Single();
            // One PhysBone moves everything. The pendant hangs from the front of the cord.
            Transform[] BonesOf() => cordStill ? new[] { physBone.transform } : physBone.GetComponentsInChildren<Transform>().Where(bone => bone.name != "Still").ToArray();
            var bones = BonesOf();
            Assert.That(bones, Has.Length.EqualTo(cordStill ? 1 : looseSides ? 5 : 3));
            var pendant = cordStill ? bones[0] : bones.Single(bone => bone.name == "Pendant Swing");
            var resting = Drawn(necklace);
            Assert.That(Apart(resting, still), Is.LessThan(.00002f), "The necklace moved.");
            var front = Fitter.PreviewEditedFit().Front;
            Assert.That(Vector3.Distance(pendant.position, front), Is.LessThan(.003f));

            float Depth(IEnumerable<Vector3> points) => points.Min(point =>
            {
                var chest = point - new Vector3(0, 1.2f, 0);
                return new Vector3(chest.x / .18f, chest.y / .28f, chest.z / .12f).magnitude - 1;
            }) * .12f;
            float before = Depth(resting);
            using (var values = new SerializedObject(physBone))
            {
                Assert.That(values.FindProperty("version").intValue, Is.EqualTo(1), "Unity makes older PhysBones in Play mode.");
                var end = values.FindProperty("endpointPosition").vector3Value;
                int LevelOf(Transform bone) => bone == physBone.transform ? 0 : LevelOf(bone.parent) + 1;
                int deepest = bones.Max(LevelOf);
                // Turn a bone to the edge of its limit, the way a PhysBone does.
                void Turn(Transform bone, float around)
                {
                    float At(string name)
                    {
                        var curve = values.FindProperty(name.Replace(".x", "X").Replace(".y", "Y").Replace(".z", "Z") + "Curve").animationCurveValue;
                        return values.FindProperty(name).floatValue * (curve.length == 0 ? 1 : curve.Evaluate((float)LevelOf(bone) / Mathf.Max(1, deepest)));
                    }
                    float degrees = At("maxAngleX");
                    var turn = LimitTurn(At("limitRotation.x"), At("limitRotation.y"), At("limitRotation.z"));
                    if (values.FindProperty("limitType").intValue == 3)
                    {
                        // A square: one angle up and down, one to the sides.
                        float sides = At("maxAngleZ");
                        var from = Quaternion.Inverse(turn) * end.normalized;
                        Assert.That(end, Is.EqualTo(Vector3.down), "Which way is up?");
                        Assert.That(Mathf.Abs(Mathf.Atan2(-from.z, -from.y)) * Mathf.Rad2Deg, Is.LessThanOrEqualTo(degrees + .1f), "The limit has to include the resting pose.");
                        Assert.That(Mathf.Abs(Mathf.Asin(from.x)) * Mathf.Rad2Deg, Is.LessThanOrEqualTo(sides + .1f), "The limit has to include the resting pose.");
                        var edge = Quaternion.Euler(0, 0, around) * Vector3.right;
                        edge /= Mathf.Max(Mathf.Abs(edge.x), Mathf.Abs(edge.y));
                        bone.localRotation *= Quaternion.FromToRotation(end, turn * (Quaternion.AngleAxis(edge.x * degrees, Vector3.right) * (Quaternion.AngleAxis(edge.y * sides, Vector3.forward) * Vector3.down)));
                        return;
                    }
                    var axis = Quaternion.FromToRotation(Vector3.up, end) * turn * Vector3.up;
                    Assert.That(Vector3.Angle(end, axis), Is.LessThanOrEqualTo(degrees + .01f), "The limit has to include the resting pose.");
                    bone.localRotation *= Quaternion.FromToRotation(end, Quaternion.AngleAxis(around, axis) * (Quaternion.AngleAxis(degrees, Vector3.Cross(axis, Vector3.right)) * axis));
                }
                var rest = bones.Select(bone => bone.localRotation).ToArray();
                void Rest()
                {
                    for (int i = 0; i < bones.Length; i++) bones[i].localRotation = rest[i];
                }
                Vector3[] AssertOutside(string what)
                {
                    var turned = Drawn(necklace);
                    Assert.That(Depth(turned), Is.GreaterThan(Mathf.Min(before, .001f) - .0025f), what + " goes into the body.");
                    // The pendant turns around the front of the cord. The cord takes it along.
                    Assert.That(turned.Min(point => Vector3.Distance(point, pendant.position)), Is.LessThan(.003f), "The pendant left the cord.");
                    return turned;
                }
                foreach (var bone in bones)
                {
                    float farthest = 0;
                    if (bone != pendant && bone.childCount > 0) Assert.That(Vector3.Distance(bone.TransformPoint(end), bone.GetChild(0).position), Is.LessThan(.0001f), "Its limit is for another direction.");
                    for (int i = 0; i < 8; i++)
                    {
                        Turn(bone, i * 45);
                        var turned = AssertOutside(bone.name);
                        farthest = Mathf.Max(farthest, Apart(turned, resting));
                        Rest();
                        if (bone != pendant) continue;
                        foreach (int k in Enumerable.Range(0, turned.Length).Where(k => Vector3.Distance(turned[k], resting[k]) > .0001f))
                            Assert.That(Vector3.Distance(turned[k], front), Is.EqualTo(Vector3.Distance(resting[k], front)).Within(.004f), "The pendant changed its shape.");
                    }
                    Assert.That(farthest, Is.GreaterThan(bone.name == "Cord Swing" ? .03f : .005f), bone.name + " should really swing.");
                }
                // Each of them goes its own way.
                for (int i = 0; i < 16 && bones.Length > 1; i++)
                {
                    for (int k = 0; k < bones.Length; k++) Turn(bones[k], i * (k + 1) * 45);
                    AssertOutside("Everything together");
                    Rest();
                }
            }

            Undo.PerformUndo();
            AssertAsItCame(necklace);
            Assert.That(Fitter.Swing.on, Is.False);
            Undo.PerformRedo();
            Assert.That(Fitter.Swings, Is.True);
            if (!cordStill)
            {
                int Moving()
                {
                    physBone = PhysBones(necklace).Single();
                    physBone.transform.Rotate(5, 0, 0);
                    int moving = Drawn(necklace).Zip(resting, Vector3.Distance).Count(distance => distance > .00005f);
                    physBone.transform.Rotate(-5, 0, 0);
                    return moving;
                }
                int all = Moving();
                chosen.endsAt = .6f;
                if (!cameWithOne)
                {
                    // The user gave the added PhysBone a parameter in the Inspector.
                    using var edit = new SerializedObject(physBone);
                    edit.FindProperty("parameter").stringValue = "Touch";
                    edit.ApplyModifiedProperties();
                    Assert.That(Fitter.BakeProblem, Is.Null);
                    Assert.That(Fitter.Bake(), Is.Null, "A second permanent fit would also replace the edit.");
                    Assert.That(window.SetUpSwing(chosen, () => false), Is.False);
                    Assert.That(window.SetUpSwing(new SwingSettings(), () => false), Is.False);
                    Assert.That(PhysBones(necklace).Single(), Is.SameAs(physBone));
                    edit.Update();
                    Assert.That(edit.FindProperty("parameter").stringValue, Is.EqualTo("Touch"));
                }
                int asked = 0;
                Assert.That(window.SetUpSwing(chosen, () => { asked++; return true; }), Is.True, Fitter.SwingError);
                Assert.That(asked, Is.EqualTo(cameWithOne ? 0 : 1));
                Assert.That(Moving(), Is.LessThan(all), "The swing does not end earlier.");
                (chosen.endsAt, chosen.looseSides) = (1, !looseSides);
                Assert.That(window.SetUpSwing(chosen), Is.True, Fitter.SwingError);
                Undo.PerformUndo();
                Undo.PerformRedo();
                Assert.That(Drawn(necklace), Has.Length.EqualTo(resting.Length), "Redo shows the necklace without the swing too.");
                Assert.That(Moving(), Is.EqualTo(all).Within(all / 20));
                Assert.That(BonesOf(), Has.Length.EqualTo(looseSides ? 3 : 5));
                Assert.That(Apart(Drawn(necklace), resting), Is.LessThan(.00002f), "The necklace moved.");
            }

            // Another fit keeps the chosen feel.
            window.ChangeFit();
            Fitter.SetFrontDrop(6);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(PhysBones(necklace).Length, Is.EqualTo(1));
            Assert.That(Vector3.Distance(PhysBones(necklace).Single().GetComponentsInChildren<Transform>().Last(bone => cordStill || bone.name == "Pendant Swing").position, Fitter.PreviewEditedFit().Front), Is.LessThan(.003f));
            Assert.That(Fitter.Swing.lightness, Is.EqualTo(1));

            if (!cameWithOne)
            {
                Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
                AssertAsItCame(necklace);
                return;
            }
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var copy = Duplicate(necklace);
            // Its own PhysBone also comes back when Undo or the user got in between.
            Assert.That(window.SetUpSwing(new SwingSettings()), Is.True, Fitter.SwingError);
            AssertAsItCame(necklace);
            Undo.PerformUndo();
            Assert.That(Fitter.Swings, Is.True);
            Object.DestroyImmediate(necklace.transform.Find("Cord Swing").gameObject);
            Assert.That(window.RestoreOriginal(true), Is.True, Fitter.HistoryProblem);
            AssertAsItCame(necklace);
            Reselect(copy);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            AssertAsItCame(copy);
        }
    }
}
