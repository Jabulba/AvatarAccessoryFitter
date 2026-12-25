using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // How far the necklace rises to lie on fur. Every amount goes from 0, which sinks in, to 1, which lies on top.
    public sealed partial class NecklaceFitter
    {
        /// <summary>Lies on small tufts and stays close to the body.</summary>
        public const float DefaultFur = .5f;
        // The rise at the default amount and at most, as a share of the shoulder width.
        const float GentleRise = .03f, FullRise = .4f;

        [SerializeField] float fur = DefaultFur, pendantFur;
        [SerializeField] bool furAtBack, overridePendantFur;

        /// <summary>How much the necklace lies on fur that is part of the body.</summary>
        public float Fur => fur;
        /// <summary>The same behind the neck. Otherwise the necklace goes under a mane there.</summary>
        public bool FurAtBack => furAtBack;
        public bool OverridePendantFur => overridePendantFur;
        /// <summary>The amount for the pendant, which follows the cord until it is chosen.</summary>
        public float PendantFur => overridePendantFur ? pendantFur : fur;

        public void SetFur(float amount)
        {
            if (!float.IsFinite(amount) || fur == (amount = Mathf.Clamp01(amount))) return;
            Record("Lie on fur");
            fur = amount;
        }

        public void SetFurAtBack(bool back)
        {
            if (furAtBack == back) return;
            Record("Lie on fur at the back");
            furAtBack = back;
        }

        /// <summary>Choose an amount for the pendant, or let it follow the cord again.</summary>
        public void SetPendantFur(float? amount)
        {
            if (amount is float value && !float.IsFinite(value)) return;
            float chosen = Mathf.Clamp01(amount.GetValueOrDefault());
            if (overridePendantFur == amount.HasValue && pendantFur == chosen) return;
            Record("Pendant on fur");
            overridePendantFur = amount.HasValue;
            pendantFur = chosen;
        }

        /// <summary>How much the necklace lies on this separate mesh. Only fur that was chosen can be less than 1.</summary>
        public float FurOn(GameObject source) => 1 - (surfaceChoices.Find(choice => choice.Source == source)?.sink ?? 0);

        public void SetFurOn(GameObject source, float amount)
        {
            var choice = surfaceChoices.Find(item => item.Source == source);
            if (choice == null || !float.IsFinite(amount) || choice.sink == (amount = 1 - Mathf.Clamp01(amount))) return;
            Record("Lie on " + source.name);
            choice.sink = amount;
        }

        /// <summary>This is fur that is separate from the body, so <see cref="SetFurOn"/> makes a difference.</summary>
        internal bool CanSinkInto(AvatarMesh mesh) => mesh.IsFur && lastBody?.Bare != null && lastBody.Body != mesh.Source;

        bool HasFurChoices => fur != DefaultFur || furAtBack || pressFur || overridePendantFur || surfaceChoices.Exists(choice => choice.sink != 0);

        void ResetFur()
        {
            fur = DefaultFur;
            pendantFur = 0;
            furAtBack = overridePendantFur = pressFur = false;
            foreach (var choice in surfaceChoices) choice.sink = 0;
        }

        // Small steps at first, where a few millimeters decide which tufts still show, and all of it at the end.
        static float FurRise(float amount) => amount >= 1 ? FullRise : Mathf.Min(GentleRise * amount / (1 - amount), FullRise);

        void AppendFur(ref Hash128 signature, FittingSurfacePreview surface)
        {
            signature.Append(Fur);
            signature.Append(PendantFur);
            signature.Append(FurAtBack ? 1 : 0);
            foreach (var selection in surface.Selections) signature.Append(FurOn(selection.Source));
        }

        /// <summary>The body has fur of its own where the necklace is, so <see cref="Fur"/> makes a difference.</summary>
        internal bool OnFur(CordFitPreview fit, bool back)
        {
            if (fit == null || lastBody?.Bare is not BodyVolume body) return false;
            var measured = lastBody.Fur ??= body.Measure(lastBody.Skin);
            return body.Lifts(measured, fit.Path, back) || fit.RigidParts.Any(part => part != fit.Clasp && body.Lifts(measured, part.Vertices, back));
        }

        /// <summary>Show this fit roughly with another amount of fur, without choosing it.</summary>
        /// <param name="source">The separate mesh this amount is for, or null for fur of the body.</param>
        internal CordFitPreview DragFur(CordFitPreview baseline, float amount, GameObject source = null, bool pendant = false)
        {
            var kept = (fur, pendantFur, overridePendantFur);
            var choice = surfaceChoices.Find(item => source && item.Source == source);
            float sink = choice?.sink ?? 0;
            if (choice != null) choice.sink = 1 - amount;
            else if (pendant) (pendantFur, overridePendantFur) = (amount, true);
            else fur = amount;
            try
            {
                // A mesh that was whole until now is still part of the clothing.
                if (choice != null && amount < 1 && lastBody?.Sunk.Exists(item => item.Source == source) == false) BodyFor(CaptureFittingSurface());
                return baseline.DragFront(frontDropMm, horizontalShiftMm, lastBody?.Bare == null ? null : Furry(lastBody, AmountsFor(lastBody))).WithCorrections(this, Corrections);
            }
            finally
            {
                (fur, pendantFur, overridePendantFur) = kept;
                if (choice != null) choice.sink = sink;
            }
        }
    }
}
