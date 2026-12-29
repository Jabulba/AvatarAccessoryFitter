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
        [SerializeField] internal bool attachesByHand;
        [SerializeField] internal bool keepsPlacement;
        // Earlier versions moved the necklace. Keep their original placement on file
        // until the user removes the fit, even when they save the scene again.
        [SerializeField] internal Transform parent;
        [SerializeField] internal Vector3 position;
        [SerializeField] internal Quaternion rotation;

        internal PlannedFit With(Action<PlannedFit> change)
        {
            // Undo keeps the old one.
            var copy = (PlannedFit)MemberwiseClone();
            copy.choices = choices.Copy();
            change(copy);
            return copy;
        }
    }

    // The scene only gets the choices. NecklaceFitter.Build fits the copy of the avatar.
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

        /// <summary>Remember this fit for the upload and for Play mode. This is one step to undo.</summary>
        public bool FitOnUpload(bool overwriteEdits = false, bool restorePermanent = false) =>
            FitOnUpload(null, overwriteEdits, restorePermanent);

        internal bool FitOnUpload(Func<BakeReview, bool> confirm, bool overwriteEdits = false, bool restorePermanent = false)
        {
            HistoryConflicts = Array.Empty<string>();
            if (!CanFitOnUpload)
            {
                LastBakeError = "Install the VRChat Avatars SDK to fit on upload, or choose Change the necklace for good in Advanced options.";
                return false;
            }
            if (!restorePermanent && BakedVersion != null)
            {
                LastBakeError = "This necklace has a permanent fit. Choose Restore Original and Fit on Upload to replace it.";
                return false;
            }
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
                if (restorePermanent && BakedVersion != null)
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
                var plan = (Planned ?? new PlannedFit { choices = new FitVersion(), keepsPlacement = true }).With(next =>
                {
                    next.choices = CaptureChoices(true);
                    next.choices.failures = review.FailedChecks.ToArray();
                    next.choices.advisories = review.Advisories.ToArray();
                    next.choices.measuredClearanceMm = fit.Clearance.MeasuredMm;
                    next.choices.swing = new SavedSwing { settings = swing.Copy() };
                });
                Progress.Report(.7f);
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
            Undo.DestroyObjectImmediate(PlanHolder);
            return change();
        });

        /// <summary>The upload will use the same choices as the preview.</summary>
        bool Plans()
        {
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

        /// <summary>Place the preview copies where they will be on upload.</summary>
        CandidatePose PoseIn(CordFitPreview fit)
        {
            var pose = new CandidatePose();
            if (BakedVersion == null) PlaceParts(fit, pose.Copy);
            return pose;
        }
    }
}
