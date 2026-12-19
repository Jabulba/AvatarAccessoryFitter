using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        [Test]
        public void ClippingAndAReversalStayFailedOnJustTheAcceptedVersionAfterReimport()
        {
            first.transform.localScale = Vector3.one;
            var shirt = support.GetComponent<MeshFilter>().sharedMesh;
            shirt.triangles = new[] { 0, 1, 2 };
            shirt.vertices = new[]
            {
                new Vector3(.002f, -.00028f, .07f), new Vector3(.002f, -.00028f, .09f),
                new Vector3(.003f, -.003f, .08f)
            };
            Fitter.SetCordClearance(-.5f);
            Fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 30);
            var review = Fitter.ReviewBake();
            Assert.That(review.HardStop, Is.Null);
            Assert.That(review.Failures, Has.Some.Contains("doubles back"));
            Assert.That(review.Failures, Has.Some.Contains("Cord clearance").And.Some.Contains("clip"));
            Assert.That(Bake(), Is.Null);
            var version = window.BakeAnyway(current => current.Failures.SequenceEqual(review.Failures));
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(version.MeshGuid);
            Assert.That(version.MeasuredClearanceMm, Is.LessThan(-.5));
            support.transform.position = Vector3.down * .05f;
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 8);
            var corrected = Bake();
            Assert.That(corrected, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(corrected.Failures, Is.Empty);
            Assert.That(corrected.Advisories, Has.Some.Contains("Sharp bend"));

            var path = FixtureHistories().Single();
            Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(path));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            window.Select(first);
            Assert.That(Fitter.FitVersions[0].Failures, Is.EqualTo(review.Failures));
            Assert.That(Fitter.FitVersions[1].Failures, Is.Empty);
        }

        [Test]
        public void BakeAnywayRequiresANewDecisionForEveryFailingFit()
        {
            int prompts = 0;
            foreach (var chosen in new[] { first, second })
            {
                window.Select(chosen);
                Fitter.AddFittingSurface(support);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                Fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
                Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 30);
                var filter = chosen.GetComponent<MeshFilter>();
                for (int i = 0; i < 2; i++)
                {
                    var before = filter.sharedMesh;
                    Assert.That(Bake(), Is.Null);
                    Assert.That(window.BakeAnyway(review => { prompts++; return false; }), Is.Null);
                    Assert.That(Fitter.ShoulderLiftMm(CordLandmark.LeftShoulder), Is.EqualTo(30));
                    Assert.That(Fitter.FitVersions.Count, Is.EqualTo(i));
                    Assert.That(filter.sharedMesh, Is.EqualTo(before));

                    var saved = window.BakeAnyway(review => { prompts++; return true; });
                    Assert.That(saved, Is.Not.Null, Fitter.LastBakeError);
                    generatedIds.Add(saved.MeshGuid);
                    Assert.That(saved.Failures, Has.Some.Contains("doubles back"));
                    Assert.That(filter.sharedMesh, Is.EqualTo(saved.Mesh));
                }
            }
            Assert.That(prompts, Is.EqualTo(8));
        }
    }
}
