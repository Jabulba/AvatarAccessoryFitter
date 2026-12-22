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
            [SerializeField] internal List<SurfacePieceChoice> overrides = new();

            [NonSerialized] FittingSurfaceCapture capture;
            internal GameObject Source => source;

            internal SurfaceChoice(GameObject source) => Replace(source);

            internal SurfaceChoice(SurfaceChoice choice)
            {
                source = choice.source;
                label = choice.label;
                includeByDefault = choice.includeByDefault;
                overrides = new List<SurfacePieceChoice>(choice.overrides);
            }

            internal SurfaceChoice(SavedSurface saved)
            {
                source = NecklaceHistory.Resolve<GameObject>(saved.id);
                label = saved.label;
                includeByDefault = saved.includeByDefault;
                overrides = saved.overrides.ToList();
            }

            internal void Replace(GameObject replacement)
            {
                source = replacement;
                label = source.name;
            }

            internal FittingSurfaceSelection Capture()
            {
                var pieces = new List<FittingSurfacePiece>();
                capture ??= new FittingSurfaceCapture();
                string problem = capture.Append(source, pieces);
                var issues = new List<(int ChoiceIndex, string Message)>();
                for (int i = 0; i < overrides.Count; i++)
                {
                    string failure = overrides[i].Resolve(pieces, i, !includeByDefault, source && problem != null);
                    if (failure != null) issues.Add((i, failure));
                }
                foreach (var piece in pieces) piece.Included = piece.ChoiceIndex < 0 ? includeByDefault : !includeByDefault;
                return new FittingSurfaceSelection(source, source ? source.name : label, problem,
                    pieces, issues);
            }
        }

        [SerializeField] List<SurfaceChoice> surfaceChoices = new();

        public void AddFittingSurface(GameObject source)
        {
            if (!CanChooseFittingSurface(source)) return;
            RecordSurfaceEdit("Add fitting surface");
            surfaceChoices.Add(new SurfaceChoice(source));
        }

        public void ReplaceFittingSurface(int index, GameObject source)
        {
            if (!CanChooseFittingSurface(source)) return;
            RecordSurfaceEdit("Replace fitting surface");
            surfaceChoices[index].Replace(source);
        }

        public void SetSurfacePieceIncluded(int surfaceIndex, int pieceIndex, bool included)
        {
            var choice = surfaceChoices[surfaceIndex];
            var pieces = choice.Capture().Pieces;
            var piece = pieces[pieceIndex];
            if (!piece.Usable || piece.Included == included) return;
            RecordSurfaceEdit(included ? "Include surface piece" : "Exclude surface piece");
            if (included == choice.includeByDefault) choice.overrides.RemoveAt(piece.ChoiceIndex);
            else choice.overrides.Add(new SurfacePieceChoice(pieces, pieceIndex));
        }

        /// <summary>Include or leave out several pieces of one mesh in a single Undo step.</summary>
        public void SetSurfacePiecesIncluded(int surfaceIndex, IEnumerable<int> pieceIndices, bool included)
        {
            var choice = surfaceChoices[surfaceIndex];
            var pieces = choice.Capture().Pieces;
            var changed = pieceIndices.Distinct().Where(i => pieces[i].Usable && pieces[i].Included != included).ToArray();
            if (changed.Length == 0) return;
            RecordSurfaceEdit(included ? "Include surface pieces" : "Exclude surface pieces");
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
            RecordSurfaceEdit("Use only this surface piece");
            choice.includeByDefault = false;
            choice.overrides.Clear();
            choice.overrides.Add(new SurfacePieceChoice(selection.Pieces, pieceIndex));
        }

        public void IncludeWholeSurface(int surfaceIndex)
        {
            var choice = surfaceChoices[surfaceIndex];
            if (choice.Capture().Unresolved.Count != 0) return;
            RecordSurfaceEdit("Include whole mesh");
            choice.includeByDefault = true;
            choice.overrides.Clear();
        }

        public void RepairSurfacePiece(int surfaceIndex, int unresolvedIndex, int pieceIndex)
        {
            var choice = surfaceChoices[surfaceIndex];
            var selection = choice.Capture();
            var piece = selection.Pieces[pieceIndex];
            if (!piece.CanRepair) return;
            RecordSurfaceEdit("Repair surface piece");
            choice.overrides[selection.ChoiceIndexForIssue(unresolvedIndex)] =
                new SurfacePieceChoice(selection.Pieces, pieceIndex);
        }

        public void RemoveUnresolvedSurfacePiece(int surfaceIndex, int unresolvedIndex)
        {
            var choice = surfaceChoices[surfaceIndex];
            var selection = choice.Capture();
            RecordSurfaceEdit("Remove unresolved surface piece");
            choice.overrides.RemoveAt(selection.ChoiceIndexForIssue(unresolvedIndex));
        }

        public void RemoveFittingSurface(int index)
        {
            RecordSurfaceEdit("Remove fitting surface");
            surfaceChoices.RemoveAt(index);
        }

        bool CanChooseFittingSurface(GameObject source) =>
            source && source.scene.IsValid() && !surfaceChoices.Exists(choice => choice.Source == source);

        void RecordSurfaceEdit(string label)
        {
            if (surfaceDraft) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, label);
        }

        /// <summary>Capture the currently evaluated pose without changing the selection or scene.</summary>
        public FittingSurfacePreview CaptureFittingSurface()
        {
            var triangles = new List<FittingSurfaceTriangle>();
            var selections = new List<FittingSurfaceSelection>(surfaceChoices.Count);
            foreach (var choice in surfaceChoices)
            {
                var selection = choice.Capture();
                selections.Add(selection);
                foreach (var piece in selection.Pieces)
                    if (piece.Included) triangles.AddRange(piece.Faces);
            }
            return new FittingSurfacePreview(triangles, selections);
        }
    }
}
