using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum FrontHandle { Drop, Horizontal, Width }

    public sealed partial class NecklaceFitterWindow
    {
        FrontPlacement requestedFront, proposedFront;
        CordFitPreview placementSource;
        public CordFitPreview RequestedPlacement => CurrentRequest?.Fit;
        public CordFitPreview ProposedPlacement => CurrentRequest == null ? null : proposedFront?.Fit;
        public string PlacementExplanation => CurrentRequest == null ? null : requestedFront.Problem +
            (RequiresUnlock ? " No nearby drop cleared the locked position. Accepting unlocks horizontal position." : "");
        bool RequiresUnlock => proposedFront != null && requestedFront.Fit.LockHorizontalPosition && !proposedFront.Fit.LockHorizontalPosition;

        FrontPlacement CurrentRequest
        {
            get
            {
                if (requestedFront != null && (!showAutomaticFit || placementSource != fitter.PreviewEditedFit()))
                    DeclinePlacement();
                return requestedFront;
            }
        }

        public void RequestFrontDrop(float millimeters)
        {
            if (!showAutomaticFit || !float.IsFinite(millimeters)) return;
            var baseline = fitter.PreviewAutomaticFit();
            if (baseline == null) return;
            placementSource = fitter.PreviewEditedFit(baseline);
            requestedFront = new FrontPlacement(fitter, baseline, millimeters, fitter.HorizontalShiftMm);
            if (requestedFront.Problem == null)
            {
                fitter.SetFrontDrop(millimeters);
                DeclinePlacement();
                return;
            }
            proposedFront = requestedFront.Nearest(fitter, baseline);
            Refresh();
        }

        public void DeclinePlacement()
        {
            requestedFront = proposedFront = null;
            placementSource = null;
            Refresh();
        }

        public void AcceptPlacement()
        {
            if (CurrentRequest != null && proposedFront != null)
                fitter.SetFrontPlacement(proposedFront.DropMm, proposedFront.ShiftMm, proposedFront.Fit.LockHorizontalPosition);
            DeclinePlacement();
        }

        void DrawPlacementChoice()
        {
            string Description(FrontPlacement placement) =>
                $"Drop {placement.DropMm:0.###} mm · Lateral shift {placement.Fit.HorizontalShiftMm:+0.###;-0.###;0} mm";
            EditorGUILayout.LabelField("Requested placement", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(Description(requestedFront));
            EditorGUILayout.HelpBox(PlacementExplanation, MessageType.Warning);
            if (proposedFront == null)
                EditorGUILayout.HelpBox("No clear placement found nearby. Try another drop or adjust the fitting surface.", MessageType.Info);
            else
            {
                EditorGUILayout.LabelField("Proposed placement", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(Description(proposedFront));
                var change = (proposedFront.Fit.Front - requestedFront.Fit.Front) * 1000;
                var right = proposedFront.Fit.Right;
                float outward = Vector3.Dot(change, proposedFront.Fit.Forward);
                string Move(float amount, string positive, string negative) => Mathf.Abs(amount) < .0005f ? "" :
                    $" {Mathf.Abs(amount):0.###} mm {(amount > 0 ? positive : negative)}.";
                EditorGUILayout.HelpBox("Every fitted part meets its minimum." +
                    Move(change.y, "higher", "lower") + Move(Vector3.Dot(change, right), "right", "left") +
                    Move(outward, "forward", "back"), MessageType.Info);
            }
            using var row = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("Keep previous placement")) DeclinePlacement();
            if (proposedFront != null && GUILayout.Button(RequiresUnlock ? "Unlock and accept placement" : "Accept placement")) AcceptPlacement();
        }

        FrontHandle? draggingFront;
        public CordFitPreview FrontDragPreview { get; private set; }
        CordFitPreview dragBaseline;
        float dragStartMm, dragTargetMm;

        float FrontValue(FrontHandle handle) => handle switch
        {
            FrontHandle.Drop => fitter.FrontDropMm,
            FrontHandle.Width => fitter.DrapeWidthMm,
            _ => fitter.HorizontalShiftMm
        };

        float LiveFrontValue(FrontHandle handle) => draggingFront == handle ? dragTargetMm : FrontValue(handle);

        public void BeginFrontDrag(FrontHandle handle)
        {
            if (handle == FrontHandle.Horizontal && fitter.LockHorizontalPosition) return;
            StartFrontDrag(handle);
        }

        // Moving the sideways slider is itself the decision to release the lock.
        void StartFrontDrag(FrontHandle handle)
        {
            draggingFront = handle;
            dragStartMm = dragTargetMm = FrontValue(handle);
            dragBaseline = fitter.PreviewAutomaticFit();
        }

        public void UpdateFrontDrag(float displacementMm)
        {
            if (draggingFront == null || dragBaseline == null || !float.IsFinite(displacementMm)) return;
            dragTargetMm = dragStartMm + Mathf.Round(displacementMm * 10) * .1f;
            if (!float.IsFinite(dragTargetMm)) return;
            var edits = fitter.Corrections;
            edits.WidthMm = dragTargetMm;
            FrontDragPreview = draggingFront == FrontHandle.Width ? dragBaseline.WithCorrections(fitter, edits) :
                new FrontPlacement(fitter, dragBaseline, LiveFrontValue(FrontHandle.Drop), LiveFrontValue(FrontHandle.Horizontal),
                    dragBaseline.OnAvatar).Fit;
            Refresh();
        }

        public void EndFrontDrag()
        {
            // On an avatar the fit clears the body at any height, so there is nothing to negotiate.
            if (draggingFront == FrontHandle.Drop && dragTargetMm != dragStartMm)
            {
                if (dragBaseline?.OnAvatar == true) fitter.SetFrontDrop(dragTargetMm);
                else RequestFrontDrop(dragTargetMm);
            }
            if (draggingFront == FrontHandle.Horizontal && dragTargetMm != dragStartMm)
                fitter.SetFrontPlacement(fitter.FrontDropMm, dragTargetMm, fitter.LockHorizontalPosition && dragTargetMm == 0);
            if (draggingFront == FrontHandle.Width) fitter.SetDrapeWidth(dragTargetMm);
            draggingFront = null;
            FrontDragPreview = dragBaseline = null;
            Refresh();
        }
    }
}
