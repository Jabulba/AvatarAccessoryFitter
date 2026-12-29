using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    [Serializable]
    public sealed class FailedFitCheck
    {
        [SerializeField] string part, check, message;
        [SerializeField] double measuredMm, requestedMm;
        public string Part => part;
        public string Check => check;
        public double MeasuredMm => measuredMm;
        public double RequestedMm => requestedMm;
        public string Message => message;
        /// <summary>Where the gap is too small. This is only known right after measuring.</summary>
        [field: NonSerialized] internal ClearanceReading? Reading { get; set; }

        internal FailedFitCheck(string part, string check, string message, double measured, double requested)
        {
            this.part = part;
            this.check = check;
            this.message = message;
            measuredMm = measured;
            requestedMm = requested;
        }
    }

    public sealed class BakeReview
    {
        public string HardStop { get; internal set; }
        readonly List<FailedFitCheck> failures = new();
        public IReadOnlyList<FailedFitCheck> FailedChecks => failures.AsReadOnly();
        public IReadOnlyList<string> Failures => failures.Select(f => f.Message).ToArray();
        readonly List<string> advisories = new();
        public IReadOnlyList<string> Advisories => advisories.AsReadOnly();

        internal void Fail(string part, string check, string message, double measured = 0, double requested = 0) =>
            Fail(new FailedFitCheck(part, check, message, measured, requested));

        internal void Fail(FailedFitCheck failure) => failures.Add(failure);

        internal void Advise(string message) => advisories.Add(message);

        internal void CheckClearance(string part, ClearanceReading reading)
        {
            if (reading.Passes) return;
            string consequence = reading.MeasuredMm < 0 ? "The part clips into the surface." :
                "The smaller gap leaves less room for motion.";
            string correction = part switch
            {
                "Clasp" => "Check the back mark or override the clasp clearance.",
                "Pendant" => "Change the front drop or override the pendant clearance.",
                "Charm" => "Change the front drop or override the clearance of the pendant and charms.",
                _ => "Lift the affected section or adjust cord clearance."
            };
            Fail(new FailedFitCheck(part, "clearance", $"{part} clearance · {reading.Label}. {consequence} {correction}",
                reading.MeasuredMm, reading.RequestedMm) { Reading = reading });
        }

        // Clearance has a minimum. Deviations in placement, thickness
        // and rigid shape have a maximum. Compare unrounded violations.
        static double Severity(FailedFitCheck failure) => failure.Check switch
        {
            "clearance" => failure.RequestedMm - failure.MeasuredMm,
            "placement" or "thickness" or "shape" => failure.MeasuredMm - failure.RequestedMm,
            _ => 0
        };

        // Generating the mesh rounds its vertices, which is no new risk.
        const double RoundingMm = .0005;

        internal bool Includes(BakeReview result) => result.HardStop == null && result.failures.All(actual =>
            actual.Check == "clearance" && Severity(actual) <= RoundingMm ||
            failures.Any(reviewed => reviewed.Part == actual.Part && reviewed.Check == actual.Check &&
                Severity(actual) <= Severity(reviewed) + RoundingMm));

        internal string Problem => HardStop ?? (failures.Count == 0 ? null : string.Join("\n", Failures));
    }
}
