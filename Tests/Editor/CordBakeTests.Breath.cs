using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.TestTools;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        const float Rise = .02f;
        GameObject breather;
        SkinnedMeshRenderer chest;

        // A body that rises by 20 mm when its shape is at 100, and an animation that does that in uneven steps.
        AnimationClip Breather(string shape = "Breathing", string clipName = "Idle Breathing", params Keyframe[] keys)
        {
            breather = new GameObject("Avatar", typeof(Animator));
            var body = new GameObject("Body", typeof(SkinnedMeshRenderer));
            body.transform.SetParent(breather.transform, false);
            // Just under the cord, which lies flat around the origin.
            body.transform.localPosition = Vector3.up * .4975f;
            var mesh = Object.Instantiate(support.GetComponent<MeshFilter>().sharedMesh);
            mesh.AddBlendShapeFrame("Breathing", 100, Enumerable.Repeat(Vector3.up * Rise, mesh.vertexCount).ToArray(), null, null);
            mesh.AddBlendShapeFrame("Blink", 100, new Vector3[mesh.vertexCount], null, null);
            AssetDatabase.CreateAsset(mesh, folder + "/Body.asset");
            chest = body.GetComponent<SkinnedMeshRenderer>();
            chest.sharedMesh = mesh;
            chest.localBounds = mesh.bounds;
            var clip = Clip(clipName, shape, keys.Length > 0 ? keys : new[] { new Keyframe(0, 0), new Keyframe(1, 40), new Keyframe(2, 100), new Keyframe(4, 0) });
            Fitter.RemoveFittingSurface(0);
            support.SetActive(false);
            Fitter.SelectAvatar(breather);
            if (!Fitter.RestsOn(body)) Fitter.AddFittingSurface(body);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            return clip;
        }

        AnimationClip Clip(string name, string shape, params Keyframe[] keys)
        {
            var clip = new AnimationClip { name = name };
            clip.SetCurve("Body", typeof(SkinnedMeshRenderer), "blendShape." + shape, new AnimationCurve(keys));
            AssetDatabase.CreateAsset(clip, $"{folder}/{name}.anim");
            return clip;
        }

        GameObject HangPendant()
        {
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(pendant.GetComponent<Collider>());
            pendant.name = "Pendant";
            pendant.transform.SetParent(first.transform, false);
            pendant.transform.position = Fitter.Landmark(CordLandmark.Front).Value;
            pendant.transform.rotation = Quaternion.Euler(20, 30, 10);
            pendant.transform.localScale = Vector3.one * .02f;
            window.Select(first);
            return pendant;
        }

        static SkinnedMeshRenderer[] Breathing(GameObject necklace) => necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(skin => skin.sharedMesh && skin.sharedMesh.GetBlendShapeIndex("Breathing") >= 0).ToArray();

        static Vector3[] Drawn(Renderer renderer)
        {
            var mesh = new Mesh();
            if (renderer is SkinnedMeshRenderer skin) skin.BakeMesh(mesh, true);
            else mesh = Object.Instantiate(renderer.GetComponent<MeshFilter>().sharedMesh);
            var world = renderer.transform.localToWorldMatrix;
            var points = mesh.vertices.Select(point => world.MultiplyPoint3x4(point)).ToArray();
            Object.DestroyImmediate(mesh);
            return points;
        }

        // What the game does: the same weight on the body and on everything linked to it.
        void Breathe(GameObject necklace, float weight)
        {
            foreach (var skin in Breathing(necklace).Append(chest))
                skin.SetBlendShapeWeight(skin.sharedMesh.GetBlendShapeIndex("Breathing"), weight);
        }

        [Test]
        public void OnlyAnimationsThatMoveTheBodyLikeABreathAreSuggested()
        {
            var breath = Breather();
            var controller = AnimatorController.CreateAnimatorControllerAtPath(folder + "/FX.controller");
            foreach (var clip in new[] { Clip("Blink", "Blink", new Keyframe(0, 0), new Keyframe(1, 100)),
                         Clip("Breathing of another body", "Lungs", new Keyframe(0, 0), new Keyframe(1, 100)), breath })
                controller.AddMotion(clip);
            breather.GetComponent<Animator>().runtimeAnimatorController = controller;
            Assert.That(Fitter.BreathClips.Select(found => found.Clip), Is.EqualTo(new[] { breath }));
            var shape = Fitter.BreathClips[0].Shapes.Single();
            Assert.That(shape.Name, Is.EqualTo("Breathing"));
            Assert.That(shape.Body, Is.EqualTo(chest));
            Assert.That(shape.Weights, Is.EqualTo(new[] { 40f, 100f }));
        }

        [Test]
        public void TheCordKeepsItsGapAtEveryKeyAndInBetween()
        {
            Fitter.SetBreathing(Breather());
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var cord = Breathing(first).Single();
            var mesh = cord.sharedMesh;
            int index = mesh.GetBlendShapeIndex("Breathing");
            // One step for each key, at the same values.
            Assert.That(Enumerable.Range(0, mesh.GetBlendShapeFrameCount(index)).Select(i => mesh.GetBlendShapeFrameWeight(index, i)),
                Is.EqualTo(new[] { 40f, 100f }));
            Assert.That(first.GetComponent<MeshRenderer>().enabled, Is.False);

            float Gap() => Drawn(cord).Min(point => point.y) - Drawn(chest).Max(point => point.y);
            float rest = Gap();
            var still = Drawn(cord);
            Assert.That(rest, Is.GreaterThan(.0009f));
            foreach (float weight in new[] { 20f, 40f, 75f, 100f })
            {
                Breathe(first, weight);
                Assert.That(Gap(), Is.EqualTo(rest).Within(.0001f), $"at {weight}");
                // The whole body rises straight up, so the cord has no reason to change its shape.
                Assert.That(Drawn(cord).Select((point, i) => Vector3.Distance(point, still[i] + Vector3.up * (Rise * weight * .01f))).Max(),
                    Is.LessThan(.0001f), $"at {weight}");
            }
        }

        [Test]
        public void ThePendantAndACharmMoveAsRigidPartsWithoutLosingTheirTransform()
        {
            var clip = Breather();
            Vector3 front = Fitter.Landmark(CordLandmark.Front).Value, middle = (front + Fitter.Landmark(CordLandmark.Back).Value) / 2;
            var charm = Object.Instantiate(HangPendant(), first.transform);
            charm.name = "Charm";
            charm.transform.position = middle + Quaternion.AngleAxis(35, Vector3.up) * (front - middle);
            charm.transform.localScale *= .5f;
            var pendant = first.transform.Find("Pendant").gameObject;
            window.Select(first);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Fitter.SelectAvatar(breather);
            if (!Fitter.RestsOn(chest.gameObject)) Fitter.AddFittingSurface(chest.gameObject);
            foreach (var (part, role) in new[] { (pendant, PieceRole.Pendant), (charm, PieceRole.Charm) })
            {
                Fitter.SelectPiece(Fitter.Pieces.ToList().FindIndex(piece => piece.Renderer.gameObject == part));
                Fitter.AssignRole(role);
            }
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetBreathing(clip);
            var fit = window.BakeAnyway(_ => true) ?? Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(fit.MeshGuid);

            foreach (var part in new[] { pendant, charm })
            {
                Breathe(first, 0);
                var copy = Breathing(first).Single(skin => skin.transform.parent == part.transform);
                Assert.That(part.GetComponent<MeshRenderer>().enabled, Is.False);
                var rest = Drawn(copy);
                Assert.That(Apart(rest, Drawn(part.GetComponent<MeshRenderer>())), Is.LessThan(.00001f));
                Breathe(first, 100);
                var full = Drawn(copy);
                var move = full[0] - rest[0];
                Assert.That(move.magnitude, Is.InRange(Rise * .9f, Rise * 1.2f), part.name);
                for (int i = 0; i < rest.Length; i++) Assert.That(Vector3.Distance(full[i] - rest[i], move), Is.LessThan(.00001f));
            }
        }

        [Test]
        public void EveryWayBackRemovesTheBreathing()
        {
            Fitter.SetBreathing(Breather());
            string Scene() => string.Join("\n", first.GetComponentsInChildren<Component>(true)
                .Select(item => $"{item.GetType().Name} {item.name} {(item is Renderer renderer ? renderer.enabled : true)}")) +
                "\n" + string.Join("\n", Overrides(first));
            var before = Scene();
            Undo.IncrementCurrentGroup();
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            var after = Breathing(first).Single().sharedMesh;
            Undo.PerformUndo();
            Assert.That(Scene(), Is.EqualTo(before));
            Undo.PerformRedo();
            Assert.That(Breathing(first).Single().sharedMesh, Is.EqualTo(after));
            if (NecklaceFitter.HasPhysBones)
            {
                Assert.That(window.SetUpSwing(new SwingSettings { on = true }), Is.True, Fitter.SwingError);
                var swinging = Breathing(first).Single().sharedMesh;
                Assert.That(swinging, Is.Not.EqualTo(after));
                Undo.PerformUndo();
                Assert.That(Breathing(first).Single().sharedMesh, Is.EqualTo(after));
                Undo.PerformRedo();
                Assert.That(Breathing(first).Single().sharedMesh, Is.EqualTo(swinging));
                Undo.PerformUndo();
            }

            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Scene(), Is.EqualTo(before));
            Assert.That(window.SwitchToFit(fit), Is.True, Fitter.HistoryProblem);
            Assert.That(Breathing(first).Single().sharedMesh, Is.EqualTo(after));
            Assert.That(Fitter.Breathing, Is.EqualTo(fit.Breathing));

            // Baking again replaces the first breath, and choosing none removes it.
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Breathing(first).Length, Is.EqualTo(1));
            Fitter.SetBreathing(null);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Breathing(first), Is.Empty);
            Assert.That(first.GetComponent<MeshRenderer>().enabled, Is.True);
        }

        [Test]
        public void TryingTheBreathInTheInspectorIsNotALaterEdit()
        {
            Fitter.SetBreathing(Breather());
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Breathe(first, 60);
            chest.SetBlendShapeWeight(0, 0);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
        }

        [Test]
        public void ACopiedNecklaceKeepsBreathingAndCanBeRestored()
        {
            Fitter.SetBreathing(Breather());
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var copy = Duplicate(first);
            Assert.That(Breathing(copy).Length, Is.EqualTo(1));
            Reselect(copy);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(1));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Breathing(copy), Is.Empty);
            Assert.That(copy.GetComponent<MeshRenderer>().enabled, Is.True);
            Assert.That(Breathing(first).Length, Is.EqualTo(1));
        }

        [Test]
        public void AnAnimationThatCannotMoveTheNecklaceIsExplained()
        {
            Fitter.SetBreathing(Breather("Lungs"));
            Assert.That(Fitter.BreathingProblem, Does.Contain("does not change the shape"));
            // The fit itself is still fine.
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Breathing(first), Is.Empty);

            Fitter.SetBreathing(Clip("Breath", "Breathing", new Keyframe(0, 0), new Keyframe(1, 100)));
            Assert.That(Fitter.BreathingProblem, Is.Null);
            chest.SetBlendShapeWeight(0, 30);
            Assert.That(Fitter.BreathingProblem, Does.Contain("Breathing").And.Contain("Body"));
        }

        [Test]
        public void WatchingTheBreathChangesNothingInTheScene()
        {
            var clip = Breather();
            window.ContinueSetup();
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.ChooseBreathing(clip);
            window.PlayBreath();
            Assert.That(window.PlaysBreath, Is.True);
            window.StopBreath();
            Assert.That(window.PlaysBreath, Is.False);
            Assert.That(chest.GetBlendShapeWeight(0), Is.Zero);
            Assert.That(chest.forceRenderingOff, Is.False);
            Assert.That(scene.isDirty, Is.False);
        }

        // Unity redraws a skinned mesh in its old shape until the player loop runs.
        [UnityTest]
        public IEnumerator WatchingTheBreathAsksUnityToBendTheMeshes()
        {
            var clip = Breather();
            window.ContinueSetup();
            window.ChooseBreathing(clip);
            var before = PlayerLoop.GetCurrentPlayerLoop();
            int loops = 0;
            try
            {
                var counted = before;
                counted.subSystemList = before.subSystemList.Append(new PlayerLoopSystem { type = typeof(CordBakeTests), updateDelegate = () => loops++ }).ToArray();
                PlayerLoop.SetPlayerLoop(counted);
                IEnumerator Wait(int until = int.MaxValue)
                {
                    for (double end = EditorApplication.timeSinceStartup + .5; EditorApplication.timeSinceStartup < end && loops < until;) yield return null;
                }
                yield return Wait();
                loops = 0;
                yield return Wait();
                int idle = loops;
                window.PlayBreath();
                loops = 0;
                yield return Wait(idle + 6);
                Assert.That(window.PlaysBreath, Is.True);
                Assert.That(loops, Is.GreaterThan(idle + 5));
                if (!NecklaceFitter.HasPhysBones) yield break;

                window.StopBreath();
                Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
                window.PlaySwing();
                loops = 0;
                yield return Wait(idle + 6);
                Assert.That(window.PlaysSwing, Is.True);
                Assert.That(loops, Is.GreaterThan(idle + 5));
            }
            finally
            {
                PlayerLoop.SetPlayerLoop(before);
                window.StopBreath();
                window.StopSwing();
            }
        }

        [Test]
        public void OnlyAChangeThatMattersIsWorthFittingAgain()
        {
            var clip = Breather();
            var bone = new GameObject("Neck").transform;
            bone.SetParent(breather.transform, false);
            Fitter.RememberScene();
            Assert.That(Fitter.PreviewAutomaticFit(), Is.Not.Null);
            Assert.That(Fitter.SceneChanged(), Is.False, "Fitting is not a change.");

            void Notices(string change)
            {
                Assert.That(Fitter.SceneChanged(), Is.True, change);
                Fitter.RememberScene();
                Assert.That(Fitter.SceneChanged(), Is.False, change);
            }
            // An animation preview moves things without marking them as changed.
            bone.localRotation = Quaternion.Euler(1, 0, 0);
            Notices("a bone");
            chest.SetBlendShapeWeight(0, 10);
            Notices("a blend shape");
            chest.transform.localPosition += Vector3.up * .001f;
            Notices("the body");
            first.transform.localPosition += Vector3.up * .001f;
            Notices("the necklace");
            EditorUtility.SetDirty(chest.sharedMesh);
            Notices("an edited mesh");
            chest.sharedMesh = Object.Instantiate(chest.sharedMesh);
            Notices("another mesh");
            Object.DestroyImmediate(chest.sharedMesh);
            Notices("a missing mesh");
            Undo.AddComponent<BoxCollider>(first);
            Notices("a new component on the necklace");
        }

        // Constraints on the legs of an avatar never settle completely in the editor.
        [Test]
        public void ABodyThatTremblesIsNotFittedAgain()
        {
            Breather();
            var fit = Fitter.PreviewAutomaticFit();
            Fitter.RememberScene();
            var place = chest.transform.localPosition;
            foreach (float tremble in new[] { .000001f, -.000002f, .0000015f })
            {
                chest.transform.localPosition = place + Vector3.up * tremble;
                Assert.That(Fitter.SceneChanged(), Is.False);
                Assert.That(Fitter.PreviewAutomaticFit(), Is.SameAs(fit));
            }
            // Small steps in one direction add up to a real change.
            int steps = 0;
            while (!Fitter.SceneChanged() && steps++ < 20) chest.transform.localPosition += Vector3.up * .000001f;
            Assert.That(steps, Is.InRange(2, 10));
            Assert.That(Fitter.PreviewAutomaticFit(), Is.Not.SameAs(fit));
        }

        [Test]
        public void VRCFuryLinksOnlyTheBreath()
        {
            if (!NecklaceFitter.HasVRCFuryLink) Assert.Ignore("Install VRCFury.");
            Fitter.SetBreathing(Breather());
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.BreathLinkProblem, Is.Null);
            var component = first.GetComponents<Component>().Single(item => item.GetType().Name == "VRCFury");
            using (var data = new SerializedObject(component))
            {
                var link = data.FindProperty("content");
                Assert.That(link.FindPropertyRelative("baseObj").stringValue, Is.EqualTo("Body"));
                Assert.That(link.FindPropertyRelative("includeAll").boolValue, Is.False);
                Assert.That(link.FindPropertyRelative("includes").arraySize, Is.EqualTo(1));
                Assert.That(link.FindPropertyRelative("includes").GetArrayElementAtIndex(0).FindPropertyRelative("nameOnBase").stringValue, Is.EqualTo("Breathing"));
                Assert.That(link.FindPropertyRelative("linkSkins").GetArrayElementAtIndex(0).FindPropertyRelative("renderer").objectReferenceValue,
                    Is.EqualTo(Breathing(first).Single()));
            }
            Object.DestroyImmediate(component);
            Assert.That(Fitter.BreathLinkProblem, Does.Contain("Blendshape Link"));
        }
    }
}
