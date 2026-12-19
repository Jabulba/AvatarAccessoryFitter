#if AAF_VRCHAT_PLATFORM_OVERRIDES
using System;
using System.Collections;
#endif
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class NecklaceTargetTests
    {
        [Test]
        public void AUniqueLocalVariantRequiresExplicitCounterpartConfirmation()
        {
            string folder = CreateVariantAssets(out Mesh pcMesh, out Mesh mobileMesh);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var pc = CreateNecklace(pcMesh);
            var mobile = CreateNecklace(mobileMesh);
            try
            {
                window.Select(pc);
                Assert.That(window.CounterpartSuggestion, Is.SameAs(mobile));
                Assert.That(window.Counterpart, Is.Null);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                Assert.That(window.ConfirmSuggestedCounterpart(), Is.True);
                Assert.That(window.Workflow.Necklace, Is.SameAs(pc));
                Assert.That(window.Counterpart, Is.SameAs(mobile));
                Assert.That(window.Workflow.PathConfirmed, Is.True);

                window.Select(mobile);
                Assert.That(window.Counterpart, Is.SameAs(pc));
                Assert.That(window.Workflow.PathConfirmed, Is.False);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(mobile);
                Object.DestroyImmediate(pc);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void DuplicateInstancesRequireManualSelectionEvenWhenOnlyOneOtherVariantIsPresent()
        {
            string folder = CreateVariantAssets(out Mesh pcMesh, out Mesh mobileMesh);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var pc = CreateNecklace(pcMesh);
            var duplicate = Object.Instantiate(pc);
            duplicate.SetActive(false);
            var mobile = CreateNecklace(mobileMesh);
            try
            {
                window.Select(pc);
                Assert.That(window.CounterpartSuggestion, Is.Null);
                Assert.That(window.ConfirmSuggestedCounterpart(), Is.False);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);

                window.Select(mobile);
                Assert.That(window.CounterpartSuggestion, Is.Null);
                Assert.That(window.ConfirmCounterpart(duplicate), Is.True);
                Assert.That(window.Counterpart, Is.SameAs(duplicate));
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                Assert.That(duplicate.activeSelf, Is.False);

                window.Select(pc);
                Assert.That(window.Counterpart, Is.Null);
                Assert.That(window.Workflow.PathConfirmed, Is.True);
                window.Select(duplicate);
                Assert.That(window.Counterpart, Is.SameAs(mobile));
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(mobile);
                Object.DestroyImmediate(duplicate);
                Object.DestroyImmediate(pc);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void AClaspWithTwoCordEndsCanBeLinkedAsACounterpart()
        {
            var closedMesh = CordPathTests.PlainLoop();
            var openMesh = Object.Instantiate(closedMesh);
            // Remove two spans at the back. The clasp spans both open ends.
            openMesh.triangles = openMesh.triangles.Where((_, i) => i / 36 != 23 && i / 36 != 24).ToArray();
            var desktop = CreateNecklace(closedMesh);
            var mobile = CreateNecklace(openMesh);
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(mobile.transform, false);
            clasp.transform.localPosition = Vector3.back * .08f;
            clasp.transform.localScale = new Vector3(.024f, .005f, .005f);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                window.Select(desktop);
                Assert.That(window.ConfirmCounterpart(mobile), Is.True);
                window.Select(mobile);
                Assert.That(window.Counterpart, Is.SameAs(desktop));
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                Assert.That(window.Workflow.OpenCord, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(mobile);
                Object.DestroyImmediate(desktop);
                Object.DestroyImmediate(openMesh);
                Object.DestroyImmediate(closedMesh);
            }
        }

        [Test]
        public void SwitchingNecklacesPreservesEachDraftAndItsEdits()
        {
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var shared = CordPathTests.PlainLoop();
            var pc = new GameObject("Desktop necklace", typeof(MeshFilter), typeof(MeshRenderer));
            pc.GetComponent<MeshFilter>().sharedMesh = shared;
            var mobile = Object.Instantiate(pc);
            mobile.name = "Mobile necklace";
            mobile.transform.position = Vector3.right;
            mobile.transform.localScale = new Vector3(.8f, .9f, 1.1f);
            var mobileScale = mobile.transform.localScale;
            var sourceVertices = shared.vertices;
            var desktopSurface = GameObject.CreatePrimitive(PrimitiveType.Plane);
            try
            {
                window.Select(mobile);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                var mobilePath = window.Workflow.CordPath.ToArray();

                window.Select(pc);
                Assert.That(window.Workflow.PathConfirmed, Is.False);
                window.Workflow.AddFittingSurface(desktopSurface);
                var path = window.Workflow.CordPath.ToArray();
                var guide = Vector3.Lerp(path[1], path[2], .5f);
                window.Workflow.AddGuide(guide);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                var edited = window.Workflow.CordPath.ToArray();
                Assert.That(edited, Is.Not.EqualTo(path));

                window.Select(mobile);
                Assert.That(window.Workflow.PathConfirmed, Is.True);
                Assert.That(window.Workflow.CordPath, Is.EqualTo(mobilePath));
                Assert.That(window.Workflow.CaptureFittingSurface().Selections, Is.Empty);
                Assert.That(mobile.transform.localScale, Is.EqualTo(mobileScale));
                Assert.That(mobile.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(shared));
                Assert.That(shared.vertices, Is.EqualTo(sourceVertices));

                window.Select(pc);
                Assert.That(window.Workflow.PathConfirmed, Is.True);
                Assert.That(window.Workflow.CordPath, Is.EqualTo(edited));
                Assert.That(window.Workflow.CaptureFittingSurface().Selections.Single().Source,
                    Is.SameAs(desktopSurface));
                Undo.PerformUndo();
                Assert.That(window.Workflow.CordPath, Is.EqualTo(path));

                window.Select(mobile);
                Assert.That(window.Workflow.PathConfirmed, Is.True);
                Assert.That(window.Workflow.CordPath, Is.EqualTo(mobilePath));
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(desktopSurface);
                Object.DestroyImmediate(mobile);
                Object.DestroyImmediate(pc);
                Object.DestroyImmediate(shared);
            }
        }
#if AAF_VRCHAT_PLATFORM_OVERRIDES
        [Test]
        public void ALinkedAvatarWithNoNecklaceDoesNotBlockTheSelectedFit()
        {
            var sdk = AppDomain.CurrentDomain.GetAssemblies();
            var overrideApi = sdk.Select(a => a.GetType("VRC.SDK3A.Editor.PerPlatformOverrides"))
                .FirstOrDefault(type => type != null);
            var descriptorType = sdk.Select(a => a.GetType("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor"))
                .FirstOrDefault(type => type != null);
            Assert.That(overrideApi, Is.Not.Null);
            Assert.That(descriptorType, Is.Not.Null);

            string folder = CreateVariantAssets(out Mesh pcMesh, out _);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var desktop = new GameObject("Desktop avatar");
            var mobile = new GameObject("Mobile avatar");
            try
            {
                desktop.AddComponent(descriptorType);
                var mobileDescriptor = mobile.AddComponent(descriptorType);
                var setOverrides = overrideApi.GetMethod("SetPlatformOverrides");
                var options = (IList)Activator.CreateInstance(setOverrides.GetParameters()[1].ParameterType);
                var optionType = overrideApi.GetNestedType("Option");
                var option = Activator.CreateInstance(optionType);
                optionType.GetField("avatar").SetValue(option, mobileDescriptor);
                optionType.GetField("platform").SetValue(option, BuildTarget.Android);
                options.Add(option);
                setOverrides.Invoke(null, new object[] { desktop, options });
                var pc = CreateNecklace(pcMesh);
                pc.transform.SetParent(desktop.transform);

                window.Select(pc);
                Assert.That(window.CounterpartSuggestion, Is.Null);
                Assert.That(window.ConfirmCounterpart(mobile), Is.False);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(mobile);
                Object.DestroyImmediate(desktop);
                AssetDatabase.DeleteAsset(folder);
            }
        }

#endif

        [TestCase("PC", 60, 100, 100, 100, .84f, .91f, .76f)]
        [TestCase("Mobile", 40, 70, 60, 80, 1.24f, 1.09f, 1.31f)]
        public void AStandaloneGankyilUsesItsOwnAdjustedStartingShape(string model, int rings,
            int width, int depth, int rise, float scaleX, float scaleY, float scaleZ)
        {
            var asset = LoadGankyil(model);
            var root = Object.Instantiate(asset);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                var cord = root.GetComponentInChildren<SkinnedMeshRenderer>();
                var mesh = cord.sharedMesh;
                cord.transform.localScale = new Vector3(scaleX, scaleY, scaleZ);
                cord.SetBlendShapeWeight(mesh.GetBlendShapeIndex("Width"), width);
                cord.SetBlendShapeWeight(mesh.GetBlendShapeIndex("Depth"), depth);
                cord.SetBlendShapeWeight(mesh.GetBlendShapeIndex("Rise"), rise);
                var expectedBack = cord.transform.TransformPoint(
                    new Vector3(0, .13839f + .0003f * rise, -.179f - .00035f * depth));

                window.Select(root);
                Assert.That(window.CounterpartSuggestion, Is.Null);
                Assert.That(window.Workflow.CordRenderer, Is.SameAs(cord));
                Assert.That(window.Workflow.CordPath.Count, Is.EqualTo(rings), window.Workflow.PathProblem);
                Assert.That(window.Workflow.CordPath.Min(p => Vector3.Distance(p, expectedBack)),
                    Is.LessThan(.0001f));
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                Assert.That(cord.sharedMesh, Is.SameAs(mesh));
                Assert.That(cord.GetBlendShapeWeight(mesh.GetBlendShapeIndex("Width")), Is.EqualTo(width));
                Assert.That(cord.GetBlendShapeWeight(mesh.GetBlendShapeIndex("Depth")), Is.EqualTo(depth));
                Assert.That(cord.GetBlendShapeWeight(mesh.GetBlendShapeIndex("Rise")), Is.EqualTo(rise));
                Assert.That(cord.transform.localScale, Is.EqualTo(new Vector3(scaleX, scaleY, scaleZ)));
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheGankyilCounterpartKeepsItsGeometryAndConfirmationDuringEdits()
        {
            var pcAsset = LoadGankyil("PC");
            var mobileAsset = LoadGankyil("Mobile");
            var pc = Object.Instantiate(pcAsset);
            var mobile = Object.Instantiate(mobileAsset);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                var mobileCord = mobile.GetComponentInChildren<SkinnedMeshRenderer>();
                var mobileMesh = mobileCord.sharedMesh;
                int depth = mobileMesh.GetBlendShapeIndex("Depth");
                mobileCord.SetBlendShapeWeight(depth, 68);
                var mobileScale = new Vector3(1.24f, 1.09f, 1.31f);
                mobileCord.transform.localScale = mobileScale;
                window.Select(pc);
                Assert.That(window.CounterpartSuggestion, Is.SameAs(mobile));
                Assert.That(window.ConfirmSuggestedCounterpart(), Is.True);

                window.Select(mobile);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                var mobilePath = window.Workflow.CordPath.ToArray();

                window.Select(pc);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                var pcPath = window.Workflow.CordPath.ToArray();
                window.Workflow.AddGuide(Vector3.Lerp(pcPath[2], pcPath[3], .5f));
                Assert.That(window.Workflow.CordPath, Is.Not.EqualTo(pcPath));
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);

                window.Select(mobile);
                Assert.That(window.Counterpart, Is.SameAs(pc));
                Assert.That(window.Workflow.PathConfirmed, Is.True);
                Assert.That(window.Workflow.CordPath, Is.EqualTo(mobilePath));
                Assert.That(mobileCord.sharedMesh, Is.SameAs(mobileMesh));
                Assert.That(mobileCord.transform.localScale, Is.EqualTo(mobileScale));
                Assert.That(mobileCord.GetBlendShapeWeight(depth), Is.EqualTo(68));
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(mobile);
                Object.DestroyImmediate(pc);
            }
        }

        static GameObject LoadGankyil(string model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            return asset;
        }

        static string CreateVariantAssets(out Mesh pcMesh, out Mesh mobileMesh)
        {
            string folder = AssetDatabase.GenerateUniqueAssetPath("Assets/NecklaceTargets");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            AssetDatabase.CreateFolder(folder, "PC");
            AssetDatabase.CreateFolder(folder, "Mobile");
            pcMesh = CordPathTests.PlainLoop(60, 8);
            mobileMesh = CordPathTests.PlainLoop(40, 5);
            pcMesh.name = mobileMesh.name = "Cord";
            AssetDatabase.CreateAsset(pcMesh, folder + "/PC/Cord.asset");
            AssetDatabase.CreateAsset(mobileMesh, folder + "/Mobile/Cord.asset");
            return folder;
        }

        static GameObject CreateNecklace(Mesh mesh)
        {
            var root = new GameObject("Necklace");
            var cord = new GameObject("Cord", typeof(MeshFilter), typeof(MeshRenderer));
            cord.transform.SetParent(root.transform, false);
            cord.GetComponent<MeshFilter>().sharedMesh = mesh;
            return root;
        }
    }
}
