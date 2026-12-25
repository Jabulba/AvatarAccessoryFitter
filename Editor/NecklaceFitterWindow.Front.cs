using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum FrontHandle { Drop, Horizontal, Width }

    public sealed partial class NecklaceFitterWindow
    {
        FrontHandle? draggingFront;
        public CordFitPreview FrontDragPreview { get; private set; }
        /// <summary>The rough fit in view while a slider moves, and after that until the exact one is ready.</summary>
        CordFitPreview Moving => FrontDragPreview ?? (stale ? letGo : null);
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
            step = FitStep.Adjust;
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
            edits.WidthMm = LiveFrontValue(FrontHandle.Width);
            var moved = draggingFront == FrontHandle.Width ? dragBaseline
                : dragBaseline.DragFront(LiveFrontValue(FrontHandle.Drop), LiveFrontValue(FrontHandle.Horizontal));
            FrontDragPreview = moved.WithCorrections(fitter, edits);
            Refresh();
        }

        public void EndFrontDrag()
        {
            var last = FrontDragPreview;
            if (draggingFront is FrontHandle handle) CommitFront(handle, dragTargetMm);
            CancelFrontDrag();
            letGo = last;
        }

        float? gapDraft;

        /// <summary>Show the necklace at this distance from the body while the slider moves.</summary>
        public void DragCordClearance(float millimeters)
        {
            if (!float.IsFinite(millimeters)) return;
            if (gapDraft == null) dragBaseline = fitter.PreviewAutomaticFit();
            if (dragBaseline == null || gapDraft == millimeters) return;
            gapDraft = millimeters;
            FrontDragPreview = fitter.DragClearance(dragBaseline, millimeters);
            Refresh();
        }

        public void EndCordClearanceDrag()
        {
            if (gapDraft is not float gap) return;
            var last = FrontDragPreview;
            CancelFrontDrag();
            CommitCordClearance(gap);
            letGo = last;
        }

        (GameObject Source, bool Pendant, float Amount)? furDraft;

        /// <summary>Show the necklace on this much fur while the slider moves.</summary>
        public void DragFur(float amount, GameObject source = null, bool pendant = false)
        {
            if (!float.IsFinite(amount)) return;
            if (furDraft == null) dragBaseline = fitter.PreviewAutomaticFit();
            if (dragBaseline == null || furDraft == (source, pendant, amount)) return;
            furDraft = (source, pendant, amount);
            FrontDragPreview = fitter.DragFur(dragBaseline, amount, source, pendant);
            Refresh();
        }

        public void EndFurDrag()
        {
            if (furDraft is not var (source, pendant, amount)) return;
            var last = FrontDragPreview;
            CancelFrontDrag();
            CommitFur(amount, source, pendant);
            letGo = last;
        }

        void CommitFur(float amount, GameObject source, bool pendant)
        {
            if (source) fitter.SetFurOn(source, amount);
            else if (pendant) fitter.SetPendantFur(amount);
            else fitter.SetFur(amount);
            Refresh();
        }

        void CommitFront(FrontHandle handle, float millimeters)
        {
            if (handle == FrontHandle.Drop) fitter.SetFrontDrop(millimeters);
            else if (handle == FrontHandle.Horizontal) fitter.SetHorizontalShift(millimeters);
            else fitter.SetDrapeWidth(millimeters);
            Refresh();
        }

        void CancelFrontDrag()
        {
            draggingFront = null;
            gapDraft = null;
            furDraft = null;
            FrontDragPreview = dragBaseline = letGo = null;
            Refresh();
        }
    }
}
