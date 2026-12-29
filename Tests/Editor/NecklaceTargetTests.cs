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
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void TheRootAndCordSelectionsShareTheSameDraft(bool startOnCord, bool hasIntermediateParent)
        {
            var mesh = CordPathTests.PlainLoop();
            var pc = CreateNecklace(mesh);
            var other = CreateNecklace(mesh);
            var window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var pcCord = pc.transform.GetChild(0).gameObject;
            if (hasIntermediateParent)
            {
                var holder = new GameObject("Cord holder");
                holder.transform.SetParent(pc.transform, false);
                pcCord.transform.SetParent(holder.transform, false);
            }
            try
            {
                window.Select(startOnCord ? pcCord : pc);
                var draft = window.Workflow;
                var path = window.Workflow.CordPath;
                var guide = Vector3.Lerp(path[1], path[2], .5f) + Vector3.up * .0002f;
                window.Workflow.AddGuide(guide);
                Assert.That(window.Workflow.ConfirmPath(), Is.True, window.Workflow.PathProblem);
                var edited = window.Workflow.CordPath.ToArray();

                window.Select(other);
                Assert.That(window.Workflow, Is.Not.SameAs(draft));
                window.Select(startOnCord ? pc : pcCord);
                Assert.That(window.Workflow, Is.SameAs(draft));
                Assert.That(window.Workflow.PathConfirmed, Is.True);
                Assert.That(window.Workflow.CordPath, Is.EqualTo(edited));
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(other);
                Object.DestroyImmediate(pc);
                Object.DestroyImmediate(mesh);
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
        // Cross-section centers measured from the original FBX rings with the
        // three source shape deltas applied at the selected weights.
        [TestCase("PC", 100, 100, 100, .84f, .91f, .76f, .007194f, .168368f, -.213890f, .096534f, .150466f, -.137333f)]
        [TestCase("Mobile", 70, 60, 80, 1.24f, 1.09f, 1.31f, .006834f, .162368f, -.199891f, .091378f, .141231f, -.118135f)]
        public void AStandaloneGankyilUsesItsOwnAdjustedStartingShape(string model,
            int width, int depth, int rise, float scaleX, float scaleY, float scaleZ,
            float backX, float backY, float backZ, float shoulderX, float shoulderY, float shoulderZ)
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
                    new Vector3(backX, backY, backZ),
                    new Vector3(-backX, backY, backZ),
                    new Vector3(shoulderX, shoulderY, shoulderZ),
                    new Vector3(-shoulderX, shoulderY, shoulderZ)
                };

                window.Select(root);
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
