using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static Jabulba.AvatarAccessoryFitter.NecklaceHistory;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        NecklaceHistory SelectedHistory
        {
            get
            {
                if (Building) return cord ? Histories.GetValueOrDefault(cord) : null;
                var selected = For(cord);
                if (selected || Histories.Count != 1) return selected;
                // Discovery can suggest a larger, previously ignored strand or
                // just the pendant if a fitted mesh has since been deleted.
                // Only an unambiguous record for this root can replace a guess.
                var saved = Histories.Values.Single();
                return !confirmed && saved && Same(saved.rootId, Id(necklace)) ? saved : null;
            }
        }
        public CordSetup OriginalSetup => SelectedHistory?.original;
        public IReadOnlyList<FitVersion> FitVersions =>
            (IReadOnlyList<FitVersion>)SelectedHistory?.versions ?? Array.Empty<FitVersion>();

        /// <summary>The fit the necklace is wearing in the scene, or null while it has its original mesh.</summary>
        internal FitVersion BakedVersion => cord && SharedMesh(cord) is Mesh worn && worn
            ? FitVersions.FirstOrDefault(version => version.Mesh == worn) : null;

        /// <summary>Does the preview match the saved upload choices or the permanent fit in the scene?</summary>
        internal bool Wears(CordFitPreview fit)
        {
            if (BakedVersion == null && Planned != null) return Plans();
            // Fitting again after a bake can settle slightly differently. Allow a hundredth of the size of the loop.
            float limit = Vector3.Distance(fit.Front, fit.Path[fit.LandmarkSection(CordLandmark.Back)]) * .01f;
            var worn = PosedVertices(cord);
            var world = cord.transform.localToWorldMatrix;
            for (int i = 0; i < fit.Vertices.Count; i++)
                if ((world.MultiplyPoint3x4(worn[fit.SourceIndices[i]]) - fit.Vertices[i]).sqrMagnitude > limit * limit) return false;
            return true;
        }

        /// <summary>Changes whenever the user decides something that shapes the fit.</summary>
        internal Hash128 Choices
        {
            get
            {
                var choices = new Hash128();
                foreach (float value in new[] { requestedClearanceMm, claspClearanceMm, pendantClearanceMm, frontDropMm, drapeWidthMm,
                    horizontalShiftMm, rightShoulderLiftMm, leftShoulderLiftMm, fur, pendantFur }) choices.Append(value);
                foreach (int value in new[] { overrideClaspClearance ? 1 : 0, overridePendantClearance ? 1 : 0, manual ? 1 : 0,
                    (int)rightShoulderSpan, (int)leftShoulderSpan, furAtBack ? 1 : 0, overridePendantFur ? 1 : 0,
                    pressFur ? 1 : 0 }) choices.Append(value);
                foreach (var mark in landmarks.Concat(guides)) choices.Append(mark.ToString("R"));
                foreach (var piece in pieces) choices.Append((int)piece.Role);
                foreach (var choice in surfaceChoices) choices.Append(JsonUtility.ToJson(choice));
                return choices;
            }
        }

        // Keep the fitting draft on its source across repeated bakes, Undo and Redo.
        // A script reload drops this, so read it again when it is first needed.
        Dictionary<Renderer, NecklaceHistory> histories;
        Dictionary<Renderer, NecklaceHistory> Histories
        {
            get
            {
                if (histories == null) FindSavedSources();
                return histories;
            }
        }

        void FindSavedSources()
        {
            histories = new Dictionary<Renderer, NecklaceHistory>();
            if (!necklace || string.IsNullOrEmpty(necklace.scene.path)) return;
            foreach (var renderer in RenderersOf(necklace))
            {
                var saved = ForNecklaceOrCopy(renderer);
                if (saved && Same(saved.rendererId, Id(renderer))) histories.Add(renderer, saved);
            }
        }

        Mesh SourceMesh(Renderer renderer)
        {
            var current = SharedMesh(renderer);
            return Histories.TryGetValue(renderer, out var saved) && saved ? saved.SourceFor(current) : current;
        }

        public string BakeProblem => ReviewBake().Problem;
        public BakeReview ReviewBake() => ReviewBake(out _);

        BakeReview ReviewBake(out CordFitPreview preview) => ReviewBake(preview = PathConfirmed ? PreviewEditedFit() : null);

        /// <summary>Review the current fit, without working it out again.</summary>
        internal BakeReview ReviewBake(CordFitPreview preview, bool onUpload = false)
        {
            var issue = ValidateBake(preview, onUpload || Building);
            if (issue != null)
            {
                reviewedFit = null;
                return new BakeReview { HardStop = issue };
            }
            bool pressed = pressFur && (onUpload || Building);
            if (preview != reviewedFit || pressed != reviewedPressed || pressed && reviewedFur != furReview ||
                rolledBackChoices != null && (rolledBackMesh != SharedMesh(cord) || rolledBackChoices != JsonUtility.ToJson(CaptureChoices())))
            {
                rolledBackChoices = null;
                rolledBackMesh = null;
                lastReview = ReviewFit(preview, pressed);
                (reviewedFit, reviewedPressed, reviewedFur) = (preview, pressed, furReview);
            }
            return lastReview;
        }

        // Reuse measured output failures while this exact pose, geometry
        // and set of corrections remain current. Never retain consent.
        CordFitPreview reviewedFit;
        bool reviewedPressed;
        FurReview reviewedFur;
        BakeReview lastReview;
        string rolledBackChoices;
        Mesh rolledBackMesh;

        static void CheckPath(CordFitPreview preview, BakeReview review)
        {
            foreach (var finding in preview.PathFindings)
                if (finding.IsFailure)
                    review.Fail("Cord", $"{finding.Kind} {finding.Section}", $"Cord section {finding.Section + 1} · {finding.Explanation}. The loop may fold or overlap. Reduce the lift or adjust drape width.");
                else
                    review.Advise($"Cord section {finding.Section + 1} · {finding.Explanation}. Check the silhouette or spread the lift.");
        }

        // Unity would turn null into an empty message when scripts reload.
        [field: System.NonSerialized] public string LastBakeError { get; private set; }

        string ValidateBake(CordFitPreview preview, bool onUpload)
        {
            if (!Building && OnAvatarBone) return BoneProblem;
            if (!PathConfirmed) return PathProblem ?? "Confirm the cord path before applying the fit.";
            if (preview == null) return AutomaticFitProblem ?? "Choose a usable fitting surface before applying the fit.";
            if (MeshOwner == null || cord.transform.localToWorldMatrix.determinant == 0)
                return "Cannot generate a usable mesh. Check the cord renderer and its scale.";
            // The original stays in the scene, and nothing is written to the history.
            if (onUpload) return null;
            var pivot = PendantRoot(preview);
            if (pivot && !pivot.IsChildOf(necklace.transform))
                return "The pendant's swing pivot is outside the necklace. Move it under the necklace or fit on upload instead.";
            if (!AssetDatabase.Contains(SourceMesh(cord)))
                return "Save the original cord mesh as an asset before applying the fit.";
            if (!HasSceneId(necklace) || !HasSceneId(cord) || pieces.Select(p => p.Renderer).Distinct().Any(renderer => !HasSceneId(renderer)) ||
                surfaceChoices.Any(choice => !HasSceneId(choice.Source)))
                return "Save the scenes containing the necklace and its fitting surfaces before applying the fit.";
            var saved = For(cord);
            if (saved && Resolve<GameObject>(saved.rootId) != necklace)
                return "Select the original necklace root before applying another fit.";
            if (saved && (!saved.original.Mesh || saved.original.Mesh != SourceMesh(cord)))
                return "The original mesh is missing or the assignment changed. Recover the original setup before applying the fit.";
            if (saved && !AssetDatabase.IsOpenForEdit(saved))
                return "Make the original setup and version history writable before applying the fit.";
            if (!saved && System.IO.File.Exists(PathFor(Id(cord))))
                return "The original setup cannot be read. Repair the history file before applying the fit.";
            return null;
        }

        static bool HasSceneId(UnityEngine.Object item)
        {
            if (!item) return false;
            if (withSceneId.Contains(item.GetInstanceID())) return true;
            var id = GlobalObjectId.GetGlobalObjectIdSlow(item);
            if (id.identifierType != 2 || id.targetObjectId == 0 || GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) != item) return false;
            withSceneId.Add(item.GetInstanceID());
            return true;
        }

        Component MeshOwner => cord is SkinnedMeshRenderer ? cord : cord.GetComponent<MeshFilter>();

        public FitVersion Bake() => Bake(null);

        /// <param name="ready">The last chance to stop. The necklace is where the fit starts from by then.</param>
        internal FitVersion Bake(Func<BakeReview, bool> confirm, Func<bool> ready = null, Func<string, bool> confirmReplacement = null)
        {
            if (PlanHolder && !Building)
            {
                FitVersion result = null;
                WithoutPlan("Apply necklace fit", () => (result = Bake(confirm, ready, confirmReplacement)) != null);
                return result;
            }
            var review = ReviewBake(out var preview);
            LastBakeError = review.Problem;
            if (review.HardStop != null) return null;
            if (confirm != null)
            {
                if (review.Failures.Count == 0) return null;
                LastBakeError = null;
                // Different surface IDs or inheritance choices can produce
                // identical geometry. Consent covers the saved choices too.
                var choices = JsonUtility.ToJson(CaptureChoices());
                var assigned = SharedMesh(cord);
                if (!confirm(review)) return null;
                if (review != ReviewBake() || assigned != SharedMesh(cord) ||
                    choices != JsonUtility.ToJson(CaptureChoices()))
                {
                    LastBakeError = "The fit changed during review. Check the current result before applying the fit.";
                    return null;
                }
            }
            else if (review.Failures.Count != 0) return null;
            if (!Building && !CheckLaterEdits(preview, confirmReplacement)) return null;
            if (ready != null && !ready()) return null;
            var mesh = Instantiate(SourceMesh(cord));
            try
            {
                var placed = PlaceCord(preview);
                ShapeCord(mesh, preview, placed);
                var body = PreviewFollow(preview);
                if (body != null && cord is SkinnedMeshRenderer) AddCordShapes(mesh, body, placed);
                return SaveVersion(mesh, preview, review, body, placed);
            }
            catch (Exception error)
            {
                LastBakeError = "Cannot save this fit. " + error.Message;
                if (AssetDatabase.Contains(mesh)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(mesh));
                else DestroyImmediate(mesh);
                return null;
            }
        }

        void ShapeCord(Mesh mesh, CordFitPreview preview, PlacedCord placed) => ShapeMesh(cord, mesh, preview, placed);

        void ShapeMesh(Renderer renderer, Mesh mesh, CordFitPreview preview, PlacedCord placed)
        {
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var tangents = mesh.tangents;
            var toWorld = placed.ToWorld;
            var skin = placed.Skin;
            // The necklace itself already made part of the turn.
            var made = Quaternion.Inverse(placed.Turn);
            void Place(int index, Vector3 target, Quaternion turn)
            {
                var delta = placed.ToLocal.MultiplyPoint3x4(target) - placed.Points[index];
                vertices[index] += skin == null ? delta : skin[index].inverse.MultiplyVector(delta);
                // Transport authored shading, including any splits at UV seams,
                // by the same world-space turn as the corresponding section.
                if (normals.Length != 0 || tangents.Length != 0)
                {
                    var frame = skin == null ? toWorld : toWorld * skin[index];
                    var rotation = Matrix4x4.Rotate(turn * made);
                    var deformation = frame.inverse * rotation * frame;
                    if (normals.Length != 0)
                        normals[index] = deformation.inverse.transpose.MultiplyVector(normals[index]).normalized;
                    if (tangents.Length != 0)
                    {
                        var tangent = deformation.MultiplyVector(tangents[index]).normalized;
                        tangents[index] = new Vector4(tangent.x, tangent.y, tangent.z, tangents[index].w);
                    }
                }
                if (!float.IsFinite(vertices[index].sqrMagnitude))
                    throw new InvalidOperationException("Check the scale of the necklace, its bone weights and the fitting pose.");
            }
            if (renderer == cord)
                for (int i = 0; i < preview.Vertices.Count; ++i)
                    Place(preview.SourceIndices[i], preview.Vertices[i], preview.VertexTurns[i]);

            // Rigid parts can share this mesh. Apply their transport to the posed part, leaving the editable frames intact.
            foreach (var part in preview.RigidParts.Where(part => part.Renderer == renderer))
                for (int i = 0; i < part.Vertices.Count; ++i)
                    Place(part.SourceIndices[i], part.Vertices[i], part.Displacement.rotation);
            mesh.vertices = vertices;
            if (normals.Length != 0) mesh.normals = normals;
            if (tangents.Length != 0) mesh.tangents = tangents;
            mesh.RecalculateBounds();
        }

        void CheckCordShape(CordFitPreview preview, Vector3[] world, BakeReview review)
        {
            const float limit = .0001f;
            if (world.Any(point => !float.IsFinite(point.sqrMagnitude)))
            {
                review.HardStop = "Cannot generate a usable cord mesh. Check scale, bone weights and fitting pose.";
                return;
            }
            float motion = 0;
            for (int i = 0; i < world.Length; i++)
                motion = Mathf.Max(motion, Vector3.Distance(world[i], preview.Vertices[i]));
            if (motion > limit)
                review.Fail("Cord", "placement", $"Cord placement changes by {motion * 1000:0.###} mm. The cord can miss its supports. Check the origin, scale and skinning.", motion * 1000, .1);

            // A displacement under half the tolerance at each endpoint
            // guarantees that the distance between them stays in budget.
            if (motion <= limit * .5f) return;
            var centers = geometry.SectionCentersByVertex;
            if (centers.Length == 0) centers = CordTrace.ManualSectionCenters(pieces[tracedPiece], path);
            float change = 0;
            foreach (var ring in Enumerable.Range(0, centers.Length).GroupBy(i => centers[i]))
            {
                var indices = ring.ToArray();
                for (int a = 0; a < indices.Length; ++a)
                for (int b = 0; b < a; ++b)
                {
                    int i = indices[a], j = indices[b];
                    float before = Vector3.Distance(preview.Vertices[i], preview.Vertices[j]);
                    change = Mathf.Max(change, Mathf.Abs(before - Vector3.Distance(world[i], world[j])));
                }
            }
            if (change > limit)
                review.Fail("Cord", "thickness", $"Cord thickness changes by {change * 1000:0.###} mm. Sections may flatten or bulge. Check the origin, scale and skinning.", change * 1000, .1);
        }

        Transform PendantRoot(CordFitPreview preview)
        {
            if (preview.Pendant == null || preview.Pendant.Renderer == cord || MeshesToShape(preview).Contains(preview.Pendant.Renderer)) return null;
            var pivot = preview.SwingPivot;
            // Bones move a skinned pendant. Its own object does nothing.
            if (!pivot) return BonesToFit().Contains(CarrierOf(preview.Pendant.Renderer, PieceRole.Pendant)) ? null : preview.Pendant.Renderer.transform;
            // Move the scale control only if it belongs solely to the
            // pendant. A sibling marked Ignore must keep its world pose.
            return NecklacePiece.AuthoredSwing(pivot) && pivot.parent != necklace.transform &&
                !pieces.Any(p => p.Role != PieceRole.Pendant && p.Renderer.transform.IsChildOf(pivot.parent))
                ? pivot.parent : pivot;
        }

        Transform ClaspRoot(CordFitPreview preview) =>
            preview.Clasp != null && preview.Clasp.Renderer != cord && !MeshesToShape(preview).Contains(preview.Clasp.Renderer) && !BonesToFit().Contains(CarrierOf(preview.Clasp.Renderer, PieceRole.Clasp))
                ? preview.Clasp.Renderer.transform : null;

        // Extract the turn in parent coordinates, removing the clasp's own
        // scale first. A rotated nonuniform parent can demand shear, which a
        // Transform cannot express. Check the actual proposed TRS on the mesh.
        static (Vector3 position, Quaternion rotation) ClaspPose(Transform node, RigidFitPreview clasp)
        {
            var local = (node.parent ? node.parent.worldToLocalMatrix : Matrix4x4.identity) * clasp.RendererToWorld;
            var turn = local * Matrix4x4.Scale(node.localScale).inverse;
            return (local.MultiplyPoint3x4(Vector3.zero), turn.rotation);
        }

        static void KeepOverride(Component changed)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(changed)) PrefabUtility.RecordPrefabInstancePropertyModifications(changed);
        }

        FitVersion SaveVersion(Mesh mesh, CordFitPreview preview, BakeReview review, BodyFollow body, PlacedCord placed)
        {
            if (!AssetDatabase.IsValidFolder(Output)) AssetDatabase.CreateFolder("Assets", "AvatarAccessoryFitter");
            string folder = Building ? Temporary : Output, inner = Building ? Temporary : Output + "/Editor";
            if (!AssetDatabase.IsValidFolder(inner)) AssetDatabase.CreateFolder(Output, System.IO.Path.GetFileName(inner));
            var owner = MeshOwner;
            var existing = For(cord);
            int sliders = SourceMesh(cord).blendShapeCount;
            // A script can move a prefab without telling it. Only what the prefab knows can be restored.
            KeepOverride(necklace.transform);
            var before = CaptureSetup(owner, preview);
            var original = existing ? existing.original : before;
            var prior = existing ? existing.versions.Select(v => v.Setup).ToArray() : null;
            Progress.Report(.4f);
            string assetPath = AssetDatabase.GenerateUniqueAssetPath(folder + "/Cord.asset");
            AssetDatabase.CreateAsset(mesh, assetPath);
            if (!AssetDatabase.Contains(mesh)) throw new InvalidOperationException("Check the generated mesh folder is writable.");

            // Only the scene changes participate in Undo. Neither the files
            // nor the version records belong to the scene's Undo stack.
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            var record = existing ? existing : CreateInstance<NecklaceHistory>();
            FitVersion version = null;
            BakeReview newRisk = null;
            var others = ShapeOthers(preview);
            try
            {
                TakeOffFollow("Apply necklace fit");
                Progress.Report(.5f);
                SceneEdit.Record(owner, "Apply necklace fit");
                PlaceParts(preview);
                Rebind(cord, mesh, placed);
                foreach (var shaped in others) Rebind(shaped.Renderer, shaped.Mesh, shaped.Placed);
                AssetDatabase.SaveAssetIfDirty(mesh);
                Vector3[] pose;
                if (owner is SkinnedMeshRenderer renderer)
                {
                    renderer.sharedMesh = mesh;
                    for (int i = sliders; i < mesh.blendShapeCount; i++)
                    {
                        float value = body == null ? 0 : body.Channels[i - sliders].Value;
                        if (renderer.GetBlendShapeWeight(i) != value) renderer.SetBlendShapeWeight(i, value);
                    }
                    pose = NecklacePiece.CapturePose(renderer);
                    var bounds = CordBounds(renderer, pose, placed, original.LocalBounds);
                    renderer.localBounds = body == null ? bounds
                        : Grown(bounds, renderer.rootBone ? renderer.rootBone : renderer.transform, body.TravelMm);
                }
                else
                {
                    ((MeshFilter)owner).sharedMesh = mesh;
                    pose = mesh.vertices;
                }
                KeepOverride(owner);
                Undo.FlushUndoRecordObjects();
                Progress.Report(.7f);
                var measured = MeasureOutput(preview, pose, null, others, pressFur && Building, out var clearance);
                Progress.Report(.8f);
                if (!review.Includes(measured))
                {
                    newRisk = measured;
                    throw new InvalidOperationException("The assigned result changed since review. " + measured.Problem);
                }
                // A permanent fit never changes the avatar's fur. Pressing it needs an upload plan.
                if (pressFur && !Building)
                {
                    Undo.RegisterCompleteObjectUndo(this, "Apply necklace fit");
                    pressFur = false;
                }
                version = CaptureVersion(owner, AssetDatabase.AssetPathToGUID(assetPath), preview, sliders);
                version.failures = measured.FailedChecks.ToArray();
                version.advisories = measured.Advisories.ToArray();
                version.measuredClearanceMm = clearance;
                if (body != null || others.Length > 0)
                {
                    var clip = version.breath.clip;
                    version.breath = BakeFollow(body, mesh, assetPath, placed, others);
                    version.breath.clip = clip;
                    WearFollow(version.breath);
                }
                record.versions.Add(version);
                if (!existing)
                {
                    record.rendererId = Id(cord);
                    record.rootId = Id(necklace);
                    record.original = original;
                    record.RememberRoutes(cord.transform);
                    if (!Building) AssetDatabase.CreateAsset(record, PathFor(record.rendererId));
                }
                else
                {
                    record.original = original.WithMissingPlacements(before, original: true);
                    for (int i = 0; i < prior.Length; i++)
                        record.versions[i].setup = prior[i].WithMissingPlacements(before);
                    record.RememberRoutes(cord.transform);
                    EditorUtility.SetDirty(record);
                    AssetDatabase.SaveAssetIfDirty(record);
                }
                if (!Building && !AssetDatabase.Contains(record) || !Building && EditorUtility.IsDirty(record))
                    throw new InvalidOperationException("Check the version history folder is writable.");
                Histories[cord] = record;
                SwingError = null;
                if (swing.on && SwingProblem == null)
                {
                    try { version.swing = WorkOutSwing(preview, null, AdviseSwing(preview)); }
                    catch (Exception error)
                    {
                        // The fit itself is fine.
                        SwingError = "The necklace does not swing in this fit. " + error.Message;
                        version.advisories = version.advisories.Append(SwingError).ToArray();
                        swing.on = false;
                    }
                    WearSwing(version.swing);
                    SaveSwing();
                }
                reviewedFit = null;
                Undo.CollapseUndoOperations(group);
                return version;
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                if (existing)
                {
                    record.versions.Remove(version);
                    record.original = original;
                    for (int i = 0; i < prior.Length; i++) record.versions[i].setup = prior[i];
                    EditorUtility.SetDirty(record);
                    AssetDatabase.SaveAssetIfDirty(record);
                }
                else if (AssetDatabase.Contains(record)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(record));
                else DestroyImmediate(record);
                if (newRisk != null)
                {
                    // A fitting surface can be skinned to a part we placed.
                    // Offer the actual measurements for a fresh decision
                    // only while this same draft and scene assignment remain.
                    reviewedFit = preview;
                    lastReview = newRisk;
                    rolledBackMesh = before.Mesh;
                    rolledBackChoices = JsonUtility.ToJson(CaptureChoices());
                }
                throw;
            }
            finally
            {
                Discard(others);
                Undo.IncrementCurrentGroup();
            }
        }
    }

    public sealed partial class NecklaceFitterWindow
    {
        bool AwaitingDecision => placement != Placement.None;

        public FitVersion Bake() => Bake(ReplaceLaterEdits);

        public FitVersion Bake(Func<string, bool> confirmReplacement)
        {
            if (AwaitingDecision) return null;
            StopFollow();
            return Finish(fitter.Bake(null, KnowsFollow, confirmReplacement));
        }

        /// <summary>Measure what the body does before anything changes, while the user can still cancel. False when they did.</summary>
        bool KnowsFollow()
        {
            try { MeasureFollow(fitter.PreviewEditedFit()); }
            catch (OperationCanceledException) { return false; }
            return true;
        }

        public FitVersion BakeAnyway(Func<BakeReview, bool> confirm)
        {
            if (AwaitingDecision || confirm == null) return null;
            StopFollow();
            var draft = fitter;
            var result = draft.Bake(review => confirm(review) && fitter == draft && !AwaitingDecision, KnowsFollow, ReplaceLaterEdits);
            return Finish(result);
        }

        /// <summary>Save the fit for upload without changing the necklace in the scene.
        /// <paramref name="confirm"/> decides about a fit with problems.</summary>
        public bool Apply(Func<BakeReview, bool> confirm = null) => Apply(confirm, restorePermanent: false);

        /// <summary>Restore a permanently fitted necklace in the scene and save the new fit for upload.</summary>
        public bool RestoreAndFitOnUpload(Func<BakeReview, bool> confirm = null) => Apply(confirm, restorePermanent: true);

        bool Apply(Func<BakeReview, bool> confirm, bool restorePermanent)
        {
            if (AwaitingDecision) return false;
            StopFollow();
            bool done = fitter.FitOnUpload(confirm, restorePermanent: restorePermanent);
            if (!done && fitter.HistoryConflicts.Count > 0 && ReplaceLaterEdits(fitter.HistoryProblem))
                done = fitter.FitOnUpload(confirm, overwriteEdits: true, restorePermanent: restorePermanent);
            Finish(done);
            return done;
        }

        FitVersion Finish(FitVersion result)
        {
            Finish(result != null);
            return result;
        }

        void Finish(bool done)
        {
            if (done)
            {
                expectBaked = true;
                showOriginal = false;
                // A swing from before was worked out again for this fit.
                step = fitter.Swings ? FitStep.Done : FitStep.Swing;
                swingDraft = fitter.Swing;
            }
            Refresh();
        }
    }
}
