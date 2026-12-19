using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        [System.Serializable]
        sealed class SavedScene
        {
            public string path, modelPath, rootId;
            public string[] overrides;
            public Vector3 pivot, pendant;
            public Vector3[] original, first, second;
        }

        bool keepSceneForRestart;

        [TestCase("PC")]
        [TestCase("Mobile")]
        public void GankyilHistorySurvivesSourceReimportAndProtectsLaterHandEdits(string model)
        {
            // In a disposable project the same test can run across two Editor processes.
            // Otherwise close the scene, unload history and create a fresh window.
            var phase = System.Environment.GetEnvironmentVariable("AAF_HISTORY_RESTART");
            string file = $"Library/GankyilHistory-{model}.json";
            var saved = phase == "reopen" ? JsonUtility.FromJson<SavedScene>(File.ReadAllText(file)) :
                BakeBothVersions(model);
            if (phase == "save")
            {
                File.WriteAllText(file, JsonUtility.ToJson(saved));
                keepSceneForRestart = true;
                return;
            }

            Object.DestroyImmediate(window);
            if (!previous.isLoaded) previous = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            EditorSceneManager.CloseScene(scene, true);
            foreach (string path in FixtureHistories()) Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(path));
            AssetDatabase.ImportAsset(saved.modelPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            scene = EditorSceneManager.OpenScene(saved.path, OpenSceneMode.Additive);
            Assert.That(GlobalObjectId.TryParse(saved.rootId, out var id), Is.True);
            var root = (GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(root);
            var cord = root.GetComponentInChildren<SkinnedMeshRenderer>();
            var pivot = root.GetComponentInChildren<MeshFilter>().transform;
            var pendant = pivot.parent;
            float initial = model == "PC" ? 65 : 45;
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            var one = Fitter.FitVersions[0];
            var two = Fitter.FitVersions[1];
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            CheckPose(cord, saved.second);
            Assert.That(window.SwitchToFit(one), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.sharedMesh, Is.EqualTo(one.Mesh));
            CheckPose(cord, saved.first);
            Assert.That(Fitter.LockHorizontalPosition, Is.False);
            Assert.That(Fitter.HorizontalShiftMm, Is.EqualTo(2));
            Assert.That(Fitter.DrapeWidthMm, Is.EqualTo(8));
            CheckPosition(pivot.position, saved.pivot - .012f * Vector3.up + .002f * Vector3.right);
            CheckPosition(pendant.position, saved.pendant - .012f * Vector3.up + .002f * Vector3.right);
            Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(initial));
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(12));
            Assert.That(Fitter.PendantClearanceOverrideMm, Is.EqualTo(1.5f));
            Assert.That(Fitter.ClaspClearanceOverrideMm, Is.EqualTo(-.5f));
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.EqualTo(.3f));
            Assert.That(Fitter.Pieces.Select(p => p.Role), Is.EquivalentTo(one.Roles));
            Assert.That(Fitter.CaptureFittingSurface().Selections.Single().Source.name, Is.EqualTo("Shirt"));
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            Assert.That(window.SwitchToFit(two), Is.True, Fitter.HistoryProblem);
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            CheckPose(cord, saved.second);
            CheckPosition(pivot.position, saved.pivot - .018f * Vector3.up);
            Assert.That(cord.GetBlendShapeWeight(0), Is.EqualTo(initial + 10));
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(18));
            Assert.That(Fitter.LockHorizontalPosition, Is.True);
            Assert.That(Fitter.HorizontalShiftMm, Is.Zero);
            Assert.That(Fitter.DrapeWidthMm, Is.Zero);
            Assert.That(Fitter.PendantClearanceOverrideMm, Is.Null);
            Assert.That(Fitter.ClaspClearanceOverrideMm, Is.Null);
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.Zero);

            pendant.position += Vector3.right * .008f;
            pivot.localPosition += Vector3.forward * .002f;
            cord.sortingOrder = 42;
            foreach (var target in new Component[] { pendant, pivot, cord })
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            var moved = pivot.position;
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("Pendant").And.Contain("pivot"));
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            Assert.That(pivot.position, Is.EqualTo(moved));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(AssetDatabase.GetAssetPath(cord.sharedMesh), Is.EqualTo(saved.modelPath));
            CheckPose(cord, saved.original);
            CheckPosition(pendant.position, saved.pendant);
            CheckPosition(pivot.position, saved.pivot);
            Assert.That(cord.sortingOrder, Is.EqualTo(42));
            var expectedOverrides = saved.overrides.Append("Necklace/m_SortingOrder/42");
            Assert.That(Overrides(root).Except(expectedOverrides), Is.Empty);
            Assert.That(expectedOverrides.Except(Overrides(root)), Is.Empty);
            Undo.PerformUndo();
            Assert.That(cord.sharedMesh, Is.EqualTo(two.Mesh));
            Assert.That(pivot.position, Is.EqualTo(moved));
            CheckPose(cord, saved.second);
            Undo.PerformRedo();
            CheckPose(cord, saved.original);
            Assert.That(Overrides(root), Is.EquivalentTo(saved.overrides.Append("Necklace/m_SortingOrder/42")));
            Assert.That(window.SwitchToFit(one), Is.True, Fitter.HistoryProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(3));
            Assert.That(one.Mesh && two.Mesh, Is.True);
            Assert.That(one.FrontDropMm, Is.EqualTo(12));
            Assert.That(two.FrontDropMm, Is.EqualTo(18));
        }

        [Test]
        public void ADeletedFitLeavesTheOriginalCordRecoverableBesideTheRemainingPendant()
        {
            var saved = BakeBothVersions("PC");
            var root = Fitter.Necklace;
            var cord = root.GetComponentInChildren<SkinnedMeshRenderer>();
            var swing = root.GetComponentInChildren<MeshFilter>().transform;
            string missing = Fitter.FitVersions[1].MeshGuid;
            Object.DestroyImmediate(window);
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(missing)), Is.True);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(root);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            Assert.That(window.SwitchToFit(Fitter.FitVersions[1]), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("missing"));
            Assert.That(!cord.sharedMesh, Is.True);
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("missing").And.Contain("mesh"));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            CheckPose(cord, saved.original);
            CheckPosition(swing.position, saved.pivot);
            Assert.That(Fitter.FitVersions[1].MeshGuid, Is.EqualTo(missing));
            Assert.That(Fitter.FitVersions[0].Mesh, Is.Not.Null);
        }

        SavedScene BakeBothVersions(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            var root = (GameObject)PrefabUtility.InstantiatePrefab(SwingPrefab(asset, model, model == "Mobile"));
            var cord = AdjustGankyil(root, model, "All");
            var pivot = root.GetComponentInChildren<MeshFilter>().transform;
            pivot.localPosition += Vector3.forward * .00005f;
            pivot.parent.localScale = Vector3.one * 1.12f;
            PrefabUtility.RecordPrefabInstancePropertyModifications(pivot);
            PrefabUtility.RecordPrefabInstancePropertyModifications(pivot.parent);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(root);
            var saved = new SavedScene
            {
                path = scene.path, modelPath = AssetDatabase.GetAssetPath(cord.sharedMesh),
                rootId = GlobalObjectId.GetGlobalObjectIdSlow(root).ToString(),
                pivot = pivot.position, pendant = pivot.parent.position,
                original = WorldPose(cord), overrides = Overrides(root)
            };
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(12);
            Fitter.SetLockHorizontalPosition(false);
            Fitter.SetHorizontalShift(2);
            Fitter.SetDrapeWidth(8);
            Fitter.SetPendantClearance(1.5f);
            Fitter.SetClaspClearance(-.5f);
            Fitter.SetShoulderLift(CordLandmark.RightShoulder, .3f);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            saved.first = WorldPose(cord);
            cord.SetBlendShapeWeight(0, cord.GetBlendShapeWeight(0) + 10);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cord);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(18);
            Fitter.SetHorizontalShift(0);
            Fitter.SetLockHorizontalPosition(true);
            Fitter.SetDrapeWidth(0);
            Fitter.SetPendantClearance(null);
            Fitter.SetClaspClearance(null);
            Fitter.ResetShoulderLift(CordLandmark.RightShoulder);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            saved.second = WorldPose(cord);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            return saved;
        }

        static string[] Overrides(GameObject root) => PrefabUtility.GetPropertyModifications(root)
            .Select(p => $"{p.target.name}/{p.propertyPath}/{p.value}").ToArray();

        static void CheckPosition(Vector3 actual, Vector3 expected) =>
            Assert.That(Vector3.Distance(actual, expected), Is.LessThanOrEqualTo(.0001f));

        static void CheckPose(SkinnedMeshRenderer cord, Vector3[] expected)
        {
            var pose = WorldPose(cord);
            Assert.That(pose.Length, Is.EqualTo(expected.Length));
            for (int i = 0; i < pose.Length; i++) CheckPosition(pose[i], expected[i]);
            Assert.That((pose.Min(p => p.y) + .5) * 1000, Is.GreaterThanOrEqualTo(1));
        }
    }
}
