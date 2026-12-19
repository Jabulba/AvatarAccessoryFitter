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
            var original = sections.OriginalPath;
            var path = fit.Path;
            float reach = Reach(original, path);
            for (int i = 0; i < path.Count; i++)
            {
                // Provisional review thresholds. Use the same physical reach
                // on either side of the corresponding section of each path.
                float bend = Bend(path, i, reach);
                float before = Bend(original, i, reach);
                var entering = path[i] - path[(i + path.Count - 1) % path.Count];
                var leaving = path[(i + 1) % path.Count] - path[i];
                if (bend >= 125 || Vector3.Angle(entering, leaving) >= 125)
                    findings.Add(new CordPathFinding(CordPathIssue.Reversal, i, "Cord doubles back"));
                else if (bend >= 40 && bend - before >= 30)
                    findings.Add(new CordPathFinding(CordPathIssue.Kink, i,
                        $"Sharp bend {bend:0.#}° (original {before:0.#}°)"));
            }
            return findings.AsReadOnly();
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
                float remaining = reach;
                int i = section;
                for (int j = 0; j < curve.Count; j++)
                {
                    int next = (i + step + curve.Count) % curve.Count;
                    float length = Vector3.Distance(curve[i], curve[next]);
                    if (length > 0 && length >= remaining)
                        return Vector3.Lerp(curve[i], curve[next], remaining / length);
                    remaining -= length;
                    i = next;
                }
                return curve[section];
            }

            return Vector3.Angle(curve[section] - Along(-1), Along(1) - curve[section]);
        }
    }
}
