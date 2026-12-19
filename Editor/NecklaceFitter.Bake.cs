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
        NecklaceHistory SelectedHistory => cord ? For(cord) : histories.Count == 1 ? histories.Values.Single() : null;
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

        public string BakeProblem => ValidateBake(out _);
        public string LastBakeError { get; private set; }

        string ValidateBake(out CordFitPreview preview)
        {
            preview = null;
            if (!PathConfirmed) return PathProblem ?? "Confirm the cord path before baking.";
            preview = PreviewEditedFit();
            if (preview == null) return AutomaticFitProblem ?? "Choose a usable fitting surface before baking.";
            if (pieces.Any(piece => piece.Role == PieceRole.Clasp || piece.Role == PieceRole.Pendant))
                return "This bake supports a plain cord. It cannot yet save a clasp or pendant's placement.";
            if (!preview.Clearance.Passes) return "Cord clearance: " + preview.Clearance.Label;
            if (MeshOwner == null || cord.transform.localToWorldMatrix.determinant == 0)
                return "Cannot generate a usable mesh. Check the cord renderer and its scale.";
            foreach (var finding in preview.PathFindings)
                if (finding.IsFailure)
                    return $"Cord section {finding.Section + 1} · {finding.Explanation}. Correct the path before baking.";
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

        public FitVersion Bake()
        {
            LastBakeError = ValidateBake(out var preview);
            if (LastBakeError != null) return null;
            var mesh = Instantiate(SourceMesh(cord));
            try
            {
                ShapeCord(mesh, preview);
                return SaveVersion(mesh, preview);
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
            for (int i = 0; i < preview.Vertices.Count; i++)
            {
                int index = preview.SourceIndices[i];
                Vector3 target = cord.transform.InverseTransformPoint(preview.Vertices[i]);
                var delta = target - geometry.Surface[i];
                vertices[index] += skin == null ? delta : skin[index].inverse.MultiplyVector(delta);
                // Transport authored shading, including any splits at UV seams,
                // by the same world-space turn as the corresponding section.
                if (normals.Length != 0 || tangents.Length != 0)
                {
                    var frame = skin == null ? toWorld : toWorld * skin[index];
                    var rotation = Matrix4x4.Rotate(preview.VertexTurns[i]);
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
            mesh.vertices = vertices;
            if (normals.Length != 0) mesh.normals = normals;
            if (tangents.Length != 0) mesh.tangents = tangents;
            mesh.RecalculateBounds();
        }

        ClearanceReading CheckAssignment(CordFitPreview preview, Vector3[] pose)
        {
            var world = preview.SourceIndices.Select(i => cord.transform.TransformPoint(pose[i])).ToArray();
            // Half the thickness budget at each endpoint bounds the change
            // in distance between any two points on a cross-section.
            for (int i = 0; i < world.Length; ++i)
                if (!(Vector3.Distance(world[i], preview.Vertices[i]) <= .00005f))
                    throw new InvalidOperationException("Cannot preserve cord position and thickness. Check the scale and skinning.");
            var reading = CaptureFittingSurface().ClearanceIndex.Measure(world, preview.Triangles,
                preview.RequestedClearanceMm, out _);
            if (!reading.Passes) throw new InvalidOperationException("Saved cord clearance: " + reading.Label);
            return reading;
        }

        FitVersion SaveVersion(Mesh mesh, CordFitPreview preview)
        {
            if (!AssetDatabase.IsValidFolder(Output)) AssetDatabase.CreateFolder("Assets", "AvatarAccessoryFitter");
            if (!AssetDatabase.IsValidFolder(Output + "/Editor")) AssetDatabase.CreateFolder(Output, "Editor");
            var owner = MeshOwner;
            var existing = For(cord);
            var original = existing ? existing.original : new CordSetup(necklace, cord, owner);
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
                Undo.FlushUndoRecordObjects();
                var reading = CheckAssignment(preview, pose);
                version = CaptureVersion(owner, AssetDatabase.AssetPathToGUID(assetPath));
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
                if (existing) record.versions.Remove(version);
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

        void DrawBakeControls()
        {
            EditorGUILayout.Space();
            string issue = fitter.BakeProblem;
            if (issue != null) EditorGUILayout.HelpBox(issue, MessageType.Warning);
            using (new EditorGUI.DisabledScope(issue != null))
                if (GUILayout.Button("Bake")) Bake();
            if (fitter.LastBakeError != null && issue == null)
                EditorGUILayout.HelpBox(fitter.LastBakeError, MessageType.Error);
            int number = 0;
            foreach (var version in fitter.FitVersions)
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField($"Fit {++number} · {version.RequestedClearanceMm:0.###} mm",
                        version.Mesh, typeof(Mesh), false);
            }
        }
    }
}
