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
        public void OnlyTheUploadedCopyGetsTheFit([Values("GoodRig")] string model)
        {
            bool swings = NecklaceFitter.HasPhysBones;
            var (avatar, _) = AvatarFitTests.BuildAvatar(.06f, new List<Object>());
            var necklace = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Packages/com.jabulba.avatar-accessory-fitter/Tests/Editor/Necklaces/{model}.fbx"), avatar.transform);
            string name = necklace.name;
            window.ChooseNecklace(necklace);
            window.ChooseAvatar(avatar);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var place = necklace.transform.position;
            string original = Parts(necklace);
            window.StartFitting();
            // A fit from before, which changed the necklace itself.
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            if (swings) Assert.That(window.SetUpSwing(new SwingSettings { on = true }), Is.True, Fitter.SwingError);
            var expected = Drawn(necklace);
            var files = AssetDatabase.GetAllAssetPaths();

            Assert.That(Fitter.FitOnUpload(), Is.True, Fitter.LastBakeError);
            var holder = necklace.GetComponent<FittedNecklace>();
            Assert.That(holder, Is.Not.Null);
            Assert.That(Parts(necklace).Replace($"\n{name} FittedNecklace 0 True ", ""), Is.EqualTo(original));
            Assert.That(Vector3.Distance(necklace.transform.position, place), Is.GreaterThan(.01f), "It is not in its place.");
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);

            // The choices are read from the necklace.
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(necklace);
            Assert.That(window.Step, Is.EqualTo(FitStep.Attach));
            Assert.That(window.ShowsWornFit, Is.True);
            Assert.That(Fitter.Swings, Is.EqualTo(swings));

            var (uploads, worn) = Upload(avatar, name);
            Assert.That(uploads, Is.True);
            Assert.That(worn.GetComponent<FittedNecklace>(), Is.Null);
            Assert.That(PhysBones(worn).Length, Is.EqualTo(swings ? 1 : 0));
            Assert.That(Apart(Drawn(worn), expected), Is.LessThan(.0001f));
            Assert.That(worn.GetComponentsInChildren<SkinnedMeshRenderer>().Where(skin => skin.enabled).All(skin => AssetDatabase.Contains(skin.sharedMesh)), Is.True);
            Assert.That(AssetDatabase.GetAllAssetPaths().Except(files).All(path => path.StartsWith(Temporary)), Is.True);
            AssetDatabase.DeleteAsset(Temporary);

            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Parts(necklace), Is.EqualTo(original));
            Assert.That(Vector3.Distance(necklace.transform.position, place), Is.LessThan(.00001f));
            Undo.PerformUndo();
            Assert.That(necklace.GetComponent<FittedNecklace>(), Is.Not.Null);
        }

        [Test]
        public void AnUploadStopsForAProblemThatNobodySaw()
        {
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
    }
}
