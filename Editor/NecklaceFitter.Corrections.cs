using System;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum LiftSpan { Local, Narrow, Spread }

    public sealed partial class CordFitPreview
    {
        internal int WidthHandleSection { get; private set; } = -1;

        // Follow the two real front spans by arc length. Taper to zero at
        // each shoulder and at the attachment (both rims of an open front).
        float[] WidthWeights()
        {
            int start = LandmarkSection(CordLandmark.Front);
            int right = LandmarkSection(CordLandmark.RightShoulder);
            int left = LandmarkSection(CordLandmark.LeftShoulder);
            int n = Path.Count;
            var weights = new float[n];
            for (int step = -1; step <= 1; step += 2)
            {
                int At(int i) => (start + i * step + n) % n;
                int first = OpenCord && Mathf.Abs(At(1) - start) > 1 ? 1 : 0;
                var length = new float[n];
                int end = first;
                while (end < n - 1 && At(end) != right && At(end) != left)
                {
                    if (OpenCord && Mathf.Abs(At(end + 1) - At(end)) > 1) break;
                    length[end + 1] = length[end] + Vector3.Distance(Path[At(end)], Path[At(end + 1)]);
                    end++;
                }
                if (end <= first + 1 || length[end] <= 0) continue;
                int middle = first + 1;
                while (middle + 1 < end && length[middle] + length[middle + 1] < length[end]) middle++;
                bool isRight = At(end) == right;
                if (isRight) WidthHandleSection = At(middle);
                for (int i = first + 1; i < end; i++)
                {
                    float weight = i < middle ? Mathf.InverseLerp(0, length[middle], length[i])
                        : Mathf.InverseLerp(length[end], length[middle], length[i]);
                    weights[At(i)] = Mathf.SmoothStep(0, isRight ? 1 : -1, weight);
                }
            }
            return weights;
        }
    }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] float drapeWidthMm;
        public float DrapeWidthMm => drapeWidthMm;

        public void SetDrapeWidth(float millimeters)
        {
            if (!float.IsFinite(millimeters) || drapeWidthMm == millimeters) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Adjust drape width");
            drapeWidthMm = millimeters;
        }

        [SerializeField] float rightShoulderLiftMm, leftShoulderLiftMm;
        [SerializeField] LiftSpan rightShoulderSpan, leftShoulderSpan;
        CordFitPreview editedFit, editedBaseline;
        (float width, float right, float left, LiftSpan rightSpan, LiftSpan leftSpan) editedCorrections;

        public LiftSpan ShoulderSpan(CordLandmark shoulder) => SpanFor(shoulder);

        public void SetLiftSpan(CordLandmark shoulder, LiftSpan span)
        {
            ref var current = ref SpanFor(shoulder);
            if (current == span) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Change shoulder lift span");
            current = span;
        }

        ref LiftSpan SpanFor(CordLandmark shoulder)
        {
            if (shoulder == CordLandmark.RightShoulder) return ref rightShoulderSpan;
            if (shoulder == CordLandmark.LeftShoulder) return ref leftShoulderSpan;
            throw new ArgumentOutOfRangeException(nameof(shoulder));
        }

        public float ShoulderLiftMm(CordLandmark shoulder) => LiftFor(shoulder);

        public void SetShoulderLift(CordLandmark shoulder, float millimeters) =>
            SetShoulderLift(shoulder, millimeters, true);

        internal void SetShoulderLift(CordLandmark shoulder, float millimeters, bool recordUndo)
        {
            ref float lift = ref LiftFor(shoulder);
            if (!float.IsFinite(millimeters) || millimeters == lift) return;
            if (recordUndo)
            {
                Undo.IncrementCurrentGroup();
                Undo.RegisterCompleteObjectUndo(this, "Adjust " + ObjectNames.NicifyVariableName(shoulder.ToString()).ToLowerInvariant());
            }
            lift = millimeters;
        }

        public void ResetShoulderLift(CordLandmark shoulder)
        {
            if (LiftFor(shoulder) == 0 && SpanFor(shoulder) == LiftSpan.Local) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Reset shoulder lift");
            LiftFor(shoulder) = 0;
            SpanFor(shoulder) = LiftSpan.Local;
        }

        ref float LiftFor(CordLandmark shoulder)
        {
            if (shoulder == CordLandmark.RightShoulder) return ref rightShoulderLiftMm;
            if (shoulder == CordLandmark.LeftShoulder) return ref leftShoulderLiftMm;
            throw new ArgumentOutOfRangeException(nameof(shoulder));
        }

        public CordFitPreview PreviewEditedFit() => PreviewEditedFit(PreviewAutomaticFit());

        internal CordFitPreview ApplyCorrections(CordFitPreview baseline, float widthMm) =>
            widthMm == 0 && rightShoulderLiftMm == 0 && leftShoulderLiftMm == 0 ? baseline :
            baseline.WithCorrections(this, widthMm, rightShoulderLiftMm, leftShoulderLiftMm, rightShoulderSpan, leftShoulderSpan);

        internal CordFitPreview PreviewEditedFit(CordFitPreview baseline)
        {
            if (baseline == null) return null;
            var corrections = (drapeWidthMm, rightShoulderLiftMm, leftShoulderLiftMm, rightShoulderSpan, leftShoulderSpan);
            if (editedBaseline == baseline && editedCorrections == corrections) return editedFit;

            editedFit = ApplyCorrections(baseline, drapeWidthMm);
            editedBaseline = baseline;
            editedCorrections = corrections;
            return editedFit;
        }
    }
}
