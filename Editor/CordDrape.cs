using System.Linq;
using UnityEngine;
using static Jabulba.AvatarAccessoryFitter.CordLandmark;

namespace Jabulba.AvatarAccessoryFitter
{
    // All distances are in world metres. The shoulder marks define the
    // transverse axis even if the avatar faces away from world forward.
    internal sealed class CordDrape
    {
        const int Samples = 32;
        readonly Vector3 center, right, forward;
        readonly float reach;
        readonly PendantPlacement pendant;
        readonly float drop, shift;
        internal Vector3 Right => right;
        internal Vector3 Forward => forward;
        readonly Vector3[] marks;
        readonly FittingSurfacePreview surface;

        Vector3 Mark(CordLandmark landmark) => marks[(int)landmark];

        internal CordDrape(Vector3[] marks, FittingSurfacePreview surface, PendantPlacement pendant, float frontDropMm, float horizontalShiftMm)
        {
            this.marks = marks;
            this.pendant = pendant;
            drop = frontDropMm * .001f;
            shift = horizontalShiftMm * .001f;
            this.surface = surface;
            var width = Vector3.ProjectOnPlane(Mark(RightShoulder) - Mark(LeftShoulder), Vector3.up);
            center = (Mark(RightShoulder) + Mark(LeftShoulder)) * .5f;
            right = width.normalized;
            forward = Vector3.Cross(right, Vector3.up);
            if (Vector3.Dot(forward, Mark(Front) - Mark(Back)) < 0) forward = -forward;
            reach = width.magnitude;
        }

        Vector3? Support(Vector3 point, Vector3 direction, float offset)
        {
            // Limit upward searches to the shoulder region, away from
            // the top of the head on a full avatar.
            bool vertical = direction == Vector3.up;
            Vector3 origin = point + direction * Vector3.Dot(center - point, direction);
            if (vertical) origin -= direction * reach;
            float range = reach * (vertical ? 1.5f : 2f);
            if (direction == -forward)
            {
                // A shallow starting loop can place both shoulder marks
                // near the chest. Search behind that frame by the missing
                // depth instead of stopping partway through the neck.
                float depth = Vector3.Dot(Mark(Front) - center, forward);
                range += Mathf.Max(0, reach - depth);
            }
            return ProjectAlong(origin, direction, range, offset);
        }

        Vector3? ProjectAlong(Vector3 origin, Vector3 direction, float range, float offset)
        {
            if (!surface.TryGetOutermostPoint(new Ray(origin, direction),
                    out var hit, out var face, range)) return null;
            // Convert the full perpendicular radius and gap into travel
            // along the projection ray, including on steep support.
            float incidence = Mathf.Abs(Vector3.Dot(face.Normal, direction));
            if (incidence == 0) return null;
            // At grazing incidence, extending the supporting plane beyond
            // the triangle can put the cord metres past a millimetre seam.
            var axis = offset < 0 ? -direction : direction;
            float extent = Mathf.Max(Vector3.Dot(face.A - hit, axis),
                Mathf.Max(Vector3.Dot(face.B - hit, axis), Vector3.Dot(face.C - hit, axis)));
            float distance = Mathf.Abs(offset);
            return hit + axis * Mathf.Min(distance / incidence, Mathf.Max(0, extent) + distance);
        }

        Vector3? BackSupport(float offset)
        {
            // The rear of a hanging loop spans both sides of the neck.
            // A recessed mark down the middle must not pull it back through
            // the collar on the way to either shoulder.
            var mark = Mark(Back);
            float depth = float.PositiveInfinity;
            for (int i = -12; i <= 12; i++)
            {
                var p = mark + right * (reach * i / 48);
                if (Support(p, -forward, offset) is Vector3 hit)
                    depth = Mathf.Min(depth, Vector3.Dot(hit - mark, forward));
            }
            return float.IsFinite(depth) ? mark + forward * depth : null;
        }

        Vector3 Shoulder(Vector3 mark, float offset)
        {
            // A hollow can straddle the mark itself. Look along the shoulder
            // at constant lateral position so a sideways slope cannot masquerade
            // as a hollow. Each pair of supports gives a lower bound on height.
            var contact = Support(mark, Vector3.up, offset);
            float height = contact?.y ?? float.NegativeInfinity;
            const int steps = 12;
            var front = new float?[steps + 1];
            var back = new float?[steps + 1];
            for (int i = 1; i <= steps; i++)
            {
                var delta = forward * (i * reach / (4 * steps));
                front[i] = Support(mark + delta, Vector3.up, offset)?.y;
                back[i] = Support(mark - delta, Vector3.up, offset)?.y;
            }
            for (int i = 1; i <= steps; i++)
            for (int j = 1; j <= steps; j++)
                if (front[i] is float a && back[j] is float b)
                    height = Mathf.Max(height, Mathf.Lerp(a, b, (float)i / (i + j)));
            if (float.IsFinite(height)) mark.y = height;
            return mark;
        }

