using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Everything needed to make a fit again on a copy of the avatar.</summary>
    [Serializable]
    internal sealed class PlannedFit : FitPlan
    {
        // Points at objects directly, so that a copy of the necklace or of the whole avatar finds its own.
        [SerializeField] internal FitVersion choices;
        // Where the necklace was before the fit.
        [SerializeField] internal Transform parent;
        [SerializeField] internal Vector3 position;
        [SerializeField] internal Quaternion rotation;
        [SerializeField] internal bool attachesByHand;

        internal PlannedFit With(Action<PlannedFit> change)
        {
            // Undo keeps the old one.
            var copy = (PlannedFit)MemberwiseClone();
            copy.choices = choices.Copy();
            change(copy);
            return copy;
        }
    }

    // The scene only gets the necklace in its place. NecklaceFitter.Build makes the rest.
    public sealed partial class NecklaceFitter
    {
        /// <summary>The VRChat SDK is in this project, so a fit can wait until the avatar is uploaded or played.</summary>
        public static bool CanFitOnUpload => Descriptor != null;

        FittedNecklace PlanHolder => necklace && necklace.TryGetComponent(out FittedNecklace found) ? found : null;

        internal PlannedFit Planned => PlanHolder is FittedNecklace holder && holder ? holder.plan as PlannedFit : null;

        /// <summary>The necklace gets its fit when the avatar is uploaded or played.</summary>
        public bool FitsOnUpload => Planned != null;

        /// <summary>The fit that the necklace has in the scene, or gets during the upload.</summary>
        internal FitVersion CurrentFit => BakedVersion ?? Planned?.choices;

        /// <summary>Put the necklace in its place and remember this fit for the upload and for Play mode. This is one step to undo.</summary>
        public bool FitOnUpload(bool overwriteEdits = false) => FitOnUpload(null, overwriteEdits);

        internal bool FitOnUpload(Func<BakeReview, bool> confirm, bool overwriteEdits = false)
        {
            HistoryConflicts = Array.Empty<string>();
            var fit = PathConfirmed ? PreviewEditedFit() : null;
            Progress.Report(.3f);
            var review = ReviewBake(fit, true);
            Progress.Report(.5f);
            LastBakeError = review.Problem;
            if (review.HardStop != null || review.Failures.Count > 0 && confirm?.Invoke(review) != true) return false;
            LastBakeError = null;
            return AsOneStep("Apply necklace fit", () =>
            {
                Undo.RegisterCompleteObjectUndo(this, "Apply necklace fit");
                if (BakedVersion != null)
                {
                    // An earlier fit changed the necklace itself. Bring the original back, but keep what the user chose.
                    var draft = CaptureChoices(true);
                    draft.swing = new SavedSwing { settings = swing.Copy() };
                    if (!ChangeFit(null, SetupAction.Restore, overwriteEdits))
                    {
                        LastBakeError = HistoryProblem;
                        return false;
                    }
                    LoadChoices(draft, SharedMesh(cord));
                    fit = PathConfirmed ? PreviewEditedFit() : null;
                    if (fit == null) throw new InvalidOperationException(PathProblem ?? AutomaticFitProblem);
                }
                var root = necklace.transform;
                var plan = (Planned ?? new PlannedFit { choices = new FitVersion(), parent = root.parent, position = root.localPosition, rotation = root.localRotation }).With(next =>
                {
                    next.choices = CaptureChoices(true);
                    next.choices.failures = review.FailedChecks.ToArray();
                    next.choices.advisories = review.Advisories.ToArray();
                    next.choices.measuredClearanceMm = fit.Clearance.MeasuredMm;
                    next.choices.swing = new SavedSwing { settings = swing.Copy() };
                });
                var (position, rotation) = RootPose(fit);
                Progress.Report(.7f);
                Undo.RecordObject(root, "Apply necklace fit");
                MoveRoot(root, position, rotation);
                KeepOverride(root);
                if (!PlanHolder) Undo.AddComponent<FittedNecklace>(necklace);
                Remember(plan);
                return true;
            });
        }

        void Remember(PlannedFit plan)
        {
            var holder = PlanHolder;
            Undo.RegisterCompleteObjectUndo(holder, "Apply necklace fit");
            holder.plan = plan;
            EditorUtility.SetDirty(holder);
            KeepOverride(holder);
        }

        bool AsOneStep(string action, Func<bool> change)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            bool done = false;
            try { done = change(); }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException) { LastBakeError = "Cannot apply this fit. " + error.Message; }
            finally
            {
                Undo.FlushUndoRecordObjects();
                if (done)
                {
                    Undo.SetCurrentGroupName(action);
                    Undo.CollapseUndoOperations(group);
                }
                else Undo.RevertAllDownToGroup(group);
                Undo.IncrementCurrentGroup();
            }
            return done;
        }

        /// <summary>Every other way to change the necklace starts from the original.</summary>
        bool WithoutPlan(string action, Func<bool> change) => !PlanHolder ? change() : AsOneStep(action, () =>
        {
            TakeOffPlan(action);
            return change();
        });

        void TakeOffPlan(string action)
        {
            var root = necklace.transform;
            // Under another parent the old position means nothing.
            if (Planned is PlannedFit plan && plan.parent == root.parent)
            {
                Undo.RecordObject(root, action);
                root.SetLocalPositionAndRotation(plan.position, plan.rotation);
                KeepOverride(root);
            }
            Undo.DestroyObjectImmediate(PlanHolder);
        }

        /// <summary>The upload would make exactly this fit, and the necklace is already where that puts it.</summary>
        bool Plans(CordFitPreview fit)
        {
            var root = necklace.transform;
            var (position, rotation) = RootPose(fit);
            if ((position - root.position).sqrMagnitude > 1e-10f || Quaternion.Angle(rotation, root.rotation) > .01f) return false;
            FitVersion now = CaptureChoices(true), then = Planned.choices;
            // Following the marks on the mesh rounds them.
            float limit = geometry.Mesh.bounds.size.magnitude * 1e-4f;
            return Close(now.landmarks, then.landmarks) && Close(now.guides, then.guides) && Rest(now) == Rest(then);

            bool Close(Vector3[] a, Vector3[] b) => a.Length == b.Length && a.Zip(b, Vector3.Distance).All(distance => distance <= limit);

            static string Rest(FitVersion version)
            {
                var rest = version.Copy();
                rest.landmarks = rest.guides = null;
                rest.anchors = null;
                rest.failures = null;
                rest.advisories = null;
                rest.setup = null;
                rest.swing = null;
                rest.measuredClearanceMm = 0;
                rest.breathingChosen = false;
                return JsonUtility.ToJson(rest);
            }
        }

        /// <summary>Remember how the necklace should move. The upload adds the PhysBone.</summary>
        bool RememberSwing(SwingSettings settings)
        {
            if (settings.on)
            {
                var fit = PathConfirmed ? PreviewEditedFit() : null;
                Progress.Report(.3f);
                if (fit == null || !Wears(fit)) SwingError = "Apply the fit again first. The necklace or the avatar changed.";
                else
                    try { PlanUsableSwing(fit, settings, AdviseSwing(fit)); }
                    catch (InvalidOperationException error) { SwingError = "Cannot set up the swing. " + error.Message; }
                Progress.Report(.7f);
                if (SwingError != null) return false;
            }
            return AsOneStep("Set up swing", () =>
            {
                Undo.RegisterCompleteObjectUndo(this, "Set up swing");
                swing = settings.Copy();
                Remember(Planned.With(plan => plan.choices.swing = new SavedSwing { settings = swing.Copy() }));
                return true;
            });
        }

        /// <summary>The necklace with this fit. A fit that waits for the upload has not moved anything in the scene but the necklace itself.</summary>
        CandidatePose PoseIn(CordFitPreview fit)
        {
            var pose = new CandidatePose();
            if (BakedVersion == null) PlaceParts(fit, pose.Copy);
            return pose;
        }
    }
}
