using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public class AutomaticFitTests
    {
        NecklaceFitter fitter;
        GameObject loop, body;
        Mesh tube, support;

        [SetUp]
        public void SetUp()
        {
            fitter = ScriptableObject.CreateInstance<NecklaceFitter>();
            loop = new GameObject("Loop", typeof(MeshFilter), typeof(MeshRenderer));
            loop.GetComponent<MeshFilter>().sharedMesh = tube = CordPathTests.PlainLoop(96, 8, .00108f);
            body = new GameObject("Torso", typeof(MeshFilter), typeof(MeshRenderer));
            body.GetComponent<MeshFilter>().sharedMesh = support = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-.2f, -.1f, .115f), new Vector3(.2f, -.1f, .115f),
                    new Vector3(.2f, .1f, .115f), new Vector3(-.2f, .1f, .115f)
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            fitter.SelectNecklace(loop);
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearUndo(fitter);
            Object.DestroyImmediate(fitter);
            Object.DestroyImmediate(loop);
            Object.DestroyImmediate(body);
            Object.DestroyImmediate(tube);
            Object.DestroyImmediate(support);
        }

        void PlaceTiltedCone(float x, float degrees, bool reverse = false)
        {
            // A narrow octagonal spike wraps the cord between two rings.
            // Near its axis several facets tie for the nearest point.
            loop.transform.position = new Vector3(2, 1.36f, .09f);
            var center = new Vector3(x, 1.36f, .17f);
            var rotation = Quaternion.AngleAxis(degrees, Vector3.right);
            var vertices = new Vector3[9];
            vertices[8] = center - rotation * Vector3.up * .002f;
            var indices = new List<int>();
            for (int i = 0; i < 8; i++)
            {
                float angle = Mathf.PI * i / 4;
                vertices[i] = center + rotation * new Vector3(.008f * Mathf.Cos(angle), .03f, .008f * Mathf.Sin(angle));
                indices.Add(8);
                int side = reverse ? 7 - i : i;
                indices.Add(side);
                indices.Add((side + 1) % 8);
            }
            support.vertices = vertices;
            support.triangles = indices.ToArray();
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheBackOfTheCordIsOutsideTheTiltedTipRegardlessOfFaceOrder(bool reverse)
        {
            PlaceTiltedCone(2.00239563f, 15, reverse);
            var fit = fitter.PreviewAutomaticFit();
            // The cone is at the front of the 160 mm loop. The opposite
            // span sees its convex tip, beyond every face projection.
            Assert.That(fit.SectionClearance(48).MeasuredMm, Is.InRange(155, 162));
            Assert.That(fit.Clearance.MeasuredMm, Is.InRange(-1, 0));
        }

        [Test]
        public void CompetingSidesOfATiltedConeResolveTheOverlapBetweenRings()
        {
            const float x = 2.00134683f;
            PlaceTiltedCone(x, -2);
            var gap = fitter.PreviewAutomaticFit().Clearance;
            // At the top of the 1.08 mm cord the cone's apothem is
            // (2 + 1.08) * (8 / 32) * cos(22.5°) mm. Measuring along
            // the sloping face normal gives about 0.69 mm of overlap.
            Assert.That(gap.MeasuredMm, Is.InRange(-.70, -.68));
            Assert.That(gap.OutsidePoint.x, Is.EqualTo(x).Within(.00001f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ABentShirtCoversTheCloserSkinEvenWithinOneRenderer(bool shared)
        {
            var shirt = Object.Instantiate(body);
            var clothing = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-.01f, .00017f, .07f), new Vector3(-.01f, .00017f, .083f),
                    new Vector3(.01f, .00017f, .083f), new Vector3(.01f, .00017f, .07f),
                    new Vector3(-.01f, .00027f, .09f), new Vector3(.01f, .00027f, .09f)
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3, 1, 4, 5, 1, 5, 2 }
            };
            shirt.GetComponent<MeshFilter>().sharedMesh = clothing;
            try
            {
                support.vertices = new[]
                {
                    new Vector3(-.01f, -.00183f, .07f), new Vector3(-.01f, -.00183f, .09f),
                    new Vector3(.01f, -.00183f, .09f), new Vector3(.01f, -.00183f, .07f)
                };
                if (shared)
                {
                    support.vertices = support.vertices.Concat(clothing.vertices).ToArray();
                    support.triangles = support.triangles.Concat(clothing.triangles.Select(i => i + 4)).ToArray();
                }
                fitter.AddFittingSurface(body);
                if (!shared) fitter.AddFittingSurface(shirt);
                fitter.SetCordClearance(.5f);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                var dressed = fitter.PreviewAutomaticFit().Clearance;
                Assert.That(dressed.MeasuredMm, Is.EqualTo(-1.25).Within(.00001));
                Assert.That(dressed.SurfacePoint.y, Is.EqualTo(.00017f));
                Assert.That(dressed.Passes, Is.False);
                if (shared) fitter.SetSurfacePieceIncluded(0, 1, false);
                else fitter.RemoveFittingSurface(1);
                Assert.That(fitter.PreviewAutomaticFit().Clearance.MeasuredMm, Is.EqualTo(.75).Within(.00001));
            }
            finally
            {
                Object.DestroyImmediate(shirt);
                Object.DestroyImmediate(clothing);
            }
        }

        [Test]
        public void AnOpenShirtHidesAClosedBodysNearerFace()
        {
            var skin = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                // The bottom of the cord sits 0.75 mm above the top face
                // of the box, but 1.25 mm behind the open shirt.
                skin.transform.position = new Vector3(0, -.00683f, .08f);
                skin.transform.localScale = new Vector3(.03f, .01f, .03f);
                support.vertices = new[]
                {
                    new Vector3(-.01f, .00017f, .07f), new Vector3(-.01f, .00017f, .09f),
                    new Vector3(.01f, .00017f, .09f), new Vector3(.01f, .00017f, .07f)
                };
                fitter.AddFittingSurface(skin);
                fitter.SetCordClearance(.5f);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                Assert.That(fitter.PreviewAutomaticFit().Clearance.MeasuredMm, Is.EqualTo(.75).Within(.00001));
                fitter.AddFittingSurface(body);
                var dressed = fitter.PreviewAutomaticFit().Clearance;
                Assert.That(dressed.MeasuredMm, Is.EqualTo(-1.25).Within(.00001));
                Assert.That(dressed.Passes, Is.False);
            }
            finally { Object.DestroyImmediate(skin); }
        }

        [Test]
        public void ALayerOfShirtOverAnOpenSkinPatchHidesTheBuriedFace()
        {
            support.vertices = new[]
            {
                new Vector3(-.01f, -.00128f, .06f), new Vector3(-.01f, -.00128f, .09f),
                new Vector3(.01f, -.00128f, .09f), new Vector3(.01f, -.00128f, .06f)
            };
            var shirt = Object.Instantiate(body);
            try
            {
                shirt.transform.position = Vector3.up * .001f;
                fitter.AddFittingSurface(body);
                fitter.AddFittingSurface(shirt);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                var dressed = fitter.PreviewAutomaticFit().Clearance;
                Assert.That(dressed.MeasuredMm, Is.EqualTo(-.8).Within(.00001));
                fitter.RemoveFittingSurface(1);
                var skin = fitter.PreviewAutomaticFit().Clearance;
                Assert.That(skin.MeasuredMm, Is.EqualTo(.2).Within(.00001));
            }
            finally { Object.DestroyImmediate(shirt); }
        }

        [Test]
        public void ARecessEndsAtAnInteriorVertexButAnOpenRimHasNoBackWall()
        {
            // Four shallow facets meet at an interior vertex directly
            // underneath a polygon corner, clear of the projection rays.
            var rotation = Quaternion.AngleAxis(3.75f, Vector3.up);
            body.transform.position = Vector3.forward;
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var initial = fitter.PreviewAutomaticFit();
            var corner = initial.Vertices[initial.SourceIndices.ToList().IndexOf(8)];
            body.transform.position = Vector3.zero;
            support.vertices = new[]
            {
                new Vector3(-.0002f, -.0002f, .080278f), new Vector3(-.0002f, .0002f, .080278f),
                new Vector3(.0002f, .0002f, .080278f), new Vector3(.0002f, -.0002f, .080278f),
                new Vector3(0, 0, .08028f)
            }.Select(p => corner + rotation * (p - Vector3.forward * .08108f)).ToArray();
            support.triangles = new[] { 0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4 };
            var crease = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(crease.MeasuredMm, Is.EqualTo(-.8).Within(.0001));
            Assert.That(Vector3.Distance(crease.SurfacePoint, support.vertices[4]), Is.LessThan(.00001f));

            // The sheet now ends 0.92 mm beyond the frontmost polygon
            // vertex. No point on the cord is under its finite footprint.
            support.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            support.vertices = new[]
            {
                new Vector3(-.001f, .0002f, .082f), new Vector3(-.001f, .0002f, .083f),
                new Vector3(.001f, .0002f, .083f), new Vector3(.001f, .0002f, .082f)
            };
            var beyond = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(beyond.MeasuredMm, Is.InRange(.92, .95));
            Assert.That(beyond.SurfacePoint.z, Is.EqualTo(.082f));
        }

        [Test]
        public void CrossingLayersExposeTheirCommonCornerInsteadOfEitherBuriedFace()
        {
            var upright = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var flat = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                // Two 1.6 mm slabs cross at the bottom edge between rings.
                // Leaving both requires 0.8 mm travel on each axis.
                upright.transform.position = flat.transform.position = new Vector3(.002f, -.00108f, .08f);
                upright.transform.localScale = new Vector3(.0016f, .008f, .008f);
                flat.transform.localScale = new Vector3(.0038f, .0016f, .008f);
                fitter.AddFittingSurface(upright);
                fitter.SetCordClearance(-1);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                Assert.That(fitter.PreviewAutomaticFit().Clearance.Passes, Is.True);

                fitter.AddFittingSurface(flat);
                var crossing = fitter.PreviewAutomaticFit().Clearance;
                Assert.That(crossing.MeasuredMm, Is.EqualTo(-1.13137085).Within(.0001));
                Assert.That(crossing.Passes, Is.False);
                Assert.That(Mathf.Abs(crossing.SurfacePoint.x - .002f), Is.EqualTo(.0008f).Within(.0000001f));
                Assert.That(Mathf.Abs(crossing.SurfacePoint.y + .00108f), Is.EqualTo(.0008f).Within(.0000001f));

                // Replacing the two meshes by the same closed islands in a
                // shared renderer must still expose the intersection.
                support.CombineMeshes(new[] { upright, flat }.Select(source => new CombineInstance
                {
                    mesh = source.GetComponent<MeshFilter>().sharedMesh,
                    transform = source.transform.localToWorldMatrix
                }).ToArray());
                fitter.RemoveFittingSurface(1);
                fitter.ReplaceFittingSurface(0, body);
                var joined = fitter.PreviewAutomaticFit().Clearance;
                Assert.That(joined.MeasuredMm, Is.EqualTo(-1.13137085).Within(.0001));
            }
            finally
            {
                Object.DestroyImmediate(flat);
                Object.DestroyImmediate(upright);
            }
        }

        [Test]
        public void AClosedRidgeIsClearRegardlessOfWhichIncidentFaceComesFirst()
        {
            // The bottom of the cord spans directly over the ridge. At the
            // first ring, the right-hand face alone sees the cord behind it.
            support.vertices = new[]
            {
                new Vector3(.002f, -.00258f, .079f), new Vector3(.002f, -.00258f, .081f),
                new Vector3(.001f, -.00458f, .08f), new Vector3(.003f, -.00458f, .08f)
            };
            support.triangles = new[] { 0, 1, 3, 1, 0, 2, 0, 3, 2, 1, 2, 3 };
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var first = fitter.PreviewAutomaticFit().Clearance;
            support.triangles = new[] { 1, 0, 2, 0, 1, 3, 0, 3, 2, 1, 2, 3 };
            var second = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(first.MeasuredMm, Is.EqualTo(1.5).Within(.00001));
            Assert.That(second.MeasuredMm, Is.EqualTo(1.5).Within(.00001));
        }

        [Test]
        public void ACloserPassingPatchCannotHidePenetrationBetweenTheSameRings()
        {
            // Both patches cross the same bottom cord edge. Neither
            // footprint reaches a ring vertex or a projection ray.
            Vector3[] Patch(float x, float y) => new[]
            {
                new Vector3(x, y, .0796f), new Vector3(x, y, .0802f),
                new Vector3(x + .0002f, y, .0802f), new Vector3(x + .0002f, y, .0796f)
            };
            support.vertices = Patch(.001f, -.00028f).Concat(Patch(.004f, -.00138f)).ToArray();
            support.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };
            fitter.AddFittingSurface(body);
            fitter.SetCordClearance(-.5f);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var gap = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(gap.MeasuredMm, Is.EqualTo(-.8).Within(.00001));
            Assert.That(gap.ShortfallMm, Is.EqualTo(.3).Within(.00001));
            fitter.SetSurfacePieceIncluded(0, 0, false);
            var clear = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(clear.MeasuredMm, Is.EqualTo(.3).Within(.00001));
            Assert.That(clear.Passes, Is.True);
        }

        [Test]
        public void InspectTheEdgeCrossingBetweenTwoRingsAndTheClearBackSpan()
        {
            support.triangles = new[] { 0, 1, 2 };
            support.vertices = new[]
            {
                new Vector3(.002f, -.00204f, .07f), new Vector3(.002f, -.00204f, .09f),
                new Vector3(.003f, -.003f, .08f)
            };
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var preview = fitter.PreviewAutomaticFit();
            Assert.That(preview.Clearance.MeasuredMm, Is.EqualTo(.96f).Within(.0001f));
            Assert.That(preview.Clearance.OutsidePoint.x, Is.EqualTo(.002f).Within(.000001f));
            Assert.That(preview.Clearance.SurfacePoint.z, Is.InRange(.079f, .081f));
            Assert.That(preview.SectionClearance(0).OutsidePoint.x, Is.EqualTo(0).Within(.000001f));
            var free = preview.SectionClearance(48);
            Assert.That(free.MeasuredMm, Is.GreaterThan(100));
            Assert.That(free.Passes, Is.True);
        }

        [Test]
        public void AConcaveFoldCanBeClosestAlongItsSharedEdge()
        {
            // The bottom of the cord at (0, -1.08, 80) mm is directly
            // under the crease. Its projections miss both finite facets.
            support.vertices = new[]
            {
                new Vector3(-.00005f, -.00027f, .0799f), new Vector3(-.00005f, -.00028f, .08f),
                new Vector3(-.00005f, -.00027f, .0801f), new Vector3(.00005f, -.00027f, .0799f),
                new Vector3(.00005f, -.00028f, .08f), new Vector3(.00005f, -.00027f, .0801f)
            };
            support.triangles = new[] { 0, 1, 4, 0, 4, 3, 1, 2, 5, 1, 5, 4 };
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Clearance.MeasuredMm, Is.InRange(-.81f, -.7999f));
        }

        [Test]
        public void AClosedSeamBetweenRingsMeasuresDepthToItsNearestSide()
        {
            var seam = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seam.transform.SetParent(loop.transform.parent, false);
            try
            {
                seam.transform.position = new Vector3(.002f, -.00108f, .08f);
                seam.transform.localScale = new Vector3(.002f, .004f, .004f);
                fitter.AddFittingSurface(seam);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                var fit = fitter.PreviewAutomaticFit();
                Assert.That(fit.Vertices.Any(p => seam.GetComponent<Renderer>().bounds.Contains(p)), Is.False);
                // x = 2 mm is on the medial plane, 1 mm from either wall.
                Assert.That(fit.Clearance.MeasuredMm, Is.EqualTo(-1).Within(.00001));
                Assert.That(fit.Clearance.OutsidePoint.x, Is.EqualTo(.002f).Within(.0000001f));
            }
            finally { Object.DestroyImmediate(seam); }
        }

        [Test]
        public void OverlapAtTheRequestedLimitIsAllowedUntilTheShirtRises()
        {
            fitter.AddFittingSurface(body);
            fitter.SetCordClearance(-.5f);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            void SetSeam(float y)
            {
                support.vertices = new[]
                {
                    new Vector3(-.04f, y, .05f), new Vector3(-.04f, y, .09f),
                    new Vector3(.04f, y, .09f), new Vector3(.04f, y, .05f)
                };
            }

            SetSeam(-.01f);
            float bottom = fitter.PreviewAutomaticFit().Vertices.Min(p => p.y);
            SetSeam(bottom);
            fitter.SetCordClearance(0);
            var contact = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(contact.MeasuredMm, Is.Zero);
            Assert.That(contact.Passes, Is.True);
            fitter.SetCordClearance(-.5f);
            const float exactDepth = 1f / 2048;
            fitter.SetCordClearance(-.48828125f);
            SetSeam(bottom + exactDepth);
            Assert.That((double)support.vertices[0].y - bottom, Is.EqualTo((double)exactDepth));
            var exact = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(exact.MeasuredMm, Is.EqualTo(-.48828125));
            Assert.That(exact.Passes, Is.True);

            fitter.SetCordClearance(-.5f);
            SetSeam(bottom + .0005f);
            double actual = ((double)bottom - support.vertices[0].y) * 1000;
            Assert.That(actual, Is.LessThan(-.5));
            var tooDeep = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(tooDeep.Passes, Is.False);
            Assert.That(tooDeep.MeasuredMm, Is.EqualTo(actual).Within(1e-14));
            SetSeam(bottom + .00049999f);
            var permitted = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(permitted.MeasuredMm, Is.GreaterThan(-.5));
            Assert.That(permitted.Passes, Is.True);
            Assert.That(permitted.Label, Does.Contain("-0.5 mm").And.Contain("Permitted overlap"));
            Assert.That(permitted.Color.r, Is.GreaterThan(permitted.Color.g));
            Assert.That(permitted.Color.g, Is.GreaterThan(.4f));
            SetSeam(bottom + .0008f);
            var clipping = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(clipping.MeasuredMm, Is.EqualTo(-.8f).Within(.00001f));
            Assert.That(clipping.Passes, Is.False);
            Assert.That(clipping.ShortfallMm, Is.EqualTo(.3f).Within(.00001f));
            Assert.That(clipping.Label, Does.Contain("!").And.Contain("-0.8 mm").And.Contain("0.3 mm short"));
            Assert.That(clipping.Color, Is.EqualTo(Color.red));

            loop.transform.position = Vector3.up * .00208f;
            fitter.SetCordClearance(1);
            SetSeam(-.01f);
            bottom = fitter.PreviewAutomaticFit().Vertices.Min(p => p.y);
            SetSeam((float)(bottom - .00099999999));
            actual = ((double)bottom - support.vertices[0].y) * 1000;
            Assert.That(actual, Is.LessThan(1));
            Assert.That((float)actual, Is.EqualTo(1f));
            var under = fitter.PreviewAutomaticFit().Clearance;
            Assert.That(under.Passes, Is.False);
            Assert.That(under.Label, Does.Contain("+1 mm"));
            Assert.That(under.MeasuredMm, Is.EqualTo(actual).Within(1e-14));
        }

        [Test]
        public void ASubMillimeterGapInsideACordFaceFailsEvenWhenItRoundsToOne()
        {
            // A tiny patch off the projection rays, under one face between rings.
            body.transform.position = Vector3.forward;
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var initial = fitter.PreviewAutomaticFit();
            Vector3 Vertex(int index) => initial.Vertices[initial.SourceIndices.ToList().IndexOf(index)];
            Vector3 a = Vertex(4 * 8 + 6), b = Vertex(5 * 8 + 6), c = Vertex(4 * 8 + 7);
            var normal = Vector3.Cross((b - a) * 1000, (c - a) * 1000).normalized;
            var middle = (a + b + c) / 3;
            var tip = middle + normal * .00096f;
            body.transform.position = Vector3.zero;
            support.triangles = new[] { 0, 2, 1 };
            support.vertices = new[] { tip, tip + (b - a) * .01f, tip + (c - a) * .05f };
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Vertices.Min(v => Vector3.Distance(v, tip)), Is.GreaterThan(.001f));
            var gap = fit.Clearance;
            Assert.That(gap.MeasuredMm, Is.EqualTo(.96).Within(.0001));
            Assert.That(gap.Passes, Is.False);
            Assert.That(gap.ShortfallMm, Is.EqualTo(.04).Within(.0001));
            Assert.That(Vector3.Distance(gap.OutsidePoint, middle), Is.LessThan(.0001f));
            Assert.That(Vector3.Distance(gap.SurfacePoint, tip), Is.LessThan(.0001f));
        }

        [Test]
        public void RequestedCordClearanceReprojectsTheOutsideWithoutLosingConfirmation()
        {
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var first = fitter.PreviewAutomaticFit();
            fitter.SetCordClearance(0);
            var contact = fitter.PreviewAutomaticFit();
            Assert.That(contact.RequestedClearanceMm, Is.Zero);
            Assert.That(contact.Path[0].z, Is.EqualTo(.11608f).Within(.000001f));
            fitter.SetCordClearance(-.5f);
            var sunk = fitter.PreviewAutomaticFit();
            Assert.That(sunk.RequestedClearanceMm, Is.EqualTo(-.5f));
            Assert.That(sunk.Path[0].z, Is.EqualTo(.11558f).Within(.000001f));
            Assert.That(first.RequestedClearanceMm, Is.EqualTo(1));
            Undo.PerformUndo();
            Assert.That(fitter.PreviewAutomaticFit().RequestedClearanceMm, Is.Zero);
        }

        [Test]
        public void TurningASideClaspLeavesTheOtherIslandOfTheSameMeshAlone()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var box = cube.GetComponent<MeshFilter>().sharedMesh;
                var center = fitter.CordPath[36];
                loop.GetComponent<MeshFilter>().sharedMesh = new Mesh();
                var combined = loop.GetComponent<MeshFilter>().sharedMesh;
                combined.CombineMeshes(new[]
                {
                    new CombineInstance { mesh = tube, transform = Matrix4x4.identity },
                    new CombineInstance { mesh = box, transform = Matrix4x4.TRS(center,
                        Quaternion.AngleAxis(135, Vector3.up), new Vector3(.012f, .005f, .005f)) },
                    new CombineInstance { mesh = box, transform = Matrix4x4.TRS(Vector3.zero,
                        Quaternion.identity, Vector3.one * .002f) }
                });
                Object.DestroyImmediate(tube);
                tube = combined;
                var original = tube.vertices;
                fitter.SelectNecklace(loop);
                fitter.SelectPiece(2);
                fitter.AssignRole(PieceRole.Ignore);
                AddNeckAndShoulders(.05f);
                fitter.AddFittingSurface(body);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                var fit = fitter.PreviewAutomaticFit();
                var clasp = fit.Clasp;
                Vector3 Axis(IReadOnlyList<Vector3> path) => ((path[36] - path[35]).normalized +
                    (path[37] - path[36]).normalized).normalized;
                var turn = Quaternion.FromToRotation(Axis(fitter.CordPath), Axis(fit.Path));
                Assert.That(Quaternion.Angle(turn, Quaternion.identity), Is.GreaterThan(5));
                Assert.That(clasp.SourceIndices, Is.EquivalentTo(Enumerable.Range(96 * 8, box.vertexCount)));
                for (int i = 0; i < clasp.Vertices.Count; i++)
                {
                    var expected = fit.Path[36] + turn * (original[clasp.SourceIndices[i]] - center);
                    Assert.That(Vector3.Distance(clasp.Vertices[i], expected), Is.LessThanOrEqualTo(.0001f));
                }
                Assert.That(tube.vertices, Is.EqualTo(original));
                Assert.That(fit.SourceIndices, Is.EquivalentTo(Enumerable.Range(0, 96 * 8)));

                fitter.SelectPiece(1);
                fitter.AssignRole(PieceRole.Ignore);
                Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
                Assert.That(fitter.PreviewAutomaticFit().Clasp, Is.Null);
            }
            finally { Object.DestroyImmediate(cube); }
        }

        [Test]
        public void AContinuousBarrelKeepsTheEndsAtTheSeparatePendant()
        {
            tube.triangles = tube.triangles.Where((_, i) => i / 48 >= 2 && i / 48 < 94).ToArray();
            foreach (string role in new[] { "Clasp", "Pendant" })
            {
                var connector = GameObject.CreatePrimitive(PrimitiveType.Cube);
                connector.name = role;
                connector.transform.SetParent(loop.transform, false);
                connector.transform.localPosition = Vector3.forward * (role == "Clasp" ? -.08f : .08f);
                connector.transform.localScale = new Vector3(.024f, .005f, .005f);
            }
            fitter.SelectNecklace(loop);
            fitter.Mark(CordLandmark.RightShoulder, Vector3.right * .08f);
            fitter.Mark(CordLandmark.LeftShoulder, Vector3.left * .08f);
            fitter.Mark(CordLandmark.Back, Vector3.back * .08f);
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var original = fitter.CordPath;
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.OpenCord, Is.True);
            Assert.That(fit.Clasp, Is.Not.Null);
            var shift = fit.Path[0] - original[0];
            Assert.That(shift.z, Is.GreaterThan(.035f));
            Assert.That(Vector3.Distance(fit.Pendant.Displacement.MultiplyPoint3x4(Vector3.zero), shift), Is.LessThan(.0001f));
            Assert.That(fit.Pendant.Clearance.Passes, Is.True, fit.Pendant.Clearance.Label);
            fitter.SetFrontDrop(20);
            var lowered = fitter.PreviewAutomaticFit();
            Assert.That(lowered.Path[0].y, Is.EqualTo(-.020f).Within(.0001f));
            Assert.That(lowered.Path[6].y, Is.EqualTo(lowered.Path[^7].y).Within(.0001f));
            Assert.That(Mathf.Abs((fit.Path[0].x + fit.Path[^1].x) * .5f), Is.LessThan(.0001f));
            Assert.That(Vector3.Distance(fit.Path[^1], original[^1] + shift), Is.LessThan(.0001f));
            Assert.That(fit.Path[fit.Path.Count / 2].z, Is.EqualTo(-.08f).Within(.0001f));

            // Unequal support under the rims must never drag the locked
            // attachment away from its lateral position.
            AddNeckAndShoulders(.05f);
            foreach (var slope in new[] { -.5f, .5f })
            {
                var points = support.vertices;
                for (int i = 0; i < 4; i++) points[i].z = .115f + slope * points[i].x;
                support.vertices = points;
                var path = fitter.PreviewAutomaticFit().Path;
                Assert.That(Mathf.Abs((path[0].x + path[^1].x) * .5f), Is.LessThan(.0001f));
            }
        }

        [TestCase(4)]
        [TestCase(96)]
        public void AShoulderOnTheRimStillFitsEveryRealSection(int rings)
        {
            if (rings == 4)
            {
                Object.DestroyImmediate(tube);
                loop.GetComponent<MeshFilter>().sharedMesh = tube = CordPathTests.PlainLoop(4, 8, .00108f);
                var rotation = Quaternion.AngleAxis(45, Vector3.up);
                tube.vertices = tube.vertices.Select(p => rotation * p).ToArray();
                tube.triangles = tube.triangles.Where((_, i) => i / 48 != 1).ToArray();
            }
            else tube.triangles = CordPathTests.WithoutBackSpans(tube, 96, 8);
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(loop.transform, false);
            clasp.transform.localPosition = Vector3.back * (rings == 4 ? .05657f : .08f);
            clasp.transform.localScale = new Vector3(rings == 4 ? .116f : .024f, .005f, .005f);
            fitter.SelectNecklace(loop);
            var path = fitter.CordPath;
            if (rings == 96)
            {
                fitter.Mark(CordLandmark.RightShoulder, path[0]);
                fitter.Mark(CordLandmark.Back, path[^1]);
            }
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Path.Count, Is.EqualTo(path.Count));
            Assert.That(fit.PathFindings.Where(f => f.Kind != CordPathIssue.SelfIntersection &&
                (f.Section == 0 || f.Section == path.Count - 1)), Is.Empty, "A rim has no outgoing bend across the gap.");
            Assert.That(fit.Path.All(p => float.IsFinite(p.magnitude) && p.magnitude > .001f), Is.True);
            Assert.That(Vector3.Distance(fit.Path[0], fit.Path[^1]),
                Is.EqualTo(Vector3.Distance(path[0], path[^1])).Within(.0001f));
        }

        [Test]
        public void ARearPatchInAnOffCenterClaspGapCannotSupportTheTube()
        {
            var center = fitter.CordPath[36];
            tube.triangles = tube.triangles.Where((_, i) => i / 48 < 34 || i / 48 >= 38).ToArray();
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(loop.transform, false);
            clasp.transform.localPosition = center;
            clasp.transform.localRotation = Quaternion.AngleAxis(135, Vector3.up);
            clasp.transform.localScale = new Vector3(.024f, .005f, .005f);
            fitter.SelectNecklace(loop);
            fitter.Mark(CordLandmark.RightShoulder, Vector3.right * .08f);
            fitter.Mark(CordLandmark.LeftShoulder, Vector3.left * .08f);
            fitter.Mark(CordLandmark.Back, Vector3.back * .08f);
            body.transform.position = Vector3.forward;
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var free = fitter.PreviewAutomaticFit();
            // Looking towards the back, this patch projects strictly between
            // the rims (x = 48.7 and 63.5 mm). Only the clasp spans it.
            body.transform.position = Vector3.zero;
            support.vertices = new[]
            {
                new Vector3(.055f, -.01f, -.1f), new Vector3(.055f, .01f, -.1f),
                new Vector3(.058f, .01f, -.1f), new Vector3(.058f, -.01f, -.1f)
            };
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Path, Is.EqualTo(free.Path));
            Assert.That(fit.Clasp.Vertices, Is.EqualTo(free.Clasp.Vertices));
            Assert.That(Vector3.Distance(fit.Path[0], fit.Path[^1]), Is.EqualTo(.020884f).Within(.0001f));
        }

        // The wall is at -65 mm. The two rim centers start at -79.31559 mm,
        // while the barrel is centered at -80 mm. Its 5 mm deep face extends
        // 1.81559 mm past the rims toward the neck. A 3 mm deep barrel leaves
        // the 1.08 mm tube radius in control. Both parts request a 1 mm gap.
        [TestCase(.005f, -.06781559f)]
        [TestCase(.003f, -.06708f)]
        public void ASplitClaspCarriesEachRealRimWithItAndLeavesTheGapOpen(float depth, float rimZ)
        {
            var full = tube.triangles;
            tube.triangles = CordPathTests.WithoutBackSpans(tube, 96, 8);
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(loop.transform, false);
            clasp.transform.localPosition = Vector3.back * .08f;
            clasp.transform.localScale = new Vector3(.024f, .005f, depth);
            AddNeckAndShoulders(.05f);
            fitter.SelectNecklace(loop);
            fitter.Mark(CordLandmark.RightShoulder, Vector3.right * .08f);
            fitter.Mark(CordLandmark.LeftShoulder, Vector3.left * .08f);
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var open = fitter.CordPath;
            var preview = fitter.PreviewAutomaticFit();
            Assert.That(preview, Is.Not.Null, fitter.AutomaticFitProblem);
            Assert.That(preview.Path.Count, Is.EqualTo(open.Count));
            Assert.That(preview.Path[0].z, Is.EqualTo(rimZ).Within(.0001f));
            Assert.That(preview.Path[^1].z, Is.EqualTo(rimZ).Within(.0001f));
            Assert.That(preview.Path[open.Count / 2].z, Is.EqualTo(.11708f).Within(.0001f));
            Assert.That(preview.Triangles.Select(i => preview.SourceIndices[i]), Is.EqualTo(tube.triangles));
            var move = preview.Clasp.Displacement;
            var source = tube.vertices;
            foreach (int end in new[] { 0, open.Count - 1 })
            {
                Assert.That(Vector3.Distance(preview.Path[end], move.MultiplyPoint3x4(open[end])),
                    Is.LessThanOrEqualTo(.0001f));
                var rim = Enumerable.Range(0, preview.Vertices.Count)
                    .Where(i => Vector3.Distance(source[preview.SourceIndices[i]], open[end]) < .002f).ToArray();
                Assert.That(rim.Length, Is.EqualTo(8));
                foreach (int i in rim)
                    Assert.That(Vector3.Distance(preview.Vertices[i], move.MultiplyPoint3x4(source[preview.SourceIndices[i]])),
                        Is.LessThanOrEqualTo(.0001f));
            }
            // A high shoulder beside the clasp tilts the axis spanning
            // the two neighboring sections. The fastener turns with it.
            AddNeckAndShoulders(.068f);
            var tilted = fitter.PreviewAutomaticFit();
            var through = tilted.Path[0] - tilted.Path[^1];
            var adjacent = tilted.Path[1] - tilted.Path[^2];
            Assert.That(Vector3.Angle(adjacent, Vector3.right), Is.GreaterThan(.1f));
            Assert.That(Vector3.Angle(through, adjacent), Is.LessThan(.1f));
            var origin = (open[0] + open[^1]) * .5f;
            var destination = Vector3.forward * rimZ;
            var turn = Quaternion.FromToRotation(Vector3.right, adjacent);
            Vector3 Intended(Vector3 point) => destination + turn * (point - origin);
            var barrelSource = clasp.GetComponent<MeshFilter>().sharedMesh.vertices;
            for (int i = 0; i < tilted.Clasp.Vertices.Count; i++)
            {
                var point = clasp.transform.TransformPoint(barrelSource[tilted.Clasp.SourceIndices[i]]);
                Assert.That(Vector3.Distance(tilted.Clasp.Vertices[i], Intended(point)), Is.LessThanOrEqualTo(.0001f));
            }
            foreach (var rim in new[] { open[0], open[^1] })
            {
                var vertices = Enumerable.Range(0, tilted.Vertices.Count)
                    .Where(i => Vector3.Distance(source[tilted.SourceIndices[i]], rim) < .002f).ToArray();
                Assert.That(vertices.Length, Is.EqualTo(8));
                foreach (int i in vertices)
                    Assert.That(Vector3.Distance(tilted.Vertices[i], Intended(source[tilted.SourceIndices[i]])),
                        Is.LessThanOrEqualTo(.0001f));
            }
            foreach (var fit in new[] { preview, tilted })
            {
                double gapMm = (-.065 - fit.Clasp.Vertices.Max(p => p.z)) * 1000;
                Assert.That(gapMm, Is.GreaterThanOrEqualTo(1));
                Assert.That(fit.Clasp.Clearance.MeasuredMm, Is.EqualTo(gapMm).Within(.00001));
                Assert.That(fit.SectionClearance(0).Passes, Is.True);
                Assert.That(fit.SectionClearance(open.Count - 1).Passes, Is.True);
            }
            Assert.That(fitter.CordPath, Is.EqualTo(open));
            Assert.That(fitter.PathConfirmed, Is.True);

            tube.triangles = full;
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.AutomaticFitProblem, Is.Null);
            Assert.That(fitter.PreviewAutomaticFit(), Is.Not.Null);
        }

        [Test]
        public void ConfirmedLoopKeepsTheOffCenterFrontAtItsMarkedHeightAndClearsTheChest()
        {
            var front = fitter.CordPath[3];
            fitter.Mark(CordLandmark.Front, front);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.PreviewAutomaticFit(), Is.Null);
            fitter.AddFittingSurface(body);
            var preview = fitter.PreviewAutomaticFit();
            Assert.That(preview, Is.Not.Null);
            Assert.That(preview.RequestedClearanceMm, Is.EqualTo(1));
            Assert.That(preview.Path[0].x, Is.EqualTo(front.x).Within(.0001f));
            Assert.That(preview.Path[0].y, Is.EqualTo(front.y).Within(.0001f));
            Assert.That(preview.Path[0].z, Is.EqualTo(.11708f).Within(.0001f));
            Assert.That(fitter.CordPath[0], Is.EqualTo(front));
            fitter.ClearPath();
            Assert.That(fitter.PreviewAutomaticFit(), Is.Null);
        }

        void AddNeckAndShoulders(float rightHeight, float recess = .008f)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            void Patch(Vector3 start, Vector3 across, Vector3 along)
            {
                int i = vertices.Count;
                vertices.AddRange(new[] { start, start + across, start + across + along, start + along });
                triangles.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }

            Patch(new Vector3(-.065f, -.1f, .115f), Vector3.right * .13f, Vector3.up * .12f);
            Patch(new Vector3(.05f, -.02f, -.065f), Vector3.left * .1f, Vector3.up * .08f);
            void Shoulder(float x, float y, float z, float depth) =>
                Patch(new Vector3(x, y, z), Vector3.forward * depth, Vector3.right * .06f);
            Shoulder(-.12f, .03f, -.03f, .075f);
            Shoulder(.06f, rightHeight, -.03f, recess + .03f);
            Shoulder(.06f, rightHeight - .015f, recess, .017f);
            Shoulder(.06f, rightHeight, recess + .017f, .028f - recess);
            support.vertices = vertices.ToArray();
            support.triangles = triangles.ToArray();
        }

        [Test]
        public void RoundedDrapeRestingOnTheNeckBridgesAHollowAsOneShoulderRises()
        {
            AddNeckAndShoulders(.03f);
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var original = fitter.PreviewAutomaticFit().Path;
            Assert.That(original[24].y, Is.EqualTo(.03208f).Within(.0001f));

            AddNeckAndShoulders(.05f);
            var path = fitter.PreviewAutomaticFit().Path;
            Assert.That(path[24].y, Is.EqualTo(.05208f).Within(.0001f));
            Assert.That(path[72].y, Is.EqualTo(.03208f).Within(.0001f));
            Assert.That(path[48].z, Is.EqualTo(-.06708f).Within(.0001f));
            Assert.That(path[0].y, Is.EqualTo(0).Within(.0001f));
            Assert.That(path[1].y, Is.GreaterThan(0));
            Assert.That(path[95].y, Is.GreaterThan(0));
            Assert.That(path[1].y + path[95].y, Is.LessThan(.001f));
            Assert.That(path[12].y, Is.InRange(.01f, .045f));
            Assert.That(path[84].y, Is.InRange(.005f, .028f));
            AssertBridge(path, .008f, .025f);
            Assert.That(fitter.PreviewAutomaticFit().PathFindings.Where(f =>
                path[f.Section].x > 0 && path[f.Section].z > .008f && path[f.Section].z < .025f), Is.Empty);
        }

        static void AssertBridge(IReadOnlyList<Vector3> path, float backLip, float frontLip)
        {
            float HeightAt(float z)
            {
                for (int i = 0; i < path.Count; i++)
                {
                    var a = path[i];
                    var b = path[(i + 1) % path.Count];
                    if (a.x < .06f || b.x < .06f || a.z < z || b.z > z) continue;
                    return Mathf.Lerp(a.y, b.y, Mathf.InverseLerp(a.z, b.z, z));
                }
                Assert.Fail($"The fitted cord did not cross the right shoulder at depth {z}.");
                return 0;
            }
            float back = HeightAt(backLip);
            float front = HeightAt(frontLip);
            Assert.That(back, Is.EqualTo(.05208f).Within(.0002f));
            Assert.That(front, Is.EqualTo(.05208f).Within(.0002f));
            for (int i = 1; i < 16; i++)
            {
                float t = i / 16f;
                Assert.That(HeightAt(Mathf.Lerp(backLip, frontLip, t)),
                    Is.EqualTo(Mathf.Lerp(back, front, t)).Within(.0002f), $"Bridge at {t}");
            }
        }

        [Test]
        public void ARecessUnderTheShoulderMarkDoesNotPullDownTheBridgeOrMoveTheOffCenterFront()
        {
            loop.transform.position = Vector3.down * .012f;
            var front = fitter.CordPath[2];
            fitter.Mark(CordLandmark.Front, front);
            AddNeckAndShoulders(.05f, -.0085f);
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Path[0].x, Is.EqualTo(front.x).Within(.0001f));
            Assert.That(fit.Path[0].y, Is.EqualTo(-.012f).Within(.0001f));
            Assert.That(fit.Path[0].z, Is.EqualTo(.11708f).Within(.0001f));
            Assert.That(Length(fit.Path), Is.GreaterThan(Length(fitter.CordPath) + .01f));
            AssertThickness(fit, tube.vertices, 8);
            AssertBridge(fit.Path, -.0085f, .0085f);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EverySectionTurnsWithTheCordWithoutStretchingOrChangingTheSource(bool manual)
        {
            var source = tube.vertices;
            var transform = loop.transform;
            transform.SetPositionAndRotation(new Vector3(1, 1.3f, -2), Quaternion.Euler(0, 24, 0));
            body.transform.SetPositionAndRotation(transform.position, transform.rotation);
            if (manual)
            {
                fitter.ClearPath();
                fitter.SetFollowDetectedCord(false);
                fitter.Mark(CordLandmark.Front, transform.TransformPoint(.08f * Vector3.forward));
                fitter.Mark(CordLandmark.RightShoulder, transform.TransformPoint(.08f * Vector3.right));
                fitter.Mark(CordLandmark.Back, transform.TransformPoint(.08f * Vector3.back));
                fitter.Mark(CordLandmark.LeftShoulder, transform.TransformPoint(.08f * Vector3.left));
            }
            AddNeckAndShoulders(.05f);
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Vertices.Count, Is.EqualTo(source.Length));
            Assert.That(fit.SourceIndices, Is.EquivalentTo(Enumerable.Range(0, source.Length)));
            var vertices = new Vector3[source.Length];
            for (int i = 0; i < vertices.Length; ++i) vertices[fit.SourceIndices[i]] = fit.Vertices[i];
            Assert.That(fit.Triangles.Select(i => fit.SourceIndices[i]), Is.EqualTo(tube.triangles));
            for (int ring = 0; ring < 96; ++ring)
            {
                // The original rings are equally spaced. Some now fall between
                // two samples of the manually marked path.
                Vector3 AtRing(int r)
                {
                    float index = fit.Path.Count * ((r + 96) % 96) / 96f;
                    return Vector3.Lerp(fit.Path[(int)index], fit.Path[((int)index + 1) % fit.Path.Count], index % 1);
                }
                var center = AtRing(ring);
                var tangent = ((AtRing(ring + 1) - center).normalized + (center - AtRing(ring - 1)).normalized).normalized;
                for (int side = 0; side < 8; ++side)
                {
                    int i = ring * 8 + side;
                    var offset = vertices[i] - center;
                    Assert.That(offset.magnitude, Is.EqualTo(.00108f).Within(.0001f));
                    Assert.That(Vector3.Dot(tangent, offset), Is.EqualTo(0).Within(.0001f),
                        $"Ring {ring}, side {side}");
                    for (int other = 0; other < side; ++other)
                    {
                        int j = ring * 8 + other;
                        Assert.That(Vector3.Distance(vertices[i], vertices[j]),
                            Is.EqualTo(Vector3.Distance(source[i], source[j])).Within(.0001f));
                    }
                }
            }
            Assert.That(tube.vertices, Is.EqualTo(source));
        }

        [Test]
        public void ClearanceUsesTheLocalRadiusAndTheSlopeOfTheRaisedShoulder()
        {
            // Double the radius over the right shoulder, leaving the front unchanged.
            var vertices = tube.vertices;
            for (int ring = 16; ring <= 32; ring++)
            {
                var center = Quaternion.AngleAxis(ring * 3.75f, Vector3.up) * Vector3.forward * .08f;
                for (int side = 0; side < 8; side++)
                {
                    int i = ring * 8 + side;
                    vertices[i] += vertices[i] - center;
                }
            }
            tube.vertices = vertices;
            AddNeckAndShoulders(.05f);
            var points = support.vertices;
            for (int i = 12; i < points.Length; i++)
                points[i].y += (.08f - points[i].x) * .75f;
            support.vertices = points;
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var path = fitter.PreviewAutomaticFit().Path;
            Assert.That(path[0].z, Is.EqualTo(.11708f).Within(.0001f));
            var hit = new Vector3(.08f, .05f, 0);
            var normal = new Vector3(.6f, .8f, 0);
            Assert.That(Vector3.Dot(path[24] - hit, normal), Is.EqualTo(.00316f).Within(.0001f));
        }

        [Test]
        public void SwappingShoulderLabelsKeepsSupportOnThePhysicalSide()
        {
            AddNeckAndShoulders(.05f);
            fitter.AddFittingSurface(body);
            var path = fitter.CordPath;
            fitter.Mark(CordLandmark.LeftShoulder, path[24]);
            fitter.Mark(CordLandmark.RightShoulder, path[72]);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Path[24].y, Is.EqualTo(.05208f).Within(.0001f));
            Assert.That(fit.Path[72].y, Is.EqualTo(.03208f).Within(.0001f));
            Assert.That(fit.Path[48].z, Is.EqualTo(-.06708f).Within(.0001f));
            Assert.That(fit.Path[0].z, Is.EqualTo(.11708f).Within(.0001f));
        }

        [TestCase("PC", .84f, .91f, .76f)]
        [TestCase("Mobile", 1.24f, 1.09f, 1.31f)]
        public void OnlyTheAdjustedTubeBendsAndItsSectionsKeepTheirDimensions(string model, float x, float y, float z)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!asset) Assert.Ignore($"Install the split Gankyil {model} fixture.");
            Object.DestroyImmediate(loop);
            loop = Object.Instantiate(asset);
            var renderer = loop.GetComponentInChildren<SkinnedMeshRenderer>();
            renderer.transform.localScale = new Vector3(x, y, z);
            foreach (string control in new[] { "Width", "Depth", "Rise" })
                renderer.SetBlendShapeWeight(renderer.sharedMesh.GetBlendShapeIndex(control), 65);
            fitter.SelectNecklace(loop);
            var cord = fitter.Pieces.Single(p => p.Role == PieceRole.Cord);
            var before = fitter.CordPath;
            var front = fitter.Landmark(CordLandmark.Front).Value;
            // A flat chest just ahead of the current attachment point.
            body.transform.position = front - Vector3.forward * .105f;
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Front.z - front.z, Is.GreaterThan(.011f));
            Assert.That(fit.SourceIndices, Is.EquivalentTo(cord.SourceIndices));
            Assert.That(fit.Triangles.Select(i => fit.SourceIndices[i]),
                Is.EqualTo(cord.Triangles.Select(i => cord.SourceIndices[i])));
            var original = cord.Vertices.Select(renderer.transform.TransformPoint).ToArray();
            var after = fit.SourceIndices.Select((index, i) => (index, i)).ToDictionary(
                pair => pair.index, pair => fit.Vertices[pair.i]);
            var rings = Enumerable.Range(0, original.Length).GroupBy(i =>
                Enumerable.Range(0, before.Count).OrderBy(k => Vector3.Distance(before[k], original[i])).First());
            foreach (var ring in rings)
            foreach (int i in ring)
            foreach (int j in ring.Where(j => j < i))
                Assert.That(Vector3.Distance(after[cord.SourceIndices[i]], after[cord.SourceIndices[j]]),
                    Is.EqualTo(Vector3.Distance(original[i], original[j])).Within(.0001f),
                    $"Section {ring.Key}, vertices {i} and {j}");

            // A supporting plane underneath the whole adjusted polygonal cord.
            // A linear height reaches its minimum at an actual mesh vertex.
            body.transform.position = Vector3.zero;
            support.vertices = new[]
            {
                new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1),
                new Vector3(1, -.5f, 1), new Vector3(1, -.5f, -1)
            };
            fitter.SetCordClearance(-.5f);
            fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Clearance.MeasuredMm, Is.EqualTo((fit.Vertices.Min(v => v.y) + .5f) * 1000).Within(.0001f));
            Assert.That(fit.Clearance.Passes, Is.True);
            Assert.That(fit.FaceClearances.Count, Is.EqualTo(model == "PC" ? 1280 : 440));
        }

        [Test]
        public void ManuallyMarkedDenseLoopKeepsObliqueSectionsRigidAsItLengthens()
        {
            const int rings = 640, sides = 6;
            Object.DestroyImmediate(tube);
            tube = CordPathTests.PlainLoop(rings, sides, .00108f);
            var source = tube.vertices;
            for (int i = 0; i < source.Length; i++)
            {
                var center = Quaternion.AngleAxis(360f * (i / sides) / rings, Vector3.up) * Vector3.forward * .08f;
                source[i] = center + Quaternion.AngleAxis(15, Vector3.up) * (source[i] - center);
            }
            tube.vertices = source;
            loop.GetComponent<MeshFilter>().sharedMesh = tube;
            fitter.SelectNecklace(loop);
            Assert.That(fitter.CordPath, Is.Empty);
            fitter.Mark(CordLandmark.Front, Vector3.forward * .08f);
            fitter.Mark(CordLandmark.Back, Vector3.back * .08f);
            fitter.Mark(CordLandmark.LeftShoulder, Vector3.left * .08f);
            fitter.Mark(CordLandmark.RightShoulder, Vector3.right * .08f);
            AddNeckAndShoulders(.05f);
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(Length(fit.Path), Is.GreaterThan(Length(fitter.CordPath) + .01f));
            AssertThickness(fit, source, sides);
        }

        [Test]
        public void AProtrudingSideCannotPushTheFrontTowardTheShoulder()
        {
            var front = fitter.CordPath[12];
            Assert.That(front.x, Is.InRange(.056f, .057f));
            fitter.Mark(CordLandmark.Front, front);
            support.Clear();
            support.vertices = new[]
            {
                new Vector3(-.2f, -.1f, .115f), new Vector3(.2f, -.1f, .115f), new Vector3(0, .1f, .115f),
                new Vector3(.2f, -.1f, -.065f), new Vector3(-.2f, -.1f, -.065f), new Vector3(0, .1f, -.065f),
                // The side catches the projected front and neighbouring rings.
                new Vector3(.062f, -.02f, .1f), new Vector3(.062f, .02f, .1f), new Vector3(.062f, 0, .13f)
            };
            support.triangles = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 };
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit.Path[0].x, Is.EqualTo(front.x).Within(.00001f));
            Assert.That(fit.Path[0].y, Is.EqualTo(front.y).Within(.00001f));
            Assert.That(fit.Path[0].z, Is.EqualTo(.11708f).Within(.00001f));
        }

        [Test]
        public void PermittedOverlapAtAGrazingFoldStopsAtItsInnerEdge()
        {
            // The chest ray passes through the middle of a 20 mm fold
            // with a rise of only two micrometres.
            support.Clear();
            support.vertices = new[]
            {
                new Vector3(-.02f, -.000001f, .105f), new Vector3(.02f, -.000001f, .105f),
                new Vector3(0, .000001f, .125f)
            };
            support.triangles = new[] { 0, 1, 2 };
            fitter.AddFittingSurface(body);
            fitter.SetCordClearance(-2);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            // At most 0.92 mm of the allowance remains beyond the 1.08 mm radius.
            Assert.That(fit.Path[0].z, Is.EqualTo(.10408f).Within(.00001f));
            Assert.That(fit.Clearance.Passes, Is.True, fit.Clearance.Label);
        }

        internal static float Length(IReadOnlyList<Vector3> path) =>
            Enumerable.Range(0, path.Count).Sum(i => Vector3.Distance(path[i], path[(i + 1) % path.Count]));

        static void AssertThickness(CordFitPreview fit, Vector3[] source, int sides)
        {
            var vertices = new Vector3[source.Length];
            for (int i = 0; i < vertices.Length; i++) vertices[fit.SourceIndices[i]] = fit.Vertices[i];
            float largestChange = 0;
            for (int i = 0; i < vertices.Length; i++)
            for (int j = i - i % sides; j < i; j++)
                largestChange = Mathf.Max(largestChange, Mathf.Abs(Vector3.Distance(vertices[i], vertices[j])
                    - Vector3.Distance(source[i], source[j])));
            Assert.That(largestChange, Is.LessThanOrEqualTo(.0001f));
        }

        [Test]
        public void SteepShoulderClearsTheCordExteriorPerpendicularToTheFace()
        {
            AddNeckAndShoulders(.05f);
            var hit = new Vector3(.08f, .05f, 0);
            var normal = new Vector3(Mathf.Sqrt(.96f), .2f, 0);
            var points = support.vertices;
            for (int i = 12; i < points.Length; i++)
                points[i].y += (hit.x - points[i].x) * normal.x / normal.y;
            support.vertices = points;
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            float gap = Enumerable.Range(0, fit.Vertices.Count)
                .Where(i => fit.SourceIndices[i] / 8 == 24)
                .Min(i => Vector3.Dot(fit.Vertices[i] - hit, normal));
            Assert.That(gap, Is.GreaterThanOrEqualTo(.001f));
            Assert.That(Vector3.Dot(fit.Path[24] - hit, normal), Is.EqualTo(.00208f).Within(.0001f));
        }

        [Test]
        public void GrazingASeamDoesNotExtendItsPlanePastTheOuterEdge()
        {
            // A narrow fold rises from the chest towards the front of the cord.
            // Its tip is 20 micrometres off the locked projection line.
            var points = support.vertices.ToList();
            points.AddRange(new[]
            {
                new Vector3(-.00002f, -.01f, .115f), new Vector3(.00002f, -.01f, .128f),
                new Vector3(.00002f, .01f, .128f), new Vector3(-.00002f, .01f, .115f)
            });
            support.vertices = points.ToArray();
            support.triangles = support.triangles.Concat(new[] { 4, 5, 6, 4, 6, 7 }).ToArray();
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var path = fitter.PreviewAutomaticFit().Path;
            Assert.That(path[0].z, Is.EqualTo(.13008f).Within(.0001f));
            Assert.That(path.Max(p => p.z), Is.LessThan(.1302f));
        }

        [Test]
        public void AHighRearCollarCarriesTheBackOverItsEdgeWithoutDoublingBack()
        {
            AddNeckAndShoulders(.05f);
            int index = support.vertexCount;
            support.vertices = support.vertices.Concat(new[]
            {
                new Vector3(.018f, -.02f, -.145f), new Vector3(.008f, -.02f, -.145f),
                new Vector3(.008f, .03f, -.145f), new Vector3(.018f, .03f, -.145f)
            }).ToArray();
            support.triangles = support.triangles.Concat(new[] { 0, 1, 2, 0, 2, 3 }.Select(i => index + i)).ToArray();
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var path = fitter.PreviewAutomaticFit().Path;
            Assert.That(path.Min(p => p.z), Is.InRange(-.148f, -.147f));
            Assert.That(path[48].z, Is.LessThan(-.14f));
            for (int i = 25; i < 72; i++)
                Assert.That(Vector3.Angle(path[i] - path[i - 1], path[i + 1] - path[i]),
                    Is.LessThan(75), $"Turn at ring {i}");
        }

        [Test]
        public void TheDrapeClearsAWideNeckBetweenChestAndShoulderSupports()
        {
            AddNeckAndShoulders(.05f);
            // The sides of the neck are outside the marked shoulder positions.
            // Vertical rays alone can hit the shoulder inside this cylinder.
            const int sides = 64;
            const float radius = .095f;
            var points = support.vertices.ToList();
            var indices = support.triangles.ToList();
            int start = points.Count;
            for (int i = 0; i < sides; i++)
            {
                var axis = Quaternion.AngleAxis(360f * i / sides, Vector3.up) * Vector3.forward;
                points.Add(radius * axis - .01f * Vector3.up);
                points.Add(radius * axis + .15f * Vector3.up);
                int a = start + 2 * i;
                int b = start + 2 * ((i + 1) % sides);
                indices.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
            }
            support.vertices = points.ToArray();
            support.triangles = indices.ToArray();
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < fit.Triangles.Count; i++)
            {
                var a = fit.Vertices[fit.Triangles[i]];
                var b = fit.Vertices[fit.Triangles[i % 3 == 2 ? i - 2 : i + 1]];
                for (int j = 0; j <= 4; j++)
                {
                    var p = Vector3.Lerp(a, b, j / 4f);
                    if (p.y < -.01f || p.y > .15f) continue;
                    nearest = Mathf.Min(nearest, new Vector2(p.x, p.z).magnitude);
                }
            }
            Assert.That(nearest, Is.GreaterThan(radius));
            Assert.That(fit.Path[24].x, Is.InRange(.097f, .105f));
            Assert.That(Vector3.Distance(fit.Path[0], new Vector3(0, 0, .11708f)), Is.LessThan(.0001f));
        }

        [Test]
        public void AShallowLoopStillReachesTheBackAndBothShoulderCrests()
        {
            // The necklace starts at the right chest depth but is too shallow
            // for this body. Its shoulder marks initially sit over empty space.
            loop.transform.position = Vector3.forward * .12f;
            AddNeckAndShoulders(.05f);
            var vertices = support.vertices;
            for (int i = 0; i < 4; i++) vertices[i].z = .195f;
            for (int i = 4; i < 8; i++) vertices[i].z = -.215f;
            support.vertices = vertices;
            fitter.AddFittingSurface(body);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var path = fitter.PreviewAutomaticFit().Path;
            Assert.That(path[48].z, Is.EqualTo(-.21708f).Within(.0001f));
            Assert.That(path[24].z, Is.InRange(-.03f, .045f));
            Assert.That(path[24].y, Is.EqualTo(.05208f).Within(.0001f));
            Assert.That(path[72].y, Is.EqualTo(.03208f).Within(.0001f));
            for (int i = 1; i < path.Count - 1; i++)
                Assert.That(Vector3.Angle(path[i] - path[i - 1], path[i + 1] - path[i]),
                    Is.LessThan(75), $"Turn at ring {i}");
        }
    }
}