        internal Vector3[] Project(Vector3[] path, float[] radii, float clearance, float claspOffset,
            out int[] landmarkSections, bool open)
        {
            var result = new Vector3[path.Length];
            var indices = marks.Select(mark => Enumerable.Range(0, path.Length)
                .OrderBy(i => (mark - path[i]).sqrMagnitude).First()).ToArray();
            landmarkSections = indices;
            int Index(CordLandmark mark) => indices[(int)mark];
            int Along(CordLandmark mark) => (Index(mark) - Index(Front) + path.Length) % path.Length;
            int winding = Along(RightShoulder) < Along(LeftShoulder) ? 1 : -1;
            float Offset(CordLandmark mark) => radii[Index(mark)] + clearance;
            var requested = Mark(Front) - Vector3.up * drop + right * shift;
            var chest = Support(requested, forward, Offset(Front));
            var front = chest ?? requested;
            if (pendant != null) front = pendant.Clear(front, forward, reach);
            var neck = BackSupport(chest.HasValue ? Mathf.Max(Offset(Back), claspOffset) : Offset(Back));
            var back = neck ?? Mark(Back);
            float sourceDepth = Vector3.Dot(Mark(Front) - Mark(Back), forward);
            float fittedDepth = Vector3.Dot(front - back, forward);
            foreach (var side in new[] { RightShoulder, LeftShoulder })
            {
                var mark = Mark(side);
                if (sourceDepth > 0 && fittedDepth > sourceDepth + reach * .5f)
                {
                    float fraction = Vector3.Dot(Mark(Front) - mark, forward) / sourceDepth;
                    mark += forward * (Vector3.Dot(front - mark, forward) - fittedDepth * fraction);
                }
                var shoulder = Shoulder(mark, Offset(side));
                int step = side == RightShoulder ? winding : -winding;
                FitSide(Front, step, front, forward);
                FitSide(Back, -step, back, -forward);

                void FitSide(CordLandmark landmark, int direction, Vector3 target, Vector3 outwards)
                {
                    int start = Index(landmark);
                    if (open && (start == 0 || start == path.Length - 1))
                    {
                        // Start on the rim facing this shoulder. Neither arc
                        // travels across the empty space inside the fastener.
                        start = direction > 0 ? 0 : path.Length - 1;
                        target += path[start] - Mark(landmark);
                    }
                    FitArc(start, Index(side), direction, target, shoulder, outwards);
                }
            }
            if (chest.HasValue && neck.HasValue)
            {
                int locked = Index(Front);
                bool frontGap = open && (locked == 0 || locked == path.Length - 1);
                bool Locked(int i) => i == locked || frontGap && (i == 0 || i == path.Length - 1);
                ClearSides(result, Locked, open);
                Conform(result, radii, clearance, Locked, Index(RightShoulder), Index(LeftShoulder), open);
            }
            return result;

            // Walk each quadrant by physical length, independently of the
            // number of rings or any extra guides on that side.
            void FitArc(int start, int end, int step, Vector3 mid, Vector3 shoulder, Vector3 outwards)
            {
                var delta = shoulder - mid;
                Vector3 Point(float fraction)
                {
                    float angle = Mathf.PI * .5f * fraction;
                    float s = Mathf.Sin(angle);
                    // Ease the loaded spans into a V with a rounded base
                    // through the hanging loop and a level shoulder crest.
                    float rise = pendant != null && outwards == forward
                        ? (Mathf.Sqrt(s * s + .01f) - .1f) / (Mathf.Sqrt(1.01f) - .1f)
                        : s * s;
                    return mid + right * (s * Vector3.Dot(right, delta))
                        + Vector3.up * (rise * delta.y)
                        + forward * ((1 - Mathf.Cos(angle)) * Vector3.Dot(forward, delta));
                }

                if (open && step * (end - start) < 0)
                {
                    // The clasp interrupts this quadrant between marks.
                    // Reserve a chord for its fixed opening and distribute
                    // the remaining angle by the lengths of real tubing.
                    int near = step > 0 ? path.Length - 1 : 0;
                    int far = step > 0 ? 0 : path.Length - 1;
                    float Length(int a, int b)
                    {
                        float length = 0;
                        for (int i = a; i != b; i += step)
                            length += Vector3.Distance(path[i], path[i + step]);
                        return length;
                    }
                    float first = Length(start, near), second = Length(far, end);
                    float share = first + second == 0 ? .5f : first / (first + second);
                    float gap = Vector3.Distance(path[near], path[far]);
                    float low = 0, high = 1;
                    for (int i = 0; i < 20; i++)
                    {
                        float width = (low + high) * .5f;
                        float a = (1 - width) * share;
                        if (Vector3.Distance(Point(a), Point(a + width)) < gap) low = width;
                        else high = width;
                    }
                    float from = (1 - high) * share;
                    FitSpan(start, near, 0, from);
                    FitSpan(far, end, from + high, 1);
                }
                else FitSpan(start, end, 0, 1);

                void FitSpan(int a, int b, float from, float to)
                {
                    int count = (step * (b - a) + path.Length) % path.Length;
                    if (count == 0)
                    {
                        // A shoulder can be the rim itself.
                        result[a] = Point(from);
                        return;
                    }
                    int At(int i) => (a + step * i + path.Length) % path.Length;
                    var length = new float[count + 1];
                    for (int i = 1; i <= count; i++)
                        length[i] = length[i - 1] + Vector3.Distance(path[At(i - 1)], path[At(i)]);

                    // Sample at a fixed spacing in angle so that the bending
                    // penalty is independent of guides and mesh tessellation.
                    var curve = new Vector3[Samples + 1];
                    var contact = new Vector3[Samples + 1];
                    var axes = new Vector3[Samples + 1];
                    int span = 1;
                    for (int i = 0; i <= Samples; i++)
                    {
                        float fraction = Mathf.Lerp(from, to, (float)i / Samples);
                        var point = Point(fraction);
                        var axis = Mathf.Sin(Mathf.PI * .5f * fraction) > .8f ? Vector3.up : outwards;
                        float distance = length[count] * ((float)i / Samples);
                        while (span < count && length[span] < distance) span++;
                        float t = Mathf.InverseLerp(length[span - 1], length[span], distance);
                        float radius = Mathf.Lerp(radii[At(span - 1)], radii[At(span)], t);
                        contact[i] = Support(point, axis, radius + clearance) ?? point;
                        curve[i] = point;
                        axes[i] = axis;
                    }
                    Smooth(curve, contact, axes, outwards, from == 0, to == 1);
                    for (int i = 0; i <= count; i++)
                    {
                        float sample = length[i] / length[count] * Samples;
                        int left = Mathf.Min(Samples - 1, (int)sample);
                        result[At(i)] = Vector3.Lerp(curve[left], curve[left + 1], sample - left);
                    }
                }
            }
        }

