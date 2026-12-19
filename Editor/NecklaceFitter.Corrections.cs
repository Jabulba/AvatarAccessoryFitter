using System;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        [SerializeField] float rightShoulderLiftMm, leftShoulderLiftMm;
        CordFitPreview editedFit, editedBaseline;
        float editedRightLift, editedLeftLift;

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
            if (editedBaseline == baseline && editedRightLift == rightShoulderLiftMm &&
                editedLeftLift == leftShoulderLiftMm) return editedFit;

            editedFit = baseline.WithShoulderLifts(this, rightShoulderLiftMm, leftShoulderLiftMm);
            editedBaseline = baseline;
            editedRightLift = rightShoulderLiftMm;
            editedLeftLift = leftShoulderLiftMm;
            return editedFit;
        }
    }
}
