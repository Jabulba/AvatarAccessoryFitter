using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum FrontHandle { Drop, Horizontal, Width }

    public sealed partial class NecklaceFitterWindow
    {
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
            if (draggingFront is FrontHandle handle) CommitFront(handle, dragTargetMm);
            CancelFrontDrag();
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
            FrontDragPreview = dragBaseline = null;
            Refresh();
        }
    }
}