        static int Neighbor(int i, int count, bool open) =>
            open ? Mathf.Clamp(i, 0, count - 1) : (i + count) % count;

        // Check the transition between depth and vertical supports. Neither
        // direction alone sees a wide neck running through the shoulder mark.
        void ClearSides(Vector3[] curve, System.Func<int, bool> locked, bool open)
        {
            int n = curve.Length;
            var shifts = new float[n];
            for (int i = 0; i < n; i++)
            {
                if (locked(i)) continue;
                float x = Vector3.Dot(curve[i] - center, right);
                if (Mathf.Abs(x) < reach * .25f) continue;
                var side = right * Mathf.Sign(x);
                if (!surface.TryGetOutermostPoint(new Ray(curve[i], side),
                        out var hit, out var face, reach * .2f)) continue;
                if (Vector3.Dot(face.Normal, side) < .5f || Mathf.Abs(face.Normal.y) > .1f) continue;
                shifts[i] = Vector3.Dot(hit - curve[i], side);
            }
            // Keep the front fixed even when its neighbours need to move.
            for (int pass = 0; pass < 30; pass++)
            for (int i = 0; i < n; i++)
            {
                if (locked(i) || Mathf.Abs(Vector3.Dot(curve[i] - center, right)) < reach * .2f) continue;
                float mean = (shifts[Neighbor(i - 1, n, open)] + shifts[Neighbor(i + 1, n, open)]) * .5f;
                shifts[i] = Mathf.Max(shifts[i], mean);
            }
            for (int i = 0; i < n; i++)
                curve[i] += right * (Mathf.Sign(Vector3.Dot(curve[i] - center, right)) * shifts[i]);
        }

