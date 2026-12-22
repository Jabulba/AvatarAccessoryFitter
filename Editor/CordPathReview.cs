using System.Collections.Generic;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum CordPathIssue { Kink, Reversal, SelfIntersection }

    public readonly struct CordPathFinding
    {
        public CordPathIssue Kind { get; }
        public int Section { get; }
        public string Explanation { get; }
        public bool IsFailure => Kind != CordPathIssue.Kink;

        internal CordPathFinding(CordPathIssue kind, int section, string explanation)
        {
            Kind = kind;
            Section = section;
            Explanation = explanation;
        }
    }

    internal static class CordPathReview
    {
        internal static IReadOnlyList<CordPathFinding> Check(CordSections sections, CordFitPreview fit)
        {
            var findings = new List<CordPathFinding>();
            CordCrossings.Find(sections, fit, findings);
            var original = sections.SourcePath;
            var path = fit.Path;
            int rim = fit.OpenCord ? 1 : 0;
            float loopReach = fit.OpenCord ? 0 : Reach(original, path);
            for (int i = rim; i < path.Count - rim; i++)
            {
                // Provisional review thresholds. Use the same physical reach
                // on either side of the corresponding section of each path.
                float reach = fit.OpenCord ? OpenReach(original, path, i) : loopReach;
                float bend = Bend(path, i, reach);
                float before = Bend(original, i, reach);
                var entering = path[i] - path[(i + path.Count - 1) % path.Count];
                var leaving = path[(i + 1) % path.Count] - path[i];
                if (bend >= 125 || Vector3.Angle(entering, leaving) >= 125)
                    findings.Add(new CordPathFinding(CordPathIssue.Reversal, i, "Cord doubles back"));
                else if (bend >= 40 && bend - before >= 30 && !fit.UnderLoad(i))
                    findings.Add(new CordPathFinding(CordPathIssue.Kink, i,
                        $"Sharp bend {bend:0.#}° (original {before:0.#}°)"));
            }
            return findings.AsReadOnly();
        }

        // Stop both samples at the same distance if either would reach
        // a real end. No incoming or outgoing segment spans a clasp gap.
        internal static float OpenReach(IReadOnlyList<Vector3> original, IReadOnlyList<Vector3> path, int section)
        {
            float reach = .016f;
            Limit(original, -1);
            Limit(original, 1);
            Limit(path, -1);
            Limit(path, 1);
            return reach;

            void Limit(IReadOnlyList<Vector3> curve, int step)
            {
                float distance = 0;
                for (int i = section; i + step >= 0 && i + step < curve.Count; i += step)
                {
                    distance += Vector3.Distance(curve[i], curve[i + step]);
                    if (distance >= reach) return;
                }
                reach = distance;
            }
        }

        internal static float Reach(IReadOnlyList<Vector3> original, IReadOnlyList<Vector3> path) =>
            Mathf.Min(.016f, Mathf.Min(Length(original), Length(path)) / 8);

        static float Length(IReadOnlyList<Vector3> curve)
        {
            float length = 0;
            for (int i = 0; i < curve.Count; i++)
                length += Vector3.Distance(curve[i], curve[(i + 1) % curve.Count]);
            return length;
        }

        internal static float Bend(IReadOnlyList<Vector3> curve, int section, float reach)
        {
            Vector3 Along(int step)
            {
                float traveled = 0;
                int i = section;
                for (int j = 0; j < curve.Count; j++)
                {
                    int next = (i + step + curve.Count) % curve.Count;
                    float length = Vector3.Distance(curve[i], curve[next]);
                    if (length > 0 && traveled + length >= reach)
                        return Vector3.Lerp(curve[i], curve[next], (reach - traveled) / length);
                    traveled += length;
                    i = next;
                }
                return curve[section];
            }

            return Vector3.Angle(curve[section] - Along(-1), Along(1) - curve[section]);
        }
    }
}
