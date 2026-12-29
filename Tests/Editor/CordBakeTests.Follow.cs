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

        // A body that rises by 20 mm when its shape is at 100, and an avatar that does that in game.
        AnimationClip Breather(float value = 0)
        {
            breather = new GameObject("Avatar", typeof(Animator));
            var body = new GameObject("Body", typeof(SkinnedMeshRenderer));
            body.transform.SetParent(breather.transform, false);
            // Just under the cord, which lies flat around the origin.
            body.transform.localPosition = Vector3.up * (.4975f - Rise * value * .01f);
            var mesh = Object.Instantiate(support.GetComponent<MeshFilter>().sharedMesh);
            mesh.AddBlendShapeFrame("Breathing", 100, Enumerable.Repeat(Vector3.up * Rise, mesh.vertexCount).ToArray(), null, null);
            mesh.AddBlendShapeFrame("Blink", 100, new Vector3[mesh.vertexCount], null, null);
            mesh.AddBlendShapeFrame("Hide body", 100, Enumerable.Repeat(Vector3.down * Rise, mesh.vertexCount).ToArray(), null, null);
            mesh.AddBlendShapeFrame("Never used", 100, Enumerable.Repeat(Vector3.up * Rise, mesh.vertexCount).ToArray(), null, null);
            AssetDatabase.CreateAsset(mesh, folder + "/Body.asset");
            chest = body.GetComponent<SkinnedMeshRenderer>();
            chest.sharedMesh = mesh;
            chest.localBounds = mesh.bounds;
            chest.SetBlendShapeWeight(0, value);
            var clip = Clip("Idle", "Breathing", new Keyframe(0, 0), new Keyframe(1, 40), new Keyframe(2, 100), new Keyframe(4, 0));
            var controller = AnimatorController.CreateAnimatorControllerAtPath(folder + "/FX.controller");
            foreach (var used in new[] { clip, Clip("Blink", "Blink", new Keyframe(0, 100)), Clip("Jacket on", "Hide body", new Keyframe(0, 100)),
                         // This keeps the value that the shape has anyway.
                         Clip("Reset", "Never used", new Keyframe(0, 0), new Keyframe(1, 0)), Clip("Other body", "Lungs", new Keyframe(0, 100)) })
                controller.AddMotion(used);
            breather.GetComponent<Animator>().runtimeAnimatorController = controller;
            Fitter.RemoveFittingSurface(0);
            support.SetActive(false);
            Fitter.SelectAvatar(breather);
            if (!Fitter.RestsOn(body)) Fitter.AddFittingSurface(body);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            // Without VRCFury the user has to ask for it.
            Fitter.SetFollowsAll(true);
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
        public void AttachShowsTheChosenBoneOnAnAvatarWithoutAHumanoidRig()
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            Breather();
            var bone = new GameObject("Collarbone").transform;
            bone.SetParent(breather.transform, false);
            chest.bones = new[] { bone };
            chest.rootBone = bone;
            var mesh = chest.sharedMesh;
            mesh.bindposes = new[] { bone.worldToLocalMatrix * chest.transform.localToWorldMatrix };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, mesh.vertexCount).ToArray();
            Assert.That(window.Apply(), Is.True, Fitter.LastBakeError);
            window.SkipSwing();
            Assert.That(Fitter.MoveUnderBone(bone), Is.True);
            Assert.That(window.Step, Is.EqualTo(FitStep.Done));
            Assert.That(window.AttachmentSummary, Is.EqualTo(bone.name));

            var generic = AvatarBuilder.BuildGenericAvatar(breather, bone.name);
            try
            {
                Assert.That(generic.isValid && !generic.isHuman, Is.True);
                breather.GetComponent<Animator>().avatar = generic;
                Assert.That(window.Step, Is.EqualTo(FitStep.Done));
                Assert.That(window.AttachmentSummary, Is.EqualTo(bone.name));
            }
            finally { Object.DestroyImmediate(generic); }
        }

        [Test]
        public void ShapesThatChangeInGameAreFollowedUnlessTheyHideSomething()
        {
            var clip = Breather();
            var fit = Fitter.PreviewEditedFit();
            string Followed() => string.Join(",", Fitter.BodyShapesUnder(fit).Where(Fitter.Follows).Select(shape => shape.Name));
            var shapes = Fitter.BodyShapesUnder(fit);
            Assert.That(shapes.Select(shape => shape.Name), Is.EqualTo(new[] { "Breathing", "Hide body" }));
            Assert.That(shapes[0].Body, Is.EqualTo(chest));
            Assert.That(shapes[0].SkinMm, Is.EqualTo(Rise * 1000).Within(.01f));
            Assert.That(Followed(), Is.EqualTo("Breathing"));
            Fitter.SetFollows(shapes[1], true);
            Fitter.SetFollows(shapes[0], false);
            Assert.That(Followed(), Is.EqualTo("Hide body"));
            Fitter.SetFollowsAll(false);
            Assert.That(Followed(), Is.Empty);
            Fitter.SetFollows(shapes[1], true);
            Assert.That(Followed(), Is.EqualTo("Hide body"));

            // Fits from before this choice only know their breathing.
            using (var saved = new SerializedObject(Fitter))
            {
                saved.FindProperty("follow").intValue = 0;
                saved.FindProperty("breathing").objectReferenceValue = clip;
                saved.ApplyModifiedProperties();
            }
            Assert.That(Followed(), Is.EqualTo("Breathing"));
            Fitter.SetFollows(shapes[1], true);
            Assert.That(Followed(), Is.EqualTo("Breathing,Hide body"));
        }

        [TestCase(0)]
        [TestCase(40)]
        [TestCase(100)]
        [TestCase(40, true)]
        public void TheCordKeepsItsGapWithEveryValueOfTheBody(float fitted, bool onUpload = false)
        {
            if (onUpload && !NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            Breather(fitted);
            var necklace = first;
            if (onUpload)
            {
                first.transform.SetParent(breather.transform, true);
                Assert.That(Fitter.FitOnUpload(), Is.True, Fitter.LastBakeError);
                Object.DestroyImmediate(window);
                window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                window.Select(first);
                Assert.That(Fitter.Avatar, Is.SameAs(breather));
                necklace = Upload(breather, first.name).necklace;
            }
            else Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var cord = Breathing(necklace).Single();
            var mesh = cord.sharedMesh;
            int index = mesh.GetBlendShapeIndex("Breathing");
            Assert.That(Enumerable.Range(0, mesh.GetBlendShapeFrameCount(index)).Select(i => mesh.GetBlendShapeFrameWeight(index, i)),
                Is.EqualTo(fitted == 40 ? new[] { 40f, 100f } : new[] { 100f }));
            Assert.That(cord.GetBlendShapeWeight(index), Is.EqualTo(fitted));
            Assert.That(necklace.GetComponent<MeshRenderer>().enabled, Is.False);

            float Gap() => Drawn(cord).Min(point => point.y) - Drawn(chest).Max(point => point.y);
            float rest = Gap();
            var still = Drawn(cord);
            Assert.That(rest, Is.GreaterThan(.0009f));
            // The mesh in the asset has the necklace at 0. With the value of the body it is exactly the fit.
            Assert.That(Fitter.PreviewEditedFit().Vertices.Max(point => still.Min(drawn => Vector3.Distance(drawn, point))), Is.LessThan(.00001f));
            foreach (float value in new[] { 0f, 20, 40, 75, 100 })
            {
                Breathe(necklace, value);
                Assert.That(Gap(), Is.EqualTo(rest).Within(.0001f), $"at {value}");
                // The whole body rises straight up, so the cord has no reason to change its shape.
                Assert.That(Drawn(cord).Select((point, i) => Vector3.Distance(point, still[i] + Vector3.up * (Rise * (value - fitted) * .01f))).Max(),
                    Is.LessThan(.0001f), $"at {value}");
            }
            if (onUpload) AssetDatabase.DeleteAsset(Temporary);
        }

        SkinnedMeshRenderer Skin(GameObject part, Transform bone)
        {
            var filter = part.GetComponent<MeshFilter>();
            var mesh = Object.Instantiate(filter.sharedMesh);
            mesh.bindposes = new[] { bone.worldToLocalMatrix * part.transform.localToWorldMatrix };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, mesh.vertexCount).ToArray();
            AssetDatabase.CreateAsset(mesh, folder + "/" + part.name + "Skin.asset");
            Object.DestroyImmediate(part.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(filter);
            var skin = part.AddComponent<SkinnedMeshRenderer>();
            (skin.sharedMesh, skin.bones, skin.rootBone, skin.localBounds) = (mesh, new[] { bone }, bone, mesh.bounds);
            return skin;
        }

        [Test]
        public void ThePendantACharmAndTheClaspMoveAsRigidPartsWithoutLosingTheirTransform([Values] bool skinnedClasp)
        {
            Breather(skinnedClasp ? 40 : 0);
            Vector3 front = Fitter.Landmark(CordLandmark.Front).Value, middle = (front + Fitter.Landmark(CordLandmark.Back).Value) / 2;
            var charm = Object.Instantiate(HangPendant(), first.transform);
            charm.name = "Charm";
            charm.transform.position = middle + Quaternion.AngleAxis(35, Vector3.up) * (front - middle);
            charm.transform.localScale *= .5f;
            var pendant = first.transform.Find("Pendant").gameObject;
            var clasp = Object.Instantiate(pendant, first.transform);
            clasp.name = "Clasp";
            clasp.transform.position = Fitter.Landmark(CordLandmark.Back).Value;
            clasp.transform.localScale = Vector3.one * .005f;
            if (skinnedClasp)
            {
                var bone = new GameObject("ClaspBone").transform;
                bone.SetParent(first.transform, false);
                bone.position = clasp.transform.position;
                Skin(clasp, bone);
            }
            window.Select(first);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Fitter.SelectAvatar(breather);
            if (!Fitter.RestsOn(chest.gameObject)) Fitter.AddFittingSurface(chest.gameObject);
            foreach (var (part, role) in new[] { (pendant, PieceRole.Pendant), (charm, PieceRole.Charm), (clasp, PieceRole.Clasp) })
            {
                Fitter.SelectPiece(Fitter.Pieces.ToList().FindIndex(piece => piece.Renderer.gameObject == part));
                Fitter.AssignRole(role);
            }
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFollowsAll(true);
            var fit = window.BakeAnyway(_ => true) ?? Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(fit.MeshGuid);

            foreach (var part in new[] { pendant, charm, clasp })
            {
                Breathe(first, skinnedClasp ? 40 : 0);
                var copy = Breathing(first).Single(skin => skin.transform.parent == part.transform);
                var original = part.GetComponent<Renderer>();
                Assert.That(original.enabled, Is.False);
                Assert.That(Apart(Drawn(copy), Drawn(original)), Is.LessThan(.00001f));
                Breathe(first, 0);
                var rest = Drawn(copy);
                Breathe(first, 100);
                var full = Drawn(copy);
                var move = full[0] - rest[0];
                Assert.That(move.magnitude, Is.InRange(Rise * .9f, Rise * 1.2f), part.name);
                for (int i = 0; i < rest.Length; i++) Assert.That(Vector3.Distance(full[i] - rest[i], move), Is.LessThan(.00001f));
            }
        }

        [Test]
        public void EveryWayBackRemovesWhatFollowsTheBody()
        {
            Breather();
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
            Assert.That(Fitter.Follows(Fitter.BodyShapesUnder(Fitter.PreviewEditedFit())[0]), Is.True);

            // Baking again replaces the first copy, and following nothing removes it.
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Breathing(first).Length, Is.EqualTo(1));
            Fitter.SetFollowsAll(false);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Breathing(first), Is.Empty);
            Assert.That(first.GetComponent<MeshRenderer>().enabled, Is.True);
        }

        [Test]
        public void TryingAShapeInTheInspectorIsNotALaterEdit()
        {
            Breather();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Breathe(first, 60);
            chest.SetBlendShapeWeight(0, 0);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
        }

        [Test]
        public void ACopiedNecklaceKeepsFollowingAndCanBeRestored()
        {
            Breather();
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
        public void WatchingTheBodyChangeChangesNothingInTheScene()
        {
            Breather();
            window.ContinueSetup();
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.PlayFollow(Fitter.BodyShapesUnder(Fitter.PreviewEditedFit())[0]);
            Assert.That(window.PlaysFollow, Is.True);
            window.StopFollow();
            Assert.That(window.PlaysFollow, Is.False);
            Assert.That(chest.GetBlendShapeWeight(0), Is.Zero);
            Assert.That(chest.forceRenderingOff, Is.False);
            Assert.That(scene.isDirty, Is.False);
        }

        // Unity redraws a skinned mesh in its old shape until the player loop runs.
        [UnityTest]
        public IEnumerator WatchingTheBodyChangeAsksUnityToBendTheMeshes()
        {
            Breather();
            window.ContinueSetup();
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
                window.PlayFollow(Fitter.BodyShapesUnder(Fitter.PreviewEditedFit())[0]);
                loops = 0;
                yield return Wait(idle + 6);
                Assert.That(window.PlaysFollow, Is.True);
                Assert.That(loops, Is.GreaterThan(idle + 5));
                if (!NecklaceFitter.HasPhysBones) yield break;

                window.StopFollow();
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
                window.StopFollow();
                window.StopSwing();
            }
        }

        [Test]
        public void OnlyAChangeThatMattersIsWorthFittingAgain()
        {
            Breather();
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
        public void FollowingTheBodyLeavesTheNecklacesOwnSlidersAlone()
        {
            Breather(40);
            first = new GameObject("Cord", typeof(MeshFilter), typeof(MeshRenderer));
            first.GetComponent<MeshFilter>().sharedMesh = source;
            var cord = Skin(first, first.transform);
            void Slider(SkinnedMeshRenderer skin, string name)
            {
                var mesh = skin.sharedMesh;
                mesh.AddBlendShapeFrame(name, 100, Enumerable.Repeat(Vector3.up * .01f, mesh.vertexCount).ToArray(), null, null);
            }
            Slider(cord, "Breathing");
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var pendant = HangPendant();
            Slider(Skin(pendant, pendant.transform), "Breathing (body)");
            Fitter.SelectNecklace(first);
            Fitter.SelectAvatar(breather);
            Fitter.SetFollowsAll(true);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var fit = window.BakeAnyway(_ => true) ?? Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(fit.MeshGuid);
            var skins = first.GetComponentsInChildren<SkinnedMeshRenderer>().Where(skin => skin.enabled).ToArray();
            Assert.That(skins, Has.Length.EqualTo(2));
            string generated = cord.sharedMesh.GetBlendShapeName(1);
            foreach (var skin in skins)
            {
                Assert.That(skin.GetBlendShapeWeight(0), Is.Zero, skin.name);
                Assert.That(skin.sharedMesh.GetBlendShapeName(1), Is.EqualTo(generated));
                Assert.That(skin.GetBlendShapeWeight(1), Is.EqualTo(40));
            }
            if (!NecklaceFitter.HasVRCFuryLink) return;
            using var data = new SerializedObject(first.GetComponents<Component>().Single(item => item.GetType().Name == "VRCFury"));
            var shapes = data.FindProperty("content.includes");
            Assert.That(shapes.arraySize, Is.EqualTo(1));
            Assert.That(shapes.GetArrayElementAtIndex(0).FindPropertyRelative("nameOnLinked").stringValue, Is.EqualTo(generated));
        }

        [Test]
        public void VRCFuryLinksOnlyTheBody()
        {
            if (!NecklaceFitter.HasVRCFuryLink) Assert.Ignore("Install VRCFury.");
            Breather();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.FollowLinkProblem, Is.Null);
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
            Assert.That(Fitter.FollowLinkProblem, Does.Contain("Blendshape Link"));
        }
    }
}
