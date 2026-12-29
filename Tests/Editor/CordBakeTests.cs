using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Jabulba.AvatarAccessoryFitter.Tests
{
    public sealed partial class CordBakeTests
    {
        NecklaceFitterWindow window;
        NecklaceFitter Fitter => window.Workflow;
        Scene scene;
        string folder;
        Mesh source;
        GameObject prefab, first, second, support;
        readonly HashSet<string> generatedIds = new();

        FitVersion Bake()
        {
            var version = window.Bake();
            if (version != null) generatedIds.Add(version.MeshGuid);
            return version;
        }

        IEnumerable<string> FixtureHistories()
        {
            string sceneId = AssetDatabase.AssetPathToGUID(folder + "/Scene.unity");
            if (string.IsNullOrEmpty(sceneId) || !AssetDatabase.IsValidFolder("Assets/AvatarAccessoryFitter/Editor")) return System.Array.Empty<string>();
            return AssetDatabase.FindAssets("t:NecklaceHistory", new[] { "Assets/AvatarAccessoryFitter/Editor" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.Contains(sceneId));
        }

        static IEnumerable<TestCaseData> GankyilModels =>
            from model in new[] { "PC", "Mobile" }
            select new TestCaseData(model).SetProperty("GankyilModel", model);

        // How detailed the mesh is makes no difference to what is saved and brought back.
        static IEnumerable<TestCaseData> OneGankyilModel => GankyilModels.Skip(1);

        static IEnumerable<TestCaseData> AdjustedGankyilModels =>
            from item in new[] { ("PC", "Width"), ("Mobile", "Depth"), ("PC", "Rise"), ("PC", "All"), ("Mobile", "All") }
            select new TestCaseData(item.Item1, item.Item2).SetProperty("GankyilModel", item.Item1);

        [SetUp]
        public void SetUp()
        {
            window = null;
            keepSceneForRestart = false;
            restartRecord = null;
            generatedIds.Clear();
            // Skip optional model cases before creating scene and prefab assets.
            var model = TestContext.CurrentContext.Test.Properties.Get("GankyilModel") as string;
            if (model is "PC" or "Mobile" &&
                !AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/AAFTestFixtures/{model}/Jabulba.fbx"))
                Assert.Ignore($"Install the split Gankyil {model} fixture.");
            // The test runner keeps the scenes that were open and brings them back afterwards.
            scene = SceneManager.GetActiveScene();
            if (scene.path != "" || scene.rootCount > 0) scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (folder == null) CreateAssets();
            source = AssetDatabase.LoadAssetAtPath<Mesh>(folder + "/Cord.asset");
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Loop.prefab");
            first = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            second = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            first.transform.localScale = new Vector3(1.1f, .95f, 1);
            PrefabUtility.RecordPrefabInstancePropertyModifications(first.transform);
            support = new GameObject("Shirt", typeof(MeshFilter), typeof(MeshRenderer));
            support.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(folder + "/Shirt.asset");
            Assert.That(EditorSceneManager.SaveScene(scene, folder + "/Scene.unity"), Is.True);
            unchanged = StateOfAssets();
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(first);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
        }

        // Making these takes longer than most tests, so the next test gets the same ones unless something changed them.
        static readonly string[] Assets = { "/Cord.asset", "/Loop.prefab", "/Shirt.asset" };
        string unchanged;

        void CreateAssets()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "CordBakeTests"));
            var cord = CordPathTests.PlainLoop(96, 8, .00108f);
            cord.RecalculateNormals();
            cord.uv = cord.vertices.Select(v => new Vector2(v.x, v.z)).ToArray();
            AssetDatabase.CreateAsset(cord, folder + "/Cord.asset");
            var loop = new GameObject("Loop", typeof(MeshFilter), typeof(MeshRenderer));
            loop.GetComponent<MeshFilter>().sharedMesh = cord;
            loop.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
            PrefabUtility.SaveAsPrefabAsset(loop, folder + "/Loop.prefab");
            Object.DestroyImmediate(loop);
            AssetDatabase.CreateAsset(new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-1, -.5f, -1), new Vector3(-1, -.5f, 1),
                    new Vector3(1, -.5f, 1), new Vector3(1, -.5f, -1)
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            }, folder + "/Shirt.asset");
        }

        // Unity counts every change to an object, also those that were never saved.
        string StateOfAssets() => string.Join("\n", Assets.Select(name => folder + name).Select(path =>
            $"{File.GetLastWriteTimeUtc(path).Ticks} {File.GetLastWriteTimeUtc(path + ".meta").Ticks} " +
            string.Join(" ", AssetDatabase.LoadAllAssetsAtPath(path).Select(EditorUtility.GetDirtyCount))));

        [TearDown]
        public void TearDown()
        {
            bool changed = folder != null && StateOfAssets() != unchanged;
            Object.DestroyImmediate(window);
            CloseScene();
            if (keepSceneForRestart) folder = null;
            if (folder == null) return;
            DeleteFixture(changed);
            if (restartRecord != null)
            {
                File.Delete(restartRecord);
                Assert.That(File.Exists(restartRecord), Is.False);
            }
        }

        static void CloseScene() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        [OneTimeTearDown]
        public void DeleteAssets()
        {
            if (folder != null) DeleteFixture(true);
        }

        // Unity takes as long to delete one file as to delete all of them together.
        void DeleteFixture(bool assets)
        {
            var paths = FixtureHistories().ToList();
            // Unity can still resolve a deleted GUID to its old path.
            paths.AddRange(generatedIds.Select(id => (id, path: AssetDatabase.GUIDToAssetPath(id)))
                .Where(item => File.Exists(item.path) && AssetDatabase.AssetPathToGUID(item.path) == item.id).Select(item => item.path));
            generatedIds.Clear();
            if (assets) paths.Add(folder);
            else paths.AddRange(Directory.GetFileSystemEntries(folder).Select(path => path.Replace('\\', '/'))
                .Where(path => !path.EndsWith(".meta") && !path.EndsWith("/Scene.unity") && !Assets.Any(path.EndsWith)));
            if (assets) folder = null;
            var failed = new List<string>();
            if (paths.Count > 0) Assert.That(AssetDatabase.DeleteAssets(paths.ToArray(), failed), Is.True, string.Join(", ", failed));
        }

        [Test]
        public void APlainCordHistoryCapturesThePendantBeforeItsFirstRigidBake()
        {
            var plain = Bake();
            Assert.That(plain, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.OriginalSetup.Pendant, Is.Null);
            // Like a pre-rigid fit, this history has no saved external placements.
            var control = new GameObject("Pendant").transform;
            control.SetParent(first.transform, false);
            control.position = Fitter.Landmark(CordLandmark.Front).Value;
            var swing = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            swing.name = "Swing";
            swing.SetParent(control, false);
            swing.localScale = Vector3.one * .006f;
            swing.localPosition = Vector3.up * -.003f;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var start = swing.position;
            var local = control.localPosition;
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            foreach (float drop in new[] { 12f, 18f })
            {
                Fitter.SetFrontDrop(drop);
                Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
                Assert.That(Vector3.Distance(swing.position, start - Vector3.up * (drop * .001f)), Is.LessThan(.00005f));
            }
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(source));
            Assert.That(Fitter.OriginalSetup.Pendant.LocalPosition, Is.EqualTo(local));
            Assert.That(Fitter.OriginalSetup.Pivot.LocalPosition, Is.EqualTo(swing.localPosition));
            Assert.That(Fitter.FitVersions.First().Mesh, Is.EqualTo(plain.Mesh));
            var addedParent = new GameObject("New parent").transform;
            addedParent.SetParent(first.transform, false);
            addedParent.localPosition = Vector3.right;
            control.SetParent(addedParent, false);
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("parent"));
            Assert.That(control.parent, Is.EqualTo(addedParent));
            control.SetParent(first.transform, false);
            Assert.That(window.SwitchToFit(plain), Is.True, Fitter.HistoryProblem);
            CheckPosition(swing.position, start);
            swing.localPosition += .004f * Vector3.left;
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("pivot"));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            CheckPosition(swing.position, start);
        }

        GameObject ShearingClasp()
        {
            first.transform.localScale = new Vector3(1, .3f, 1);
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(first.transform, false);
            clasp.transform.localScale = new Vector3(.012f, .012f, .003f);
            clasp.transform.position = Fitter.CordPath[4];
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(first);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(22);
            return clasp;
        }

        [Test]
        public void ASeparateClaspThatWouldShearWarnsBeforeChangingTheInstance()
        {
            var clasp = ShearingClasp();
            var before = clasp.transform.localToWorldMatrix;
            var fit = Fitter.PreviewEditedFit();
            Assert.That(Quaternion.Angle(Quaternion.identity, fit.Clasp.Displacement.rotation), Is.GreaterThan(1));
            Assert.That(Fitter.BakeProblem, Does.Contain("nonuniform").And.Contain("Clasp"));
            Assert.That(Bake(), Is.Null);
            Assert.That(clasp.transform.localToWorldMatrix, Is.EqualTo(before));
            Assert.That(Fitter.FitVersions, Is.Empty);
            var accepted = window.BakeAnyway(review => review.Failures.Any(m => m.Contains("nonuniform")));
            Assert.That(accepted, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(accepted.MeshGuid);
            Assert.That(accepted.Failures, Has.Some.Contains("Clasp").And.Some.Contains("shape"));
            var actual = clasp.GetComponent<MeshFilter>().sharedMesh.vertices;
            Assert.That(fit.Clasp.SourceIndices.Select((index, i) => Vector3.Distance(
                clasp.transform.TransformPoint(actual[index]), fit.Clasp.Vertices[i])).Max(), Is.GreaterThan(.0001f));
            Undo.PerformUndo();
            Assert.That(clasp.transform.localToWorldMatrix, Is.EqualTo(before));
        }

        GameObject AddClaspAtFront()
        {
            first.transform.localScale = Vector3.one;
            var clasp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clasp.name = "Clasp";
            clasp.transform.SetParent(first.transform, false);
            clasp.transform.localScale = new Vector3(.008f, .005f, .005f);
            clasp.transform.position = Fitter.Landmark(CordLandmark.Front).Value;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(first);
            return clasp;
        }

        [Test]
        public void MakingAnIgnoredDetailAClaspAsksBeforeReplacingAnEdit()
        {
            var clasp = AddClaspAtFront();
            Fitter.SelectPiece(Fitter.Pieces.ToList().FindIndex(p => p.Renderer.gameObject == clasp));
            Fitter.AssignRole(PieceRole.Ignore);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            clasp.transform.position += Vector3.right * .0015f;
            var edited = clasp.transform.position;
            Fitter.SelectPiece(Fitter.Pieces.ToList().FindIndex(p => p.Renderer.gameObject == clasp));
            Fitter.AssignRole(PieceRole.Clasp);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetFrontDrop(14);
            Assert.That(window.Bake(_ => false), Is.Null);
            Assert.That(Fitter.HistoryProblem, Does.Contain("Clasp position"));
            Assert.That(clasp.transform.position, Is.EqualTo(edited));
            Assert.That(Fitter.FitVersions, Has.Count.EqualTo(1));
        }

        [Test]
        public void ASeparateClaspMovesWithItsSectionAndKeepsTheOriginalAnchorOnRevision()
        {
            var clasp = AddClaspAtFront();
            var original = clasp.transform.position;
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            foreach (float drop in new[] { 8f, 14f })
            {
                bool revision = drop == 14;
                if (revision)
                {
                    clasp.transform.position += Vector3.right * .0015f;
                    Reselect(first);
                    window.ChangeFit();
                }
                var before = clasp.transform.localToWorldMatrix;
                Fitter.SetFrontDrop(drop);
                var fit = Fitter.PreviewEditedFit();
                var expected = original - Vector3.up * (drop * .001f);
                Assert.That(Vector3.Distance(fit.Clasp.RendererToWorld.MultiplyPoint3x4(Vector3.zero), expected),
                    Is.LessThan(.00005f));
                if (revision)
                {
                    Assert.That(window.ShowsWornFit, Is.False);
                    Assert.That(window.Bake(_ => false), Is.Null);
                    Assert.That(Fitter.HistoryProblem, Does.Contain("Clasp position"));
                    Assert.That(clasp.transform.localToWorldMatrix, Is.EqualTo(before));
                    Assert.That(Fitter.FitVersions, Has.Count.EqualTo(1));
                    Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(Fitter.FitVersions[0].Mesh));
                }
                int asked = 0;
                var version = window.Bake(_ => { asked++; return true; });
                Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
                generatedIds.Add(version.MeshGuid);
                Assert.That(asked, Is.EqualTo(revision ? 1 : 0));
                Assert.That(Fitter.HistoryProblem, Is.Null);
                Assert.That(Vector3.Distance(clasp.transform.position, expected), Is.LessThan(.00005f));
                Assert.That(Fitter.OriginalSetup.Clasp.LocalPosition, Is.EqualTo(original));
                Undo.PerformUndo();
                Assert.That(clasp.transform.localToWorldMatrix, Is.EqualTo(before));
                Undo.PerformRedo();
                Assert.That(Vector3.Distance(clasp.transform.position, expected), Is.LessThan(.00005f));
            }
            // An animator on the necklace itself does not make it an avatar.
            first.AddComponent<Animator>();
            Assert.That(window.SwitchToFit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            CheckPosition(clasp.transform.position, original - .008f * Vector3.up);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            CheckPosition(clasp.transform.position, original);
        }

        [Test]
        public void PassingPreviewBecomesAStandaloneMeshOnlyOnTheChosenInstance()
        {
            var preview = Fitter.PreviewAutomaticFit();
            Assert.That(preview.Clearance.Passes, Is.True, preview.Clearance.Label);
            var before = source.vertices;
            var materials = first.GetComponent<MeshRenderer>().sharedMaterials;
            int components = scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Component>(true).Length);

            window.ContinueSetup();
            var version = Bake();
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            var filter = first.GetComponent<MeshFilter>();
            var baked = filter.sharedMesh;
            Assert.That(baked, Is.Not.EqualTo(source));
            Assert.That(AssetDatabase.IsMainAsset(baked), Is.True);
            Assert.That(AssetDatabase.GetAssetPath(baked), Does.EndWith(".asset"));
            Assert.That(new SerializedObject(filter).FindProperty("m_Mesh").prefabOverride, Is.True);
            Assert.That(baked.triangles, Is.EqualTo(source.triangles));
            Assert.That(baked.uv, Is.EqualTo(source.uv));
            Assert.That(first.GetComponent<MeshRenderer>().sharedMaterials, Is.EqualTo(materials));
            var positions = baked.vertices.Select(first.transform.TransformPoint).ToArray();
            for (int i = 0; i < preview.Vertices.Count; i++)
                Assert.That(Vector3.Distance(preview.Vertices[i], positions[preview.SourceIndices[i]]),
                    Is.LessThanOrEqualTo(.0001f));
            Assert.That((positions.Min(v => v.y) + .5) * 1000, Is.GreaterThanOrEqualTo(preview.RequestedClearanceMm));
            Assert.That(version.MeasuredClearanceMm, Is.EqualTo((positions.Min(v => v.y) + .5) * 1000).Within(.00001));
            Assert.That(positions.Where((v, i) => Vector3.Distance(v, first.transform.TransformPoint(before[i])) > .0001f),
                Is.Not.Empty, "Check a real deformation.");
            for (int i = 0; i < positions.Length; i++)
            for (int j = i - i % 8; j < i; j++)
            {
                var originalWidth = first.transform.TransformVector(before[i] - before[j]).magnitude;
                Assert.That(Vector3.Distance(positions[i], positions[j]), Is.EqualTo(originalWidth).Within(.0001f));
            }
            Assert.That(source.vertices, Is.EqualTo(before));
            Assert.That(prefab.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(second.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Component>(true).Length),
                Is.EqualTo(components));
            window.Select(second);
            Assert.That(Fitter.FitVersions, Is.Empty);
        }

        [Test]
        public void SecondBakeUndoesAsOneChangeAndBothVersionsRetainTheirOwnChoicesAfterReopening()
        {
            Fitter.SetLiftSpan(CordLandmark.LeftShoulder, LiftSpan.Narrow);
            window.CommitShoulderLift(CordLandmark.LeftShoulder, 30);
            Assert.That(Fitter.PreviewEditedFit().Clearance.Passes, Is.True);
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.BakeProblem, Does.Contain("doubles back"));
            Assert.That(Fitter.FitVersions, Is.Empty);

            Fitter.SetCordClearance(2);
            Fitter.SetFrontDrop(12.5f);
            Fitter.SetClaspClearance(-.5f);
            Fitter.SetPendantClearance(1);
            var shirt = support.GetComponent<MeshFilter>().sharedMesh;
            shirt.vertices = shirt.vertices.Concat(new[] {
                new Vector3(2, -.1f, 0), new Vector3(2, -.1f, 1), new Vector3(3, -.1f, 0)
            }).ToArray();
            shirt.triangles = shirt.triangles.Concat(new[] { 4, 5, 6 }).ToArray();
            EditorUtility.SetDirty(shirt);
            AssetDatabase.SaveAssetIfDirty(shirt);
            Fitter.UseOnlySurfacePiece(0, 0);
            var guide = Vector3.Lerp(Fitter.CordPath[6], Fitter.CordPath[7], .4f);
            Fitter.AddGuide(guide);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            window.CommitShoulderLift(CordLandmark.LeftShoulder, 8);
            Assert.That(Fitter.PreviewEditedFit().PathFindings.Any(f => f.Kind == CordPathIssue.Kink), Is.True);
            var filter = first.GetComponent<MeshFilter>();
            var initialScale = first.transform.localScale;
            var one = Bake();
            Assert.That(one, Is.Not.Null, Fitter.LastBakeError);
            var firstMesh = filter.sharedMesh;
            first.transform.localScale = Vector3.one;
            PrefabUtility.RecordPrefabInstancePropertyModifications(first.transform);
            Fitter.SetCordClearance(3);
            Fitter.SetFrontDrop(-2.5f);
            Fitter.SetClaspClearance(null);
            Fitter.SetPendantClearance(null);
            Fitter.IncludeWholeSurface(0);
            window.CommitShoulderLift(CordLandmark.RightShoulder, 1.3f);
            Fitter.SetLiftSpan(CordLandmark.RightShoulder, LiftSpan.Spread);
            var edited = Fitter.PreviewEditedFit();
            var two = Bake();
            Assert.That(two, Is.Not.Null, Fitter.LastBakeError);
            var secondMesh = filter.sharedMesh;
            Assert.That(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(firstMesh)),
                Is.Not.EqualTo(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(secondMesh))));
            Undo.PerformUndo();
            Assert.That(filter.sharedMesh, Is.EqualTo(firstMesh));
            Assert.That(new SerializedObject(filter).FindProperty("m_Mesh").prefabOverride, Is.True);
            Assert.That(Fitter.RequestedClearanceMm, Is.EqualTo(3));
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            Undo.PerformRedo();
            Assert.That(filter.sharedMesh, Is.EqualTo(secondMesh));
            Assert.That(new SerializedObject(filter).FindProperty("m_Mesh").prefabOverride, Is.True);

            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            var id = GlobalObjectId.GetGlobalObjectIdSlow(first);
            Object.DestroyImmediate(window);
            var path = scene.path;
            CloseScene();
            var historyPath = FixtureHistories().Single();
            Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(historyPath));
            AssetDatabase.ImportAsset(historyPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(source), ImportAssetOptions.ForceUpdate);
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select((GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id));
            var reopened = Fitter.CordRenderer.GetComponent<MeshFilter>();
            Assert.That(reopened.sharedMesh, Is.EqualTo(secondMesh));
            Assert.That(new SerializedObject(reopened).FindProperty("m_Mesh").prefabOverride, Is.True);
            var positions = reopened.sharedMesh.vertices.Select(reopened.transform.TransformPoint).ToArray();
            for (int i = 0; i < edited.Vertices.Count; i++)
                Assert.That(Vector3.Distance(positions[edited.SourceIndices[i]], edited.Vertices[i]),
                    Is.LessThanOrEqualTo(.0001f));
            Assert.That((positions.Min(v => v.y) + .5) * 1000, Is.GreaterThanOrEqualTo(edited.RequestedClearanceMm));
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(source));
            Assert.That(Fitter.OriginalSetup.LocalScale, Is.EqualTo(initialScale));
            Assert.That(Fitter.OriginalSetup.MeshOverride, Is.False);
            Assert.That(Fitter.FitVersions.Select(v => v.Mesh), Is.EqualTo(new[] { firstMesh, secondMesh }));
            Assert.That(Fitter.FitVersions.Select(v => v.RequestedClearanceMm), Is.EqualTo(new[] { 2, 3 }));
            Assert.That(Fitter.FitVersions.Select(v => v.FrontDropMm), Is.EqualTo(new[] { 12.5f, -2.5f }));
            Assert.That(Fitter.FitVersions.Select(v => v.LeftShoulderLiftMm), Is.EqualTo(new[] { 8f, 8f }));
            Assert.That(Fitter.FitVersions.Select(v => v.LeftShoulderSpan), Is.EqualTo(new[] { LiftSpan.Narrow, LiftSpan.Narrow }));
            Assert.That(Fitter.FitVersions.Select(v => v.RightShoulderSpan), Is.EqualTo(new[] { LiftSpan.Local, LiftSpan.Spread }));
            Assert.That(Fitter.FitVersions.Select(v => v.RightShoulderLiftMm), Is.EqualTo(new[] { 0f, 1.3f }));
            Assert.That(Fitter.FitVersions[0].SurfaceObjects.Single().name, Is.EqualTo("Shirt"));
            Assert.That(Fitter.FitVersions[1].Roles, Is.EqualTo(new[] { PieceRole.Cord }));
            Assert.That(Fitter.FitVersions[1].Landmarks.Count, Is.EqualTo(4));

            Assert.That(window.SwitchToFit(Fitter.FitVersions[0]), Is.True, Fitter.HistoryProblem);
            Assert.That(reopened.sharedMesh, Is.EqualTo(firstMesh));
            Assert.That(reopened.transform.localScale, Is.EqualTo(initialScale));
            var selection = Fitter.CaptureFittingSurface().Selections.Single();
            Assert.That(selection.Source.name, Is.EqualTo("Shirt"));
            Assert.That(selection.Pieces.Select(p => p.Included), Is.EqualTo(new[] { true, false }));
            CheckPosition(reopened.transform.TransformPoint(Fitter.FitVersions[0].Guides.Single()), guide);
            Assert.That(Fitter.CordPath.Any(p => Vector3.Distance(p, guide) < .0001f), Is.True);
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(12.5f));
            Assert.That(Fitter.ClaspClearanceOverrideMm, Is.EqualTo(-.5f));
            Assert.That(Fitter.PendantClearanceOverrideMm, Is.EqualTo(1));
            Assert.That(Fitter.RequestedClearanceMm, Is.EqualTo(2));
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.Zero);
            Assert.That(Fitter.ShoulderSpan(CordLandmark.LeftShoulder), Is.EqualTo(LiftSpan.Narrow));
            Assert.That(Fitter.PreviewEditedFit().Clearance.Passes, Is.True);
            Assert.That(window.SwitchToFit(Fitter.FitVersions[1]), Is.True, Fitter.HistoryProblem);
            Assert.That(reopened.sharedMesh, Is.EqualTo(secondMesh));
            Assert.That(reopened.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(Fitter.FrontDropMm, Is.EqualTo(-2.5f));
            Assert.That(Fitter.CaptureFittingSurface().Selections.Single().Pieces.Select(p => p.Included),
                Is.EqualTo(new[] { true, true }));
            Assert.That(Fitter.ClaspClearanceOverrideMm, Is.Null);
            Assert.That(Fitter.PendantClearanceOverrideMm, Is.Null);
            Assert.That(Fitter.RequestedClearanceMm, Is.EqualTo(3));
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.RightShoulder), Is.EqualTo(1.3f));
            Assert.That(Fitter.ShoulderSpan(CordLandmark.RightShoulder), Is.EqualTo(LiftSpan.Spread));
        }


        [Test]
        public void UnconfirmedPathFailedClearanceOrUnrecoverableSourceLeavesNoFilesOrAssignments()
        {
            var filter = first.GetComponent<MeshFilter>();
            Fitter.Mark(CordLandmark.Front, Fitter.CordPath[0]);
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.BakeProblem, Does.Contain("onfirm"));
            ExpectNoOverride();
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            first.transform.localScale = Vector3.one;
            var shirt = support.GetComponent<MeshFilter>().sharedMesh;
            shirt.triangles = new[] { 0, 1, 2 };
            shirt.vertices = new[]
            {
                new Vector3(.002f, -.00204f, .07f), new Vector3(.002f, -.00204f, .09f),
                new Vector3(.003f, -.003f, .08f)
            };
            Assert.That(Fitter.PreviewAutomaticFit().Clearance.MeasuredMm, Is.EqualTo(.96).Within(.0001));
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.BakeProblem, Does.Contain("0.96"));
            Assert.That(filter.sharedMesh, Is.EqualTo(source));

            var existingFiles = AssetDatabase.GetAllAssetPaths();
            var transient = Object.Instantiate(source);
            try
            {
                filter.sharedMesh = transient;
                Fitter.SetCordClearance(.5f);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                Assert.That(Bake(), Is.Null);
                Assert.That(Fitter.BakeProblem, Does.Contain("original"));
                ExpectNoOverride();
                Assert.That(filter.sharedMesh, Is.EqualTo(transient));
                Assert.That(Fitter.OriginalSetup, Is.Null);
                Assert.That(AssetDatabase.GetAllAssetPaths().Except(existingFiles)
                    .Where(path => path.EndsWith(".asset")), Is.Empty);
            }
            finally { Object.DestroyImmediate(transient); }
        }

        [TestCase(SkinQuality.Auto)]
        [TestCase(SkinQuality.Bone1)]
        public void ActiveShapeAndPosedBonesAreAppliedOnceAndRemainEditable(SkinQuality quality)
        {
            var skinned = new GameObject("Custom cord").AddComponent<SkinnedMeshRenderer>();
            var bone = new GameObject("Support").transform;
            bone.SetParent(skinned.transform, false);
            skinned.quality = quality;
            bool oneBone = quality == SkinQuality.Bone1 || QualitySettings.skinWeights == SkinWeights.OneBone;
            bone.localRotation = oneBone ? Quaternion.Euler(60, 40, 0) : Quaternion.Euler(2, 4, 0);
            skinned.transform.localScale = new Vector3(1.15f, .9f, 1.1f);
            var mesh = Object.Instantiate(source);
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight
            {
                boneIndex0 = 0, weight0 = .6f, boneIndex1 = 1, weight1 = .4f
            }, mesh.vertexCount).ToArray();
            var deltas = Enumerable.Repeat(Vector3.up * .012f, source.vertexCount).ToArray();
            mesh.AddBlendShapeFrame("Lift", 50, deltas, null, null);
            mesh.AddBlendShapeFrame("Lift", 100, deltas.Select(v => 2 * v).ToArray(), null, null);
            AssetDatabase.CreateAsset(mesh, folder + "/Skinned.asset");
            skinned.sharedMesh = mesh;
            skinned.bones = new[] { skinned.transform, bone };
            skinned.rootBone = skinned.transform;
            skinned.SetBlendShapeWeight(0, 35);
            var initial = new Mesh();
            skinned.BakeMesh(initial, true);
            initial.RecalculateBounds();
            var originalBounds = initial.bounds;
            skinned.localBounds = originalBounds;
            Object.DestroyImmediate(initial);
            var model = PrefabUtility.SaveAsPrefabAsset(skinned.gameObject, folder + "/Skinned.prefab");
            Object.DestroyImmediate(skinned.gameObject);
            skinned = ((GameObject)PrefabUtility.InstantiatePrefab(model)).GetComponent<SkinnedMeshRenderer>();
            bone = skinned.bones[1];
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(skinned.gameObject);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetShoulderLift(CordLandmark.RightShoulder, 12);
            var fit = Fitter.PreviewEditedFit();
            var camera = new GameObject("Detail camera").AddComponent<Camera>();
            camera.orthographic = true;
            camera.aspect = 1;
            camera.orthographicSize = .0005f;
            camera.transform.position = fit.Vertices.OrderByDescending(point => point.y).First() - Vector3.forward;
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            Assert.That(GeometryUtility.TestPlanesAABB(planes, skinned.bounds), Is.False, $"Camera {camera.transform.position:F6}, bounds {skinned.bounds}");
            var before = mesh.vertices.Select(v => skinned.transform.TransformPoint(
                oneBone ? v : .6f * v + .4f * (bone.localRotation * v))).ToArray();
            // The fit moves the bone along with the cord.
            var turn = bone.localRotation;
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            var baked = skinned.sharedMesh;
            bool OverridesBounds() => new SerializedObject(skinned).FindProperty("m_AABB").prefabOverride;
            Assert.That(GeometryUtility.TestPlanesAABB(planes, skinned.bounds), Is.True);
            Assert.That(OverridesBounds(), Is.True);
            Undo.PerformUndo();
            Assert.That(skinned.sharedMesh, Is.EqualTo(mesh));
            Assert.That(skinned.localBounds, Is.EqualTo(originalBounds));
            Assert.That(OverridesBounds(), Is.False);
            Undo.PerformRedo();
            Assert.That(skinned.sharedMesh, Is.EqualTo(baked));
            Assert.That(OverridesBounds(), Is.True);
            Assert.That(Fitter.OriginalSetup.BlendShapeWeights, Is.EqualTo(new[] { 35f }));
            Assert.That(skinned.GetBlendShapeWeight(0), Is.EqualTo(35));
            Assert.That(baked, Is.Not.EqualTo(mesh));
            Assert.That(baked.boneWeights, Is.EqualTo(mesh.boneWeights));
            Assert.That(baked.GetBlendShapeName(0), Is.EqualTo("Lift"));
            Assert.That(baked.GetBlendShapeFrameCount(0), Is.EqualTo(2));
            Assert.That(baked.GetBlendShapeFrameWeight(0, 0), Is.EqualTo(50));
            for (int i = 0; i < mesh.GetBlendShapeFrameCount(0); i++)
            {
                var expected = new Vector3[mesh.vertexCount];
                var frame = new Vector3[baked.vertexCount];
                mesh.GetBlendShapeFrameVertices(0, i, expected, null, null);
                baked.GetBlendShapeFrameVertices(0, i, frame, null, null);
                Assert.That(frame, Is.EqualTo(expected));
                Assert.That(baked.GetBlendShapeFrameWeight(0, i), Is.EqualTo(mesh.GetBlendShapeFrameWeight(0, i)));
            }
            var pose = new Mesh();
            try
            {
                skinned.BakeMesh(pose, true);
                var positions = pose.vertices.Select(skinned.transform.TransformPoint).ToArray();
                Assert.That(positions.All(skinned.bounds.Contains), Is.True);
                for (int i = 0; i < fit.Vertices.Count; i++)
                    Assert.That(Vector3.Distance(positions[fit.SourceIndices[i]], fit.Vertices[i]),
                        Is.LessThanOrEqualTo(.0001f));
                for (int i = 0; i < positions.Length; i++)
                for (int j = i - i % 8; j < i; j++)
                    Assert.That(Vector3.Distance(positions[i], positions[j]),
                        Is.EqualTo(Vector3.Distance(before[i], before[j])).Within(.0001f));
                skinned.SetBlendShapeWeight(0, 85);
                skinned.BakeMesh(pose, true);
                Assert.That(skinned.transform.TransformPoint(pose.vertices[0]).y - positions[0].y,
                    Is.EqualTo(.0108f).Within(.0001f));
                Object.DestroyImmediate(window);
                window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
                window.Select(skinned.gameObject);
                Fitter.AddFittingSurface(support);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
                var original = Fitter.Pieces.Single();
                var vertices = mesh.vertices;
                for (int i = 0; i < original.Vertices.Count; i++)
                {
                    var local = vertices[original.SourceIndices[i]] + Vector3.up * .0204f;
                    var adjusted = oneBone ? local : .6f * local + .4f * (turn * local);
                    Assert.That(Vector3.Distance(original.Vertices[i], adjusted), Is.LessThanOrEqualTo(.0001f));
                }
                Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
                Assert.That(Fitter.FitVersions.Select(v => v.Setup.BlendShapeWeights[0]), Is.EqualTo(new[] { 35f, 85f }));
                if (quality == SkinQuality.Auto)
                {
                    var larger = skinned.localBounds;
                    larger.Expand(.05f);
                    skinned.localBounds = larger;
                    Assert.That(window.Bake(_ => false), Is.Null);
                    Assert.That(Fitter.HistoryConflicts, Does.Contain("Cord bounds"));
                    Assert.That(skinned.localBounds, Is.EqualTo(larger));
                }
            }
            finally { Object.DestroyImmediate(pose); }
        }

        [Test]
        public void ExistingMeshAndTransformOverridesSurviveTheFirstBakeAndLossOfItsFile()
        {
            var replacement = Object.Instantiate(source);
            AssetDatabase.CreateAsset(replacement, folder + "/Creator.asset");
            var owner = first.GetComponent<MeshFilter>();
            owner.sharedMesh = replacement;
            PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var version = Bake();
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(replacement));
            Assert.That(Fitter.OriginalSetup.MeshOverride, Is.True);
            Assert.That(window.RestoreOriginal(), Is.True, Fitter.HistoryProblem);
            Assert.That(owner.sharedMesh, Is.SameAs(replacement));
            Assert.That(new SerializedObject(owner).FindProperty("m_Mesh").prefabOverride, Is.True);
            Undo.PerformUndo();
            Assert.That(owner.sharedMesh, Is.SameAs(version.Mesh));
            Assert.That(Fitter.OriginalSetup.TransformOverrides, Does.Contain("m_LocalScale.x"));
            Undo.PerformUndo();
            Assert.That(owner.sharedMesh, Is.EqualTo(replacement));
            Assert.That(new SerializedObject(owner).FindProperty("m_Mesh").prefabOverride, Is.True);
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(version.Mesh)), Is.True);
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(replacement));
            Assert.That(Fitter.FitVersions.Single().MeshGuid, Is.Not.Empty);
            var newFit = Bake();
            Assert.That(newFit, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(newFit.Mesh)), Is.True);
            window.Select(second);
            window.Select(first);
            Assert.That(Fitter.PathConfirmed, Is.False);
            Assert.That(Fitter.OriginalSetup.Mesh, Is.EqualTo(replacement));
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RestoreChecksForChangedOverridesEvenWhenTheirValuesMatch(bool originallyExplicit)
        {
            const string axis = "m_LocalScale.z";
            bool Explicit() => new SerializedObject(first.transform).FindProperty(axis).prefabOverride;
            void PinAxis()
            {
                var changes = PrefabUtility.GetPropertyModifications(first);
                PrefabUtility.SetPropertyModifications(first, changes.Append(new PropertyModification
                {
                    target = prefab.transform, propertyPath = axis, value = "1"
                }).ToArray());
            }

            if (originallyExplicit) PinAxis();
            Assert.That(Explicit(), Is.EqualTo(originallyExplicit));
            var fit = Bake();
            Assert.That(fit, Is.Not.Null, Fitter.LastBakeError);
            if (originallyExplicit)
                PrefabUtility.RevertPropertyOverride(new SerializedObject(first.transform).FindProperty(axis),
                    InteractionMode.AutomatedAction);
            else PinAxis();
            Assert.That(Explicit(), Is.EqualTo(!originallyExplicit));
            Assert.That(first.transform.localScale.z, Is.EqualTo(1));
            Assert.That(window.SwitchToFit(fit), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("override"));
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Explicit(), Is.EqualTo(!originallyExplicit));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(Explicit(), Is.EqualTo(originallyExplicit));
            Undo.PerformUndo();
            Assert.That(Explicit(), Is.EqualTo(!originallyExplicit));
            Undo.PerformRedo();
            Assert.That(Explicit(), Is.EqualTo(originallyExplicit));
        }

        [Test]
        public void RestoreKeepsInheritedAxesWhenThePrefabChangesAfterBake()
        {
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            string path = AssetDatabase.GetAssetPath(prefab);
            using (var contents = new PrefabUtility.EditPrefabContentsScope(path))
                contents.prefabContentsRoot.transform.localScale = new Vector3(2, 2, 1.25f);
            var expected = new Vector3(1.1f, .95f, 1.25f);
            Assert.That(first.transform.localScale, Is.EqualTo(expected));
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("scale"));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(first.transform.localScale, Is.EqualTo(expected));
            Assert.That(new SerializedObject(first.transform).FindProperty("m_LocalScale.z").prefabOverride, Is.False);
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(source));
        }

        [Test]
        public void RestoreProtectsLaterEditsAndKeepsBothInstanceHistoriesThroughUndo()
        {
            var filter = first.GetComponent<MeshFilter>();
            var renderer = first.GetComponent<MeshRenderer>();
            var scale = first.transform.localScale;
            var firstFit = Bake();
            Assert.That(firstFit, Is.Not.Null, Fitter.LastBakeError);
            window.Select(second);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetCordClearance(3);
            var secondFit = Bake();
            Assert.That(secondFit, Is.Not.Null, Fitter.LastBakeError);
            window.Select(first);
            Assert.That(window.SwitchToFit(secondFit), Is.False);
            renderer.sortingOrder = 5;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            first.transform.localScale = Vector3.one;
            PrefabUtility.RecordPrefabInstancePropertyModifications(first.transform);
            bool MeshOverride() => new SerializedObject(filter).FindProperty("m_Mesh").prefabOverride;
            Assert.That(window.RestoreOriginal(), Is.False);
            Assert.That(Fitter.HistoryProblem, Does.Contain("scale"));
            Assert.That(filter.sharedMesh, Is.EqualTo(firstFit.Mesh));
            Assert.That(first.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(window.RestoreOriginal(overwriteEdits: true), Is.True, Fitter.HistoryProblem);
            Assert.That(filter.sharedMesh, Is.EqualTo(source));
            Assert.That(first.transform.localScale, Is.EqualTo(scale));
            Assert.That(MeshOverride(), Is.False);
            Assert.That(renderer.sortingOrder, Is.EqualTo(5));
            Assert.That(Fitter.FitVersions.Single().Mesh, Is.EqualTo(firstFit.Mesh));
            Undo.PerformUndo();
            Assert.That(filter.sharedMesh, Is.EqualTo(firstFit.Mesh));
            Assert.That(first.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(MeshOverride(), Is.True);
            Undo.PerformRedo();
            Assert.That(filter.sharedMesh, Is.EqualTo(source));
            Assert.That(MeshOverride(), Is.False);
            Assert.That(window.SwitchToFit(firstFit), Is.True, Fitter.HistoryProblem);
            window.Select(second);
            Assert.That(second.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(secondFit.Mesh));
            Assert.That(Fitter.FitVersions.Single().Mesh, Is.EqualTo(secondFit.Mesh));
            Assert.That(Fitter.RequestedClearanceMm, Is.EqualTo(3));
        }

        [Test]
        public void AnUnsavedFittingSurfaceExplainsHowToPreserveTheChoice()
        {
            var unsaved = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.MoveGameObjectToScene(support, unsaved);
                Assert.That(Bake(), Is.Null);
                Assert.That(Fitter.BakeProblem, Does.Contain("Save").And.Contain("scene"));
                ExpectNoOverride();
                Assert.That(Fitter.OriginalSetup, Is.Null);
                Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            }
            finally { EditorSceneManager.CloseScene(unsaved, true); }
        }

        [Test]
        public void CollapsedScaleCannotProduceAnEditableCord()
        {
            first.transform.localScale = new Vector3(1, 0, 1);
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.BakeProblem, Does.Contain("scale"));
            ExpectNoOverride();
            Assert.That(first.GetComponent<MeshFilter>().sharedMesh, Is.EqualTo(source));
            Assert.That(Fitter.FitVersions, Is.Empty);
        }

        [Test]
        public void EachRendererInTheAssemblyKeepsItsOwnSource()
        {
            var root = new GameObject("Two alternative cords");
            var alternate = CordPathTests.PlainLoop(64);
            AssetDatabase.CreateAsset(alternate, folder + "/Alternate.asset");
            var filter = second.GetComponent<MeshFilter>();
            filter.sharedMesh = alternate;
            PrefabUtility.RecordPrefabInstancePropertyModifications(filter);
            first.transform.SetParent(root.transform);
            second.transform.SetParent(root.transform);
            second.transform.localPosition = Vector3.right;
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(root);
            Fitter.AddFittingSurface(support);
            void ChooseCord(GameObject chosen, GameObject ignored)
            {
                int IndexOf(GameObject obj) => Fitter.Pieces.ToList().FindIndex(piece => piece.Renderer.gameObject == obj);
                Fitter.SelectPiece(IndexOf(ignored));
                Fitter.AssignRole(PieceRole.Ignore);
                Fitter.SelectPiece(IndexOf(chosen));
                Fitter.AssignRole(PieceRole.Cord);
                Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            }

            ChooseCord(second, first);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(root);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(1));
            Assert.That(window.SwitchToFit(Fitter.FitVersions.Single()), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.CordRenderer.gameObject, Is.SameAs(second));
            Assert.That(window.Refit(Fitter.FitVersions.Single()), Is.True, Fitter.HistoryProblem);
            Assert.That(Fitter.CordRenderer.gameObject, Is.SameAs(second));
            Assert.That(Fitter.PathConfirmed, Is.True, Fitter.PathProblem);
            Assert.That(Fitter.Pieces.Single(p => p.Renderer.gameObject == first).Role, Is.EqualTo(PieceRole.Ignore));
            ChooseCord(first, second);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Object.DestroyImmediate(window);
            window = ScriptableObject.CreateInstance<NecklaceFitterWindow>();
            window.Select(root);
            Fitter.AddFittingSurface(support);
            ChooseCord(second, first);
            Assert.That(Bake(), Is.Not.Null, Fitter.LastBakeError);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(2));
            ChooseCord(first, second);
            Assert.That(Fitter.FitVersions.Count, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TwoBakesKeepTheModelAndAssemblyOverridesIndependent(bool nested)
        {
            var path = folder + "/Loop.obj";
            var indices = source.triangles;
            File.WriteAllLines(path, source.vertices
                .Select(v => System.FormattableString.Invariant($"v {v.x:R} {v.y:R} {v.z:R}"))
                .Concat(Enumerable.Range(0, indices.Length / 3).Select(i =>
                    $"f {indices[i * 3] + 1} {indices[i * 3 + 1] + 1} {indices[i * 3 + 2] + 1}")));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var inherited = model.GetComponentInChildren<MeshFilter>().sharedMesh;
            var assembly = model;
            if (nested)
            {
                var root = new GameObject("Necklace assembly");
                var child = (GameObject)PrefabUtility.InstantiatePrefab(model);
                child.transform.SetParent(root.transform);
                child.transform.localPosition = Vector3.up * .008f;
                PrefabUtility.RecordPrefabInstancePropertyModifications(child.transform);
                assembly = PrefabUtility.SaveAsPrefabAsset(root, folder + "/Nested.prefab");
                Object.DestroyImmediate(root);
            }
            var selected = (GameObject)PrefabUtility.InstantiatePrefab(assembly);
            var other = (GameObject)PrefabUtility.InstantiatePrefab(assembly);
            var owner = selected.GetComponentInChildren<MeshFilter>();
            var renderer = owner.GetComponent<MeshRenderer>();
            selected.transform.localScale = new Vector3(1.2f, .95f, 1);
            renderer.sortingOrder = 37;
            PrefabUtility.RecordPrefabInstancePropertyModifications(selected.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            window.Select(selected);
            Fitter.AddFittingSurface(support);
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            var one = Bake();
            Assert.That(one, Is.Not.Null, Fitter.LastBakeError);
            var original = Fitter.OriginalSetup;
            Assert.That(original.RootScale, Is.EqualTo(selected.transform.localScale));
            Assert.That(original.Overrides.Any(o => o.Target == selected.transform &&
                o.Path == "m_LocalScale.x" && o.Value == "1.2"), Is.True);
            Assert.That(original.Overrides.Any(o => o.Target == renderer &&
                o.Path == "m_SortingOrder" && o.Value == "37"), Is.True);
            bool HasOverride() => new SerializedObject(owner).FindProperty("m_Mesh").prefabOverride;
            Assert.That(HasOverride(), Is.True);
            Undo.PerformUndo();
            Assert.That(HasOverride(), Is.False);
            Assert.That(owner.sharedMesh, Is.EqualTo(inherited));
            Undo.PerformRedo();
            Assert.That(owner.sharedMesh, Is.EqualTo(one.Mesh));
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, .5f);
            var two = Bake();
            Assert.That(two, Is.Not.Null, Fitter.LastBakeError);
            Assert.That(two.MeshGuid, Is.Not.EqualTo(one.MeshGuid));
            Undo.PerformUndo();
            Assert.That(owner.sharedMesh, Is.EqualTo(one.Mesh));
            Assert.That(HasOverride(), Is.True);
            Undo.PerformRedo();
            Assert.That(owner.sharedMesh, Is.EqualTo(two.Mesh));
            Assert.That(HasOverride(), Is.True);
            Assert.That(renderer.sortingOrder, Is.EqualTo(37));
            Assert.That(selected.transform.localScale.x, Is.EqualTo(1.2f));
            if (nested) Assert.That(selected.transform.GetChild(0).localPosition.y, Is.EqualTo(.008f));
            Assert.That(other.GetComponentInChildren<MeshFilter>().sharedMesh, Is.EqualTo(inherited));
            Assert.That(assembly.GetComponentInChildren<MeshFilter>().sharedMesh, Is.EqualTo(inherited));
            Assert.That(model.GetComponentInChildren<MeshFilter>().sharedMesh, Is.EqualTo(inherited));
        }

        [Test]
        public void AFailedSavedShapeCheckRollsBackTheAssignmentAndKeepsThePreviousUndo()
        {
            var owner = first.GetComponent<MeshFilter>();
            // The high local origin gives the base mesh 0.24 mm steps in
            // height. The world-space preview is near zero and remains precise.
            source.vertices = source.vertices.Select(v => v + Vector3.up * 2048).ToArray();
            first.transform.localScale = Vector3.one;
            first.transform.position = Vector3.down * 2048;
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 3.7f);
            var before = AssetDatabase.GetAllAssetPaths();
            Assert.That(Fitter.BakeProblem, Does.Contain("thickness"));
            Assert.That(Bake(), Is.Null);
            Assert.That(Fitter.LastBakeError, Does.Contain("thickness"));
            Assert.That(owner.sharedMesh, Is.EqualTo(source));
            Assert.That(new SerializedObject(owner).FindProperty("m_Mesh").prefabOverride, Is.False);
            Assert.That(Fitter.FitVersions, Is.Empty);
            Assert.That(AssetDatabase.GetAllAssetPaths().Except(before).Where(path => path.EndsWith(".asset")), Is.Empty);
            Undo.PerformUndo();
            Assert.That(Fitter.ShoulderLiftMm(CordLandmark.LeftShoulder), Is.Zero);
            Fitter.SetShoulderLift(CordLandmark.LeftShoulder, 3.7f);
            var version = window.BakeAnyway(review => review.Failures.Any(f => f.Contains("thickness")));
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            generatedIds.Add(version.MeshGuid);
            Assert.That(version.Failures, Has.Some.Contains("thickness"));
        }

        [Test]
        public void AShoulderLiftCarriesTheShadingFrameAcrossASplitUvSeam()
        {
            first.transform.localScale = Vector3.one;
            int count = source.vertexCount;
            var vertices = source.vertices;
            var uv = source.uv;
            var triangles = source.triangles;
            // Duplicate the first ring for the closing strip's second UV island.
            source.vertices = vertices.Concat(vertices.Take(8)).ToArray();
            source.uv = uv.Concat(uv.Take(8).Select(v => v + Vector2.right)).ToArray();
            for (int i = triangles.Length - 48; i < triangles.Length; i++)
                if (triangles[i] < 8) triangles[i] += count;
            source.triangles = triangles;
            var normals = new Vector3[source.vertexCount];
            var tangents = new Vector4[source.vertexCount];
            for (int i = 0; i < normals.Length; i++)
            {
                var orientation = Quaternion.AngleAxis((i % count / 8) * 3.75f, Vector3.up);
                normals[i] = orientation * Quaternion.AngleAxis(-45 * (i % 8), Vector3.right) * Vector3.forward;
                var tangent = orientation * Vector3.right;
                tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, -1);
            }
            source.normals = normals;
            source.tangents = tangents;
            Assert.That(Fitter.ConfirmPath(), Is.True, Fitter.PathProblem);
            Fitter.SetShoulderLift(CordLandmark.RightShoulder, 12);
            var version = Bake();
            Assert.That(version, Is.Not.Null, Fitter.LastBakeError);
            var positions = version.Mesh.vertices;
            var fittedNormals = version.Mesh.normals;
            var fittedTangents = version.Mesh.tangents;
            for (int i = 0; i < positions.Length; i += 8)
            {
                var radial = (positions[i] - positions[i + 4]).normalized;
                var up = (positions[i + 2] - positions[i + 6]).normalized;
                var along = Vector3.Cross(up, radial).normalized;
                Assert.That(Vector3.Distance(fittedNormals[i], radial), Is.LessThan(.0001f));
                Assert.That(Vector3.Distance(fittedTangents[i], along), Is.LessThan(.0001f));
                Assert.That(fittedTangents[i].w, Is.EqualTo(-1));
            }
            Assert.That(version.Mesh.uv, Is.EqualTo(source.uv));
            Assert.That(source.normals, Is.EqualTo(normals));
            Assert.That(source.tangents, Is.EqualTo(tangents));
        }
    }
}
