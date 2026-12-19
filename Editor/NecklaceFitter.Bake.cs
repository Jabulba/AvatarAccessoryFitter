using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static Jabulba.AvatarAccessoryFitter.NecklaceHistory;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed class BakeReview
    {
        public string HardStop { get; internal set; }
        readonly List<string> failures = new();
        public IReadOnlyList<string> Failures => failures.AsReadOnly();
        readonly List<string> advisories = new();
        public IReadOnlyList<string> Advisories => advisories.AsReadOnly();

        internal void Fail(string message)
        {
            if (!failures.Contains(message)) failures.Add(message);
        }

        internal void Advise(string message) => advisories.Add(message);

        internal void CheckClearance(string part, ClearanceReading reading)
        {
            if (reading.Passes) return;
            string consequence = reading.MeasuredMm < 0 ? "The part clips into the surface." :
                "The smaller gap leaves less room for motion.";
            Fail($"{part} clearance · {reading.Label}. {consequence} Lift the cord or adjust the minimum.");
        }

        internal string Problem => HardStop ?? (failures.Count == 0 ? null : string.Join("\n", failures));
    }

    public sealed partial class NecklaceFitter
    {
        NecklaceHistory SelectedHistory
        {
            get
            {
                var selected = For(cord);
                if (selected || histories.Count != 1) return selected;
                // Discovery can suggest a larger, previously ignored strand or
                // just the pendant if a fitted mesh has since been deleted.
                // Only an unambiguous record for this root can replace a guess.
                var saved = histories.Values.Single();
                return !confirmed && saved && saved.rootId == Id(necklace) ? saved : null;
            }
        }
        public CordSetup OriginalSetup => SelectedHistory?.original;
        public IReadOnlyList<FitVersion> FitVersions =>
            (IReadOnlyList<FitVersion>)SelectedHistory?.versions ?? Array.Empty<FitVersion>();

        // Keep the fitting draft on its source across repeated bakes, Undo and Redo.
        readonly Dictionary<Renderer, NecklaceHistory> histories = new();

        void FindSavedSources()
        {
            histories.Clear();
            if (!necklace || string.IsNullOrEmpty(necklace.scene.path)) return;
            foreach (var renderer in necklace.GetComponentsInChildren<Renderer>(true))
            {
                var saved = For(renderer);
                if (saved && saved.rendererId == Id(renderer)) histories.Add(renderer, saved);
            }
        }

        Mesh SourceMesh(Renderer renderer)
        {
            var current = SharedMesh(renderer);
            return histories.TryGetValue(renderer, out var saved) && saved ? saved.SourceFor(current) : current;
        }

        public string BakeProblem => ReviewBake().Problem;
        public BakeReview ReviewBake() => ReviewBake(out _);

        BakeReview ReviewBake(out CordFitPreview preview)
        {
            var issue = ValidateBake(out preview);
            if (issue != null) return new BakeReview { HardStop = issue };
            return ReviewFit(preview);
        }

        internal BakeReview ReviewFit(CordFitPreview preview)
        {
            var review = new BakeReview();
            review.CheckClearance("Cord", preview.Clearance);
            if (preview.Clasp != null) review.CheckClearance("Clasp", preview.Clasp.Clearance);
            if (preview.Pendant != null) review.CheckClearance("Pendant", preview.Pendant.Clearance);
            foreach (var finding in preview.PathFindings)
                if (finding.IsFailure)
                    review.Fail($"Cord section {finding.Section + 1} · {finding.Explanation}. The loop may fold or overlap. Reduce the lift or adjust drape width.");
                else
                    review.Advise($"Cord section {finding.Section + 1} · {finding.Explanation}. Check the silhouette or spread the lift.");
            return review;
        }

        public string LastBakeError { get; private set; }

        string ValidateBake(out CordFitPreview preview)
        {
            preview = null;
            if (!PathConfirmed) return PathProblem ?? "Confirm the cord path before baking.";
            preview = PreviewEditedFit();
            if (preview == null) return AutomaticFitProblem ?? "Choose a usable fitting surface before baking.";
            if (ClaspPlacementProblem(preview) is string placement) return placement;
            if (MeshOwner == null || cord.transform.localToWorldMatrix.determinant == 0)
                return "Cannot generate a usable mesh. Check the cord renderer and its scale.";
            if (!AssetDatabase.Contains(SourceMesh(cord)))
                return "Save the original cord mesh as an asset before baking.";
            if (!HasSceneId(necklace) || !HasSceneId(cord) || pieces.Any(p => !HasSceneId(p.Renderer)) ||
                surfaceChoices.Any(choice => !HasSceneId(choice.Source)))
                return "Save the scenes containing the necklace and its fitting surfaces before baking.";
            var saved = For(cord);
            if (saved && (!saved.original.Mesh || saved.original.Mesh != SourceMesh(cord)))
                return "The original mesh is missing or the assignment changed. Recover the original setup before baking.";
            if (saved && !AssetDatabase.IsOpenForEdit(saved))
                return "Make the original setup and version history writable before baking.";
            if (!saved && System.IO.File.Exists(PathFor(Id(cord))))
                return "The original setup cannot be read. Repair the history file before baking.";
            return null;
        }

        static bool HasSceneId(UnityEngine.Object item)
        {
            var id = GlobalObjectId.GetGlobalObjectIdSlow(item);
            return id.identifierType == 2 && id.targetObjectId != 0 &&
                GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) == item;
        }

        Component MeshOwner => cord is SkinnedMeshRenderer ? cord : cord.GetComponent<MeshFilter>();

        public FitVersion Bake() => Bake(null);

        internal FitVersion Bake(Func<BakeReview, bool> confirm)
        {
            var review = ReviewBake(out var preview);
            LastBakeError = review.Problem;
            if (review.HardStop != null) return null;
            if (review.Failures.Count != 0)
            {
                if (confirm == null || !confirm(review)) return null;
                LastBakeError = null;
            }
            var mesh = Instantiate(SourceMesh(cord));
            try
            {
                ShapeCord(mesh, preview);
                return SaveVersion(mesh, preview, review);
            }
            catch (Exception error)
            {
                LastBakeError = "Cannot save this fit. " + error.Message;
                if (AssetDatabase.Contains(mesh)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(mesh));
                else DestroyImmediate(mesh);
                return null;
            }
        }

        void ShapeCord(Mesh mesh, CordFitPreview preview)
        {
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var tangents = mesh.tangents;
            var toWorld = cord.transform.localToWorldMatrix;
            var skin = cord is SkinnedMeshRenderer skinned ? CordSkin.Matrices(skinned, mesh) : null;
            void Place(int index, Vector3 original, Vector3 target, Quaternion turn)
            {
                var delta = cord.transform.InverseTransformPoint(target) - original;
                vertices[index] += skin == null ? delta : skin[index].inverse.MultiplyVector(delta);
                // Transport authored shading, including any splits at UV seams,
                // by the same world-space turn as the corresponding section.
                if (normals.Length != 0 || tangents.Length != 0)
                {
                    var frame = skin == null ? toWorld : toWorld * skin[index];
                    var rotation = Matrix4x4.Rotate(turn);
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
                    throw new InvalidOperationException("Check the cord scale, bone weights and fitting pose.");
            }
            for (int i = 0; i < preview.Vertices.Count; ++i)
                Place(preview.SourceIndices[i], geometry.Surface[i], preview.Vertices[i], preview.VertexTurns[i]);

            // The barrel shares the adjusted cord mesh. Apply its transport
            // to the posed barrel, leaving the editable frames intact.
            foreach (var part in new[] { preview.Clasp, preview.Pendant })
            {
                if (part == null || part.Renderer != cord) continue;
                int start = 0;
                foreach (var piece in pieces.Where(p => p.Renderer == cord && p.Role ==
                             (part == preview.Clasp ? PieceRole.Clasp : PieceRole.Pendant)))
                {
                    for (int i = 0; i < piece.Vertices.Count; ++i)
                        Place(piece.SourceIndices[i], piece.Vertices[i], part.Vertices[start + i], part.Displacement.rotation);
                    start += piece.Vertices.Count;
                }
            }
            mesh.vertices = vertices;
            if (normals.Length != 0) mesh.normals = normals;
            if (tangents.Length != 0) mesh.tangents = tangents;
            mesh.RecalculateBounds();
        }

        ClearanceReading CheckAssignment(CordFitPreview preview, Vector3[] pose, BakeReview review)
        {
            var world = preview.SourceIndices.Select(i => cord.transform.TransformPoint(pose[i])).ToArray();
            // Half the thickness budget at each endpoint bounds the change
            // in distance between any two points on a cross-section.
            for (int i = 0; i < world.Length; ++i)
                if (!(Vector3.Distance(world[i], preview.Vertices[i]) <= .00005f))
                    throw new InvalidOperationException("Cannot preserve cord position and thickness. Check the scale and skinning.");
            var surface = CaptureFittingSurface().ClearanceIndex;
            var reading = surface.Measure(world, preview.Triangles,
                preview.RequestedClearanceMm, out _);
            review.CheckClearance("Cord", reading);
            CheckPart("Clasp", preview.Clasp);
            CheckPart("Pendant", preview.Pendant);
            return reading;

            void CheckPart(string name, RigidFitPreview part)
            {
                if (part == null) return;
                var renderer = part.Renderer;
                var local = renderer == cord ? pose : renderer is SkinnedMeshRenderer skinned
                    ? NecklacePiece.CapturePose(skinned) : SharedMesh(renderer).vertices;
                var points = part.SourceIndices.Select(i => renderer.transform.TransformPoint(local[i])).ToArray();
                for (int i = 0; i < points.Length; ++i)
                    if (!(Vector3.Distance(points[i], part.Vertices[i]) <= .00005f))
                        throw new InvalidOperationException($"Cannot preserve {name} placement. Check the parent scale and skinning.");
                var gap = surface.Measure(points, part.Triangles, part.Clearance.RequestedMm, out _);
                review.CheckClearance(name, gap);
            }
        }

        Transform PendantRoot(CordFitPreview preview)
        {
            if (preview.Pendant == null || preview.Pendant.Renderer == cord) return null;
            var pivot = preview.SwingPivot;
            if (!pivot) return preview.Pendant.Renderer.transform;
            // Move the scale control only if it belongs solely to the
            // pendant. A sibling marked Ignore must keep its world pose.
            return NecklacePiece.AuthoredSwing(pivot) && pivot.parent != necklace.transform &&
                !pieces.Any(p => p.Role != PieceRole.Pendant && p.Renderer.transform.IsChildOf(pivot.parent))
                ? pivot.parent : pivot;
        }

        Transform ClaspRoot(CordFitPreview preview) =>
            preview.Clasp != null && preview.Clasp.Renderer != cord ? preview.Clasp.Renderer.transform : null;

        // Extract the turn in parent coordinates, removing the clasp's own
        // scale first. A rotated nonuniform parent can demand shear, which a
        // Transform cannot express. Check the actual proposed TRS on the mesh.
        static (Vector3 position, Quaternion rotation) ClaspPose(Transform node, RigidFitPreview clasp)
        {
            var local = (node.parent ? node.parent.worldToLocalMatrix : Matrix4x4.identity) * clasp.RendererToWorld;
            var turn = local * Matrix4x4.Scale(node.localScale).inverse;
            return (local.MultiplyPoint3x4(Vector3.zero), turn.rotation);
        }

        string ClaspPlacementProblem(CordFitPreview preview)
        {
            var node = ClaspRoot(preview);
            if (!node) return null;
            var pose = ClaspPose(node, preview.Clasp);
            var matrix = (node.parent ? node.parent.localToWorldMatrix : Matrix4x4.identity)
                * Matrix4x4.TRS(pose.position, pose.rotation, node.localScale);
            var vertices = InspectionBarrel().Vertices;
            for (int i = 0; i < vertices.Count; ++i)
                if (!(Vector3.Distance(matrix.MultiplyPoint3x4(vertices[i]), preview.Clasp.Vertices[i]) <= .00005f))
                    return "Clasp would change shape under nonuniform scale. Use a uniformly scaled parent or join the clasp to the cord mesh as a separate island.";
            return null;
        }

        void PlaceRigidParts(CordFitPreview preview)
        {
            var root = PendantRoot(preview);
            if (root)
            {
                Undo.RecordObject(root, "Bake necklace");
                root.position = preview.Pendant.Displacement.MultiplyPoint3x4(root.position);
                if (PrefabUtility.IsPartOfPrefabInstance(root))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(root);
            }
            var node = ClaspRoot(preview);
            if (!node) return;
            var pose = ClaspPose(node, preview.Clasp);
            Undo.RecordObject(node, "Bake necklace");
            node.SetLocalPositionAndRotation(pose.position, pose.rotation);
            if (PrefabUtility.IsPartOfPrefabInstance(node))
                PrefabUtility.RecordPrefabInstancePropertyModifications(node);
        }

        FitVersion SaveVersion(Mesh mesh, CordFitPreview preview, BakeReview review)
        {
            if (!AssetDatabase.IsValidFolder(Output)) AssetDatabase.CreateFolder("Assets", "AvatarAccessoryFitter");
            if (!AssetDatabase.IsValidFolder(Output + "/Editor")) AssetDatabase.CreateFolder(Output, "Editor");
            var owner = MeshOwner;
            var existing = For(cord);
            var before = CaptureSetup(owner, preview);
            var original = existing ? existing.original : before;
            var prior = existing ? existing.versions.Select(v => v.Setup).ToArray() : null;
            string assetPath = AssetDatabase.GenerateUniqueAssetPath(Output + "/Cord.asset");
            AssetDatabase.CreateAsset(mesh, assetPath);
            if (!AssetDatabase.Contains(mesh)) throw new InvalidOperationException("Check the generated mesh folder is writable.");

            // Only the scene changes participate in Undo. Neither the files
            // nor the version records belong to the scene's Undo stack.
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            var record = existing ? existing : CreateInstance<NecklaceHistory>();
            FitVersion version = null;
            try
            {
                Undo.RecordObject(owner, "Bake necklace");
                Vector3[] pose;
                if (owner is SkinnedMeshRenderer renderer)
                {
                    var bounds = renderer.localBounds;
                    renderer.sharedMesh = mesh;
                    pose = NecklacePiece.CapturePose(renderer);
                    // Skinned culling uses root bone coordinates. Retain the
                    // creator's animation envelope as well as the new shape.
                    var root = renderer.rootBone ? renderer.rootBone : renderer.transform;
                    var toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                    var fitted = new Bounds(toRoot.MultiplyPoint3x4(pose[0]), Vector3.zero);
                    foreach (var vertex in pose) fitted.Encapsulate(toRoot.MultiplyPoint3x4(vertex));
                    fitted.Expand(.00002f);
                    bounds.Encapsulate(fitted);
                    renderer.localBounds = bounds;
                }
                else
                {
                    ((MeshFilter)owner).sharedMesh = mesh;
                    pose = mesh.vertices;
                }
                if (PrefabUtility.IsPartOfPrefabInstance(owner))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
                PlaceRigidParts(preview);
                Undo.FlushUndoRecordObjects();
                int reviewed = review.Failures.Count;
                var reading = CheckAssignment(preview, pose, review);
                if (review.Failures.Count > reviewed)
                    throw new InvalidOperationException(review.Problem);
                version = CaptureVersion(owner, AssetDatabase.AssetPathToGUID(assetPath), preview);
                version.failures = review.Failures.ToArray();
                version.advisories = review.Advisories.ToArray();
                version.measuredClearanceMm = reading.MeasuredMm;
                record.versions.Add(version);
                if (!existing)
                {
                    record.rendererId = Id(cord);
                    record.rootId = Id(necklace);
                    record.original = original;
                    AssetDatabase.CreateAsset(record, PathFor(record.rendererId));
                }
                else
                {
                    record.original = original.WithMissingPlacements(before);
                    for (int i = 0; i < prior.Length; i++)
                        record.versions[i].setup = prior[i].WithMissingPlacements(before);
                    EditorUtility.SetDirty(record);
                    AssetDatabase.SaveAssetIfDirty(record);
                }
                if (!AssetDatabase.Contains(record) || EditorUtility.IsDirty(record))
                    throw new InvalidOperationException("Check the version history folder is writable.");
                histories[cord] = record;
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
                }
                else if (AssetDatabase.Contains(record)) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(record));
                else DestroyImmediate(record);
                throw;
            }
            finally { Undo.IncrementCurrentGroup(); }
        }
    }

    public sealed partial class NecklaceFitterWindow
    {
        public FitVersion Bake()
        {
            var result = fitter.Bake();
            Refresh();
            return result;
        }

        public FitVersion BakeAnyway(Func<BakeReview, bool> confirm)
        {
            var result = fitter.Bake(confirm);
            Refresh();
            return result;
        }

        void DrawBakeControls()
        {
            EditorGUILayout.Space();
            var review = fitter.ReviewBake();
            foreach (string advisory in review.Advisories)
                EditorGUILayout.HelpBox(advisory, MessageType.Info);
            string issue = review.Problem;
            if (issue != null) EditorGUILayout.HelpBox(issue, MessageType.Warning);
            using (new EditorGUI.DisabledScope(issue != null))
                if (GUILayout.Button("Bake")) Bake();
            if (review.Failures.Count != 0 && GUILayout.Button("Bake Anyway"))
                BakeAnyway(current => EditorUtility.DisplayDialog("Accept failures for this version only?",
                    current.Problem, "Bake Anyway", "Go Back"));
            if (fitter.LastBakeError != null && issue == null)
                EditorGUILayout.HelpBox(fitter.LastBakeError, MessageType.Error);
        }
    }
}
