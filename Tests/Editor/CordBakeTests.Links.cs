using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        static Mesh Worn(GameObject necklace) => necklace.GetComponentInChildren<MeshFilter>().sharedMesh;

        // Forget everything the window remembers, as after closing it.
        void Reselect(GameObject necklace)
        {
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(necklace);
        }

        // The menu command does this too, but needs a focused Hierarchy.
        static GameObject Duplicate(GameObject item)
        {
            Selection.activeGameObject = item;
            Unsupported.DuplicateGameObjectsUsingPasteboard();
            var copy = Selection.activeGameObject;
            Selection.activeGameObject = null;
            Assert.That(copy, Is.Not.EqualTo(item));
            return copy;
        }

        static void Unpack(GameObject instance, PrefabUnpackMode mode = PrefabUnpackMode.Completely)
        {
            Undo.IncrementCurrentGroup();
            PrefabUtility.UnpackPrefabInstance(instance, mode, InteractionMode.UserAction);
        }

        // Put the necklace in an avatar prefab, with its own body and a scale that only the avatar prefab knows.
        GameObject Avatar(out GameObject necklace, out GameObject body)
        {
            var root = new GameObject("Avatar");
            var shirt = Object.Instantiate(support, root.transform);
            shirt.name = "Body";
            var inner = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inner.transform.SetParent(root.transform, false);
            inner.transform.localScale = new Vector3(1.1f, .95f, 1);
            var asset = PrefabUtility.SaveAsPrefabAsset(root, folder + "/Avatar.prefab");
            Object.DestroyImmediate(root);
            var avatar = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            body = avatar.transform.Find("Body").gameObject;
            necklace = avatar.GetComponentsInChildren<MeshFilter>().Single(f => f.gameObject.name != "Body").gameObject;
            window.Select(necklace);
            Fitter.AddFittingSurface(body);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            return avatar;
        }

        [Test]
        public void OpeningTheWindowAgainBringsBackTheNecklace([Values("nothing", "another object", "a part of the necklace")] string selected)
        {
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Object.DestroyImmediate(window);
            var item = new GameObject(selected);
            if (selected == "a part of the necklace")
            {
                item.transform.SetParent(first.transform, false);
                SessionState.EraseString("Jabulba.AvatarAccessoryFitter.LastNecklace");
            }
            try
            {
                Selection.activeGameObject = selected == "nothing" ? null : item;
                window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                window.ReviewSelection();
                Assert.That(Fitter.Necklace, Is.EqualTo(first));
                Assert.That(window.Step, Is.EqualTo(FitStep.Done));
                window.ChangeFit();
                Assert.That(window.Step, Is.EqualTo(FitStep.Adjust));
            }
            finally { Selection.activeGameObject = null; }
        }

        [Test]
        public void AnUnpackedNecklaceKeepsItsFits([Values] bool saved)
        {
            var scale = first.transform.localScale;
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            Unpack(first);
            if (saved) Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Reselect(first);

            Assert.That(Fitter.FitVersions.Select(v => v.Mesh), Is.EqualTo(new[] { fit.Mesh }));
            // Unpacking changed no value, so there is nothing to warn about.
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Worn(first), Is.EqualTo(source));
            Assert.That(first.transform.localScale, Is.EqualTo(scale));
            Assert.That(window.Refit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            var second = Bake();
            Assert.That(second, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            Assert.That(FixtureHistories().Count(), Is.EqualTo(1));
        }

        [Test]
        public void UndoingAnUnpackKeepsTheFits()
        {
            var before = Overrides(first);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Unpack(first);
            Reselect(first);
            Fitter.AddFittingSurface(support);
            Assert.That(window.Refit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            for (int i = 0; i < 20 && !PrefabUtility.IsPartOfPrefabInstance(first); i++) Undo.PerformUndo();
            Assert.That(PrefabUtility.IsPartOfPrefabInstance(first), Is.True);
            Reselect(first);

            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Worn(first), Is.EqualTo(source));
            Assert.That(Overrides(first), Is.EquivalentTo(before));
        }

        [Test]
        public void ANecklaceInAnUnpackedAvatarKeepsItsFitsAndItsBody([Values] PrefabUnpackMode mode)
        {
            var avatar = Avatar(out var necklace, out var body);
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            var scale = necklace.transform.localScale;
            Unpack(avatar, mode);
            Reselect(necklace);

            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(1));
            Assert.That(Fitter.FitVersions[0].SurfaceObjects, Is.EqualTo(new[] { body }));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Worn(necklace), Is.EqualTo(source));
            Assert.That(necklace.transform.localScale, Is.EqualTo(scale));
            Assert.That(window.SwitchToFit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            Assert.That(Worn(necklace), Is.EqualTo(fit.Mesh));
            Assert.That(necklace.transform.localScale, Is.EqualTo(scale));
        }

        [Test]
        public void ACopyGetsItsOwnFits([Values] bool unpacked)
        {
            if (unpacked)
            {
                Unpack(first);
                Reselect(first);
                Fitter.AddFittingSurface(support);
                Fitter.ConfirmPath();
            }
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            var original = FixtureHistories().Single();
            var record = System.IO.File.ReadAllText(original);
            var copy = Duplicate(first);
            window.Select(copy);

            Assert.That(Fitter.Necklace, Is.EqualTo(copy));
            Assert.That(Fitter.FitVersions.Select(v => v.Mesh), Is.EqualTo(new[] { fit.Mesh }));
            Assert.That(Fitter.FitVersions[0].SurfaceObjects, Is.EqualTo(new[] { support }));
            Assert.That(window.Refit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            Fitter.SetFrontDrop(Fitter.FrontDropMm + 5);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));

            Assert.That(Worn(first), Is.EqualTo(fit.Mesh));
            Assert.That(System.IO.File.ReadAllText(original), Is.EqualTo(record));
            Reselect(first);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(1));
            Reselect(copy);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Worn(copy), Is.EqualTo(source));
            Assert.That(Worn(first), Is.EqualTo(fit.Mesh));
        }

        [Test]
        public void ACopyKeepsItsFitsAfterTheFirstNecklaceIsDeleted([Values] bool unpacked)
        {
            if (unpacked)
            {
                Unpack(first);
                Reselect(first);
                Fitter.AddFittingSurface(support);
                Fitter.ConfirmPath();
            }
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            var copy = Duplicate(first);
            Object.DestroyImmediate(first);
            Reselect(copy);

            Assert.That(Fitter.FitVersions.Select(v => v.Mesh), Is.EqualTo(new[] { fit.Mesh }));
            Assert.That(Fitter.FitVersions[0].SurfaceObjects, Is.EqualTo(new[] { support }));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Worn(copy), Is.EqualTo(source));
        }

        [Test]
        public void ACopiedAvatarIsFittedToItsOwnBody([Values] bool unpacked)
        {
            var avatar = Avatar(out _, out var body);
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            if (unpacked) Unpack(avatar, PrefabUnpackMode.OutermostRoot);
            var copy = Duplicate(avatar);
            var ownBody = copy.transform.Find("Body").gameObject;
            var necklace = copy.GetComponentsInChildren<MeshFilter>().Single(f => f.gameObject != ownBody).gameObject;
            var scale = necklace.transform.localScale;
            Reselect(necklace);

            Assert.That(Fitter.FitVersions.Select(v => v.Mesh), Is.EqualTo(new[] { fit.Mesh }));
            Assert.That(Fitter.FitVersions[0].SurfaceObjects, Is.EqualTo(new[] { ownBody }));
            Assert.That(ownBody, Is.Not.EqualTo(body));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Worn(necklace), Is.EqualTo(source));
            Assert.That(necklace.transform.localScale, Is.EqualTo(scale));
        }

        [Test]
        public void ACopiedSceneHasItsOwnFits()
        {
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            var original = FixtureHistories().Single();
            var record = System.IO.File.ReadAllText(original);
            string path = scene.path, copied = folder + "/Copy.unity";
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(AssetDatabase.CopyAsset(path, copied), Is.True);
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            scene = EditorSceneManager.OpenScene(copied, OpenSceneMode.Additive);
            try
            {
                var necklace = scene.GetRootGameObjects().Single(root => root.GetComponent<MeshFilter>()?.sharedMesh == fit.Mesh);
                Reselect(necklace);
                Assert.That(Fitter.FitVersions.Select(v => v.Mesh), Is.EqualTo(new[] { fit.Mesh }));
                Assert.That(Fitter.FitVersions[0].SurfaceObjects.Single().scene, Is.EqualTo(scene));
                Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
                Assert.That(Worn(necklace), Is.EqualTo(source));
                Assert.That(System.IO.File.ReadAllText(original), Is.EqualTo(record));
            }
            finally
            {
                string id = AssetDatabase.AssetPathToGUID(copied);
                foreach (var own in AssetDatabase.FindAssets("t:NecklaceHistory").Select(AssetDatabase.GUIDToAssetPath)
                    .Where(file => file.Contains(id)).ToArray()) AssetDatabase.DeleteAsset(own);
            }
        }

        [TestCaseSource(nameof(GankyilModels))]
        public void ACopiedGankyilRestoresItsOwnPendant(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            var chosen = (GameObject)PrefabUtility.InstantiatePrefab(SwingPrefab(asset, model, false));
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(chosen);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Vector3[] Places(GameObject root) => root.GetComponentsInChildren<Transform>(true).Skip(1).Select(t => t.localPosition).ToArray();
            var before = Places(chosen);
            Fitter.SetFrontDrop(10);
            var fit = window.BakeAnyway(_ => true) ?? Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(fit.MeshGuid);
            var fitted = Places(chosen);
            Assert.That(fitted, Is.Not.EqualTo(before));
            var copy = Duplicate(chosen);
            Unpack(copy);
            window.Select(copy);

            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(1));
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Places(copy), Is.EqualTo(before));
            Assert.That(Places(chosen), Is.EqualTo(fitted));
            Assert.That(window.SwitchToFit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            Assert.That(Places(copy), Is.EqualTo(fitted));
        }

        [Test]
        public void ABakedMeshOnAnotherObjectIsNotTakenForACopy()
        {
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            Object.DestroyImmediate(first);
            var shelf = new GameObject("Shelf");
            SceneManager.MoveGameObjectToScene(shelf, scene);
            var other = new GameObject("Other", typeof(SkinnedMeshRenderer));
            other.transform.SetParent(shelf.transform);
            other.GetComponent<SkinnedMeshRenderer>().sharedMesh = fit.Mesh;
            window.Select(other);
            Assert.That(Fitter.FitVersions, Is.Empty);
            Assert.That(FixtureHistories().Count(), Is.EqualTo(1));
        }
    }
}
