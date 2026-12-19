using System;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum LiftSpan { Local, Narrow, Spread }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] float rightShoulderLiftMm, leftShoulderLiftMm;
        [SerializeField] LiftSpan rightShoulderSpan, leftShoulderSpan;
        CordFitPreview editedFit, editedBaseline;
        (float right, float left, LiftSpan rightSpan, LiftSpan leftSpan) editedLifts;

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

        internal CordFitPreview PreviewEditedFit(CordFitPreview baseline)
        {
            if (baseline == null || (rightShoulderLiftMm == 0 && leftShoulderLiftMm == 0)) return baseline;
            var lifts = (rightShoulderLiftMm, leftShoulderLiftMm, rightShoulderSpan, leftShoulderSpan);
            if (editedBaseline == baseline && editedLifts == lifts) return editedFit;

            editedFit = baseline.WithShoulderLifts(this, rightShoulderLiftMm, leftShoulderLiftMm,
                rightShoulderSpan, leftShoulderSpan);
            editedBaseline = baseline;
            editedLifts = lifts;
            return editedFit;
        }
    }
}
