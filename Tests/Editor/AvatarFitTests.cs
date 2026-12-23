using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    /// <summary>Fits on a humanoid, where the skeleton places and sizes the loop.</summary>
    public class AvatarFitTests
    {
        const int Rings = 96, Sides = 8;
        static readonly Vector3 Neck = new(0, 1.45f, 0);

        NecklaceFitter fitter;
        NecklaceFitterWindow window;
        GameObject avatar, loop;
        Avatar humanoid;
        readonly List<Object> meshes = new();

        [SetUp]
        public void SetUp() => fitter = ScriptableObject.CreateInstance<NecklaceFitter>();

        [TearDown]
        public void TearDown()
        {
            if (window) Object.DestroyImmediate(window);
            Undo.ClearUndo(fitter);
            Object.DestroyImmediate(fitter);
            Object.DestroyImmediate(avatar);
            Object.DestroyImmediate(loop);
            Object.DestroyImmediate(humanoid);
            foreach (var mesh in meshes) Object.DestroyImmediate(mesh);
            meshes.Clear();
        }

        void Build(float neckRadius, bool fur = false)
        {
            avatar = new GameObject("Avatar");
            var bones = new Dictionary<string, Transform>();
            void Bone(string name, string parent, float x, float y)
            {
                var bone = new GameObject(name).transform;
                bone.SetParent(parent == null ? avatar.transform : bones[parent]);
                bone.position = new Vector3(x, y, 0);
                bones.Add(name, bone);
            }
            Bone("Hips", null, 0, .95f);
            Bone("Spine", "Hips", 0, 1.1f);
            Bone("Neck", "Spine", Neck.x, Neck.y);
            Bone("Head", "Neck", 0, 1.55f);
            foreach (var (side, x) in new[] { ("Left", -1), ("Right", 1) })
            {
                Bone(side + "UpperArm", "Spine", x * .16f, 1.4f);
                Bone(side + "LowerArm", side + "UpperArm", x * .4f, 1.4f);
                Bone(side + "Hand", side + "LowerArm", x * .62f, 1.4f);
                Bone(side + "UpperLeg", "Hips", x * .09f, .9f);
                Bone(side + "LowerLeg", side + "UpperLeg", x * .09f, .5f);
                Bone(side + "Foot", side + "LowerLeg", x * .09f, .08f);
            }
            humanoid = AvatarBuilder.BuildHumanAvatar(avatar, new HumanDescription
            {
                human = bones.Keys.Select(name => new HumanBone
                {
                    boneName = name, humanName = name, limit = new HumanLimit { useDefaultValues = true }
                }).ToArray(),
                skeleton = avatar.GetComponentsInChildren<Transform>().Select(t => new SkeletonBone
                {
                    name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale
                }).ToArray(),
                upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f,
                armStretch = .05f, legStretch = .05f
            });
            Assert.That(humanoid.isValid && humanoid.isHuman, Is.True);
            avatar.AddComponent<Animator>().avatar = humanoid;

            var parts = new List<CombineInstance>
            {
                Part(PrimitiveType.Sphere, new Vector3(0, 1.2f, 0), new Vector3(.18f, .28f, .12f), Quaternion.identity),
                Part(PrimitiveType.Cylinder, new Vector3(0, 1.47f, 0), new Vector3(neckRadius, .12f, neckRadius), Quaternion.identity),
                Part(PrimitiveType.Sphere, new Vector3(0, 1.66f, 0), new Vector3(.1f, .12f, .11f), Quaternion.identity)
            };
            for (int i = 0; fur && i < 12; i++)
            {
                var turn = Quaternion.AngleAxis(i * 30 + 15, Vector3.up);
                parts.Add(Part(PrimitiveType.Sphere, Neck + turn * new Vector3(0, 0, neckRadius + .02f),
                    new Vector3(.006f, .006f, .04f), turn * Quaternion.Euler(20, 0, 0)));
            }
            var mesh = new Mesh();
            mesh.CombineMeshes(parts.ToArray(), true, true);
            meshes.Add(mesh);
            Assert.That(mesh.bounds.extents.x, Is.EqualTo(.18f).Within(.001f));
            var body = new GameObject("Body", typeof(MeshFilter), typeof(MeshRenderer));
            body.transform.SetParent(avatar.transform, false);
            body.GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        // The built-in shapes extend one unit from their center.
        static CombineInstance Part(PrimitiveType type, Vector3 position, Vector3 halfSize, Quaternion rotation) => new()
        {
            mesh = Resources.GetBuiltinResource<Mesh>(type + ".fbx"), transform = Matrix4x4.TRS(position, rotation, halfSize)
        };

        void PlaceLoop(Vector3 position, Quaternion rotation)
        {
            Object.DestroyImmediate(loop);
            loop = new GameObject("Loop", typeof(MeshFilter), typeof(MeshRenderer));
            var tube = CordPathTests.PlainLoop(Rings, Sides);
            meshes.Add(tube);
            loop.GetComponent<MeshFilter>().sharedMesh = tube;
            loop.transform.SetPositionAndRotation(position, rotation);
        }

        // The user's whole setup: one necklace, one avatar.
        void SetUpWindow()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(loop);
            window.ChooseAvatar(avatar);
            window.ContinueSetup();
        }

        GameObject Wear(string name)
        {
            var clothes = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            clothes.transform.SetParent(avatar.transform, false);
            clothes.transform.position = new Vector3(0, 1.38f, 0);
            clothes.transform.localScale = new Vector3(.2f, .1f, .15f);
            clothes.GetComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            return clothes;
        }

        CordFitPreview Fit(Vector3 position, Quaternion rotation)
        {
            PlaceLoop(position, rotation);
            fitter.SelectNecklace(loop);
            fitter.AddFittingSurface(avatar.transform.Find("Body").gameObject);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            var fit = fitter.PreviewAutomaticFit();
            Assert.That(fit, Is.Not.Null, fitter.AutomaticFitProblem);
            return fit;
        }

        // The original loop has an 80 mm radius. One neck is far thinner, the other thicker.
        [TestCase(.035f)]
        [TestCase(.095f)]
        public void TheLoopSizesItselfToTheNeckAndKeepsItsThickness(float neckRadius)
        {
            Build(neckRadius);
            var fit = Fit(Neck, Quaternion.identity);

            Assert.That(fit.Clearance.Passes, Is.True, fit.Clearance.Label);
            AssertSmooth(fit);
            float turns = 0;
            for (int i = 0; i < fit.Path.Count; i++)
            {
                var a = Vector3.ProjectOnPlane(fit.Path[i] - Neck, Vector3.up);
                var b = Vector3.ProjectOnPlane(fit.Path[(i + 1) % fit.Path.Count] - Neck, Vector3.up);
                turns += Vector3.SignedAngle(a, b, Vector3.up);
            }
            Assert.That(Mathf.Abs(turns), Is.EqualTo(360).Within(.1f), "The cord does not go around the neck.");
            Assert.That(-fit.Path.Min(p => p.z), Is.InRange(neckRadius, neckRadius + .04f), "The cord is not resting behind the neck.");

            var vertices = new Vector3[fit.Vertices.Count];
            for (int i = 0; i < vertices.Length; i++) vertices[fit.SourceIndices[i]] = fit.Vertices[i];
            for (int i = 0; i < vertices.Length; i += Sides)
                Assert.That(Vector3.Distance(vertices[i], vertices[i + Sides / 2]), Is.EqualTo(.002f).Within(.0001f));
        }

        [Test]
        public void WhereTheNecklaceStartsDoesNotMatter()
        {
            Build(.05f);
            var expected = Fit(Neck, Quaternion.identity).Path.ToArray();
            var actual = Fit(new Vector3(3, -1, 2), Quaternion.Euler(0, 140, 0)).Path;
            for (int i = 0; i < expected.Length; i++)
                Assert.That(Vector3.Distance(actual[i], expected[i]), Is.LessThan(.001f), $"Section {i}");
        }

        [Test]
        public void TheCordSinksIntoFurInsteadOfRidingOnTheTips()
        {
            Build(.05f);
            float bare = AutomaticFitTests.Length(Fit(Neck, Quaternion.identity).Path);
            Object.DestroyImmediate(avatar);
            Object.DestroyImmediate(humanoid);
            Object.DestroyImmediate(fitter);
            SetUp();
            Build(.05f, true);
            var furry = Fit(Neck, Quaternion.identity);
            // The tips reach 60 mm beyond the neck. Riding on them would add far more.
            Assert.That(AutomaticFitTests.Length(furry.Path), Is.EqualTo(bare).Within(.03f));
            AssertSmooth(furry);
        }

        [Test]
        public void TheFrontMovesByTheRequestedDrop()
        {
            Build(.05f);
            float before = Fit(Neck, Quaternion.identity).Front.y;
            fitter.SetFrontDrop(20);
            var lowered = fitter.PreviewAutomaticFit();
            Assert.That(before - lowered.Front.y, Is.EqualTo(.02f).Within(.0005f));
            Assert.That(lowered.Clearance.Passes, Is.True, lowered.Clearance.Label);
        }

        [Test]
        public void ASurfaceWithoutANeckStillFitsWhereTheNecklaceWasPlaced()
        {
            Build(.05f);
            var patch = new Mesh
            {
                vertices = new[] { new Vector3(-.2f, 1.3f, .1f), new Vector3(.2f, 1.3f, .1f), new Vector3(.2f, 1.5f, .1f), new Vector3(-.2f, 1.5f, .1f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            meshes.Add(patch);
            avatar.transform.Find("Body").GetComponent<MeshFilter>().sharedMesh = patch;
            var fit = Fit(Neck, Quaternion.identity);
            // The fallback may bend sharply over a flat sheet, but must not fold or cross itself.
            Assert.That(fit.PathFindings.Where(f => f.IsFailure).Select(f => f.Explanation), Is.Empty);
            Assert.That(AutomaticFitTests.Length(fit.Path), Is.EqualTo(2 * Mathf.PI * .08f).Within(.1f));
        }

        [Test]
        public void ANecklaceAndAnAvatarAreAllTheWindowNeeds()
        {
            SetUpWindow();
            Assert.That(window.Workflow.PathConfirmed, Is.True);
            Assert.That(window.Workflow.Avatar, Is.EqualTo(avatar));
            Assert.That(window.VisibleSceneClearance?.Passes, Is.True);
        }

        [Test]
        public void AnAvatarGivenAsTheNecklaceIsUsedAsTheAvatar()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(avatar);
            Assert.That(!window.Workflow.Necklace, Is.True);

            window.ChooseNecklace(loop);
            window.ContinueSetup();
            Assert.That(window.Workflow.Avatar, Is.EqualTo(avatar));
            Assert.That(window.VisibleSceneClearance?.Passes, Is.True);
        }

        [Test]
        public void AnAvatarChosenBeforeTheNecklaceIsKept()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            var statue = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            try
            {
                window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                window.ChooseAvatar(statue);
                window.ChooseNecklace(loop);
                window.ContinueSetup();
                Assert.That(window.Workflow.Avatar, Is.EqualTo(statue));
            }
            finally { Object.DestroyImmediate(statue); }
        }

        [TestCase(typeof(ParticleSystem))]
        [TestCase(typeof(LineRenderer))]
        [TestCase(typeof(TrailRenderer))]
        [TestCase(typeof(MeshRenderer))]
        public void AnEffectOnTheAvatarOrTheNecklaceIsIgnored(System.Type effect)
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            foreach (var parent in new[] { avatar, loop }) new GameObject("Effect", effect).transform.SetParent(parent.transform, false);
            fitter.SelectNecklace(loop);
            fitter.SelectAvatar(avatar);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.PreviewEditedFit().Clearance.Passes, Is.True);
        }

        // The pendant holds the front of the cord. A smaller gap for the pendant must not leave the cord short there.
        [TestCase("Assets/Dragon/Meshes/FBX/Quest Nardoragon.fbx", 3, -3f, 0)]
        [TestCase("Assets/Dragon/Meshes/FBX/Quest Nardoragon.fbx", 1, -3f, 25)]
        [TestCase("Assets/Avatars/Rexouium/FBX_Rigs/Rig1.7/RexouiumRig1.7_V509_HD_OneMesh.fbx", 10, null, 25)]
        public void TheCordAndThePendantBothKeepTheirGap(string model, float gap, float? pendantGap, float drop)
        {
            var body = AssetDatabase.LoadAssetAtPath<GameObject>(model);
            var necklace = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/AAFTestFixtures/PC/Jabulba.fbx");
            if (!body || !necklace) Assert.Ignore("Install the avatars and the split Gankyil PC fixture.");
            avatar = Object.Instantiate(body);
            loop = Object.Instantiate(necklace);
            fitter.SelectNecklace(loop);
            fitter.SelectAvatar(avatar);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            fitter.SetCordClearance(gap);
            fitter.SetPendantClearance(pendantGap);
            fitter.SetFrontDrop(drop);
            var fit = fitter.PreviewEditedFit();
            Assert.That(fit.Clearance.Passes, Is.True, "Cord " + fit.Clearance.Label);
            Assert.That(fit.Pendant.Clearance.Passes, Is.True, "Pendant " + fit.Pendant.Clearance.Label);
            Assert.That(fit.PathFindings.Where(finding => finding.IsFailure), Is.Empty);
        }

        // The cord hangs free between two contact points here, which smooth test bodies do not do.
        [Test]
        public void ALargeAvatarKeepsTheWholeGap([Values("PC", "Mobile")] string model, [Values(1f, 1.6f, 2.4f, 3f)] float size)
        {
            var body = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Avatars/Rexouium/FBX_Rigs/Rig1.7/RexouiumRig1.7_V509_HD_OneMesh.fbx");
            var necklace = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx");
            if (!body || !necklace) Assert.Ignore("Install the Rexouium and the split Gankyil fixtures.");
            avatar = Object.Instantiate(body);
            loop = Object.Instantiate(necklace);
            avatar.transform.localScale *= size;
            loop.transform.localScale *= size;
            fitter.SelectNecklace(loop);
            fitter.SelectAvatar(avatar);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            foreach (float drop in new[] { 0f, 15f, -15f })
            {
                fitter.SetFrontDrop(drop);
                var gap = fitter.PreviewEditedFit().Clearance;
                Assert.That(gap.Passes, Is.True, $"{drop} mm lower: {gap.Label}");
            }
        }

        [Test]
        public void TheNecklaceRestsOnTheBodyAndClothesButNotOnHair()
        {
            Build(.06f);
            var shirt = Wear("Shirt");
            var hair = Wear("Hair");
            PlaceLoop(Neck, Quaternion.identity);
            fitter.SelectNecklace(loop);
            fitter.SelectAvatar(avatar);
            Assert.That(fitter.RestsOn(avatar.transform.Find("Body").gameObject), Is.True);
            Assert.That(fitter.RestsOn(shirt), Is.True);
            Assert.That(fitter.RestsOn(hair), Is.False);
            fitter.SetRestsOn(hair, true);
            Assert.That(fitter.RestsOn(hair), Is.True);
        }

        // A strap around the neck, far thinner than the tufts that are shaved off, with air between it and the skin.
        GameObject WearCollar(float inner, float outer, float bottom, float top)
        {
            const int sides = 48;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i < sides; i++)
            {
                var around = Quaternion.AngleAxis(360f * i / sides, Vector3.up) * Vector3.forward;
                foreach (var (radius, height) in new[] { (inner, bottom), (outer, bottom), (outer, top), (inner, top) })
                    vertices.Add(around * radius + Vector3.up * height);
                for (int j = 0; j < 4; j++)
                {
                    int a = i * 4 + j, b = i * 4 + (j + 1) % 4, c = (a + 4) % (sides * 4), d = (b + 4) % (sides * 4);
                    triangles.AddRange(new[] { a, c, b, b, c, d });
                }
            }
            var mesh = new Mesh { vertices = vertices.ToArray(), triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            meshes.Add(mesh);
            var collar = new GameObject("Collar", typeof(MeshFilter), typeof(MeshRenderer));
            collar.transform.SetParent(avatar.transform, false);
            collar.GetComponent<MeshFilter>().sharedMesh = mesh;
            return collar;
        }

        [Test]
        public void TheCordLiesOverAThinCollarThatWasChosen([Values(false, true)] bool fur)
        {
            const float outer = .073f, bottom = 1.42f, top = 1.47f;
            Build(.06f, fur);
            var collar = WearCollar(.069f, outer, bottom, top);
            fitter.SetFrontDrop(-20);
            var before = Fit(Neck, Quaternion.identity);
            Assert.That(before.Path.Any(p => Through(p)), Is.True, "Without the collar, the cord should pass where it is.");

            fitter.SetRestsOn(collar, true);
            var fit = fitter.PreviewAutomaticFit();

            Assert.That(fit, Is.Not.Null, fitter.AutomaticFitProblem);
            Assert.That(fit.Path.Any(p => Through(p)), Is.False, "The cord goes through the collar.");
            Assert.That(fit.Vertices.Any(p => Through(p)), Is.False, "The cord sinks into the collar.");
            Assert.That(fit.Clearance.Passes, Is.True, fit.Clearance.Label);
            Assert.That(fit.Path.Max(p => Around(p)), Is.LessThan(before.Path.Max(p => Around(p)) + .02f), "The cord stands off the collar.");
            Assert.That(fit.Path.Min(p => p.y), Is.EqualTo(before.Path.Min(p => p.y)).Within(.004f), "Choosing the collar moved the front.");

            static float Around(Vector3 p) => new Vector2(p.x, p.z).magnitude;
            static bool Through(Vector3 p) => p.y > bottom && p.y < top && Around(p) < outer * .997f;
        }

        [Test]
        public void ADraggedHeightStaysAndUndoesInOneStep()
        {
            SetUpWindow();
            window.BeginFrontDrag(FrontHandle.Drop);
            window.UpdateFrontDrag(-10);
            window.UpdateFrontDrag(-20);
            var dragged = window.FrontDragPreview.Front;
            window.EndFrontDrag();
            Assert.That(window.Workflow.FrontDropMm, Is.EqualTo(-20).Within(.001f));
            var fit = window.Workflow.PreviewEditedFit();
            Assert.That(fit.Clearance.Passes, Is.True, fit.Clearance.Label);
            Assert.That(Vector3.Distance(fit.Front, dragged), Is.LessThan(.005f), "The necklace jumped on release.");
            Undo.PerformUndo();
            Assert.That(window.Workflow.FrontDropMm, Is.Zero);
        }

        [Test]
        public void LiftingAShoulderOnceClearsIt()
        {
            SetUpWindow();
            window.CommitShoulderLift(CordLandmark.LeftShoulder, -15);
            Assert.That(window.Workflow.PreviewEditedFit().Clearance.Passes, Is.False);
            window.LiftUntilClear(CordLandmark.LeftShoulder);
            Assert.That(window.Workflow.PreviewEditedFit().Clearance.Passes, Is.True);
        }

        [Test]
        public void AllAdjustmentsResetInOneStep()
        {
            SetUpWindow();
            var workflow = window.Workflow;
            workflow.SetFrontDrop(-10);
            workflow.SetDrapeWidth(3);
            workflow.SetShoulderLift(CordLandmark.RightShoulder, 2);
            workflow.SetCordClearance(2);
            workflow.ResetAdjustments();
            Assert.That((workflow.FrontDropMm, workflow.DrapeWidthMm, workflow.ShoulderLiftMm(CordLandmark.RightShoulder),
                workflow.RequestedClearanceMm), Is.EqualTo((0f, 0f, 0f, 1f)));
            Undo.PerformUndo();
            Assert.That(workflow.FrontDropMm, Is.EqualTo(-10));
        }

        [Test]
        public void ClickingATuftLetsTheWholeManeClip()
        {
            Build(.06f, fur: true);
            PlaceLoop(Neck, Quaternion.identity);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(loop);
            window.ChooseAvatar(avatar);
            window.ContinueSetup();
            int Clipped() => window.Workflow.CaptureFittingSurface().Selections[0].Pieces.Count(piece => !piece.Included);
            var turn = Quaternion.AngleAxis(15, Vector3.up);
            var tuft = new Ray(Neck + turn * new Vector3(0, .5f, .11f), Vector3.down);
            var chest = new Ray(new Vector3(0, 1.15f, 2), Vector3.back);

            Assert.That(window.ToggleClipping(chest), Is.False, "The body holds the necklace up.");
            Assert.That(Clipped(), Is.Zero);
            Assert.That(window.ToggleClipping(tuft), Is.True);
            Assert.That(Clipped(), Is.EqualTo(12));
            Assert.That(window.Workflow.PreviewEditedFit(), Is.Not.Null, window.Workflow.AutomaticFitProblem);
            Undo.PerformUndo();
            Assert.That(Clipped(), Is.Zero);
            Undo.PerformRedo();
            Assert.That(window.ToggleClipping(tuft, alone: true), Is.True);
            Assert.That(Clipped(), Is.EqualTo(11));
            window.ContinueSetup();
        }

        [Test]
        public void MovingTheNecklaceUnderABoneLeavesItInPlace()
        {
            SetUpWindow();
            var workflow = window.Workflow;
            var pose = loop.transform.localToWorldMatrix;
            Assert.That(workflow.AttachmentAvatar, Is.EqualTo(avatar));
            Assert.That(workflow.Attachment, Is.Null);
            Assert.That(workflow.AttachmentBones, Is.EqualTo(new[] { HumanBodyBones.Spine, HumanBodyBones.Neck }));

            Assert.That(workflow.MoveUnderBone(HumanBodyBones.Spine), Is.True);
            Assert.That(loop.transform.parent.name, Is.EqualTo("Spine"));
            Assert.That(workflow.Attachment, Does.Contain("Spine"));
            AssertSame(pose);
            Undo.PerformUndo();
            Assert.That(loop.transform.parent, Is.Null);
            Assert.That(workflow.Attachment, Is.Null);
            AssertSame(pose);
        }

        [Test]
        public void AVRCFuryLinkKeepsTheNecklaceInTheAvatarRoot()
        {
            if (!NecklaceFitter.HasVRCFury) Assert.Ignore("VRCFury is not installed in this project.");
            SetUpWindow();
            var workflow = window.Workflow;
            var pose = loop.transform.localToWorldMatrix;
            int components = loop.GetComponents<Component>().Length;
            Assert.That(workflow.LinkWithVRCFury(HumanBodyBones.Spine), Is.True);
            Assert.That(loop.transform.parent, Is.EqualTo(avatar.transform));
            Assert.That(workflow.Attachment, Does.Contain("VRCFury"));
            AssertSame(pose);
            Undo.PerformUndo();
            Assert.That(loop.transform.parent, Is.Null);
            Assert.That(loop.GetComponents<Component>().Length, Is.EqualTo(components));
        }

        void AssertSame(Matrix4x4 pose)
        {
            for (int i = 0; i < 16; i++) Assert.That(loop.transform.localToWorldMatrix[i], Is.EqualTo(pose[i]).Within(1e-5f));
        }

        static void AssertSmooth(CordFitPreview fit) => Assert.That(fit.PathFindings
            .Select(f => $"{f.Section}: {f.Explanation} at {(fit.Path[f.Section] - Neck) * 1000:F0} mm"), Is.Empty);
    }
}
