using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        [Serializable]
        internal sealed class SurfacePieceChoice
        {
            [SerializeField] Hash128 signature;
            [SerializeField] Mesh sourceMesh;
            [SerializeField] Hash128 sourceIdentity;
            [SerializeField] int index;
            [SerializeField] int duplicates;

            internal SurfacePieceChoice(IReadOnlyList<FittingSurfacePiece> pieces, int index)
            {
                this.index = index;
                sourceMesh = pieces[index].SourceMesh;
                signature = pieces[index].Signature;
                sourceIdentity = pieces[index].SourceIdentity;
                duplicates = pieces.Count(piece => piece.Signature == signature);
            }

            internal string Resolve(List<FittingSurfacePiece> pieces, int choiceIndex, bool included, bool unusable)
            {
                var matches = pieces.FindAll(piece => piece.Signature == signature);
                string label = (included ? "Include" : "Exclude") + $" piece {index + 1}";
                if (matches.Count == 0) return label + (unusable ? " is unusable." : " is missing.");
                var match = matches[0];
                if (matches.Count > 1 || duplicates > 1)
                {
                    // An explicit pick among identical pieces is valid only on that same mesh.
                    match = matches.Find(piece => piece.SourceMesh == sourceMesh &&
                        piece.SourceIdentity == sourceIdentity);
                    if (matches.Count != duplicates || match == null) return label + " is ambiguous.";
                }
                if (match.ChoiceIndex >= 0) return label + " is ambiguous.";
                match.ChoiceIndex = choiceIndex;
                return match.Usable ? null : label + " is unusable in this pose.";
            }
        }

        [Serializable]
        sealed class SurfaceChoice
        {
            [SerializeField] GameObject source;
            [SerializeField] string label;
            [SerializeField] internal bool includeByDefault = true;
            // How far the necklace sinks into this mesh, from 0 for on top to 1.
            [SerializeField] internal float sink;
            [SerializeField] internal List<SurfacePieceChoice> overrides = new();

            [NonSerialized] FittingSurfaceCapture capture;
            /// <summary>This mesh was read before. The first time takes much longer.</summary>
            internal bool Known { get; private set; }
            internal bool IsPreparing(double seconds) => !Known && (capture ??= new FittingSurfaceCapture()).IsPreparing(source, seconds);
            internal GameObject Source => source;

            internal SurfaceChoice(GameObject source) => Replace(source);

            internal SurfaceChoice(SavedSurface saved)
            {
                source = string.IsNullOrEmpty(saved.id) ? saved.source : NecklaceHistory.Resolve<GameObject>(saved.id);
                label = saved.label;
                includeByDefault = saved.includeByDefault;
                sink = saved.sink;
                overrides = saved.overrides.ToList();
            }

            internal void Replace(GameObject replacement)
            {
                source = replacement;
                capture = null;
                Known = false;
                label = source.name;
                // Clothing always stays whole.
                if (!AvatarMesh.IsNamedLikeFur(label)) sink = 0;
            }

            internal FittingSurfaceSelection Capture()
            {
                var pieces = new List<FittingSurfacePiece>();
                capture ??= new FittingSurfaceCapture();
                string problem = capture.Append(source, pieces);
                Known = true;
                var issues = new List<(int ChoiceIndex, string Message)>();
                for (int i = 0; i < overrides.Count; i++)
                {
                    string failure = overrides[i].Resolve(pieces, i, !includeByDefault, source && problem != null);
                    if (failure != null) issues.Add((i, failure));
                }
                foreach (var piece in pieces) piece.Included = piece.ChoiceIndex < 0 ? includeByDefault : !includeByDefault;
                return new FittingSurfaceSelection(source, source ? source.name : label, problem,
                    pieces, issues, capture.Pose);
            }
        }

        [SerializeField] List<SurfaceChoice> surfaceChoices = new();

        public void AddFittingSurface(GameObject source)
        {
            if (!CanChooseFittingSurface(source)) return;
            Record("Add fitting surface");
            surfaceChoices.Add(new SurfaceChoice(source));
        }

        public void ReplaceFittingSurface(int index, GameObject source)
        {
            if (!CanChooseFittingSurface(source)) return;
            Record("Replace fitting surface");
            surfaceChoices[index].Replace(source);
        }

        public void SetSurfacePieceIncluded(int surfaceIndex, int pieceIndex, bool included) =>
            SetSurfacePiecesIncluded(surfaceIndex, new[] { pieceIndex }, included);

        /// <summary>Include or leave out several pieces of one mesh in a single Undo step.</summary>
        public void SetSurfacePiecesIncluded(int surfaceIndex, IEnumerable<int> pieceIndices, bool included)
        {
            var choice = surfaceChoices[surfaceIndex];
            var pieces = choice.Capture().Pieces;
            var changed = pieceIndices.Distinct().Where(i => pieces[i].Usable && pieces[i].Included != included).ToArray();
            if (changed.Length == 0) return;
            Record(included ? "Include surface pieces" : "Exclude surface pieces");
            if (included != choice.includeByDefault)
                choice.overrides.AddRange(changed.Select(i => new SurfacePieceChoice(pieces, i)));
            else
                foreach (int i in changed.Select(i => pieces[i].ChoiceIndex).OrderByDescending(i => i)) choice.overrides.RemoveAt(i);
        }

        public void UseOnlySurfacePiece(int surfaceIndex, int pieceIndex)
        {
            var choice = surfaceChoices[surfaceIndex];
            var selection = choice.Capture();
            if (selection.Unresolved.Count != 0 || !selection.Pieces[pieceIndex].Usable) return;
            Record("Use only this surface piece");
            choice.includeByDefault = false;
            choice.overrides.Clear();
            choice.overrides.Add(new SurfacePieceChoice(selection.Pieces, pieceIndex));
        }

        public void IncludeWholeSurface(int surfaceIndex)
        {
            var choice = surfaceChoices[surfaceIndex];
            if (choice.Capture().Unresolved.Count != 0) return;
            Record("Include whole mesh");
            choice.includeByDefault = true;
            choice.overrides.Clear();
        }

        public void RepairSurfacePiece(int surfaceIndex, int unresolvedIndex, int pieceIndex)
        {
            var choice = surfaceChoices[surfaceIndex];
            var selection = choice.Capture();
            var piece = selection.Pieces[pieceIndex];
            if (!piece.CanRepair) return;
            Record("Repair surface piece");
            choice.overrides[selection.ChoiceIndexForIssue(unresolvedIndex)] =
                new SurfacePieceChoice(selection.Pieces, pieceIndex);
        }

        public void RemoveUnresolvedSurfacePiece(int surfaceIndex, int unresolvedIndex)
        {
            var choice = surfaceChoices[surfaceIndex];
            var selection = choice.Capture();
            Record("Remove unresolved surface piece");
            choice.overrides.RemoveAt(selection.ChoiceIndexForIssue(unresolvedIndex));
        }

        public void RemoveFittingSurface(int index)
        {
            Record("Remove fitting surface");
            surfaceChoices.RemoveAt(index);
        }

        bool CanChooseFittingSurface(GameObject source) =>
            source && source.scene.IsValid() && !surfaceChoices.Exists(choice => choice.Source == source);

        /// <summary>Capture the currently evaluated pose without changing the selection or scene.</summary>
        public FittingSurfacePreview CaptureFittingSurface()
        {
            var selections = surfaceChoices.ConvertAll(choice => choice.Capture());
            // A new look at the same meshes in the same pose.
            if (captured != null && captured.Shows(selections)) return captured;
            var triangles = new List<FittingSurfaceTriangle>();
            foreach (var selection in selections)
                foreach (var piece in selection.Pieces)
                    if (piece.Included) triangles.AddRange(piece.Faces);
            return captured = new FittingSurfacePreview(triangles, selections);
        }

        [NonSerialized] FittingSurfacePreview captured;

        // Unity keeps solving constraints while editing, and rounding moves the skin by a fraction of a micrometer
        // each time. A pose this close to the last one, in meters, is the same. The window shows no less than twice as much.
        internal const float SamePlace = .000005f;

        static readonly List<Transform> sceneNodes = new();
        static readonly List<Component> sceneComponents = new();
        [NonSerialized] List<Matrix4x4> seenPlaces = new(), places = new();
        [NonSerialized] Hash128 seenInputs;

        /// <summary>Remember what the fit depends on, for <see cref="SceneChanged"/>.</summary>
        public void RememberScene()
        {
            seenInputs = ReadScene();
            (seenPlaces, places) = (places, seenPlaces);
        }

        /// <summary>Something in the scene can have changed the fit since <see cref="RememberScene"/>. Asking is far cheaper than fitting again.</summary>
        public bool SceneChanged()
        {
            if (ReadScene() != seenInputs || places.Count != seenPlaces.Count) return true;
            for (int i = 0; i < places.Count; i++)
            {
                Matrix4x4 now = places[i], before = seenPlaces[i];
                for (int column = 0; column < 4; column++)
                {
                    var moved = now.GetColumn(column) - before.GetColumn(column);
                    // An axis is as long as the scale of its bone, which is often 100. The last column is the position.
                    float size = column < 3 ? before.GetColumn(column).sqrMagnitude : 1;
                    if (!(moved.sqrMagnitude <= SamePlace * SamePlace * size)) return true;
                }
            }
            return false;
        }

        Hash128 ReadScene()
        {
            places.Clear();
            var inputs = new Hash128();
            Follow(Avatar);
            Follow(necklace);
            foreach (var choice in surfaceChoices)
            {
                Follow(choice.Source);
                if (choice.Source) Read(choice.Source);
            }
            if (!necklace) return inputs;
            inputs.Append(necklace.scene.path);
            // Settings such as those of a PhysBone matter only on the necklace.
            necklace.GetComponentsInChildren(true, sceneComponents);
            foreach (var component in sceneComponents)
            {
                if (!component) continue;
                inputs.Append(component.GetInstanceID());
                inputs.Append(EditorUtility.GetDirtyCount(component));
                if (component is Renderer) Read(component.gameObject);
            }
            return inputs;

            void Follow(GameObject root)
            {
                inputs.Append(root ? root.GetInstanceID() : 0);
                if (!root) return;
                root.GetComponentsInChildren(true, sceneNodes);
                foreach (var node in sceneNodes) places.Add(node.localToWorldMatrix);
            }

            void Read(GameObject source)
            {
                if (!source.TryGetComponent(out Renderer renderer)) return;
                var mesh = SharedMesh(renderer);
                inputs.Append(mesh ? mesh.GetInstanceID() : 0);
                if (!mesh) return;
                inputs.Append(EditorUtility.GetDirtyCount(mesh));
                if (renderer is not SkinnedMeshRenderer skin) return;
                inputs.Append((int)skin.quality);
                for (int i = 0; i < mesh.blendShapeCount; i++) inputs.Append(skin.GetBlendShapeWeight(i));
                foreach (var bone in skin.bones) if (bone) places.Add(bone.localToWorldMatrix);
            }
        }
    }
}
