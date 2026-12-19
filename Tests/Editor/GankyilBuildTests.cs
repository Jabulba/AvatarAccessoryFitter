using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        [Test]
        public void GankyilBuildCopyKeepsTheExistingSwingWithoutRuntimeFittingComponents()
        {
            var expected = new Dictionary<string, string[]>();
            foreach (var model in new[] { "PC", "Mobile" })
            {
                var package = model == "PC" ? "Pro" : "Mobile";
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(
                    $"Assets/Jabulba Gankyil Split {package}/Jabulba Necklace.prefab");
                if (!asset) Assert.Ignore("Install both shipped split prefabs and the VRChat SDK.");
                var selected = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                selected.name = "Avatar " + model;
                var cord = AdjustGankyil(selected, model, "All");
                var swing = selected.transform.Find("Pendant/Swing");
                Assert.That(swing.GetComponents<MonoBehaviour>().Any(b => b && b.GetType().Name == "VRCPhysBone"), Is.True);
                var hierarchy = GankyilBuildCopy.Components(selected);
                PrefabUtility.RecordPrefabInstancePropertyModifications(selected);
                Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
                window.Select(selected);
                Fitter.AddFittingSurface(support);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                Fitter.SetFrontDrop(15);
                Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
                Assert.That(GankyilBuildCopy.Components(selected), Is.EqualTo(hierarchy));
                Assert.That(cord.sharedMesh, Is.EqualTo(Fitter.FitVersions.Single().Mesh));
                expected.Add(selected.name, GankyilBuildCopy.Snapshot(selected));
            }
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(AssetDatabase.GetDependencies(scene.path).Any(p => p.StartsWith("Assets/AvatarAccessoryFitter/Editor/")),
                Is.False);
            var output = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
            try
            {
                GankyilBuildCopy.CapturePath = scene.path;
                var build = new AssetBundleBuild { assetBundleName = "necklace", assetNames = new[] { scene.path } };
                var manifest = BuildPipeline.BuildAssetBundles(output.FullName, new[] { build },
                    BuildAssetBundleOptions.UncompressedAssetBundle, EditorUserBuildSettings.activeBuildTarget);
                Assert.That(manifest, Is.Not.Null);
                Assert.That(GankyilBuildCopy.Result, Is.EqualTo(expected));
            }
            finally
            {
                GankyilBuildCopy.CapturePath = null;
                GankyilBuildCopy.Result = null;
                output.Delete(true);
            }
        }
    }

    // Observe Unity's actual scene build copy before serialization. No scene
    // callback work is needed during ordinary project builds.
    public sealed class GankyilBuildCopy : IProcessSceneWithReport
    {
        internal static string CapturePath;
        internal static Dictionary<string, string[]> Result;

        public int callbackOrder => int.MaxValue;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (CapturePath == null || scene.path != CapturePath) return;
            Result = scene.GetRootGameObjects().Where(root => root.name.StartsWith("Avatar "))
                .ToDictionary(root => root.name, Snapshot);
        }

        internal static string[] Components(GameObject root) => root.GetComponentsInChildren<Component>(true)
            .Select(component => component ? component.name + "/" + component.GetType().FullName : "Missing").ToArray();

        internal static string[] Snapshot(GameObject root)
        {
            var cord = root.GetComponentInChildren<SkinnedMeshRenderer>();
            var pivot = root.transform.Find("Pendant/Swing");
            var driver = pivot.GetComponents<MonoBehaviour>().Single(b => b && b.GetType().Name == "VRCPhysBone");
            using var serialized = new SerializedObject(driver);
            return Components(root).Concat(new[]
            {
                AssetDatabase.GetAssetPath(cord.sharedMesh), pivot.position.ToString("F6"),
                serialized.FindProperty("maxAngleX").floatValue.ToString(),
                serialized.FindProperty("limitRotation").vector3Value.ToString("F6"),
                (serialized.FindProperty("rootTransform").objectReferenceValue == pivot).ToString()
            }).ToArray();
        }
    }
}
