using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public partial class CordBakeTests
    {
        [Test]
        public void CharmsHangFromTheirPlaceOnTheCordAndSwing([Values("CharmsMixed", "CharmsOwnMesh")] string model)
        {
            var loose = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Packages/com.jabulba.avatar-accessory-fitter/Tests/Editor/Necklaces/{model}.fbx"));
            var original = Drawn(loose);
            bool ownBones = model == "CharmsOwnMesh" && NecklaceFitter.HasPhysBones;
            var necklace = Wear(model, ownBones ? made => WithOwnBones(made, "MoonBone", "StarBone") : TwiceAsBig);
            string came = OwnBone(necklace);
            // Another fit starts from charms that the first one already moved.
            window.ChangeFit();
            Fitter.SetFrontDrop(6);
            var fit = Fitter.PreviewEditedFit();
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(fit.Pendant, Is.Not.Null);
            Assert.That(fit.Charms.Count(charm => charm.Hangs), Is.EqualTo(4));
            // The other model has no beads.
            Assert.That(fit.Charms.Count(charm => !charm.Hangs), Is.EqualTo(model == "CharmsMixed" ? 5 : 0));
            var drawn = Drawn(necklace);
            foreach (var charm in fit.Charms)
            {
                var points = charm.Parts.SelectMany(part => part.Vertices).ToArray();
                Assert.That(points.Min(point => fit.Path.Min(center => Vector3.Distance(center, point))), Is.LessThan(.004f), "A charm left the cord.");
                Assert.That(charm.Parts.All(part => part.Clearance.Passes), Is.True, "A charm is in the body.");
                if (charm.Hangs) Assert.That(points.Average(point => point.y), Is.LessThan(charm.Anchor.y));
                foreach (var point in points.Where((_, i) => i % 20 == 0))
                    Assert.That(drawn.Min(vertex => Vector3.Distance(vertex, point)), Is.LessThan(.0001f), "The necklace does not show the fit.");
            }

            if (NecklaceFitter.HasPhysBones)
            {
                if (ownBones)
                {
                    Assert.That(window.SetUpSwing(new SwingSettings { on = true, own = OwnSwing.FixLimits }), Is.True, Fitter.SwingError);
                    Assert.That(OwnBone(necklace).Split('\n').Select(text => text.Substring(0, text.IndexOf("33 1"))), Is.EqualTo(new[] { "MoonBone True 0.", "StarBone True 0." }));
                }
                Assert.That(window.SetUpSwing(new SwingSettings { on = true, own = ownBones ? OwnSwing.Replace : OwnSwing.Keep }), Is.True, Fitter.SwingError);
                Assert.That(Apart(Drawn(necklace), drawn), Is.LessThan(.00002f), "The necklace moved.");
                var bone = PhysBones(necklace).Single();
                using var values = new SerializedObject(bone);
                var charms = bone.GetComponentsInChildren<Transform>().Where(node => node.name == "Charm Swing").ToArray();
                // The still bone, the charms, the bone that starts the cord, the cord with two bones, and the pendant. A hand touches the end of a bone.
                float RadiusAfter(int level) => values.FindProperty("radius").floatValue * values.FindProperty("radiusCurve").animationCurveValue.Evaluate(level / 5f);
                float radius = RadiusAfter(2);
                Assert.That(RadiusAfter(3), Is.Zero.Within(.0001f), "Hands push the cord.");
                Assert.That(RadiusAfter(4), Is.Zero.Within(.0001f), "Hands push the cord.");
                Assert.That(RadiusAfter(5), Is.Positive);
                Assert.That(charms, Is.Not.Empty);
                foreach (var node in charms)
                {
                    var charm = fit.Charms.OrderBy(item => Vector3.Distance(item.Anchor, node.position)).First();
                    Assert.That(Vector3.Distance(charm.Anchor, node.position), Is.LessThan(.0005f));
                    Assert.That(radius * node.lossyScale.x, Is.LessThan(charm.Parts.SelectMany(part => part.Vertices).Max(point => Vector3.Distance(charm.Anchor, point)) * .5f), "Hands touch it before they are there.");
                    var turn = node.localRotation;
                    node.Rotate(20, 0, 0);
                    Assert.That(Apart(Drawn(necklace), drawn), Is.GreaterThan(.002f), "Nothing hangs on this bone.");
                    node.localRotation = turn;
                }
            }
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(Apart(Drawn(necklace), original), Is.LessThan(.00002f));
            Assert.That(OwnBone(necklace), Is.EqualTo(came));
            Assert.That(necklace.GetComponentsInChildren<Transform>(true).Length, Is.EqualTo(loose.GetComponentsInChildren<Transform>(true).Length));
        }

        /// <summary>It looks the same, but it measures everything in other units.</summary>
        static GameObject TwiceAsBig(GameObject necklace)
        {
            necklace.transform.localScale *= 2;
            foreach (Transform part in necklace.transform) (part.localScale, part.localPosition) = (part.localScale / 2, part.localPosition / 2);
            return necklace;
        }

        [Test]
        public void ATasselWithLooseThreadsIsThePendant()
        {
            Wear("Tassel");
            Assert.That(Fitter.PreviewEditedFit().Pendant.Vertices.Count, Is.GreaterThan(24 * 6));
            Assert.That(Fitter.Pieces.Count(piece => piece.Role == PieceRole.Pendant), Is.EqualTo(25));
        }
    }
}
