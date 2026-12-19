using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // All distances are in world metres. The shoulder marks define the
    // transverse axis even if the avatar faces away from world forward.
    internal sealed class CordDrape
    {
        readonly Vector3 center, right, forward;
        readonly float reach;
        readonly FittingSurfacePreview surface;

        internal CordDrape(Vector3[] marks, FittingSurfacePreview surface)
        {
            this.surface = surface;
            var width = Vector3.ProjectOnPlane(marks[1] - marks[3], Vector3.up);
            center = (marks[1] + marks[3]) * .5f;
            right = width.normalized;
            forward = Vector3.Cross(right, Vector3.up);
            if (Vector3.Dot(forward, marks[0] - marks[2]) < 0) forward = -forward;
            reach = width.magnitude;
        }

        Vector3 Support(Vector3 point, Vector3 direction, float offset)
        {
            // Limit upward searches to the shoulder region, away from
            // the top of the head on a full avatar.
            bool vertical = direction == Vector3.up;
            Vector3 origin = point + direction * Vector3.Dot(center - point, direction);
            if (vertical) origin -= direction * reach;
            float range = reach * (vertical ? 1.5f : 2f);
            if (!FittingSurfacePreview.TryGetOutermostPoint(surface.Triangles, new Ray(origin, direction),
                    out var hit, out var normal, range)) return point;
            // Measure gap perpendicular to a slope. Bound the response at
            // grazing angles where a single face is a poor support estimate.
            float incidence = Mathf.Abs(Vector3.Dot(normal, direction));
            return hit + direction * (offset / Mathf.Max(.25f, incidence));
        }

        internal Vector3[] Project(Vector3[] path, Vector3[] marks, float[] radii, float clearance)
        {
            var result = new Vector3[path.Length];
            var indices = marks.Select(mark => Enumerable.Range(0, path.Length)
                .OrderBy(i => (mark - path[i]).sqrMagnitude).First()).ToArray();
            int Along(int mark) => (indices[mark] - indices[0] + path.Length) % path.Length;
            int winding = Along(1) < Along(3) ? 1 : -1;
            // Walk each quadrant by physical length, independently of the
            // number of rings or any extra guides on that side.
            for (int quarter = 0; quarter < 4; quarter++)
            {
                int start = quarter % 2 == 0 ? quarter : (quarter + 1) % 4;
                int end = quarter % 2 == 0 ? (quarter + 1) % 4 : quarter;
                int step = quarter % 2 == 0 ? winding : -winding;
                int count = (step * (indices[end] - indices[start]) + path.Length) % path.Length;
                int Index(int i) => (indices[start] + step * i + path.Length) % path.Length;
                var length = new float[count + 1];
                for (int i = 1; i <= count; i++)
                    length[i] = length[i - 1] + Vector3.Distance(path[Index(i - 1)], path[Index(i)]);

                var outwards = start == 0 ? forward : -forward;
                var mid = Support(marks[start], outwards, radii[indices[start]] + clearance);
                var shoulder = Support(marks[end], Vector3.up, radii[indices[end]] + clearance);
                var delta = shoulder - mid;
                // Sample at a fixed spacing in angle so that the bending
                // penalty is independent of guides and mesh tessellation.
                const int samples = 32;
                var curve = new Vector3[samples + 1];
                var contact = new Vector3[samples + 1];
                var axes = new Vector3[samples + 1];
                int span = 1;
                for (int i = 0; i <= samples; i++)
                {
                    float angle = Mathf.PI * .5f * i / samples;
                    float s = Mathf.Sin(angle);
                    // Horizontal tangents at both the bottom of the U and
                    // the shoulder crest. The support can lift either side.
                    var point = mid + right * (s * Vector3.Dot(right, delta))
                        + Vector3.up * (s * s * delta.y)
                        + forward * ((1 - Mathf.Cos(angle)) * Vector3.Dot(forward, delta));
                    var axis = s > .8f ? Vector3.up : outwards;
                    float distance = length[count] * ((float)i / samples);
                    while (span < count && length[span] < distance) span++;
                    float t = Mathf.InverseLerp(length[span - 1], length[span], distance);
                    float radius = Mathf.Lerp(radii[Index(span - 1)], radii[Index(span)], t);
                    contact[i] = Support(point, axis, radius + clearance);
                    curve[i] = point;
                    axes[i] = axis;
                }
                // Minimise changes in tangent (squared second differences)
                // subject to outward contact. Reflect the curve at the two
                // ends to retain horizontal tangents through the landmarks.
                float crest = Mathf.Max(mid.y, shoulder.y);
                for (int i = 1; i < samples; i++)
                    if (axes[i] == Vector3.up) crest = Mathf.Max(crest, contact[i].y);
                for (int pass = 0; pass < 160; pass++)
                for (int i = 1; i < samples; i++)
                {
                    var prev = i == 1 ? curve[1] : curve[i - 2];
                    var next = i == samples - 1 ? Vector3.Reflect(curve[i] - shoulder, forward) + shoulder : curve[i + 2];
                    var smooth = (4 * (curve[i - 1] + curve[i + 1]) - prev - next) / 6;
                    var bridge = curve[i] + Vector3.ProjectOnPlane(smooth - curve[i], right);
                    float lift = Vector3.Dot(contact[i] - bridge, axes[i]);
                    curve[i] = bridge + axes[i] * Mathf.Max(0, lift);
                    curve[i].y = Mathf.Min(curve[i].y, crest);
                }
                for (int i = 0; i <= count; i++)
                {
                    float sample = length[i] / length[count] * samples;
                    int left = Mathf.Min(samples - 1, (int)sample);
                    result[Index(i)] = Vector3.Lerp(curve[left], curve[left + 1], sample - left);
                }
            }
            return result;
        }
    }
}