        void Conform(Vector3[] curve, float[] radii, float clearance, System.Func<int, bool> locked, int rightShoulder, int leftShoulder, bool open)
        {
            var clearanceIndex = surface.ClearanceIndex;
            int n = curve.Length;
            var nominal = (Vector3[])curve.Clone();
            var changes = new Vector3[n];
            var weights = new float[n];
            for (int pass = 0; pass < 12; pass++)
            {
                System.Array.Clear(changes, 0, n);
                System.Array.Clear(weights, 0, n);
                bool contact = false;
                for (int i = 0; i < n; i++)
                {
                    if (open && i == n - 1) break;
                    int next = (i + 1) % n;
                    int steps = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(curve[i], curve[next]) / .004f), 1, 16);
                    for (int j = 0; j < steps; j++)
                    {
                        float t = (float)j / steps;
                        var p = Vector3.Lerp(curve[i], curve[next], t);
                        var near = clearanceIndex.Nearest(p);
                        float gap = (float)(near.MeasuredMm * .001);
                        float lift = Mathf.Lerp(radii[i], radii[next], t) + clearance - gap;
                        if (lift < .00001f || lift > reach * .25f) continue;
                        var normal = near.SurfaceNormal;
                        if (gap < 0 && Vector3.Dot(p - near.SurfacePoint, normal) > gap * .9999f)
                        {
                            // A point behind the plane at a free edge can be
                            // outside the mesh. Require a local exit before
                            // responding to an edge or vertex as penetration.
                            var direction = Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
                            bool Exit(Vector3 axis) => surface.TryGetOutermostPoint(new Ray(p, axis),
                                out _, out var face, reach * .3f) && Vector3.Dot(axis, face.Normal) > 0;
                            if (!Exit(direction) && !Exit(Vector3.up * Mathf.Sign(normal.y))) continue;
                        }
                        contact = true;
                        var change = gap < 0 ? near.SurfacePoint - p + normal * (gap + lift) : normal * lift;
                        changes[i] += change * (1 - t);
                        changes[next] += change * t;
                        weights[i] += 1 - t;
                        weights[next] += t;
                    }
                }
                if (!contact) break;
                for (int i = 0; i < n; i++)
                    changes[i] = locked(i) || weights[i] == 0 ? Vector3.zero : changes[i] / weights[i];
                for (int i = 0; i < n; i++)
                {
                    if (locked(i) || ((i == rightShoulder || i == leftShoulder) && weights[i] == 0)) continue;
                    var shift = changes[i] * .375f
                        + (changes[Neighbor(i - 1, n, open)] + changes[Neighbor(i + 1, n, open)]) * .25f
                        + (changes[Neighbor(i - 2, n, open)] + changes[Neighbor(i + 2, n, open)]) * .0625f;
                    curve[i] = nominal[i] + Vector3.ClampMagnitude(curve[i] + shift - nominal[i], reach * .25f);
                }
            }
        }

        // Minimise changes in tangent (squared second differences) subject
        // to contact. Reflect the curve at the ends for horizontal tangents.
        void Smooth(Vector3[] curve, Vector3[] contact, Vector3[] axes, Vector3 outwards, bool atMid, bool atShoulder)
        {
            var shoulder = curve[Samples];
            float crest = Mathf.Max(curve[0].y, shoulder.y);
            for (int i = 1; i < Samples; i++)
                if (axes[i] == Vector3.up) crest = Mathf.Max(crest, contact[i].y);
            // Constrain the rear arc to progress between the shoulder
            // and the midline. An unconstrained cubic overshoots a
            // sharp lip and can turn the cord almost completely around.
            float depth = Vector3.Dot(curve[0] - shoulder, outwards);
            for (int pass = 0; pass < 160; pass++)
            for (int i = 1; i < Samples; i++)
            {
                var prev = i == 1 ? (atMid ? curve[1] : 2 * curve[0] - curve[1]) : curve[i - 2];
                var next = i == Samples - 1 ? (atShoulder ? Vector3.Reflect(curve[i] - shoulder, forward) + shoulder
                    : 2 * shoulder - curve[i]) : curve[i + 2];
                var smooth = (4 * (curve[i - 1] + curve[i + 1]) - prev - next) / 6;
                var bridge = curve[i] + Vector3.ProjectOnPlane(smooth - curve[i], right);
                float lift = Vector3.Dot(contact[i] - bridge, axes[i]);
                curve[i] = bridge + axes[i] * Mathf.Max(0, lift);
                curve[i].y = Mathf.Min(curve[i].y, crest);
                float current = Vector3.Dot(curve[i] - shoulder, outwards);
                if (outwards == forward) continue;
                float inner = Vector3.Dot(curve[i + 1] - shoulder, outwards);
                curve[i] += outwards * (Mathf.Clamp(current, inner, depth) - current);
            }
        }
    }
}
