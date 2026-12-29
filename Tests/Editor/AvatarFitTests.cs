using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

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

        void Build(float neckRadius, bool fur = false) => (avatar, humanoid) = BuildAvatar(neckRadius, meshes, fur);

        internal static (GameObject avatar, Avatar humanoid) BuildAvatar(float neckRadius, List<Object> meshes, bool fur = false)
        {
            var avatar = new GameObject("Avatar");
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
            var humanoid = AvatarBuilder.BuildHumanAvatar(avatar, new HumanDescription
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
            return (avatar, humanoid);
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
            OpenWindow();
        }

        void OpenWindow()
        {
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

        CordFitPreview Fit(Vector3 position, Quaternion rotation, float fur = NecklaceFitter.DefaultFur)
        {
            PlaceLoop(position, rotation);
            fitter.SelectNecklace(loop);
            fitter.SetFur(fur);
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
            var top = Fit(Neck, Quaternion.identity, 1).Path;
            fitter.SetFur(0);
            var furry = fitter.PreviewAutomaticFit();
            // The tips reach 60 mm beyond the neck. Riding on them would add far more.
            Assert.That(AutomaticFitTests.Length(furry.Path), Is.EqualTo(bare).Within(.03f));
            AssertSmooth(furry);

            // Even on top it goes under the fur behind the neck, unless asked. It must not slip off the tufts and fall around the body.
            float behind = -furry.Path.Min(p => p.z);
            Assert.That(top.Min(p => p.y), Is.GreaterThan(furry.Path.Min(p => p.y) - .03f));
            Assert.That(-top.Min(p => p.z), Is.EqualTo(behind).Within(.004f));
            fitter.SetFur(1);
            fitter.SetFurAtBack(true);
            Assert.That(-fitter.PreviewAutomaticFit().Path.Min(p => p.z), Is.GreaterThan(behind + .006f));
        }

        static float Around(Vector3 p) => new Vector2(p.x, p.z).magnitude;

        // A ruff of fur, far thinner than what is shaved off. It is part of the body mesh.
        void GrowRuff() => GrowRuff(avatar, meshes, .045f, .075f, 1.44f, 1.455f);

        internal static void GrowRuff(GameObject avatar, List<Object> meshes, float inner, float outer, float bottom, float top)
        {
            var ruff = WearCollar(avatar, meshes, inner, outer, bottom, top);
            var filter = avatar.transform.Find("Body").GetComponent<MeshFilter>();
            var both = new Mesh();
            both.CombineMeshes(new[] { filter.sharedMesh, ruff.GetComponent<MeshFilter>().sharedMesh }
                .Select(mesh => new CombineInstance { mesh = mesh, transform = Matrix4x4.identity }).ToArray(), true, true);
            meshes.Add(both);
            filter.sharedMesh = both;
            Object.DestroyImmediate(ruff);
        }

        [Test]
        public void TheNecklaceCanSinkIntoAChosenFurMesh()
        {
            Build(.06f);
            // It touches the whole neck, so that the neck looks thicker.
            var mane = WearCollar(.055f, .085f, 1.38f, 1.6f);
            mane.name = "Mane";
            PlaceLoop(Neck, Quaternion.identity);
            fitter.SelectNecklace(loop);
            fitter.AddFittingSurface(avatar.transform.Find("Body").gameObject);
            fitter.SetRestsOn(mane, true);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.FurOn(mane), Is.EqualTo(1), "It starts on top.");
            var fits = new[] { 1, .5f, 0 }.Select(amount =>
            {
                fitter.SetFurOn(mane, amount);
                return fitter.PreviewAutomaticFit();
            }).ToArray();
            float Behind(int fit) => -fits[fit].Path.Min(p => p.z);
            Assert.That(Behind(1), Is.InRange(Behind(2) + .003f, Behind(0) - .003f), "Halfway sunken in.");
            Assert.That(Behind(2), Is.LessThan(Behind(0) - .015f));
            foreach (var fit in fits) Assert.That(fit.Front.y, Is.EqualTo(fits[0].Front.y).Within(.001f), "Sinking in moved the front.");
            Undo.PerformUndo();
            Assert.That(fitter.FurOn(mane), Is.EqualTo(.5f));
            // Unticking forgets it.
            fitter.SetRestsOn(mane, false);
            fitter.SetRestsOn(mane, true);
            Assert.That(fitter.FurOn(mane), Is.EqualTo(1));
        }

        [Test]
        public void ThePendantFollowsTheFurSliderUntilItHasItsOwn()
        {
            WearGankyil(Rexouium, "PC");
            SelectBoth();
            float Lean()
            {
                var fit = fitter.PreviewEditedFit();
                Assert.That(fit.Clearance.Passes, Is.True, "Cord " + fit.Clearance.Label);
                Assert.That(fit.Pendant.Clearance.Passes, Is.True, "Pendant " + fit.Pendant.Clearance.Label);
                return Vector3.Angle(fit.Pendant.Displacement.rotation * loop.transform.up, loop.transform.up);
            }
            // This is also the check of the gap on this avatar at its own size, see ALargeAvatarKeepsTheWholeGap.
            KeepsTheGapAtOtherHeights();
            fitter.SetFrontDrop(0);
            float following = Lean();
            fitter.SetPendantFur(0);
            float own = Lean();
            Assert.That(following, Is.GreaterThan(own + 10), "A tuft under the pendant tilts it.");
            fitter.SetFur(0);
            Assert.That(own, Is.EqualTo(Lean()).Within(5), "Only the cord lies on the fur.");
            fitter.SetPendantFur(null);
            fitter.SetFur(.5f);
            Assert.That((fitter.OverridePendantFur, fitter.PendantFur), Is.EqualTo((false, .5f)));
            BothKeepTheirGap(10, null, 25);
        }

        [Test]
        public void TheFurSliderShowsWhatItDoes()
        {
            Build(.05f);
            GrowRuff();
            OpenWindow();
            Assert.That(window.Step, Is.EqualTo(FitStep.Adjust));
            Assert.That(window.CanLieOnFur, Is.True);
            var workflow = window.Workflow;
            Assert.That(workflow.Fur, Is.EqualTo(NecklaceFitter.DefaultFur));
            var gentle = workflow.PreviewEditedFit();
            window.DragFur(.8f);
            window.DragFur(1);
            float dragged = AutomaticFitTests.Length(window.FrontDragPreview.Path);
            Assert.That(workflow.Fur, Is.EqualTo(NecklaceFitter.DefaultFur), "Nothing is chosen yet.");
            window.EndFurDrag();
            _ = window.Step;
            Assert.That(workflow.Fur, Is.EqualTo(1));
            Assert.That(window.CanLieOnFur, Is.True, "The slider must not vanish once the necklace lies on top.");
            var full = workflow.PreviewEditedFit();
            Assert.That(dragged, Is.EqualTo(AutomaticFitTests.Length(full.Path)).Within(.01f), "The necklace jumped on release.");
            Undo.PerformUndo();
            Assert.That(workflow.Fur, Is.EqualTo(NecklaceFitter.DefaultFur));

            workflow.SetFur(0);
            var sunk = workflow.PreviewEditedFit();
            foreach (var fit in new[] { gentle, full })
            {
                Assert.That(fit.Clearance.Passes, Is.True, fit.Clearance.Label);
                Assert.That(fit.Front.y, Is.EqualTo(sunk.Front.y).Within(.002f), "Lying on fur moved the front up or down.");
            }
            // The cord hangs free at the front, so it swings out a little more than the fur lifts it.
            Assert.That(gentle.Front.z - sunk.Front.z, Is.InRange(.005f, .02f), "The gentle amount rises a little.");
            Assert.That(full.Front.z - gentle.Front.z, Is.InRange(.001f, .035f), "The full amount lies on top.");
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
        public void APartOfTheAvatarIsNotTakenForTheNecklace()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            var trousers = new GameObject("Trousers", typeof(SkinnedMeshRenderer)).GetComponent<SkinnedMeshRenderer>();
            trousers.transform.SetParent(avatar.transform, false);
            var tube = Object.Instantiate(loop.GetComponent<MeshFilter>().sharedMesh);
            meshes.Add(tube);
            tube.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, tube.vertexCount).ToArray();
            tube.bindposes = new[] { Matrix4x4.identity };
            trousers.sharedMesh = tube;
            trousers.bones = new[] { avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftUpperLeg) };

            foreach (string name in new[] { "Body", "Spine", "Trousers" })
                foreach (bool opening in new[] { true, false })
                {
                    string how = name + (opening ? " selected while opening the window" : " chosen by hand");
                    var part = avatar.GetComponentsInChildren<Transform>().Single(node => node.name == name).gameObject;
                    if (window) Object.DestroyImmediate(window);
                    SessionState.EraseString("Jabulba.AvatarAccessoryFitter.LastNecklace");
                    window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                    if (opening)
                    {
                        Selection.activeGameObject = part;
                        try { window.ReviewSelection(); }
                        finally { Selection.activeGameObject = null; }
                    }
                    // A mesh without a skeleton can be the necklace, so a choice made by hand is respected.
                    else if (name != "Body") window.ChooseNecklace(part);
                    Assert.That(!window.Workflow.Necklace, Is.True, how);

                    window.ChooseNecklace(loop);
                    Assert.That(window.Step, Is.EqualTo(FitStep.Choose), how);
                    Assert.That(window.Workflow.Avatar, Is.EqualTo(avatar), how);
                }
            window.ContinueSetup();
            Assert.That(window.Workflow.Avatar, Is.EqualTo(avatar));
        }

        [Test]
        public void ChoosingACordUnderSpineNeverMovesTheBone([Values] bool extraBone)
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            var spine = avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine);
            if (extraBone)
            {
                // The body also follows a joint outside the humanoid bone map.
                var joint = new GameObject("Upper Spine").transform;
                joint.SetParent(spine, false);
                var body = avatar.transform.Find("Body").gameObject;
                var mesh = body.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(body.GetComponent<MeshRenderer>());
                Object.DestroyImmediate(body.GetComponent<MeshFilter>());
                mesh.bindposes = new[] { joint.worldToLocalMatrix };
                mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, mesh.vertexCount).ToArray();
                var skin = body.AddComponent<SkinnedMeshRenderer>();
                (skin.sharedMesh, skin.bones, skin.rootBone) = (mesh, new[] { joint }, spine);
                spine = joint;
            }
            var before = spine.localToWorldMatrix;
            loop.transform.SetParent(spine);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            avatar.SetActive(false);
            Selection.activeGameObject = loop;
            try { window.ReviewSelection(); }
            finally { Selection.activeGameObject = null; }
            Assert.That(window.Workflow.Necklace, Is.SameAs(loop));
            avatar.SetActive(true);
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(loop);
            Assert.That(window.Workflow.Necklace, Is.SameAs(loop));
            window.ChooseAvatar(avatar);
            window.StartFitting();
            Assert.That(window.Apply(), Is.True, window.Workflow.LastBakeError);
            Assert.That(spine.localToWorldMatrix, Is.EqualTo(before));
            Assert.That(avatar.GetComponentInChildren<FittedNecklace>().gameObject, Is.SameAs(loop));
        }

        [Test]
        public void ThePendantLeadsToTheWholeNecklace()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            var pendant = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pendant.name = "Pendant";
            pendant.transform.SetParent(loop.transform, false);
            pendant.transform.localPosition = new Vector3(0, -.02f, .08f);
            pendant.transform.localScale = Vector3.one * .02f;
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(pendant);
            Assert.That(window.Workflow.Necklace, Is.EqualTo(loop));
        }

        [Test]
        public void AnObjectWithoutMeshesIsNotANecklace()
        {
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            var empty = new GameObject("Empty");
            try
            {
                window.ChooseNecklace(empty);
                Assert.That(!window.Workflow.Necklace, Is.True);
            }
            finally { Object.DestroyImmediate(empty); }
        }

        [TestCase("Loop, Avatar", true, true)]
        [TestCase("Avatar, Loop", true, true)]
        [TestCase("Loop, Body", true, true)]
        [TestCase("Loop, Lamp", true, false)]
        [TestCase("Lamp, Avatar", false, true)]
        [TestCase("Loop, Avatar, Lamp", false, false)]
        [TestCase("Loop, Other loop", false, false)]
        [TestCase("Avatar, Other avatar", false, false)]
        public void TheWindowStartsWithTheSelectedNecklaceAndAvatar(string selection, bool necklace, bool wearer)
        {
            var extra = new List<GameObject>();
            try
            {
                Build(.06f);
                PlaceLoop(Neck, Quaternion.identity);
                // A second avatar, so that the first one is not simply the only choice.
                extra.Add(Object.Instantiate(avatar));
                extra[^1].name = "Other avatar";
                extra.Add(Object.Instantiate(loop));
                extra[^1].name = "Other loop";
                extra.Add(new GameObject("Lamp"));
                var all = extra.Append(loop).Append(avatar).Append(avatar.transform.Find("Body").gameObject).ToArray();
                Selection.objects = selection.Split(", ").Select(name => (Object)all.Single(item => item.name == name)).ToArray();

                SessionState.EraseString("Jabulba.AvatarAccessoryFitter.LastNecklace");
                window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                window.ReviewSelection();
                Assert.That(window.Step, Is.EqualTo(FitStep.Choose));
                Assert.That(window.Workflow.Necklace ? window.Workflow.Necklace.name : null, Is.EqualTo(necklace ? "Loop" : null));
                // The avatar shows only together with a necklace, so choose one if there is none.
                if (!necklace)
                {
                    window.ChooseNecklace(loop);
                    Assert.That(window.Step, Is.EqualTo(FitStep.Choose));
                }
                Assert.That(window.Workflow.Avatar ? window.Workflow.Avatar.name : null, Is.EqualTo(wearer ? "Avatar" : null));
            }
            finally
            {
                Selection.objects = new Object[0];
                foreach (var item in extra) Object.DestroyImmediate(item);
            }
        }

        [Test]
        public void SlidingTheDistanceMovesTheNecklaceBeforeItIsChosen()
        {
            SetUpWindow();
            float gap = window.Workflow.RequestedClearanceMm;
            var still = window.Workflow.PreviewEditedFit();
            window.DragCordClearance(gap + 6);
            var shown = window.FrontDragPreview;
            Assert.That(Vector3.Distance(shown.Front, still.Front) * 1000, Is.EqualTo(6).Within(2));
            Assert.That(shown.RequestedClearanceMm, Is.EqualTo(gap + 6));
            Assert.That(window.Workflow.RequestedClearanceMm, Is.EqualTo(gap));
            Assert.That(window.Workflow.PreviewEditedFit(), Is.SameAs(still));

            window.EndCordClearanceDrag();
            Assert.That(window.FrontDragPreview, Is.Null);
            Assert.That(window.Workflow.RequestedClearanceMm, Is.EqualTo(gap + 6));
            Assert.That(Vector3.Distance(window.Workflow.PreviewEditedFit().Front, shown.Front) * 1000, Is.LessThan(2));
        }

        [Test]
        public void FurCanBeChosenOnlyWhereThereIsSome([Values] bool fur)
        {
            Build(.06f, fur);
            PlaceLoop(Neck, Quaternion.identity);
            if (!fur)
            {
                // The usual test body has a separate neck. Use one piece from the hips to the head.
                var body = new Mesh();
                body.CombineMeshes(new[] { Part(PrimitiveType.Cylinder, new Vector3(0, 1.3f, 0), new Vector3(.06f, .4f, .06f), Quaternion.identity) }, true, true);
                meshes.Add(body);
                avatar.transform.Find("Body").GetComponent<MeshFilter>().sharedMesh = body;
            }
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(loop);
            window.ChooseAvatar(avatar);
            window.StartFitting();
            Assert.That(window.Step, Is.EqualTo(FitStep.Adjust));
            Assert.That(window.Workflow.PreviewEditedFit(), Is.Not.Null);
            Assert.That(window.CanChooseFur, Is.EqualTo(fur));
        }

        [Test]
        public void AClearedAvatarStaysClearedUntilAnotherIsChosen()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(loop);
            Assert.That(window.Step, Is.EqualTo(FitStep.Choose));
            Assert.That(window.Workflow.Avatar, Is.EqualTo(avatar));

            window.ChooseAvatar(null);
            Assert.That(window.Step, Is.EqualTo(FitStep.Choose));
            Assert.That(!window.Workflow.Avatar, Is.True);
            window.StartFitting();
            Assert.That(window.Step, Is.EqualTo(FitStep.Choose));

            window.ChooseAvatar(avatar);
            window.StartFitting();
            Assert.That(window.Step, Is.EqualTo(FitStep.Adjust));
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

        [Test]
        public void EffectsOnTheAvatarAndTheNecklaceAreIgnored()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            foreach (var parent in new[] { avatar, loop })
                foreach (var effect in new[] { typeof(ParticleSystem), typeof(LineRenderer), typeof(TrailRenderer), typeof(MeshRenderer) })
                    new GameObject(effect.Name, effect).transform.SetParent(parent.transform, false);
            fitter.SelectNecklace(loop);
            fitter.SelectAvatar(avatar);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
            Assert.That(fitter.PreviewEditedFit().Clearance.Passes, Is.True);
        }

        const string Rexouium = "Assets/Avatars/Rexouium/FBX_Rigs/Rig1.7/RexouiumRig1.7_V509_HD_OneMesh.fbx";

        // Real avatars take long to measure, so check everything that needs the same one together.
        void WearGankyil(string body, params string[] models)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(body);
            var necklaces = models.Select(model => AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx")).ToArray();
            if (!source || !necklaces.All(necklace => necklace)) Assert.Ignore("Install the avatars and the split Gankyil fixtures.");
            avatar = Object.Instantiate(source);
            loop = Object.Instantiate(necklaces[0]);
        }

        void SelectBoth()
        {
            fitter.SelectNecklace(loop);
            fitter.SelectAvatar(avatar);
            Assert.That(fitter.ConfirmPath(), Is.True, fitter.PathProblem);
        }

        // The pendant holds the front of the cord. A smaller gap for the pendant must not leave the cord short there.
        void BothKeepTheirGap(float gap, float? pendantGap, float drop)
        {
            fitter.SetCordClearance(gap);
            fitter.SetPendantClearance(pendantGap);
            fitter.SetFrontDrop(drop);
            var fit = fitter.PreviewEditedFit();
            Assert.That(fit.Clearance.Passes, Is.True, "Cord " + fit.Clearance.Label);
            Assert.That(fit.Pendant.Clearance.Passes, Is.True, "Pendant " + fit.Pendant.Clearance.Label);
            Assert.That(fit.PathFindings.Where(finding => finding.IsFailure), Is.Empty);
        }

        [Test]
        public void TheCordAndThePendantBothKeepTheirGap()
        {
            WearGankyil("Assets/Dragon/Meshes/FBX/Quest Nardoragon.fbx", "PC");
            SelectBoth();
            BothKeepTheirGap(3, -3, 0);
            BothKeepTheirGap(1, -3, 25);
        }

        // The cord hangs free between two contact points here, which smooth test bodies do not do.
        // ThePendantFollowsTheFurSliderUntilItHasItsOwn checks the PC necklace at size 1, to load this heavy avatar once less.
        [TestCase(1, "Mobile")]
        [TestCase(1.6f, "PC", "Mobile")]
        [TestCase(2.4f, "PC", "Mobile")]
        [TestCase(3, "PC", "Mobile")]
        public void ALargeAvatarKeepsTheWholeGap(float size, params string[] models)
        {
            WearGankyil(Rexouium, models);
            avatar.transform.localScale *= size;
            foreach (string model in models)
            {
                Object.DestroyImmediate(loop);
                loop = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx"));
                loop.transform.localScale *= size;
                SelectBoth();
                fitter.SetFrontDrop(0);
                var gap = fitter.PreviewEditedFit().Clearance;
                Assert.That(gap.Passes, Is.True, $"{model}: {gap.Label}");
                KeepsTheGapAtOtherHeights();
            }
        }

        void KeepsTheGapAtOtherHeights()
        {
            foreach (float drop in new[] { 15f, -15f })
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
        GameObject WearCollar(float inner, float outer, float bottom, float top) => WearCollar(avatar, meshes, inner, outer, bottom, top);

        static GameObject WearCollar(GameObject avatar, List<Object> meshes, float inner, float outer, float bottom, float top)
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
            workflow.SetFur(.1f);
            workflow.SetPendantFur(.2f);
            workflow.SetFurAtBack(true);
            var body = avatar.transform.Find("Body").gameObject;
            workflow.SetFurOn(body, .3f);
            workflow.ResetAdjustments();
            Assert.That((workflow.Fur, workflow.OverridePendantFur, workflow.FurAtBack, workflow.FurOn(body)),
                Is.EqualTo((NecklaceFitter.DefaultFur, false, false, 1f)));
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
            // Clicks can come faster than the window fits.
            window.LookForChanges();
            Assert.That(window.ToggleClipping(tuft) && window.ToggleClipping(tuft), Is.True);
            Assert.That(Clipped(), Is.EqualTo(12));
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
        public void ComparingTheAppliedFitKeepsTheNewHeight()
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            SetUpWindow();
            var workflow = window.Workflow;
            var pose = loop.transform.localToWorldMatrix;
            var mesh = loop.GetComponent<MeshFilter>().sharedMesh;
            var applied = workflow.PreviewEditedFit().Front;
            Assert.That(window.Apply(), Is.True, workflow.LastBakeError);
            AssertSame(pose);
            Assert.That(window.ShowsWornFit, Is.True);
            window.ChangeFit();
            workflow.SetFrontDrop(20);
            var draft = workflow.PreviewEditedFit().Front;
            Assert.That(Vector3.Distance(applied, draft), Is.GreaterThan(.005f));
            Assert.That(Vector3.Distance(window.ShowOriginal(true).Front, applied), Is.LessThan(.0001f));
            Assert.That(loop.GetComponent<Renderer>().forceRenderingOff, Is.True);
            Assert.That(Vector3.Distance(window.ShowOriginal(false).Front, draft), Is.LessThan(.0001f));
            Assert.That(window.Apply(), Is.True, workflow.LastBakeError);
            AssertSame(pose);
            Undo.DestroyObjectImmediate(loop.GetComponent<FittedNecklace>());
            Assert.That(loop.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
            AssertSame(pose);
        }

        [Test]
        public void RemovingAnUploadFitKeepsLaterHandEdits([Values] bool reopen)
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            SetUpWindow();
            loop.transform.SetParent(avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine));
            Assert.That(window.Apply(), Is.True, window.Workflow.LastBakeError);
            window.SkipSwing();
            loop.transform.localPosition += new Vector3(.004f, 0, .008f);
            loop.transform.localRotation *= Quaternion.Euler(0, 8, 0);
            var edited = loop.transform.localToWorldMatrix;
            if (reopen)
            {
                Object.DestroyImmediate(window);
                window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                window.Select(loop);
            }
            else window.LookForChanges();
            Assert.That(window.Step, Is.EqualTo(FitStep.Done));
            Assert.That(window.RestoreOriginal(), Is.True, window.Workflow.HistoryProblem);
            Assert.That(loop.GetComponent<FittedNecklace>(), Is.Null);
            AssertSame(edited);
            Undo.PerformUndo();
            Assert.That(loop.GetComponent<FittedNecklace>(), Is.Not.Null);
            AssertSame(edited);
            Undo.PerformRedo();
            Assert.That(loop.GetComponent<FittedNecklace>(), Is.Null);
            AssertSame(edited);
        }

        [Test]
        public void ANecklaceUnderAnotherAvatarStillNeedsAttaching()
        {
            if (!NecklaceFitter.CanFitOnUpload) Assert.Ignore("Install the VRChat Avatars SDK.");
            Build(.06f);
            var (previous, rig) = BuildAvatar(.06f, meshes);
            meshes.Add(previous);
            meshes.Add(rig);
            var necklace = new GameObject("Necklace");
            necklace.transform.SetParent(previous.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine));
            PlaceLoop(Neck, Quaternion.identity);
            loop.transform.SetParent(necklace.transform);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(necklace);
            window.ChooseAvatar(avatar);
            window.StartFitting();
            var workflow = window.Workflow;
            var pose = loop.transform.localToWorldMatrix;
            Assert.That(window.Apply(), Is.True, workflow.LastBakeError);
            window.SkipSwing();
            Assert.That(window.Step, Is.EqualTo(FitStep.Attach));
            Assert.That(workflow.AttachmentAvatar, Is.SameAs(avatar));
            var spine = avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine);
            Assert.That(workflow.MoveUnderBone(HumanBodyBones.Spine), Is.True);
            Assert.That(necklace.transform.parent, Is.SameAs(spine));
            AssertSame(pose);
            if (!NecklaceFitter.HasVRCFury) return;
            Undo.PerformUndo();
            Assert.That(necklace.transform.IsChildOf(previous.transform), Is.True);

            // A link to a specific object on the old avatar must be dealt with before adding another.
            workflow.SelectAvatar(previous);
            Assert.That(workflow.LinkWithVRCFury(necklace.transform.parent), Is.True);
            workflow.SelectAvatar(avatar);
            Assert.That(workflow.AttachmentProblem, Does.Contain("Armature Link"));
            Assert.That(workflow.MoveUnderBone(HumanBodyBones.Spine), Is.False);
            Assert.That(workflow.LinkWithVRCFury(HumanBodyBones.Spine), Is.False);
            Object.DestroyImmediate(necklace.GetComponents<Component>().Single(item => item.GetType().Name == "VRCFury"));
            Assert.That(workflow.LinkWithVRCFury(HumanBodyBones.Spine), Is.True);
            Assert.That(necklace.transform.parent, Is.SameAs(avatar.transform));
            Assert.That(workflow.AttachedBone, Is.SameAs(spine));
            Assert.That(window.RestoreOriginal(), Is.True, workflow.HistoryProblem);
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

        [Test]
        public void ALinkThatLeadsNowhereDoesNotCount()
        {
            SetUpWindow();
            var workflow = window.Workflow;
            loop.transform.SetParent(avatar.transform, true);
            var link = loop.AddComponent<UnityEngine.Animations.ParentConstraint>();
            Assert.That(workflow.Attachment, Is.Null, "Nothing to follow yet.");
            var spine = avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine);
            link.AddSource(new UnityEngine.Animations.ConstraintSource { sourceTransform = spine, weight = 1 });
            Assert.That(workflow.Attachment, Does.Contain("Constraint"));
            Assert.That(workflow.AttachedBone, Is.EqualTo(spine));
            loop.transform.SetParent(null, true);
            Assert.That(workflow.Attachment, Is.Null, "Outside the avatar it is not uploaded.");
        }

        [Test]
        public void AVRCFuryLinkCountsOnceItIsFilledIn()
        {
            if (!NecklaceFitter.HasVRCFury) Assert.Ignore("VRCFury is not installed in this project.");
            SetUpWindow();
            var workflow = window.Workflow;
            Assert.That(workflow.LinkWithVRCFury(HumanBodyBones.Neck), Is.True);
            Assert.That(workflow.AttachedBone.name, Is.EqualTo("Neck"));
            using var data = new SerializedObject(loop.GetComponents<MonoBehaviour>().Single());
            var part = data.FindProperty("content.propBone");
            part.objectReferenceValue = null;
            data.ApplyModifiedProperties();
            Assert.That(workflow.Attachment, Is.Null, "The link moves nothing.");
            part.objectReferenceValue = loop;
            var target = data.FindProperty("content.linkTo").GetArrayElementAtIndex(0);
            target.FindPropertyRelative("useBone").boolValue = false;
            target.FindPropertyRelative("offset").stringValue = "Hips/Spine";
            data.ApplyModifiedProperties();
            Assert.That(workflow.AttachedBone.name, Is.EqualTo("Spine"), "The link names a path.");
            data.FindProperty("content.linkTo").ClearArray();
            data.ApplyModifiedProperties();
            Assert.That(workflow.Attachment, Is.Null, "The link leads nowhere.");
        }

        [Test]
        public void AnAvatarWithoutAHumanoidRigCanWearTheNecklaceToo()
        {
            Build(.06f);
            Object.DestroyImmediate(avatar.GetComponent<Animator>());
            PlaceLoop(Neck, Quaternion.identity);
            fitter.SelectNecklace(loop);
            fitter.SelectAvatar(avatar);
            Assert.That(fitter.AttachmentAvatar, Is.EqualTo(avatar));
            Assert.That(fitter.AttachmentBones, Is.Empty);
            Assert.That(fitter.Attachment, Is.Null);
            Assert.That(fitter.MoveUnderBone(loop.transform), Is.False, "It cannot follow itself.");
            Assert.That(fitter.MoveUnderBone(avatar.GetComponentsInChildren<Transform>().Single(node => node.name == "Neck")), Is.True);
            Assert.That(loop.transform.parent.name, Is.EqualTo("Neck"));
        }

        [TestCase(0, true)]
        [TestCase(-.15f, false)]
        public void OnlyACordAroundTheNeckSitsHigh(float height, bool high)
        {
            Build(.06f);
            PlaceLoop(Neck + Vector3.up * height, Quaternion.identity);
            fitter.SelectNecklace(loop);
            fitter.SelectAvatar(avatar);
            Assert.That(fitter.SitsHigh, Is.EqualTo(high));
        }

        [Test]
        public void ClothingInTheWayIsNamedUntilTheNecklaceLiesOverItOrMayGoThrough()
        {
            Build(.06f);
            var collar = WearCollar(.069f, .073f, 1.42f, 1.47f);
            var mane = WearCollar(.069f, .073f, 1.42f, 1.47f);
            mane.name = "Mane";
            fitter.SetFrontDrop(-20);
            var fit = Fit(Neck, Quaternion.identity);
            GameObject[] InTheWay(CordFitPreview worn) => fitter.ClothingInTheWay(worn).Select(item => item.Source).ToArray();

            Assert.That(InTheWay(fit), Is.EqualTo(new[] { collar }), "Fur moves aside.");
            Assert.That(collar.GetComponent<Renderer>().bounds.Contains(fitter.ClothingInTheWay(fit)[0].Point), Is.True);
            fitter.LeaveClothing(collar);
            Assert.That(InTheWay(fit), Is.Empty);
            Undo.PerformUndo();
            Assert.That(InTheWay(fit), Is.EqualTo(new[] { collar }));
            fitter.SetRestsOn(collar, true);
            Assert.That(InTheWay(fitter.PreviewAutomaticFit()), Is.Empty);
            fitter.SetRestsOn(collar, false);
            Assert.That(InTheWay(fit), Is.Empty, "Unticking it is an answer too.");
        }

        [Test]
        public void TheWindowWaitsForTheUserAtEveryStep()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.StartFitting();
            Assert.That(window.Step, Is.EqualTo(FitStep.Choose), "There is no necklace.");
            window.ChooseNecklace(loop);
            window.ChooseAvatar(avatar);
            Assert.That(window.Step, Is.EqualTo(FitStep.Choose));
            // By now the window shows how the necklace would look on the avatar.
            Assert.That(window.Step, Is.EqualTo(FitStep.Choose));
            Assert.That(loop.transform.position, Is.EqualTo(Neck));
            Assert.That(window.VisibleSceneClearance, Is.Null, "Nothing is fitted before the user asks for it.");
            window.StartFitting();
            Assert.That(window.Step, Is.EqualTo(FitStep.Adjust));
            Assert.That(window.VisibleSceneClearance, Is.Not.Null);
            Assert.That(window.CanLieOnFur, Is.False, "A smooth body has no fur.");
        }

        // Working out a fit stutters the Scene view. It must not happen again and again, least of all while the user looks for a problem.
        [Test]
        public void NothingIsWorkedOutAgainUntilSomethingChanges()
        {
            Build(.06f);
            PlaceLoop(Neck, Quaternion.identity);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.ChooseNecklace(loop);
            window.ChooseAvatar(avatar);
            var body = avatar.transform.Find("Body");

            void Rests(string state)
            {
                // The preview on the avatar comes a moment after choosing it.
                _ = window.Step;
                window.LookForChanges();
                int checks = window.FitChecks;
                for (int i = 0; i < 5; i++) window.LookForChanges();
                Assert.That(window.FitChecks, Is.EqualTo(checks), state);
                body.position += Vector3.up * .001f;
                window.LookForChanges();
                Assert.That(window.FitChecks, Is.EqualTo(checks + 1), "The body moved. " + state);
            }

            Rests("Choosing");
            window.StartFitting();
            Assert.That(window.VisibleSceneClearance?.Passes, Is.True);
            Rests("A good fit");
            window.Workflow.SetDrapeWidth(-80);
            window.SelectAutomaticFitSection(-1);
            Assert.That(window.Workflow.PreviewEditedFit().Clearance.Passes, Is.False);
            Rests("A cord that goes through the body");
            var pieces = window.Workflow.CaptureFittingSurface().Selections[0].Pieces;
            window.Workflow.SetSurfacePiecesIncluded(0, Enumerable.Range(0, pieces.Count), false);
            window.SelectAutomaticFitSection(-1);
            Assert.That(window.VisibleSceneClearance, Is.Null);
            Assert.That(window.Step, Is.EqualTo(FitStep.Adjust));
            Rests("Nothing to rest on");
        }

        // The window stays usable while another thread measures the avatar. An error on that thread is logged, which fails the test.
        [UnityTest, Timeout(60000)]
        public IEnumerator WhatIsMeasuredInTheBackgroundFitsTheAvatarAsItIsNow()
        {
            SetUpWindow();
            var body = avatar.transform.Find("Body");
            // It stays where it is, moves once in the middle, or never stops moving. Without a screen, Unity draws thousands of frames a second.
            foreach (var (moves, step) in new[] { (0, 0f), (1, .0001f), (int.MaxValue, .0000003f) })
            {
                body.position += Vector3.up * .001f;
                int checks = window.FitChecks;
                window.LookForChanges(false);
                Assert.That((window.IsWorking, window.FitChecks), Is.EqualTo((true, checks)));
                for (int i = 0; window.IsWorking; i++)
                {
                    if (i < moves) body.position += Vector3.up * step;
                    yield return null;
                }
                Assert.That(window.FitChecks, Is.EqualTo(checks + 1), "The window did not fit by itself.");
                window.LookForChanges();
                Assert.That(window.FitChecks, Is.EqualTo(checks + 1), "What the window showed was out of date.");
                Object.DestroyImmediate(fitter);
                fitter = ScriptableObject.CreateInstance<NecklaceFitter>();
                fitter.SelectNecklace(loop);
                fitter.SelectAvatar(avatar);
                Assert.That(fitter.ConfirmPath(), Is.True);
                Assert.That(window.Workflow.PreviewEditedFit().Vertices, Is.EqualTo(fitter.PreviewEditedFit().Vertices));
            }
        }

        void AssertSame(Matrix4x4 pose)
        {
            for (int i = 0; i < 16; i++) Assert.That(loop.transform.localToWorldMatrix[i], Is.EqualTo(pose[i]).Within(1e-5f));
        }

        static void AssertSmooth(CordFitPreview fit) => Assert.That(fit.PathFindings
            .Select(f => $"{f.Section}: {f.Explanation} at {(fit.Path[f.Section] - Neck) * 1000:F0} mm"), Is.Empty);
    }
}
