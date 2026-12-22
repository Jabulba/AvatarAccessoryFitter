using System.Collections.Generic;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Search against a single pose. Each candidate runs the same projection,
    // rigid placement and manual corrections as the final accepted fit.
    internal sealed class FrontPlacement
    {
        internal readonly float DropMm, ShiftMm;
        internal readonly CordFitPreview Fit;
        readonly NecklaceFitter fitter;
        BakeReview candidate;

        internal FrontPlacement(NecklaceFitter fitter, CordFitPreview baseline, float dropMm, float shiftMm, bool rough = false)
        {
            this.fitter = fitter;
            DropMm = dropMm;
            ShiftMm = shiftMm;
            Fit = baseline.ProjectFront(dropMm, shiftMm, rough).WithCorrections(fitter, fitter.Corrections);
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
                // A clear ideal path may still distort a rigid part or lose
                // its connection when expressed by the actual mesh and TRS.
                return (candidate ??= fitter.ReviewFit(Fit)).Problem;
            }
        }

        ClearanceReading WorstGap
        {
            get
            {
                var worst = Fit.Clearance;
                if (Fit.Pendant != null && Fit.Pendant.Clearance.ShortfallMm > worst.ShortfallMm) worst = Fit.Pendant.Clearance;
                if (Fit.Clasp != null && Fit.Clasp.Clearance.ShortfallMm > worst.ShortfallMm) worst = Fit.Clasp.Clearance;
                return worst;
            }
        }

        // Sample inside openings as well as at increasing distances. A
        // blocked endpoint on each of two separate fins does not imply
        // that the interval between them is blocked. Project the nearby
        // triangle extents along the travel axis of the limiting contact.
        IEnumerable<float> Distances(Vector3 axis, float previous, float limit)
        {
            var distances = new SortedSet<float> { limit };
            if (previous > 0) distances.Add(previous);
            var gap = WorstGap;
            float step = Mathf.Max(.1f, (float)gap.ShortfallMm) + .001f;
            for (int i = 0; i < 16 && step < limit; i++, step *= 2) distances.Add(step);

            var cuts = new SortedSet<float>();
            var witness = gap.SurfacePoint;
            foreach (var face in Fit.ExposedTriangles)
            {
                var bounds = new Bounds(face.A, Vector3.zero);
                bounds.Encapsulate(face.B);
                bounds.Encapsulate(face.C);
                bounds.Expand(.004f);
                if (!bounds.IntersectRay(new Ray(witness, axis)) &&
                    !bounds.IntersectRay(new Ray(witness, -axis))) continue;
                float a = Vector3.Dot(face.A - witness, axis) * 1000;
                float b = Vector3.Dot(face.B - witness, axis) * 1000;
                float c = Vector3.Dot(face.C - witness, axis) * 1000;
                cuts.Add(Mathf.Min(a, Mathf.Min(b, c)));
                cuts.Add(Mathf.Max(a, Mathf.Max(b, c)));
            }
            float last = float.NegativeInfinity;
            foreach (float cut in cuts)
            {
                float middle = Mathf.Abs((last + cut) * .5f);
                if (middle > 0 && middle <= limit && cut - last > .005f) distances.Add(middle);
                last = cut;
            }
            return distances;
        }

        internal FrontPlacement Nearest(NecklaceFitter fitter, CordFitPreview baseline)
        {
            const float resolution = .005f;
            float span = Vector3.Distance(baseline.Path[baseline.LandmarkSection(CordLandmark.RightShoulder)],
                baseline.Path[baseline.LandmarkSection(CordLandmark.LeftShoulder)]) * 1000;
            FrontPlacement At(float drop, float shift) => new(fitter, baseline, drop, shift);

            // First try every constraint with the lock retained. If the lock
            // cannot hold, the window must explicitly offer to release it.
            FrontPlacement best = null;
            var vertical = Search(false);
            if (vertical != null && fitter.LockHorizontalPosition) return vertical;
            best = vertical;
            var lateral = Search(true);
            if (lateral != null) return lateral;
            if (best == null || best == vertical) return best;

            // A lateral probe can clear one obstacle and uncover another.
            // Minimize the change in drop first, then the remaining shift.
            var raised = Refine(best, DropMm, false);
            return Refine(raised, ShiftMm, true);

            FrontPlacement Search(bool sideways)
            {
                float origin = sideways ? ShiftMm : DropMm;
                float current = Mathf.Abs((sideways ? fitter.HorizontalShiftMm : fitter.FrontDropMm) - origin);
                float limit = Mathf.Max(span, current);
                float low = 0;
                foreach (float high in Distances(sideways ? Fit.Right : Vector3.down, current, limit))
                {
                    FrontPlacement nearest = null;
                    float distance = float.PositiveInfinity;
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        var trial = sideways ? At(DropMm, origin + sign * high) : At(origin + sign * high, ShiftMm);
                        if (trial.Problem != null)
                        {
                            if (sideways) CheckCombined(trial);
                            continue;
                        }
                        trial = Refine(trial, origin + sign * low, sideways);
                        float d = Mathf.Abs((sideways ? trial.ShiftMm : trial.DropMm) - origin);
                        if (d >= distance) continue;
                        nearest = trial;
                        distance = d;
                    }
                    if (nearest != null) return nearest;
                    low = high;
                }
                return null;
            }

            void CheckCombined(FrontPlacement trial)
            {
                var gap = trial.WorstGap;
                float normal = gap.SurfaceNormal.y;
                if (gap.Passes || Mathf.Abs(normal) < .001f) return;
                float delta = ((float)gap.ShortfallMm + .001f) / normal;
                if (Mathf.Abs(delta) > span || best != null && Mathf.Abs(delta) >= Mathf.Abs(best.DropMm - DropMm)) return;
                var candidate = At(DropMm - delta, trial.ShiftMm);
                if (candidate.Problem == null) best = candidate;
            }

            FrontPlacement Refine(FrontPlacement clear, float blocked, bool sideways)
            {
                float pass = sideways ? clear.ShiftMm : clear.DropMm;
                for (int j = 0; j < 24 && Mathf.Abs(pass - blocked) > resolution; j++)
                {
                    // A flat shelf often clears by exactly the measured shortfall.
                    float mid = j == 0 ? Mathf.MoveTowards(pass, blocked, resolution) : (blocked + pass) * .5f;
                    var candidate = sideways ? At(clear.DropMm, mid) : At(mid, clear.ShiftMm);
                    if (candidate.Problem != null) blocked = mid;
                    else
                    {
                        pass = mid;
                        clear = candidate;
                    }
                }
                return clear;
            }
        }
    }
}
