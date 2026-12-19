#if AAF_VRCHAT_PLATFORM_OVERRIDES
using System;
using System.Collections;
#endif
using System.Collections.Generic;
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
        public void AnInvalidVariantAssetDoesNotAppearAsASuggestion()
        {
            string folder = CreateVariantAssets(out Mesh pcMesh, out Mesh mobileMesh);
            mobileMesh.triangles = new[] { 0, 1, 5 };
            var pc = CreateNecklace(pcMesh);
            var mobile = CreateNecklace(mobileMesh);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                window.Select(pc);
                Assert.That(window.CounterpartSuggestion, Is.Null);
                Assert.That(window.ConfirmSuggestedCounterpart(), Is.False);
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
        public void AnIgnoredCordIsIneligibleUntilTheCreatorAssignsItsRole()
        {
            string folder = CreateVariantAssets(out Mesh pcMesh, out Mesh mobileMesh);
            var pc = CreateNecklace(pcMesh);
            var mobile = CreateNecklace(mobileMesh);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            try
            {
                window.Select(mobile);
                window.Workflow.AssignRole(PieceRole.Ignore);
                window.Select(pc);
                Assert.That(window.CounterpartSuggestion, Is.Null);
                Assert.That(window.ConfirmCounterpart(mobile), Is.False);

                window.Select(mobile);
                window.Workflow.AssignRole(PieceRole.Cord);
                window.Select(pc);
                Assert.That(window.CounterpartSuggestion, Is.SameAs(mobile));
                Assert.That(window.ConfirmCounterpart(mobile), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(mobile);
                Object.DestroyImmediate(pc);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void TheRootAndCordSelectionsShareTheSameDraftAndLink(bool startOnCord, bool hasIntermediateParent)
        {
            var mesh = CordPathTests.PlainLoop();
            var pc = CreateNecklace(mesh);
            var mobile = CreateNecklace(mesh);
            var third = CreateNecklace(mesh);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var pcCord = pc.transform.GetChild(0).gameObject;
            var mobileCord = mobile.transform.GetChild(0).gameObject;
            if (hasIntermediateParent)
            {
                var holder = new GameObject("Cord holder");
                holder.transform.SetParent(pc.transform, false);
                pcCord.transform.SetParent(holder.transform, false);
            }
            try
            {
                window.Select(startOnCord ? pcCord : pc);
                var desktopScope = window.Workflow.Necklace;
                Assert.That(window.ConfirmCounterpart(mobileCord), Is.True);
                var path = window.Workflow.CordPath;
                var guide = Vector3.Lerp(path[1], path[2], .5f) + Vector3.up * .0002f;
                window.Workflow.AddGuide(guide);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                var edited = window.Workflow.CordPath.ToArray();

                window.Select(startOnCord ? pc : pcCord);
                Assert.That(window.Counterpart, Is.SameAs(mobile));
                Assert.That(window.Workflow.PathConfirmed, Is.True);
                Assert.That(window.Workflow.CordPath, Is.EqualTo(edited));
                Assert.That(window.ConfirmCounterpart(third), Is.False);

                window.Select(mobile);
                Assert.That(window.Counterpart, Is.SameAs(desktopScope));
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(third);
                Object.DestroyImmediate(mobile);
                Object.DestroyImmediate(pc);
                Object.DestroyImmediate(mesh);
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
            openMesh.triangles = CordPathTests.WithoutBackSpans(openMesh);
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
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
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
                window.Workflow.AddGuide(Vector3.Lerp(mobilePath[3], mobilePath[4], .5f) + Vector3.up * .0002f);
                Assert.That(window.Workflow.PathConfirmed, Is.False);
                var mobileEdited = window.Workflow.CordPath.ToArray();
                Assert.That(mobileEdited, Is.Not.EqualTo(mobilePath));

                window.Select(pc);
                Undo.PerformUndo();
                CheckDesktop(edited, true, desktopSurface);
                window.Select(mobile);
                CheckMobile(mobilePath, true);

                Undo.PerformUndo();
                CheckMobile(mobilePath, true);
                window.Select(pc);
                CheckDesktop(path, true, desktopSurface);

                Undo.PerformUndo();
                CheckDesktop(path, true, null);
                Undo.PerformRedo();
                CheckDesktop(path, true, desktopSurface);
                window.Select(mobile);
                CheckMobile(mobilePath, true);

                Undo.PerformRedo();
                CheckMobile(mobilePath, true);
                window.Select(pc);
                CheckDesktop(edited, true, desktopSurface);

                Undo.PerformRedo();
                CheckDesktop(edited, true, desktopSurface);
                window.Select(mobile);
                CheckMobile(mobileEdited, false);

                void CheckDesktop(Vector3[] expectedPath, bool confirmed, GameObject surface)
                {
                    Assert.That(window.Workflow.CordPath, Is.EqualTo(expectedPath));
                    Assert.That(window.Workflow.PathConfirmed, Is.EqualTo(confirmed));
                    var choices = window.Workflow.CaptureFittingSurface().Selections;
                    Assert.That(choices.Count, Is.EqualTo(surface ? 1 : 0));
                    if (surface) Assert.That(choices.Single().Source, Is.SameAs(surface));
                }

                void CheckMobile(Vector3[] expectedPath, bool confirmed)
                {
                    Assert.That(window.Workflow.CordPath, Is.EqualTo(expectedPath));
                    Assert.That(window.Workflow.PathConfirmed, Is.EqualTo(confirmed));
                    Assert.That(window.Workflow.CaptureFittingSurface().Selections, Is.Empty);
                }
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

        // Cross-section centers measured from the original FBX rings with the
        // three source shape deltas applied at the selected weights.
        [TestCase("PC", 100, 100, 100, .84f, .91f, .76f, .168389f, -.213999f, .089576f, .128969f, -.091227f)]
        [TestCase("Mobile", 70, 60, 80, 1.24f, 1.09f, 1.31f, .162389f, -.199999f, .085097f, .123916f, -.085651f)]
        public void AStandaloneGankyilUsesItsOwnAdjustedStartingShape(string model,
            int width, int depth, int rise, float scaleX, float scaleY, float scaleZ,
            float backY, float backZ, float shoulderX, float shoulderY, float shoulderZ)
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
                var ringCenters = new[]
                {
                    new Vector3(0, backY, backZ),
                    new Vector3(shoulderX, shoulderY, shoulderZ),
                    new Vector3(-shoulderX, shoulderY, shoulderZ)
                };

                window.Select(root);
                Assert.That(window.CounterpartSuggestion, Is.Null);
                Assert.That(window.Workflow.CordRenderer, Is.SameAs(cord));
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                var preview = window.Workflow.CordPath;
                foreach (var center in ringCenters)
                {
                    var expected = cord.transform.TransformPoint(center);
                    Assert.That(DistanceToPreview(expected, preview), Is.LessThan(.0001f),
                        $"Adjusted ring at {center:F5}");
                }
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
                var midpoint = Vector3.Lerp(pcPath[2], pcPath[3], .5f);
                var perpendicular = Vector3.ProjectOnPlane(Vector3.up, pcPath[3] - pcPath[2]).normalized;
                var guide = midpoint + perpendicular * .00025f;
                Assert.That(DistanceToPreview(guide, pcPath), Is.GreaterThan(.0002f));
                window.Workflow.AddGuide(guide);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                var editedPath = window.Workflow.CordPath;
                Assert.That(DistanceToPreview(guide, editedPath), Is.LessThan(.00001f));
                Assert.That(DistanceToPreview(midpoint, editedPath), Is.GreaterThan(.0002f));
                Assert.That(DistanceToPreview(pcPath[pcPath.Length / 2], editedPath), Is.LessThan(.00001f));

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

        static float DistanceToPreview(Vector3 point, IReadOnlyList<Vector3> loop)
        {
            float distance = float.PositiveInfinity;
            for (int i = 0; i < loop.Count; i++)
            {
                var start = loop[i];
                var edge = loop[(i + 1) % loop.Count] - start;
                var fraction = edge.sqrMagnitude > 0
                    ? Mathf.Clamp01(Vector3.Dot(point - start, edge) / edge.sqrMagnitude)
                    : 0f;
                distance = Mathf.Min(distance, Vector3.Distance(point, start + edge * fraction));
            }
            return distance;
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
