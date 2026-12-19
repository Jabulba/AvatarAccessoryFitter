using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed class ProjectionReview
    {
        public CordFitPreview Current { get; }
        public CordFitPreview Proposed { get; }
        public string Adjustments { get; }
        public string RemainingFailures { get; }

        string Choice => (keep ? "Keep " : "Clear ") + count;
        public string PreviewLabel => "Proposed fit · " + Choice;
        public string ActionLabel => "Apply · " + Choice;
        internal string Confirmation => (keep ? "Reapplied " : "Cleared ") + count + "\n" + Adjustments;
        readonly bool keep;
        internal CordFitPreview Automatic { get; }
        readonly string count;

        internal ProjectionReview(NecklaceFitter fitter, CordFitPreview current, CordFitPreview automatic, bool keep)
        {
            this.keep = keep;
            Current = current;
            Automatic = automatic;
            var edits = fitter.Corrections;
            Proposed = keep ? automatic.WithCorrections(fitter, edits) : automatic;
            RemainingFailures = fitter.ProjectionFailures(Proposed);
            var changes = new List<string>();
            void Add(string name, float mm, string span = "")
            {
                if (mm != 0) changes.Add(FormattableString.Invariant($"{name} {mm:+0.###;-0.###;0} mm{span}"));
            }
            Add("Right shoulder", edits.RightMm, " · " + edits.RightSpan);
            Add("Left shoulder", edits.LeftMm, " · " + edits.LeftSpan);
            Add("Drape width", edits.WidthMm);
            count = changes.Count == 1 ? "1 correction" : changes.Count + " corrections";
            Adjustments = string.Join("\n", changes);
        }
    }

    public sealed partial class NecklaceFitter
    {
        internal string ProjectionFailures(CordFitPreview fit)
        {
            var failures = new List<string>();
            void Check(string part, ClearanceReading reading)
            {
                if (!reading.Passes) failures.Add(part + "  " + reading.Label);
            }
            if (ClaspPlacementProblem(fit) is string problem) failures.Add(problem);
            Check("Cord", fit.Clearance);
            if (fit.Clasp != null) Check("Clasp", fit.Clasp.Clearance);
            if (fit.Pendant != null) Check("Pendant", fit.Pendant.Clearance);
            foreach (var finding in fit.PathFindings)
                if (finding.IsFailure) failures.Add($"Cord section {finding.Section + 1} · {finding.Explanation}");
            return string.Join("\n", failures);
        }

        bool surfaceDraft;

        // Surface edits during review belong to the proposal. They must not
        // modify the active surface choices or create separate Undo entries.
        internal NecklaceFitter CreateSurfaceDraft()
        {
            var draft = CreateInstance<NecklaceFitter>();
            draft.hideFlags = HideFlags.HideAndDontSave;
            draft.surfaceDraft = true;
            draft.surfaceChoices = surfaceChoices.Select(choice => new SurfaceChoice(choice)).ToList();
            return draft;
        }

        internal CordFitPreview ProjectOn(NecklaceFitter draft, FittingSurfacePreview surface) =>
            PreviewAutomaticFit(surface, draft.automatic);

        internal void ApplyProjection(NecklaceFitter draft, bool keep)
        {
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Project again");
            surfaceChoices = draft.surfaceChoices;
            if (keep) return;
            drapeWidthMm = 0;
            ClearShoulderLift(CordLandmark.LeftShoulder);
            ClearShoulderLift(CordLandmark.RightShoulder);
        }
    }

    public sealed partial class NecklaceFitterWindow
    {
        NecklaceFitter proposedSurfaces;
        ProjectionReview projection, displayedProjection;
        bool keepCorrections;
        CordFitPreview appliedFit;
        string projectionConfirmation, projectionFailures;
        public string ProjectionFailures => ProjectionConfirmation != null ? projectionFailures : null;
        public string ProjectionConfirmation => appliedFit != null && fitter.PreviewEditedFit() == appliedFit
            ? projectionConfirmation : null;

        public void ProjectAgain()
        {
            if (!showAutomaticFit || proposedSurfaces || VisibleCorrection != null || CurrentRequest != null ||
                fitter.PreviewEditedFit() == null) return;
            proposedSurfaces = fitter.CreateSurfaceDraft();
            keepCorrections = true;
            displayedSurfaceChoices = null;
            Refresh();
        }

        public void SetKeepCorrections(bool keep)
        {
            if (!proposedSurfaces || keepCorrections == keep) return;
            keepCorrections = keep;
            projection = null;
            Refresh();
        }

        public ProjectionReview Projection => proposedSurfaces ?
            ReviewProjection(fitter.PreviewEditedFit(), proposedSurfaces.CaptureFittingSurface()) : null;

        ProjectionReview ReviewProjection(CordFitPreview current, FittingSurfacePreview proposedSurface)
        {
            var automatic = fitter.ProjectOn(proposedSurfaces, proposedSurface);
            if (current == null || automatic == null) return projection = null;
            if (projection == null || projection.Current != current || projection.Automatic != automatic)
                projection = new ProjectionReview(fitter, current, automatic, keepCorrections);
            return projection;
        }

        public void ApplyProjection(ProjectionReview reviewed)
        {
            if (reviewed == null || reviewed != Projection) return;
            fitter.ApplyProjection(proposedSurfaces, keepCorrections);
            appliedFit = fitter.PreviewEditedFit();
            projectionConfirmation = reviewed.Confirmation;
            projectionFailures = fitter.ProjectionFailures(appliedFit);
            CancelProjection();
        }

        void DrawProjectionControls()
        {
            EditorGUILayout.LabelField("Project again", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Try a different surface below. The current fit stays on its original selection until you apply.", MessageType.Info);
            DrawFittingSurfaceControls();
            SetKeepCorrections(GUILayout.Toolbar(keepCorrections ? 0 : 1,
                new[] { "Keep corrections", "Clear corrections" }) == 0);
            var review = Projection;
            // Layout, Scene view and mouse input can all recalculate the fit.
            // Only a repaint shows the creator the new proposal.
            if (Event.current.type == EventType.Repaint) displayedProjection = review;
            if (review == null)
            {
                EditorGUILayout.HelpBox("Check the confirmed path and both fitting surfaces.", MessageType.Warning);
                if (GUILayout.Button("Cancel")) CancelProjection();
                return;
            }
            EditorGUILayout.LabelField(review.PreviewLabel, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(review.Adjustments, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Current cord  " + review.Current.Clearance.Label, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Proposed cord  " + review.Proposed.Clearance.Label, EditorStyles.wordWrappedLabel);
            DrawRemainingFailures(review.RemainingFailures);
            using var row = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("Cancel")) CancelProjection();
            if (GUILayout.Button(review.ActionLabel)) ApplyProjection(displayedProjection);
        }

        static void DrawRemainingFailures(string failures)
        {
            if (failures.Length > 0) EditorGUILayout.HelpBox("Remaining failures\n" + failures, MessageType.Warning);
            else EditorGUILayout.LabelField("No remaining clearance or path failures.");
        }

        public void CancelProjection()
        {
            if (proposedSurfaces) DestroyImmediate(proposedSurfaces);
            proposedSurfaces = null;
            displayedProjection = null;
            displayedSurfaceChoices = null;
            projection = null;
            Refresh();
        }
    }
}
