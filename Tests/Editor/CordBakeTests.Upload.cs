using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.TestTools;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public partial class CordBakeTests
    {
        const string Temporary = "Assets/AvatarAccessoryFitter/Temporary";

        /// <summary>What VRChat uploads: a copy of the avatar, with every fit made on it.</summary>
        static (bool uploads, GameObject necklace) Upload(GameObject avatar, string necklace, System.Func<string, string, bool> goOn = null)
        {
            var copy = Object.Instantiate(avatar);
            bool uploads = NecklaceFitter.FitForUpload(copy, goOn ?? ((title, problem) => throw new AssertionException(title + " " + problem)));
            return (uploads, copy.GetComponentsInChildren<Transform>(true).First(node => node.name == necklace).gameObject);
        }

        static string Parts(GameObject root) => string.Join("\n", root.GetComponentsInChildren<Component>(true).Select(part =>
            $"{part.name} {part.GetType().Name} {(part is SkinnedMeshRenderer skin ? skin.sharedMesh.GetInstanceID() : 0)} {(part is Renderer shown ? shown.enabled : true)} " +
            (part is Transform node && node != root.transform ? node.localPosition.ToString("F6") + node.localRotation.ToString("F6") : "")));

        [Test]
        public void ApplyNeverBakesTheSceneNecklace()
        {
            var pose = first.transform.localToWorldMatrix;
            Assert.That(window.Apply(), Is.EqualTo(NecklaceFitter.CanFitOnUpload), Fitter.LastBakeError);
            Assert.That(Fitter.FitsOnUpload, Is.EqualTo(NecklaceFitter.CanFitOnUpload));
            Assert.That(Fitter.FitVersions, Is.Empty);
            Assert.That(first.transform.localToWorldMatrix, Is.EqualTo(pose));
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(source));
            if (NecklaceFitter.CanFitOnUpload) return;
            Assert.That(Fitter.LastBakeError, Does.Contain("SDK"));
            Assert.That(Fitter.FitOnUpload(), Is.False);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.Not.SameAs(source));
        }

        [Test]
        public void OnlyTheUploadedCopyGetsTheFit([Values("GoodRig", "CharmsMixed")] string model)
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            bool swings = NecklaceFitter.HasPhysBones;
            var (avatar, _) = AvatarFitTests.BuildAvatar(.06f, new List<Object>());
            var necklace = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Packages/com.jabulba.avatar-accessory-fitter/Tests/Editor/Necklaces/{model}.fbx"), avatar.transform);
            string name = necklace.name;
            // The creator hid this charm.
            if (necklace.transform.Find("Bell") is Transform hidden && hidden) hidden.GetComponent<Renderer>().enabled = false;
            window.ChooseNecklace(necklace);
            window.ChooseAvatar(avatar);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var place = necklace.transform.position;
            string original = Parts(necklace);
            window.StartFitting();
            // A fit from before, which changed the necklace itself.
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            if (swings) Assert.That(window.SetUpSwing(new SwingSettings { on = true, looseSides = true }), Is.True, Fitter.SwingError);
            var expected = Drawn(necklace);
            var files = AssetDatabase.GetAllAssetPaths();

            var permanent = Parts(necklace);
            var drivers = PhysBones(necklace);
            Reselect(necklace);
            if (swings && model == "GoodRig")
            {
                window.OpenSwing();
                Assert.That(window.Step, Is.EqualTo(FitStep.Swing));
            }
            else window.ChangeFit();
            Assert.That(window.ShowsWornFit, Is.True);
            Assert.That(PhysBones(necklace), Is.EqualTo(drivers));
            Assert.That(window.Apply(), Is.False);
            Assert.That(Fitter.LastBakeError, Does.Contain("permanent"));
            Assert.That(Parts(necklace), Is.EqualTo(permanent));
            Assert.That(window.RestoreAndFitOnUpload(), Is.True, Fitter.LastBakeError);
            var holder = necklace.GetComponent<FittedNecklace>();
            Assert.That(holder, Is.Not.Null);
            Assert.That(Parts(necklace).Replace($"\n{name} FittedNecklace 0 True ", ""), Is.EqualTo(original));
            Assert.That(necklace.transform.position, Is.EqualTo(place));
            bool fromEarlierVersion = swings && model == "GoodRig";
            void MakeOlder(bool bends)
            {
                using var values = new SerializedObject(necklace.GetComponent<FittedNecklace>());
                // Earlier versions moved the necklace and recorded where it had been.
                values.FindProperty("plan.keepsPlacement").boolValue = false;
                values.FindProperty("plan.parent").objectReferenceValue = necklace.transform.parent;
                values.FindProperty("plan.position").vector3Value = Vector3.right;
                values.FindProperty("plan.rotation").quaternionValue = Quaternion.identity;
                values.FindProperty("plan.choices.swing.settings.bends").boolValue = bends;
                values.FindProperty("plan.choices.swing.settings.falls").boolValue = false;
                values.ApplyModifiedPropertiesWithoutUndo();
            }
            if (fromEarlierVersion) MakeOlder(false);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);

            // The choices are read from the necklace.
            Reselect(necklace);
            Assert.That(window.Step, Is.EqualTo(FitStep.Attach));
            Assert.That(window.ShowsWornFit, Is.True);
            Assert.That(Fitter.Swings, Is.EqualTo(swings));
            if (swings)
            {
                // The scene does not have this fit yet, so the preview has to make its own.
                window.OpenSwing();
                window.PlaySwing();
                Assert.That(window.PlaysSwing, Is.True);
                window.StopSwing();
                window.SkipSwing();
            }

            var (uploads, worn) = Upload(avatar, name);
            Assert.That(uploads, Is.True);
            Assert.That(worn.GetComponent<FittedNecklace>(), Is.Null);
            Assert.That(PhysBones(worn).Length, Is.EqualTo(swings ? 1 : 0));
            void AssertSwing(bool bends, int limits)
            {
                Assert.That(worn.GetComponentsInChildren<Transform>().Any(node => node.name == "Front Swing"), Is.EqualTo(bends), "Only an update gives an old swing other bones.");
                using var values = new SerializedObject(PhysBones(worn).Single());
                Assert.That(values.FindProperty("limitType").intValue, Is.EqualTo(limits), "Only an update gives an old swing other limits.");
            }
            if (swings) AssertSwing(!fromEarlierVersion, fromEarlierVersion ? 1 : 3);
            if (fromEarlierVersion)
            {
                // From when the cord could bend, but not fall away from the chest.
                MakeOlder(true);
                (_, worn) = Upload(avatar, name);
                AssertSwing(true, 1);
            }
            Assert.That(Apart(Drawn(worn), expected), Is.LessThan(.0001f));
            Assert.That(worn.GetComponentsInChildren<Renderer>().Any(part => part.enabled && part.name.StartsWith("Bell")), Is.False);
            Assert.That(worn.GetComponentsInChildren<SkinnedMeshRenderer>().Where(skin => skin.enabled).All(skin => AssetDatabase.Contains(skin.sharedMesh)), Is.True);
            Assert.That(AssetDatabase.GetAllAssetPaths().Except(files).All(path => path.StartsWith(Temporary)), Is.True);
            AssetDatabase.DeleteAsset(Temporary);

            if (fromEarlierVersion)
            {
                Assert.That(window.RestoreOriginal(), Is.False);
                Assert.That(Fitter.HistoryProblem, Does.Contain("placement"));
                Assert.That(Fitter.FitsOnUpload, Is.True);
                Assert.That(necklace.transform.position, Is.EqualTo(place));
            }
            Assert.That(window.RestoreOriginal(fromEarlierVersion), Is.True, Fitter.HistoryProblem);
            Assert.That(Parts(necklace), Is.EqualTo(original));
            Assert.That(Vector3.Distance(necklace.transform.position, place), Is.LessThan(.00001f));
            Undo.PerformUndo();
            Assert.That(necklace.GetComponent<FittedNecklace>(), Is.Not.Null);
        }

        [Test]
        public void UploadCannotMoveAPendantBoneLeftOnAnotherAvatar()
        {
            if (!NecklaceFitter.HasPhysBones) Assert.Ignore("Install the VRChat Avatars SDK.");
            var avatar = new GameObject("Avatar");
            first.transform.localScale = Vector3.one;
            first.transform.SetParent(avatar.transform);
            support.transform.SetParent(avatar.transform);
            var pendant = HangPendant();
            var hinge = new GameObject("Pendant bone").transform;
            hinge.position = pendant.transform.position;
            var skin = Skin(pendant, hinge);
            AddPhysBone(first, hinge);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var before = hinge.localToWorldMatrix;
            var vertices = Drawn(skin);
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(12);
            Assert.That(Fitter.PreviewEditedFit().SwingPivot, Is.SameAs(hinge));
            Assert.That(Fitter.ReviewBake().HardStop, Does.Contain("outside the necklace"));
            Assert.That(window.Apply(_ => true), Is.True, Fitter.LastBakeError);
            Assert.That(hinge.localToWorldMatrix, Is.EqualTo(before));
            Assert.That(Drawn(skin), Is.EqualTo(vertices));
            string problem = null;
            var result = Upload(avatar, first.name, (_, message) => { problem = message; return true; });
            Assert.That(hinge.localToWorldMatrix, Is.EqualTo(before));
            Assert.That(Drawn(skin), Is.EqualTo(vertices));
            Assert.That(result.uploads, Is.False);
            Assert.That(problem, Does.Contain("pendant").And.Contain("outside"));

            hinge.SetParent(avatar.transform);
            Assert.That(Fitter.ReviewBake().HardStop, Does.Contain("outside the necklace"));
            Assert.That(Upload(avatar, first.name, (_, _) => true).uploads, Is.True);
            Assert.That(hinge.localToWorldMatrix, Is.EqualTo(before));
            AssetDatabase.DeleteAsset(Temporary);
        }

        (GameObject avatar, Transform joint) FitOnExtraJoint()
        {
            var (avatar, _) = AvatarFitTests.BuildAvatar(.06f, new List<Object>());
            var joint = new GameObject("Upper Spine").transform;
            joint.SetParent(avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine), false);
            first.transform.SetParent(joint);
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(joint.gameObject);
            window.ChooseAvatar(avatar);
            window.StartFitting();
            return (avatar, joint);
        }

        SkinnedMeshRenderer BindBody(GameObject avatar, Transform joint)
        {
            var body = Skin(avatar.transform.Find("Body").gameObject, joint);
            body.localBounds = new Bounds(joint.InverseTransformPoint(body.transform.TransformPoint(body.sharedMesh.bounds.center)), body.sharedMesh.bounds.size);
            return body;
        }

        [Test]
        public void ASavedFitOnABodyBoneCannotMoveItAgain()
        {
            var (avatar, joint) = FitOnExtraJoint();
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var version = Bake();
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            var body = BindBody(avatar, joint);
            var before = joint.localToWorldMatrix;
            var vertices = Drawn(body);
            Assert.That(window.SwitchToFit(version, overwriteEdits: true), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("bone"));
            window.ChooseNecklace(first);
            Assert.That(Fitter.Necklace, Is.SameAs(first));
            Assert.That(window.Refit(version, overwriteEdits: true), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("bone"));
            Assert.That(joint.localToWorldMatrix, Is.EqualTo(before));
            Assert.That(Drawn(body), Is.EqualTo(vertices));
            var filter = first.GetComponent<MeshFilter>();
            Assert.That(filter.sharedMesh, Is.SameAs(source));

            // If the cord still wears that fit, take it off without resetting the joint.
            filter.sharedMesh = version.Mesh;
            PrefabUtility.RecordPrefabInstancePropertyModifications(filter);
            joint.localPosition += Vector3.up * .002f;
            before = joint.localToWorldMatrix;
            vertices = Drawn(body);
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(joint.localToWorldMatrix, Is.EqualTo(before));
            Assert.That(Drawn(body), Is.EqualTo(vertices));
            Assert.That(filter.sharedMesh, Is.SameAs(source));
        }

        [Test]
        public void AnOldFitOnABodyBoneCannotMoveItDuringUpload()
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            var (avatar, joint) = FitOnExtraJoint();
            Assert.That(window.Apply(), Is.True, Fitter.LastBakeError);
            Assert.That(joint.GetComponent<FittedNecklace>(), Is.Not.Null);

            // An older plan can be on a joint used by another renderer.
            BindBody(avatar, joint);
            Assert.That(window.Apply(), Is.False);
            Assert.That(Fitter.LastBakeError, Does.Contain("bone"));
            Assert.That(Fitter.AttachmentProblem, Does.Contain("bone"));
            Assert.That(Fitter.MoveUnderBone(HumanBodyBones.Neck), Is.False);
            var copy = Object.Instantiate(avatar);
            var bone = copy.GetComponentInChildren<SkinnedMeshRenderer>().bones.Single();
            var before = bone.localToWorldMatrix;
            string problem = null;
            Assert.That(NecklaceFitter.FitForUpload(copy, (_, message) => { problem = message; return true; }), Is.False);
            Assert.That(problem, Does.Contain("bone"));
            Assert.That(bone.localToWorldMatrix, Is.EqualTo(before));

            Undo.DestroyObjectImmediate(joint.GetComponent<FittedNecklace>());
            window.ChooseNecklace(first);
            Assert.That(Fitter.Necklace, Is.SameAs(first));
            window.ChooseAvatar(avatar);
            window.ContinueSetup();
            window.StartFitting();
            Assert.That(window.Apply(), Is.True, Fitter.LastBakeError);
            Assert.That(first.GetComponent<FittedNecklace>(), Is.Not.Null);
            Assert.That(joint.GetComponent<FittedNecklace>(), Is.Null);
        }

        GameObject FitOffsetLoop(float offset)
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            var (avatar, _) = AvatarFitTests.BuildAvatar(.06f, new List<Object>());
            first.transform.localScale = Vector3.one;
            first.transform.position = new Vector3(offset, 1.45f, 0);
            first.transform.SetParent(avatar.transform);
            window.Select(first);
            window.ChooseAvatar(avatar);
            window.StartFitting();
            return avatar;
        }

        [Test]
        public void SwingChecksIgnoredDetailsWhereTheyWillBeOnUpload()
        {
            if (!NecklaceFitter.HasPhysBones) Assert.Ignore("Install the VRChat Avatars SDK.");
            var avatar = FitOffsetLoop(.55f);
            var spine = avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine);
            first.transform.SetParent(spine);
            var detail = GameObject.CreatePrimitive(PrimitiveType.Cube);
            detail.name = "Ignore";
            detail.transform.SetParent(first.transform, false);
            detail.transform.position = Fitter.Landmark(CordLandmark.Front).Value;
            detail.transform.localScale = Vector3.one * .004f;
            window.Select(first);
            Assert.That(Fitter.Pieces.Single(p => p.Renderer.gameObject == detail).Role, Is.EqualTo(PieceRole.Ignore));
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(30);
            var before = detail.transform.localToWorldMatrix;
            Assert.That(window.Apply(_ => true), Is.True, Fitter.LastBakeError);
            Assert.That(window.SetUpSwing(new SwingSettings { on = true }), Is.False);
            Assert.That(Fitter.SwingError, Does.Contain("something else hangs on it"));
            var result = Upload(avatar, first.name);
            Assert.That(result.uploads, Is.True);
            Assert.That(PhysBones(result.necklace), Is.Empty);
            Assert.That(detail.transform.localToWorldMatrix, Is.EqualTo(before));
            AssetDatabase.DeleteAsset(Temporary);
        }

        [UnityTest]
        public System.Collections.IEnumerator ParentConstraintKeepsTheUploadedLoopOnTheNeck()
        {
            var avatar = FitOffsetLoop(.18f);
            var wrapper = new GameObject("Necklace");
            wrapper.transform.SetParent(avatar.transform, false);
            first.transform.SetParent(wrapper.transform);
            Reselect(wrapper);
            window.ChooseAvatar(avatar);
            window.StartFitting();
            Assert.That(Fitter.Necklace, Is.SameAs(wrapper));
            var fit = Fitter.PreviewEditedFit();
            var before = first.transform.position;
            Assert.That(window.Apply(), Is.True, Fitter.LastBakeError);
            var spine = avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine);
            var link = first.AddComponent<ParentConstraint>();
            link.AddSource(new ConstraintSource { sourceTransform = spine, weight = 1 });
            var offset = spine.InverseTransformPoint(before);
            link.SetTranslationOffset(0, offset);
            link.SetRotationOffset(0, (Quaternion.Inverse(spine.rotation) * first.transform.rotation).eulerAngles);
            link.weight = 1;
            link.locked = true;
            link.constraintActive = true;

            var copy = Object.Instantiate(avatar);
            var loop = copy.GetComponentInChildren<FittedNecklace>().GetComponentInChildren<Renderer>();
            Assert.That(NecklaceFitter.FitForUpload(copy), Is.True);
            var travel = Vector3.up * .03f;
            copy.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine).position += travel;
            // Read the mesh after Unity has evaluated the constraint.
            EditorApplication.QueuePlayerLoopUpdate();
            yield return null;
            yield return null;
            var worn = Drawn(loop);
            Assert.That(fit.Vertices.Select((point, i) => Vector3.Distance(worn[fit.SourceIndices[i]], point + travel)).Max(),
                Is.LessThan(.0001f));
            Assert.That(Vector3.Distance(first.transform.position, before), Is.LessThan(.0001f));
            Assert.That(link.GetTranslationOffset(0), Is.EqualTo(offset));
            AssetDatabase.DeleteAsset(Temporary);
        }

        [Test]
        public void AnUploadStopsForAProblemThatNobodySaw()
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            var avatar = new GameObject("Avatar");
            foreach (var part in new[] { first, support }) part.transform.SetParent(avatar.transform, true);
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(first.transform, false);
            clasp.transform.localScale = Vector3.one * .006f;
            clasp.transform.position = Fitter.Landmark(CordLandmark.Back).Value;
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Fitter.FitOnUpload(), Is.True, Fitter.LastBakeError);

            clasp.transform.position += Vector3.up * .015f;
            var asked = new List<string>();
            foreach (bool goOn in new[] { false, true })
                Assert.That(Upload(avatar, first.name, (_, problem) => { asked.Add(problem); return goOn; }).uploads, Is.EqualTo(goOn));
            Assert.That(asked, Has.Count.EqualTo(2));
            Assert.That(asked, Has.All.Contains("detached"));

            // Nothing to rest on is more than a bad fit.
            Object.DestroyImmediate(support);
            Assert.That(Upload(avatar, first.name, (_, _) => true).uploads, Is.False);
            AssetDatabase.DeleteAsset(Temporary);
        }

        [Test]
        public void FurIsPressedOnlyOnTheUploadedCopy()
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("The VRChat SDK is not installed in this project.");
            var used = new List<Object>();
            var (avatar, humanoid) = AvatarFitTests.BuildAvatar(.06f, used);
            var necklace = new GameObject("Loop", typeof(MeshFilter), typeof(MeshRenderer));
            necklace.transform.SetParent(avatar.transform);
            necklace.GetComponent<MeshFilter>().sharedMesh = source;
            window.ChooseNecklace(necklace);
            window.ChooseAvatar(avatar);
            window.StartFitting();
            Assert.That(window.Step, Is.EqualTo(FitStep.Adjust));
            Assert.That(window.CanPressFur, Is.False, "There is no fur.");

            // A tip that hangs over the front of the cord.
            var cord = Fitter.PreviewEditedFit().Front;
            var tuft = new GameObject("Tuft", typeof(SkinnedMeshRenderer)).GetComponent<SkinnedMeshRenderer>();
            tuft.transform.SetParent(avatar.transform);
            var shape = new Mesh();
            shape.vertices = new[] { new Vector3(-.01f, .012f, 0), new Vector3(.01f, .012f, 0), new Vector3(0, -.012f, 0) };
            shape.triangles = new[] { 0, 2, 1, 0, 1, 2 };
            shape.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 3).ToArray();
            shape.bindposes = new[] { Matrix4x4.identity };
            // The bone turns the mesh, so that a move in the world is another one in the mesh.
            var bone = new GameObject("Bone").transform;
            bone.SetParent(avatar.transform);
            shape.vertices = System.Array.ConvertAll(shape.vertices, point => Quaternion.Euler(0, -90, 0) * point);
            bone.rotation = Quaternion.Euler(0, 90, 0);
            (tuft.sharedMesh, tuft.bones, tuft.rootBone) = (shape, new[] { bone }, bone);
            void Hang(float away)
            {
                bone.position = cord + Vector3.forward * away;
                window.ChooseAvatar(null);
                window.ChooseAvatar(avatar);
                window.StartFitting();
                _ = window.Step;
            }
            Hang(.05f);
            Assert.That(window.CanPressFur, Is.False, "This is too far to press it.");
            // Moving only the tuft changes what can be pressed, without choosing the avatar again.
            bone.position = cord + Vector3.forward * .008f;
            window.LookForChanges();
            Assert.That(window.CanPressFur, Is.True, "The tuft moved over the cord.");
            bone.position = cord + Vector3.forward * .05f;
            window.LookForChanges();
            Assert.That(window.CanPressFur, Is.False, "The tuft moved away again.");

            // Clothing in the same place stays as it is.
            var collar = Object.Instantiate(tuft, avatar.transform);
            collar.name = "Collar";
            Hang(.008f);
            Assert.That(window.CanPressFur, Is.True);

            // A permanent fit has no upload step, even when pressing was checked before the bake.
            Fitter.SetPressFur(true);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            window.ChangeFit();
            Assert.That(Fitter.PressesFur, Is.False);
            Fitter.SetPressFur(true);
            Assert.That(window.ShowsWornFit, Is.False);
            Fitter.SetPressFur(false);
            Assert.That(window.ShowsWornFit, Is.True);
            Fitter.SetPressFur(true);
            Assert.That(window.RestoreAndFitOnUpload(), Is.True, Fitter.LastBakeError);
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(necklace);
            Assert.That(Fitter.FitsOnUpload && Fitter.PressesFur, Is.True);

            (float weight, float front, GameObject copy) Uploaded()
            {
                var fur = Upload(avatar, "Tuft").necklace.GetComponent<SkinnedMeshRenderer>();
                var copy = fur.transform.parent.gameObject;
                Assert.That(fur.sharedMesh.blendShapeCount, Is.EqualTo(1));
                Assert.That(AssetDatabase.Contains(fur.sharedMesh), "VRChat can only upload files.");
                Assert.That(copy.transform.Find("Collar").GetComponent<SkinnedMeshRenderer>().sharedMesh, Is.SameAs(shape));
                var posed = new Mesh();
                fur.BakeMesh(posed, true);
                // The cord runs halfway between the root and the tip.
                var points = posed.vertices;
                float front = fur.transform.TransformPoint((points[0] + points[2]) * .5f).z;
                Object.DestroyImmediate(posed);
                return (fur.GetBlendShapeWeight(0), front, copy);
            }
            var worn = Uploaded();
            Assert.That(worn.weight, Is.EqualTo(100));
            Assert.That(worn.front, Is.LessThan(cord.z), "The fur still covers the cord.");
            Assert.That((tuft.sharedMesh, shape.blendShapeCount), Is.EqualTo((shape, 0)));

            // Copying just the necklace keeps references to the first avatar. Even accepting warnings must leave it alone.
            var (other, otherRig) = AvatarFitTests.BuildAvatar(.06f, used);
            used.Add(otherRig);
            var duplicate = Object.Instantiate(necklace, other.transform, false);
            string reason = null;
            Assert.That(Upload(other, duplicate.name, (_, problem) => { reason = problem; return true; }).uploads, Is.False);
            Assert.That(reason, Does.Contain("Choose the avatar"));
            Assert.That(tuft.sharedMesh, Is.SameAs(shape));

            // A toggle that turns the necklace on starts without it.
            if (NecklaceFitter.HasVRCFury)
            {
                var toggle = System.Type.GetType("com.vrcfury.api.FuryComponents, com.vrcfury.api").GetMethod("CreateToggle").Invoke(null, new object[] { avatar });
                var actions = toggle.GetType().GetMethod("GetActions").Invoke(toggle, null);
                actions.GetType().GetMethod("AddTurnOn").Invoke(actions, new object[] { necklace });
                var hidden = Uploaded();
                Assert.That(hidden.weight, Is.Zero);
                Assert.That(hidden.front, Is.EqualTo(cord.z + .008f).Within(.0001f));
                // Turning it on presses the fur.
                var pressed = hidden.copy.GetComponents<MonoBehaviour>().Where(item => item.GetType().Name == "VRCFury").SelectMany(item =>
                {
                    var found = new List<(string, float)>();
                    for (var part = new SerializedObject(item).GetIterator(); part.Next(true);)
                        if (part.name == "blendShape") found.Add((part.stringValue, part.serializedObject.FindProperty(part.propertyPath + "Value").floatValue));
                    return found;
                });
                Assert.That(pressed, Is.EqualTo(new[] { ("Fur under Loop", 100f) }));
            }
            AssetDatabase.DeleteAsset(Temporary);
            Assert.That(tuft.sharedMesh, Is.SameAs(shape));
            foreach (var item in used.Append(humanoid).Append(shape)) Object.DestroyImmediate(item);
        }

        [Test]
        public void PressedFurMakesRoomForTheNecklace()
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("The VRChat SDK is not installed in this project.");
            var used = new List<Object>();
            var (avatar, humanoid) = AvatarFitTests.BuildAvatar(.06f, used);
            var body = avatar.transform.Find("Body").gameObject;
            var plain = body.GetComponent<MeshFilter>().sharedMesh;
            SkinnedMeshRenderer skin = null;
            var necklace = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Packages/com.jabulba.avatar-accessory-fitter/Tests/Editor/Necklaces/PlainCord.fbx"), avatar.transform);
            window.ChooseNecklace(necklace);
            window.ChooseAvatar(avatar);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.StartFitting();
            var path = Fitter.PreviewEditedFit().Path;
            Vector3 left = path.OrderBy(point => point.x).First(), back = path.OrderBy(point => point.z).First();

            void Grow(Vector3 spot, float length, float up = 0)
            {
                var outward = Quaternion.LookRotation(Vector3.ProjectOnPlane(spot, Vector3.up).normalized + Vector3.up * up);
                var tuft = Matrix4x4.TRS(spot, outward, new Vector3(.006f, .006f, length));
                var furry = new Mesh();
                furry.CombineMeshes(new[]
                {
                    new CombineInstance { mesh = plain, transform = Matrix4x4.identity },
                    new CombineInstance { mesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx"), transform = tuft }
                }, true, true);
                furry.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, furry.vertexCount).ToArray();
                furry.bindposes = new[] { Matrix4x4.identity };
                used.Add(furry);
                if (skin) skin.sharedMesh = furry;
                else body.GetComponent<MeshFilter>().sharedMesh = furry;
                window.LookForChanges();
            }
            Grow(left, .014f);
            window.CommitShoulderLift(CordLandmark.LeftShoulder, -6);
            window.LookForChanges();
            Assert.That(window.OffersToPressFur, Is.False, "A static mesh cannot be pressed.");
            Fitter.SetPressFur(true);
            Assert.That(Fitter.FitOnUpload(), Is.False);
            Assert.That(Fitter.LastBakeError, Does.StartWith("Cord clearance"));
            Fitter.SetPressFur(false);

            // A different tuft can be pressed at the front, but the shoulder still clips.
            var front = new GameObject("Fur", typeof(SkinnedMeshRenderer)).GetComponent<SkinnedMeshRenderer>();
            front.transform.SetParent(avatar.transform, false);
            var tip = Fitter.PreviewEditedFit().Front + Vector3.forward * .008f;
            var tuftMesh = new Mesh
            {
                vertices = new[] { tip + new Vector3(-.01f, .012f), tip + new Vector3(.01f, .012f), tip - Vector3.up * .012f },
                triangles = new[] { 0, 2, 1, 0, 1, 2 },
                bindposes = new[] { Matrix4x4.identity },
                boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 3).ToArray()
            };
            used.Add(tuftMesh);
            (front.bones, front.rootBone, front.sharedMesh) = (new[] { avatar.transform }, avatar.transform, tuftMesh);
            Fitter.SetRestsOn(front.gameObject, true);
            Fitter.SetFurOn(front.gameObject, 0);
            window.LookForChanges();
            Assert.That(window.CanPressFur, Is.True);
            Assert.That(window.OffersToPressFur, Is.False);
            Fitter.SetRestsOn(front.gameObject, false);
            Object.DestroyImmediate(front.gameObject);

            // The same tuft on a skinned mesh can move.
            var same = body.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(body.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(body.GetComponent<MeshFilter>());
            skin = body.AddComponent<SkinnedMeshRenderer>();
            (skin.bones, skin.rootBone, skin.sharedMesh) = (new[] { avatar.transform }, avatar.transform, same);
            window.LookForChanges();
            Assert.That(window.OffersToPressFur, Is.True);
            Assert.That(Fitter.FitOnUpload(), Is.False);
            Fitter.SetPressFur(true);
            Assert.That(Fitter.FitOnUpload(), Is.True, Fitter.LastBakeError);
            Assert.That(Upload(avatar, necklace.name).uploads, Is.True);
            Assert.That(Fitter.BakeProblem, Does.StartWith("Cord clearance"), "Changing the necklace for good presses no fur.");

            window.ResetShoulderLift(CordLandmark.LeftShoulder);
            Grow(back, .014f);
            Assert.That(window.CanPressFur, Is.True, "Fur behind the neck stays.");
            Assert.That(Fitter.BakeProblem, Is.Null);

            // Too long to press.
            window.CommitShoulderLift(CordLandmark.LeftShoulder, -6);
            Grow(left, .05f, .5f);
            Assert.That(Fitter.FitOnUpload(), Is.False);
            Fitter.SetPressFur(false);
            window.LookForChanges();
            Assert.That(window.OffersToPressFur, Is.False);
            AssetDatabase.DeleteAsset(Temporary);
            foreach (var item in used.Append(humanoid)) Object.DestroyImmediate(item);
        }
    }
}
