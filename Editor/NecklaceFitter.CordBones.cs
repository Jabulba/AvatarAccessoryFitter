using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Let the front of the cord bend with several bones, and find out how far they can turn together.
    public sealed partial class NecklaceFitter
    {
        /// <summary>How much one place on the cord follows its bones. What is left stays still.</summary>
        internal struct CordWeight
        {
            // Two of the cord's bones, and the part that follows each.
            internal int A, B;
            internal float PartA, PartB;

            internal float Moving => PartA + PartB;
        }

        /// <summary>Which place on the cord each vertex of it follows. A bead follows a place of its own, after the sections of the cord.</summary>
        internal sealed class CordPlaces
        {
            readonly Dictionary<(Renderer renderer, int vertex), int> places = new();
            internal readonly FittedCharm[] Beads;
            internal readonly int Sections;
            /// <summary>Half the thickness of the cord at each section, in millimeters.</summary>
            internal readonly float[] Radii;

            internal CordPlaces(NecklaceFitter fitter, CordFitPreview fit)
            {
                (Sections, Beads) = (fit.Path.Count, fit.Charms.Where(charm => !charm.Hangs).ToArray());
                Radii = new float[Sections];
                var around = new int[Sections];
                for (int i = 0; i < fit.Vertices.Count; i++)
                {
                    int near = Nearest(fit.Path, fit.Vertices[i]);
                    places[(fitter.cord, fit.SourceIndices[i])] = near;
                    Radii[near] += Vector3.Distance(fit.Path[near], fit.Vertices[i]) * 1000;
                    around[near]++;
                }
                float usual = Radii.Sum() / Mathf.Max(1, around.Sum());
                for (int i = 0; i < Sections; i++) Radii[i] = around[i] > 0 ? Radii[i] / around[i] : usual;
                for (int i = 0; i < Beads.Length; i++)
                    foreach (var part in Beads[i].Parts)
                        foreach (int vertex in part.SourceIndices) places[(part.Renderer, vertex)] = Sections + i;
            }

            internal bool TryGetWeight(Renderer renderer, int vertex, CordWeight[] weights, out CordWeight weight)
            {
                bool found = places.TryGetValue((renderer, vertex), out int place);
                weight = found ? weights[place] : default;
                return found;
            }
        }

        static int Nearest(IReadOnlyList<Vector3> path, Vector3 point)
        {
            int near = 0;
            for (int i = 1; i < path.Count; i++) if ((path[i] - point).sqrMagnitude < (path[near] - point).sqrMagnitude) near = i;
            return near;
        }

        /// <summary>One bone of the cord at rest, in world space.</summary>
        internal readonly struct RestingBone
        {
            internal readonly Vector3 Pivot, Hang, Outward;
            internal readonly float Length;

            internal RestingBone(Vector3 pivot, Vector3 end, Vector3 away)
            {
                Pivot = pivot;
                Hang = (end - pivot).normalized;
                Length = Vector3.Distance(pivot, end);
                Outward = Vector3.ProjectOnPlane(away, Hang).normalized;
                if (Outward == Vector3.zero) Outward = Vector3.ProjectOnPlane(Vector3.up, Hang).normalized;
            }

            /// <summary>A limit that leans away from the body.</summary>
            internal SwingRoom Room(float degrees, float lean) =>
                new(Pivot, Hang, Hang * Mathf.Cos(lean * Mathf.Deg2Rad) + Outward * Mathf.Sin(lean * Mathf.Deg2Rad), degrees);

            /// <summary>A square limit that has the resting pose at its lowest place.</summary>
            internal SwingRoom Room(LimitShape shape, float degrees, float side = 0) => new(Pivot, Hang, Outward, shape, degrees, side, degrees);
        }

        /// <summary>
        /// Distances to the real surface of the body. The volume is fast, but it rounds off edges by several millimeters.
        /// So close to the body, this measures the corners of small cells once and reads between them.
        /// </summary>
        sealed class CloseBody
        {
            const float Cell = .004f, FarMm = 10, Beyond = .03f;
            readonly BodyVolume volume;
            readonly ClearanceSurface surface;
            readonly Vector3 origin;
            readonly int nx, ny, nz;
            readonly float[] gaps;

            internal CloseBody(BodyVolume volume, FittingSurfacePreview support, IEnumerable<Vector3> points)
            {
                (this.volume, surface) = (volume, support.ClearanceIndex);
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                foreach (var point in points) (min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
                origin = min - Vector3.one * Beyond;
                var size = Vector3Int.CeilToInt((max - min + Vector3.one * (2 * Beyond)) / Cell) + Vector3Int.one;
                (nx, ny, nz) = (size.x, size.y, size.z);
                gaps = new float[nx * ny * nz];
                Array.Fill(gaps, float.NaN);
            }

            /// <summary>In millimeters, and negative inside the body.</summary>
            internal float Gap(Vector3 point)
            {
                float rough = volume.Distance(point) * 1000;
                if (rough > FarMm) return rough;
                var at = (point - origin) / Cell;
                int x = Mathf.FloorToInt(at.x), y = Mathf.FloorToInt(at.y), z = Mathf.FloorToInt(at.z);
                if (x < 0 || y < 0 || z < 0 || x >= nx - 1 || y >= ny - 1 || z >= nz - 1) return rough;
                float u = at.x - x, v = at.y - y, w = at.z - z;
                return Mathf.Lerp(Mathf.Lerp(Along(x, y, z, u), Along(x, y + 1, z, u), v), Mathf.Lerp(Along(x, y, z + 1, u), Along(x, y + 1, z + 1, u), v), w);
            }

            float Along(int x, int y, int z, float part) => Mathf.Lerp(Corner(x, y, z), Corner(x + 1, y, z), part);

            // Two threads can measure the same corner, and both find the same.
            float Corner(int x, int y, int z)
            {
                ref float gap = ref gaps[x + nx * (y + ny * z)];
                if (float.IsNaN(gap)) gap = (float)surface.Nearest(origin + new Vector3(x, y, z) * Cell).MeasuredMm;
                return gap;
            }
        }

        /// <summary>The outermost points in many directions. Between them, they reach the body first.</summary>
        static IEnumerable<Vector3> Outermost(IReadOnlyList<Vector3> points, int directions)
        {
            var found = new int[directions];
            Parallel.For(0, directions, i =>
            {
                // Evenly around a sphere.
                float up = 1 - (2 * i + 1f) / directions, around = i * 2.39996f, beside = Mathf.Sqrt(1 - up * up), most = float.NegativeInfinity;
                var direction = new Vector3(beside * Mathf.Cos(around), up, beside * Mathf.Sin(around));
                for (int k = 0; k < points.Count; k++)
                    if (Vector3.Dot(points[k], direction) is var far && far > most) (most, found[i]) = (far, k);
            });
            return found.Distinct().Select(i => points[i]);
        }

        // The order of the bones in the mesh. The last two are only there when the sides also move on their own.
        const int UpperBone = 0, LowerBone = 1, LeftSide = 2, RightSide = 3;

        /// <summary>The front of the cord, its bones and everything that moves with it.</summary>
        sealed class BendingCord
        {
            /// <summary>Cord and pendant may come this much closer to the body than asked for, but never into it.</summary>
            const float SlackMm = 1.5f;
            /// <summary>But never closer than this. The measurement rounds off sharp edges a little.</summary>
            const float LeastGapMm = .3f;
            /// <summary>What rests closer than that, or in the body, may still go this much deeper.</summary>
            const float DeeperMm = .2f;
            /// <summary>The cord shows a visible kink at 27 degrees more than at rest.</summary>
            const float MostBend = 22;
            /// <summary>Each step of the search makes a limit this much narrower.</summary>
            const float Narrower = .85f;
            /// <summary>A cord that falls also swings to the side right where it lies on the body. There it may sink in this much, but never more than its thickness.</summary>
            const float SinksMm = 2;

            /// <summary>A point that has to stay off the body.</summary>
            struct Spot
            {
                internal Vector3 Rest;
                internal CloseBody Body;
                internal float ThicknessMm, FloorMm;
                /// <summary>Within this distance from where it rests, it cannot get too close.</summary>
                internal float Safe;
                // How much it follows the lower bone, and the one for its side.
                internal float Front, Side;

                internal Spot(Vector3 rest, CloseBody body, float thicknessMm, float requestedMm, float sinksMm) : this()
                {
                    (Rest, Body, ThicknessMm) = (rest, body, thicknessMm);
                    float gap = body.Gap(rest) - thicknessMm;
                    // Every point has its own floor. One spot in the body must not let the rest of the cord follow it.
                    FloorMm = Mathf.Max(Mathf.Min(gap, requestedMm) - SlackMm, Mathf.Min(gap - DeeperMm, LeastGapMm));
                    if (sinksMm > 0) FloorMm = Mathf.Min(gap, 0) - sinksMm;
                    Safe = (gap - FloorMm) * .0009f;
                }

                /// <summary>It gets this close anyway, so it may do that.</summary>
                internal void Allow(Vector3 moved)
                {
                    float least = Body.Gap(moved) - ThicknessMm - DeeperMm;
                    if (least >= FloorMm) return;
                    Safe += (FloorMm - least) * .0009f;
                    FloorMm = least;
                }

                internal bool TooClose(Vector3 moved) => (moved - Rest).sqrMagnitude > Safe * Safe && Body.Gap(moved) - ThicknessMm < FloorMm;
            }

            /// <summary>Where the cord may bend: a section, and the cord a tenth of the way before and after it.</summary>
            struct Bend
            {
                internal int At, Before, After;
                internal float BeforePart, AfterPart, Limit;
            }

            /// <summary>One side of the cord, from the front to a little behind the place where it becomes still.</summary>
            sealed class Half
            {
                internal Vector3[] Path;
                /// <summary>Bends that only depend on the lower bone and the one for the side, bends near the place where the upper bone takes over, and bends after that.</summary>
                internal Bend[] InnerBends, MixedBends, OuterBends;
                /// <summary>The first section that a mixed bend needs.</summary>
                internal int MixedStart;
                /// <summary>Points between the lower bone and the one for the side, and points between that and the still part. The sections of the path come first.</summary>
                internal Spot[] Inner, Outer;
                // How many of them are sections of the path. The inner ones start at the front, and the outer ones follow.
                internal int InnerSections, OuterSections;
            }

            readonly CordFitPreview fit;
            readonly BodyCache body;
            readonly int count;
            readonly CordPlaces places;
            // The way from the front to the back on each side: which sections, how far along they are, and where the shoulder is.
            readonly int[][] ways = new int[2][];
            readonly float[][] along = new float[2][];
            readonly float[] toShoulder = new float[2], stop = new float[2];
            readonly Spot[] sections;
            readonly Spot[][] beads;
            readonly Spot[] pendant;
            /// <summary>The same, for how far the pendant swings now.</summary>
            Spot[] swinging;

            // Depends on where the swing ends and on the sides.
            float endsAt;
            Half[] halves;
            Vector3[] outerMoved = Array.Empty<Vector3>();

            internal RestingBone[] Bones { get; private set; }
            /// <summary>How each section of the cord moves, and then each bead.</summary>
            internal CordWeight[] Weights { get; private set; }
            /// <summary>For each of these, how far along the moving part it is. 0 is the front, 1 the place where the cord becomes still. Negative on the left.</summary>
            float[] at;
            /// <summary>Why it has to stay still whatever the settings are, or null.</summary>
            internal string Problem { get; }

            internal BendingCord(NecklaceFitter fitter, CordFitPreview fit, BodyCache body, CordPlaces places, bool falls = false)
            {
                (this.fit, this.body, this.places, count) = (fit, body, places, fit.Path.Count);
                int front = fit.LandmarkSection(CordLandmark.Front), back = fit.LandmarkSection(CordLandmark.Back);
                // A charm turns around one point that stays still, and a clasp does not move.
                var charms = fit.Charms.Where(charm => charm.Hangs).SelectMany(charm => new[] { charm.Source.At.a, charm.Source.At.b }).ToHashSet();
                var clasp = fit.Clasp == null ? new HashSet<int>() : Some(fit.Clasp.Vertices, 60).Select(point => Nearest(fit.Path, point)).ToHashSet();
                for (int side = 0; side < 2; side++)
                {
                    int shoulder = fit.LandmarkSection(side == 0 ? CordLandmark.LeftShoulder : CordLandmark.RightShoulder);
                    int step = (shoulder - front + count) % count <= count / 2 ? 1 : -1;
                    var way = new List<int> { front };
                    var far = new List<float> { 0 };
                    while (way[^1] != back && way.Count < count)
                    {
                        int from = way[^1], to = (from + step + count) % count;
                        // The pendant sits between two ends that meet at it.
                        bool gap = fit.EndsAtPendant && Mathf.Abs(from - to) == count - 1;
                        far.Add(far[^1] + (gap ? 0 : Vector3.Distance(fit.Path[from], fit.Path[to])));
                        way.Add(to);
                    }
                    (ways[side], along[side]) = (way.ToArray(), far.ToArray());
                    toShoulder[side] = Mathf.Max(1e-6f, far[Mathf.Max(0, way.IndexOf(shoulder))]);
                    int held = way.FindIndex(section => charms.Contains(section) || clasp.Contains(section));
                    stop[side] = Mathf.Max(1e-6f, held < 0 ? far[^1] : far[held]);
                    if (stop[side] < toShoulder[side] * .2f) Problem ??= charms.Contains(way[held]) ? "a charm hangs close to its front" : "its clasp is close to its front";
                }
                if (Problem != null) return;
                sections = pendant = Array.Empty<Spot>();
                beads = Array.ConvertAll(places.Beads, _ => sections);
                if (body == null) return;
                var parts = places.Beads.Select(bead => bead.Parts.SelectMany(part => part.Vertices).ToArray()).ToArray();
                var hanging = fit.Pendant?.Vertices ?? Array.Empty<Vector3>();
                var everything = fit.Path.Concat(hanging).Concat(parts.SelectMany(part => part)).ToArray();
                var close = new CloseBody(body.Volume, body.Support, everything);
                var under = body.PendantVolume == body.Volume ? close : new CloseBody(body.PendantVolume, body.PendantSupport, everything);
                sections = fit.Path.Select((point, i) => new Spot(point, close, places.Radii[i], fitter.RequestedClearanceMm, falls ? Mathf.Min(SinksMm, places.Radii[i] * 2) : 0)).ToArray();
                IEnumerable<Spot> Rigid(IEnumerable<Vector3> points) => points.Select(point => new Spot(point, under, 0, fitter.RequestedPendantClearanceMm, falls ? SinksMm : 0));
                // A bead hardly turns, so the side next to the body stays there.
                beads = Array.ConvertAll(parts, part => Rigid(Outermost(part, 40)).OrderBy(spot => under.Gap(spot.Rest)).Take(10).ToArray());
                // Something of the body can also reach between the outermost points.
                if (hanging.Count > 0) pendant = Rigid(Outermost(hanging, 150).Concat(Some(hanging, 40))).ToArray();
            }

            /// <summary>Lay out the bones. Returns false when they are like that already.</summary>
            internal bool Shape(float ends, bool looseSides)
            {
                if (Bones != null && endsAt == ends && Bones.Length > 2 == looseSides) return false;
                endsAt = ends;
                at = new float[count + places.Beads.Length];
                var end = new float[2];
                for (int side = 0; side < 2; side++)
                {
                    end[side] = Mathf.Min(stop[side], toShoulder[side] * ends);
                    for (int i = 1; i < ways[side].Length; i++) at[ways[side][i]] = along[side][i] / end[side] * (side == 0 ? -1 : 1);
                }
                var middle = (fit.Path[fit.LandmarkSection(CordLandmark.LeftShoulder)] + fit.Path[fit.LandmarkSection(CordLandmark.RightShoulder)]) / 2;
                var half = (middle + fit.Front) / 2;
                var bones = new List<RestingBone> { new(middle, half, fit.Forward), new(half, fit.Front, fit.Forward) };
                for (int side = 0; side < 2 && looseSides; side++)
                {
                    var tip = PointAt(side, end[side] / 2);
                    bones.Add(new RestingBone(Vector3.Lerp(middle, tip, .25f), tip, body?.Volume.Outward(tip) ?? fit.Forward));
                }
                Bones = bones.ToArray();
                for (int i = 0; i < places.Beads.Length; i++)
                {
                    var on = places.Beads[i].Source.At;
                    // Both sides also meet at the back.
                    at[count + i] = at[on.a] * at[on.b] < 0 && Mathf.Abs(at[on.a]) + Mathf.Abs(at[on.b]) > 1 ? 1 : Mathf.Lerp(at[on.a], at[on.b], on.t);
                }
                Weights = Array.ConvertAll(at, WeightAt);
                halves = Enumerable.Range(0, 2).Select(side => HalfOf(side, end[side])).ToArray();
                return true;
            }

            Vector3 PointAt(int side, float distance)
            {
                int next = Mathf.Max(1, Array.FindIndex(along[side], far => far >= distance));
                return Vector3.Lerp(fit.Path[ways[side][next - 1]], fit.Path[ways[side][next]], Mathf.InverseLerp(along[side][next - 1], along[side][next], distance));
            }

            /// <summary>All of the front follows the lower bone. From there the cord goes over to the bone for its side halfway, and then to nothing.</summary>
            CordWeight WeightAt(float place)
            {
                float inside = 2 * (1 - Mathf.Abs(place));
                int side = Bones.Length == 2 ? UpperBone : place < 0 ? LeftSide : RightSide;
                if (inside < 1) return new CordWeight { A = side, PartA = Mathf.SmoothStep(0, 1, inside) };
                float front = Mathf.SmoothStep(0, 1, inside - 1);
                return new CordWeight { A = LowerBone, PartA = front, B = side, PartB = 1 - front };
            }

            Half HalfOf(int side, float end)
            {
                int[] way = ways[side];
                float[] far = along[side];
                float window = toShoulder[side] * .1f;
                int last = Array.FindIndex(far, distance => distance >= end + window);
                if (last < 0) last = far.Length - 1;
                var half = new Half { Path = way.Take(last + 1).Select(section => fit.Path[section]).ToArray() };

                var bends = new List<Bend>();
                // The front moves in one piece, and a corner is normal where the pendant hangs.
                for (int i = 1; i < last && far[i] - window < end; i++)
                {
                    if (far[i] < window || far[i] + window > far[last]) continue;
                    var bend = new Bend { At = i, Before = i - 1, After = i + 1 };
                    while (far[bend.Before] > far[i] - window) bend.Before--;
                    while (far[bend.After] < far[i] + window) bend.After++;
                    // Between the points of the cord, because the nearest ones can be much farther away.
                    bend.BeforePart = Mathf.InverseLerp(far[bend.Before], far[bend.Before + 1], far[i] - window);
                    bend.AfterPart = Mathf.InverseLerp(far[bend.After], far[bend.After - 1], far[i] + window);
                    var (into, on) = Around(bend, half.Path);
                    bend.Limit = Mathf.Cos(Mathf.Min(180, Vector3.Angle(into, on) + MostBend) * Mathf.Deg2Rad);
                    bends.Add(bend);
                }
                Spot Weighted(Spot spot, int place)
                {
                    var weight = Weights[place];
                    (spot.Front, spot.Side) = weight.A == LowerBone ? (weight.PartA, weight.PartB) : (0, weight.PartA);
                    return spot;
                }
                bool IsInner(int place) => Mathf.Abs(at[place]) <= .5f;
                bool IsOuter(int place) => Mathf.Abs(at[place]) is > .5f and < 1;
                // Without a body only the bends count, and those need the sections too.
                var cord = way.Take(last + 1).Select(section => (place: section, spot: sections.Length > 0 ? sections[section] : new Spot { Rest = fit.Path[section], Safe = float.PositiveInfinity })).ToArray();
                var others = beads.SelectMany((spots, i) => spots.Select(spot => (place: count + i, spot))).Where(item => at[item.place] < 0 == (side == 0));
                half.InnerSections = cord.Count(item => IsInner(item.place));
                half.OuterSections = cord.Count(item => IsOuter(item.place));
                half.InnerBends = bends.Where(bend => bend.After < half.InnerSections).ToArray();
                half.OuterBends = bends.Where(bend => bend.Before >= half.InnerSections).ToArray();
                half.MixedBends = bends.Where(bend => bend.Before < half.InnerSections && bend.After >= half.InnerSections).ToArray();
                half.MixedStart = half.MixedBends.Select(bend => bend.Before).DefaultIfEmpty().Min();
                var all = cord.Concat(others).ToArray();
                half.Inner = all.Where(item => IsInner(item.place)).Select(item => Weighted(item.spot, item.place)).ToArray();
                half.Outer = all.Where(item => IsOuter(item.place)).Select(item => Weighted(item.spot, item.place)).ToArray();
                return half;
            }

            static (Vector3 into, Vector3 on) Around(in Bend bend, ReadOnlySpan<Vector3> path) =>
                (path[bend.At] - Vector3.LerpUnclamped(path[bend.Before], path[bend.Before + 1], bend.BeforePart), Vector3.LerpUnclamped(path[bend.After], path[bend.After - 1], bend.AfterPart) - path[bend.At]);

            static bool Kinks(Bend[] bends, ReadOnlySpan<Vector3> path)
            {
                foreach (ref var bend in bends.AsSpan())
                {
                    var (into, on) = Around(bend, path);
                    if (Vector3.Dot(into, on) < bend.Limit * Mathf.Sqrt(into.sqrMagnitude * on.sqrMagnitude)) return true;
                }
                return false;
            }

            /// <summary>Limits for the upper bone, and for the lower one and the sides.</summary>
            readonly struct Limits
            {
                internal readonly float Upper, Lower;
                /// <summary>How far they lean away from the body. At 1 the edge of a limit goes through the resting pose.</summary>
                internal readonly float Lean;

                internal Limits(float upper, float lower, float lean) => (Upper, Lower, Lean) = (upper, lower, lean);

                /// <summary>How far the front can turn, seen from between the shoulders. The lower bone is half as long as the way there.</summary>
                internal float Front => Upper + Lower / 2;
            }

            SwingRoom[] RoomsFor(Limits limits) => Bones.Select((bone, i) => i == UpperBone ? bone.Room(limits.Upper, limits.Upper * limits.Lean) : bone.Room(limits.Lower, limits.Lower * limits.Lean)).ToArray();

            /// <summary>The widest limits, up to the wanted angle of the front, with which nothing goes into the body and the cord does not kink.
            /// Null when it cannot move.</summary>
            /// <param name="sharp">It would have more room, but it would bend too sharply.</param>
            internal (RestingBone bone, SwingRoom room)[] Widest(float wanted, SwingRoom? hanging, out float front, out bool sharp)
            {
                (front, sharp) = (0, false);
                swinging = (Spot[])pendant.Clone();
                // The pendant has its own limit. Whatever it does while the cord rests, the cord cannot help.
                if (hanging is SwingRoom room)
                    foreach (var turn in Turns(room, fit.Forward, 12, 1).Concat(Turns(room, fit.Forward, 6, .5f)))
                        foreach (ref var spot in swinging.AsSpan()) spot.Allow(turn.MultiplyPoint3x4(spot.Rest));
                // Two thirds for each of them add up to the wanted angle.
                float most = wanted * 2 / 3, least = Mathf.Min(.5f, most * .3f);
                var steps = new List<float>();
                for (float degrees = most; degrees > least; degrees *= Narrower) steps.Add(degrees);
                steps.Add(0);
                int none = steps.Count - 1;
                Limits At(int upper, int lower, float lean = 1) => new(steps[upper], steps[lower], lean);

                // A narrower upper bone can leave more room for the lower one, so try all of them for the most that both reach together.
                var (best, u, l) = (default(Limits), 0, 0);
                for (int upper = 0; upper <= none && best.Front < most * 1.5f; upper++)
                {
                    // First the least that would be better, then everything, and then half of what is left.
                    int clear = none, blocked = -1;
                    while (clear >= 0 && At(upper, clear).Front <= best.Front) clear--;
                    if (clear < 0 || !Clear(At(upper, clear), hanging)) continue;
                    for (int lower = 0; clear > blocked + 1; lower = (clear + blocked) / 2)
                        if (Clear(At(upper, lower), hanging)) clear = lower;
                        else blocked = lower;
                    (best, u, l) = (At(upper, clear), upper, clear);
                }
                while (best.Front > 0 && !SurelyClear(best, hanging))
                    best = best.Front > least ? new Limits(best.Upper * .93f, best.Lower * .93f, 1) : default;
                if (best.Front < wanted * .8f)
                {
                    bool TooSharp(int upper, int lower) => upper >= 0 && lower >= 0 && !Clear(At(upper, lower), hanging) && Clear(At(upper, lower), hanging, bends: false);
                    sharp = best.Front == 0 ? TooSharp(none - 1, none) || TooSharp(none, none - 1) : TooSharp(u - 1, l) || TooSharp(u, l - 1);
                }
                if (best.Front == 0) return null;
                // Lean no more than needed, so that the cord can also swing back a little. Without a body, lean the whole limit away from it.
                float low = 0, high = 1;
                for (int i = 0; i < 4 && body != null; i++)
                    if (Clear(new Limits(best.Upper, best.Lower, (low + high) / 2), hanging)) high = (low + high) / 2;
                    else low = (low + high) / 2;
                while (high < 1 && !SurelyClear(new Limits(best.Upper, best.Lower, high), hanging)) high += .125f;
                front = best.Front;
                return Bones.Zip(RoomsFor(new Limits(best.Upper, best.Lower, Mathf.Min(high, 1))), (bone, room) => (bone, room)).ToArray();
            }

            /// <summary>The farthest that the lower bone swings to each side without lifting. The upper one adds more as soon as it lifts.</summary>
            const float MostAside = 20;
            // The same for the sides, when they also move on their own.
            const float SideLift = 10, SideAside = 3;
            /// <summary>With less than this, a pendant cannot hang down when the avatar bends.</summary>
            const float UsefulPendant = 30;

            /// <summary>The largest limits with which the front lifts up to the wanted angle and nothing goes into the body. The cord has the most room
            /// away from the body and hardly any beside it, so its limits get wider the farther it lifts. Null when it cannot move.</summary>
            /// <param name="hanging">How far the pendant can swing. It gets less when it would reach the body, or the head, from a lifted cord.</param>
            /// <param name="sharp">It would have more room, but it would bend too sharply.</param>
            internal (RestingBone bone, SwingRoom room)[] WidestFalling(float wanted, ref SwingRoom? hanging, out float front, out bool sharp)
            {
                (front, sharp) = (0, false);
                swinging = (Spot[])pendant.Clone();
                // The upper bone turns by twice its angle, and the front follows half of what the lower one turns. With more for the upper one the
                // cord goes farther to the side, and with less it bends more softly.
                float upper = .386f;
                SwingRoom[] Rooms(float part, float aside, float sides = 0) => Bones.Select((bone, i) => i == UpperBone ? bone.Room(LimitShape.Corner, wanted * upper * part)
                    : i == LowerBone ? bone.Room(LimitShape.Box, wanted * (1 - 2 * upper) * part, aside) : bone.Room(LimitShape.Box, SideLift / 2 * sides, SideAside * sides)).ToArray();
                bool Free(SwingRoom[] rooms, SwingRoom? swung = null) => Clear(rooms, swung, 8) && Clear(rooms, swung, 8, .5f);
                float aside = Most(MostAside, .25f, value => Clear(Rooms(.1f, value), null, 8)), lift = 0;
                // Going far to the side can leave less room to lift, so see whether less of that gives more of this.
                void Look()
                {
                    for (float tried = aside; ; tried = tried > 1 ? tried / 2 : 0)
                    {
                        float part = Most(1, .01f, value => Free(Rooms(value, tried)));
                        if (part > lift * 1.1f) (lift, aside) = (part, tried);
                        if (lift > .9f || tried == 0) break;
                    }
                }
                Look();
                float least = Mathf.Min(1, 2 / wanted);
                bool Sharp() => lift < .8f && Clear(Rooms(Mathf.Max(lift * 1.15f, least), aside), null, 8, 1, false);
                if (Sharp())
                {
                    var (before, usual) = (lift, upper);
                    upper = 1 / 3f;
                    Look();
                    if (lift == before) upper = usual;
                }
                while (lift > least && !Clear(Rooms(lift, aside), null, 16)) lift *= .95f;
                sharp = Sharp();
                if (lift <= least) return null;
                if (hanging is SwingRoom own) hanging = Hang(own);
                float loose = 0;
                if (Bones.Length > 2)
                {
                    var swung = hanging;
                    // The front needs nearly all of what the cord can bend. Whoever wants the sides to move too gets a little of that for them.
                    float before = lift;
                    for (float part = 1; part > .75f && loose < .5f; part -= .1f)
                    {
                        float found = Most(1, .1f, value => Clear(Rooms(before * part, aside, value), swung, 12) && Clear(Rooms(before * part, aside, value), swung, 8, .5f));
                        if (found > loose && (part == 1 || found > .3f)) (loose, lift) = (found, before * part);
                    }
                }
                front = wanted * lift;
                return Bones.Zip(Rooms(lift, aside, loose), (bone, room) => (bone, room)).ToArray();

                SwingRoom Hang(SwingRoom alone)
                {
                    // Whatever it does while the cord rests, the cord cannot help.
                    foreach (var turn in Turns(alone, fit.Forward, 16, 1).Concat(Turns(alone, fit.Forward, 8, .5f)))
                        foreach (ref var spot in swinging.AsSpan()) spot.Allow(turn.MultiplyPoint3x4(spot.Rest));
                    float inward = alone.Degrees - Vector3.Angle(alone.Hang, alone.Axis), enough = Mathf.Min(UsefulPendant, alone.Degrees);
                    SwingRoom With(float degrees, float back) => new(alone.Pivot, alone.Hang, fit.Forward, alone.Shape, degrees, 0, Mathf.Max(0, degrees - back));
                    // From far to the side, a pendant that also swings back would soon reach the body.
                    var ways = new[] { (aside, inward), (aside, inward / 3), (aside / 2, inward / 3), (aside / 2, 0), (0, 0) };
                    float Swings(float aside, float back, float part) => Most(alone.Degrees, 1, value => Free(Rooms(lift * part, aside), With(value, back)));
                    for (float part = 1; part == 1 || part * lift * wanted > UsefulPendant / 2; part *= .85f)
                        foreach (var (less, back) in ways)
                        {
                            if (!Free(Rooms(lift * part, less), With(enough, back))) continue;
                            float degrees = Swings(less, back, part);
                            (aside, lift) = (less, lift * part);
                            return With(Mathf.Max(degrees, enough), back);
                        }
                    // It never gets enough, so at least do not take the lift away for it.
                    var best = ways.Select(way => (way, degrees: Swings(way.Item1, way.Item2, 1))).OrderByDescending(found => found.degrees).First();
                    aside = best.way.Item1;
                    return With(Mathf.Max(best.degrees, Mathf.Min(alone.Degrees, LeastPendantDegrees)), best.way.Item2);
                }

                static float Most(float top, float step, Func<float, bool> clear)
                {
                    if (clear(top)) return top;
                    float low = 0, high = top;
                    while (high - low > step)
                        if (clear((low + high) / 2)) low = (low + high) / 2;
                        else high = (low + high) / 2;
                    return low;
                }
            }

            /// <summary>The search only looks in a few directions. This looks in more, and also halfway inside the limits.</summary>
            bool SurelyClear(Limits limits, SwingRoom? hanging) => Clear(limits, hanging, 12) && Clear(limits, hanging, 6, .5f);

            bool Clear(Limits limits, SwingRoom? hanging, int directions = 8, float part = 1, bool bends = true) => Clear(RoomsFor(limits), hanging, directions, part, bends);

            /// <summary>However the bones turn along the edges of their limits, everything stays off the body and the cord does not bend too sharply.</summary>
            /// <param name="part">How far to go towards the edges.</param>
            bool Clear(SwingRoom[] rooms, SwingRoom? hanging, int directions, float part = 1, bool bends = true)
            {
                var still = new[] { Matrix4x4.identity };
                Matrix4x4[] TurnsOf(int bone) => Turns(rooms[bone], Bones[bone].Outward, directions, part);
                Matrix4x4[] upper = TurnsOf(UpperBone), lower = TurnsOf(LowerBone), swung = hanging is SwingRoom room ? Turns(room, fit.Forward, directions, part) : still;
                for (int side = 0; side < 2; side++)
                    if (!SideClears(halves[side], upper, lower, rooms.Length == 2 ? still : TurnsOf(LeftSide + side), bends)) return false;
                return swinging.Length == 0 || PendantClears(upper, lower, swung);
            }

            // This runs again and again while a slider moves. Much garbage would make Unity stop for a moment, so the points live on the stack.
            bool SideClears(Half half, Matrix4x4[] upper, Matrix4x4[] lower, Matrix4x4[] sides, bool bends)
            {
                // First what only the upper bone and the one for the side move.
                int inners = half.InnerSections, outers = half.OuterSections, sections = half.Path.Length;
                if (outerMoved.Length < upper.Length * sides.Length * outers) outerMoved = new Vector3[upper.Length * sides.Length * outers];
                if (!Everywhere(upper.Length * sides.Length, k =>
                {
                    var turn = upper[k / sides.Length] * sides[k % sides.Length];
                    Span<Vector3> path = stackalloc Vector3[sections];
                    half.Path.CopyTo(path);
                    for (int i = 0; i < half.Outer.Length; i++)
                    {
                        ref var spot = ref half.Outer[i];
                        var moved = Vector3.LerpUnclamped(spot.Rest, turn.MultiplyPoint3x4(spot.Rest), spot.Side);
                        if (spot.TooClose(moved)) return false;
                        if (i < outers) outerMoved[k * outers + i] = path[inners + i] = moved;
                    }
                    return !bends || !Kinks(half.OuterBends, path);
                })) return false;
                // Turn the rest around its own bones once. The upper bone moves the result in one piece.
                float[] farthest = Farthest(half.Inner, upper);
                return Everywhere(sides.Length * lower.Length, k =>
                {
                    int side = k % sides.Length, count = 0;
                    Span<Vector3> turned = stackalloc Vector3[half.Inner.Length], path = stackalloc Vector3[sections];
                    Span<int> near = stackalloc int[half.Inner.Length];
                    for (int i = 0; i < turned.Length; i++)
                    {
                        ref var spot = ref half.Inner[i];
                        turned[i] = lower[k / sides.Length].MultiplyPoint3x4(spot.Rest) * spot.Front + sides[side].MultiplyPoint3x4(spot.Rest) * spot.Side;
                        // Most points cannot get too close, however the upper bone turns.
                        if (Vector3.Distance(turned[i], spot.Rest) + farthest[i] > spot.Safe) near[count++] = i;
                    }
                    if (bends && Kinks(half.InnerBends, turned)) return false;
                    half.Path.CopyTo(path);
                    for (int u = 0; u < upper.Length; u++)
                    {
                        foreach (int i in near[..count]) if (half.Inner[i].TooClose(upper[u].MultiplyPoint3x4(turned[i]))) return false;
                        if (!bends || half.MixedBends.Length == 0) continue;
                        for (int i = half.MixedStart; i < inners; i++) path[i] = upper[u].MultiplyPoint3x4(turned[i]);
                        outerMoved.AsSpan((u * sides.Length + side) * outers, outers).CopyTo(path[inners..]);
                        if (Kinks(half.MixedBends, path)) return false;
                    }
                    return true;
                });
            }

            bool PendantClears(Matrix4x4[] upper, Matrix4x4[] lower, Matrix4x4[] swung)
            {
                float[] farthest = Farthest(swinging, upper);
                return Everywhere(lower.Length * swung.Length, k =>
                {
                    var turn = lower[k / swung.Length] * swung[k % swung.Length];
                    for (int i = 0; i < swinging.Length; i++)
                    {
                        ref var spot = ref swinging[i];
                        var turned = turn.MultiplyPoint3x4(spot.Rest);
                        if (Vector3.Distance(turned, spot.Rest) + farthest[i] <= spot.Safe) continue;
                        foreach (ref var above in upper.AsSpan()) if (spot.TooClose(above.MultiplyPoint3x4(turned))) return false;
                    }
                    return true;
                });
            }

            /// <summary>How far these turns take each point from where it rests.</summary>
            static float[] Farthest(Spot[] spots, Matrix4x4[] turns)
            {
                var far = new float[spots.Length];
                for (int i = 0; i < spots.Length; i++)
                    foreach (ref var turn in turns.AsSpan()) far[i] = Mathf.Max(far[i], Vector3.Distance(turn.MultiplyPoint3x4(spots[i].Rest), spots[i].Rest));
                return far;
            }

            static bool Everywhere(int count, Func<int, bool> clear)
            {
                bool all = true;
                Parallel.For(0, count, (i, loop) =>
                {
                    if (loop.IsStopped || clear(i)) return;
                    all = false;
                    loop.Stop();
                });
                return all;
            }

            /// <summary>What turns a bone from rest to places around its limit. One of them is straight towards the body.</summary>
            static Matrix4x4[] Turns(SwingRoom room, Vector3 outward, int directions, float part)
            {
                var rest = Matrix4x4.identity;
                if (room.Degrees <= 0) return new[] { rest };
                if (room.Shape != LimitShape.Cone)
                    return Enumerable.Range(0, directions).Select(i => Around(Quaternion.FromToRotation(room.Hang, room.Edge((float)i / directions, part)))).Prepend(rest).ToArray();
                var aside = Vector3.Cross(room.Axis, Vector3.ProjectOnPlane(outward, room.Axis)).normalized;
                var edge = Quaternion.AngleAxis(room.Degrees * part, aside) * room.Axis;
                return Enumerable.Range(0, directions).Select(i => Quaternion.FromToRotation(room.Hang, Quaternion.AngleAxis(360f * i / directions, room.Axis) * edge))
                    .Select(Around).Prepend(rest).ToArray();

                Matrix4x4 Around(Quaternion turn) => Matrix4x4.Translate(room.Pivot) * Matrix4x4.Rotate(turn) * Matrix4x4.Translate(-room.Pivot);
            }
        }
    }
}
