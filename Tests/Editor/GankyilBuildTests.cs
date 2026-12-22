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
#if AAF_VRCHAT_PLATFORM_OVERRIDES
    public sealed partial class CordBakeTests
    {
        [Test]
        public void ChangingThePhysBoneRootCannotMoveAnIgnoredSibling()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Jabulba Gankyil Split Pro/Jabulba Necklace.prefab");
            if (!asset) Assert.Ignore("Install the shipped split PC prefab and the VRChat SDK.");
            var selected = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            var swing = selected.transform.Find("Pendant/Swing");
            var detail = GameObject.CreatePrimitive(PrimitiveType.Cube);
            detail.name = "Ignore";
            detail.transform.SetParent(swing.parent, false);
            var before = detail.transform.position;
            var driver = swing.GetComponents<MonoBehaviour>().Single(b => b && b.GetType().Name == "VRCPhysBone");
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(selected);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(12);
            using var serialized = new SerializedObject(driver);
            serialized.FindProperty("rootTransform").objectReferenceValue = swing.parent;
            serialized.ApplyModifiedProperties();
            Assert.That(Fitter.PathProblem, Does.Contain("Ignore"));
            ExpectNoOverride();
            Assert.That(Bake(), Is.Null);
            Assert.That(detail.transform.position, Is.EqualTo(before));
        }

        [Test]
        public void GankyilBuildCopyKeepsTheExistingSwingWithoutRuntimeFittingComponents()
        {
            var expected = new Dictionary<string, Vector3[]>();
            foreach (var model in new[] { "PC", "Mobile" })
            {
                var package = model == "PC" ? "Pro" : "Mobile";
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(
                    $"Assets/Jabulba Gankyil Split {package}/Jabulba Necklace.prefab");
                if (!asset) Assert.Ignore("Install both shipped split prefabs and the VRChat SDK.");
                var selected = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                var avatar = MountOnAvatar(selected, model);
                var cord = AdjustGankyil(selected, model, "All");
                var swing = selected.transform.Find("Pendant/Swing");
                var pivot = swing.position;
                var driver = swing.GetComponents<MonoBehaviour>().Single(b => b && b.GetType().Name == "VRCPhysBone");
                var settings = EditorJsonUtility.ToJson(driver);
                var hierarchy = GankyilBuildCopy.Hierarchy(scene);
                Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
                window.Select(selected);
                Fitter.AddFittingSurface(support);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                Fitter.SetFrontDrop(15);
                Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
                Assert.That(GankyilBuildCopy.Hierarchy(scene), Is.EqualTo(hierarchy));
                Assert.That(EditorJsonUtility.ToJson(driver), Is.EqualTo(settings));
                Assert.That(Vector3.Distance(swing.position, pivot - Vector3.up * .015f), Is.LessThan(.00005f));
                Assert.That(cord.sharedMesh, Is.EqualTo(Fitter.FitVersions.Single().Mesh));
                expected.Add(avatar.name, WorldPose(cord).Append(swing.position).ToArray());
            }
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var saved = GankyilBuildCopy.Hierarchy(scene);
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
                Assert.That(GankyilBuildCopy.Result, Is.EqualTo(saved));
                foreach (var pair in expected)
                {
                    var positions = GankyilBuildCopy.BuiltPose[pair.Key];
                    Assert.That(positions.Length, Is.EqualTo(pair.Value.Length));
                    for (int i = 0; i < positions.Length; ++i)
                        Assert.That(Vector3.Distance(positions[i], pair.Value[i]), Is.LessThan(.00005f));
                }
            }
            finally
            {
                GankyilBuildCopy.CapturePath = null;
                GankyilBuildCopy.Result = null;
                GankyilBuildCopy.BuiltPose.Clear();
                output.Delete(true);
            }
        }

        static GameObject MountOnAvatar(GameObject selected, string model)
        {
            var path = model == "PC" ? "Assets/Avatars/Rexouium/FBX_Rigs/Rig1.7/RexouiumRig1.7_V510_HD.fbx"
                : "Assets/Dragon/Meshes/FBX/Quest Nardoragon.fbx";
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!source) Assert.Ignore("Install the two stock avatar rig fixtures.");
            var avatar = Object.Instantiate(source);
            avatar.name = model;
            var animator = avatar.GetComponent<Animator>();
            var chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Assert.That(chest, Is.Not.Null);
            // The rig and geometry matter here. Avoid packaging avatar textures.
            foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
                renderer.sharedMaterials = new Material[renderer.sharedMaterials.Length];
            selected.transform.position = chest.position;
            selected.transform.SetParent(chest, true);
            PrefabUtility.RecordPrefabInstancePropertyModifications(selected.transform);
            return avatar;
        }
    }

#endif

    // Observe Unity's actual scene build copy before serialization.
    public sealed class GankyilBuildCopy : IProcessSceneWithReport
    {
        internal static string CapturePath;
        internal static string[] Result;
        internal static readonly Dictionary<string, Vector3[]> BuiltPose = new();

        public int callbackOrder => int.MaxValue;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (CapturePath == null || scene.path != CapturePath) return;
            Result = Hierarchy(scene);
            foreach (var root in scene.GetRootGameObjects())
            foreach (var swing in root.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Swing"))
            {
                var cord = swing.parent.parent.Find("Necklace").GetComponent<SkinnedMeshRenderer>();
                BuiltPose[root.name] = CordBakeTests.WorldPose(cord).Append(swing.position).ToArray();
            }
        }

        internal static string[] Hierarchy(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(Components).OrderBy(label => label).ToArray();

        internal static string[] Components(GameObject root) => root.GetComponentsInChildren<Component>(true)
            .Select(component =>
            {
                if (!component) return "Missing";
                string label = root.name + "/" + AnimationUtility.CalculateTransformPath(component.transform, root.transform)
                    + "/" + component.GetType().FullName;
                if (component.GetType().Name != "VRCPhysBone") return label;
                // The build opens a fresh scene. Object IDs change, so compare
                // serialized PhysBone settings with references resolved by path.
                var settings = System.Text.RegularExpressions.Regex.Replace(JsonUtility.ToJson(component),
                    @"""instanceID"":(-?\d+)", match =>
                    {
                        var reference = EditorUtility.InstanceIDToObject(int.Parse(match.Groups[1].Value));
                        return reference is Transform node ? AnimationUtility.CalculateTransformPath(node, root.transform)
                            : reference ? AssetDatabase.GetAssetPath(reference) : "None";
                    });
                return label + "/" + settings;
            }).ToArray();
    }
}
