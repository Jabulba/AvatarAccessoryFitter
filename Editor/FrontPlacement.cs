using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Search against a single pose. Each candidate runs the same projection,
    // rigid placement and manual corrections as the final accepted fit.
    internal sealed class FrontPlacement
    {
        internal readonly float DropMm, ShiftMm;
        internal readonly CordFitPreview Fit;

        internal FrontPlacement(NecklaceFitter fitter, CordFitPreview baseline, float dropMm, float shiftMm)
        {
            DropMm = dropMm;
            ShiftMm = shiftMm;
            Fit = fitter.ApplyCorrections(baseline.ProjectFront(fitter, dropMm, shiftMm), fitter.DrapeWidthMm);
        }

        internal string Problem
        {
            get
            {
                if (Fit.Pendant != null && !Fit.Pendant.Clearance.Passes) return "Pendant " + Fit.Pendant.Clearance.Label;
                if (Fit.Clasp != null && !Fit.Clasp.Clearance.Passes) return "Clasp " + Fit.Clasp.Clearance.Label;
                if (!Fit.Clearance.Passes) return "Cord " + Fit.Clearance.Label;
                foreach (var issue in Fit.PathFindings)
                    if (issue.IsFailure) return issue.Explanation;
                return null;
            }
        }

        internal FrontPlacement Nearest(NecklaceFitter fitter, CordFitPreview baseline)
        {
            // With the lock open, try to preserve the exact drop before
            // changing it. Otherwise keep the selected horizontal position.
            if (!fitter.LockHorizontalPosition && Search(true) is FrontPlacement side) return side;
            return Search(false);

            FrontPlacement Search(bool lateral)
            {
                float span = Vector3.Distance(baseline.Path[baseline.LandmarkSection(CordLandmark.RightShoulder)],
                    baseline.Path[baseline.LandmarkSection(CordLandmark.LeftShoulder)]) * 1000;
                float current = lateral ? fitter.HorizontalShiftMm - ShiftMm : fitter.FrontDropMm - DropMm;
                float limit = Mathf.Max(span, Mathf.Abs(current));
                float low = 0;
                // Use the unrounded shortfall as the first estimate, then
                // bracket both sides. Keep the previous placement in range.
                float step = Mathf.Max(.1f, (float)(Fit.Pendant?.Clearance.ShortfallMm ?? 0),
                    (float)Fit.Clearance.ShortfallMm) + .001f;
                FrontPlacement At(float delta) => new(fitter, baseline,
                    lateral ? DropMm : DropMm + delta, lateral ? ShiftMm + delta : ShiftMm);
                for (int i = 0; i < 16 && low < limit; i++)
                {
                    float high = Mathf.Min(limit, step);
                    if (Mathf.Abs(current) > low) high = Mathf.Min(high, Mathf.Abs(current));
                    FrontPlacement best = null;
                    float nearest = float.PositiveInfinity;
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        var trial = At(sign * high);
                        if (trial.Problem != null) continue;
                        float blocked = low, clear = high;
                        // A shelf often clears by exactly the measured shortfall.
                        // Probe just inside that estimate before subdividing.
                        const float resolution = .005f;
                        for (int j = 0; j < 24 && clear - blocked > resolution; j++)
                        {
                            float mid = j == 0 ? clear - resolution : (blocked + clear) * .5f;
                            var candidate = At(sign * mid);
                            if (candidate.Problem != null) blocked = mid;
                            else
                            {
                                clear = mid;
                                trial = candidate;
                            }
                        }
                        if (clear >= nearest) continue;
                        best = trial;
                        nearest = clear;
                    }
                    if (best != null) return best;
                    low = high;
                    step *= 2;
                }
                return null;
            }
        }
    }
}
