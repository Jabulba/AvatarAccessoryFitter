using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Where the fitted necklace goes when the body changes in game.</summary>
    public sealed class BodyFollow
    {
        /// <summary>The necklace with one shape of the body at 0 and at 100. In between it moves in a straight line, like the skin.</summary>
        internal sealed class Channel
        {
            internal BodyShape Shape;
            internal string NecklaceShape;
            /// <summary>The value the necklace was fitted with.</summary>
            internal float Value;
            internal CordFitPreview Low, High;
            /// <summary>The farthest any part of the necklace moves.</summary>
            internal float TravelMm;
            /// <summary>How much closer to the body than at rest the necklace gets.</summary>
            internal float ShortfallMm;

            /// <summary>The places the necklace goes through after 0, in rising order.</summary>
            internal IEnumerable<(float value, CordFitPreview fit)> Steps(CordFitPreview rest)
            {
                // Without this step a fit in the middle would only be almost the same.
                if (Value is > 0 and < 100) yield return (Value, rest);
                yield return (100, High);
            }
        }

        internal CordFitPreview Rest;
        /// <summary>The cord before any fit. The necklace may already wear the fitted one.</summary>
        internal Mesh Original;
        internal List<Channel> Channels = new();
        /// <summary>The farthest any part of the necklace moves when everything changes at once.</summary>
        public float TravelMm { get; internal set; }

        internal bool Moves(SkinnedMeshRenderer skin) => Channels.Exists(channel => channel.Shape.Skins.Contains(skin));
    }

    public sealed partial class CordFitPreview
    {
        internal Vector3 PendantTravel(CordFitPreview moved) => Pendant == null ? Vector3.zero
            : (Vector3)(moved.Pendant.Displacement.GetColumn(3) - Pendant.Displacement.GetColumn(3));

        /// <summary>The farthest any part of the necklace is away from its place in this fit.</summary>
        internal float TravelTo(CordFitPreview moved)
        {
            float most = PendantTravel(moved).sqrMagnitude;
            for (int i = 0; i < Vertices.Count; i++) most = Mathf.Max(most, (moved.Vertices[i] - Vertices[i]).sqrMagnitude);
            return Mathf.Sqrt(most) * 1000;
        }

        /// <summary>The surface under the necklace after the skin has moved.</summary>
        internal sealed class MovedSurface
        {
            readonly CordFitPreview fit;
            readonly SkinMotion.Anchor[] corners, path, hanging;
            // Points of the pendant, close enough together where it faces the skin that the body cannot poke through between them.
            readonly Vector3[] pendant;
            // Some points of all parts.
            readonly Vector3[] necklace;
            readonly FittingSurfaceTriangle[] faces;
            internal bool Empty => faces.Length == 0;
            readonly KnownGaps atRest;

            /// <summary>Points close enough together along the cord that the body cannot poke through between them.</summary>
            internal readonly List<(int a, int b, float t)> Edges;
            /// <summary>The gap each part has at rest. A fit that was accepted with a smaller gap only has to keep that one.</summary>
            internal readonly float CordMm, ClaspMm, PendantMm;
            internal readonly float[] CharmMm;
            /// <summary>The way out of the body at each part of the cord. Single tufts of fur point anywhere, but not all of them together.</summary>
            internal readonly Vector3[] Outward;

            /// <param name="farthest">How far the skin can move, in meters.</param>
            internal MovedSurface(CordFitPreview fit, SkinMotion skin, float farthest)
            {
                this.fit = fit;
                // A few hundred points say enough about where a pendant touches.
                var some = fit.Pendant == null ? Array.Empty<Vector3>() : NecklaceFitter.Some(fit.Pendant.Vertices, 400).ToArray();
                necklace = fit.Path.Concat(some).Concat(fit.Clasp?.Vertices ?? Array.Empty<Vector3>()).Concat(fit.Charms.SelectMany(PointsOf)).ToArray();
                // Skin farther away cannot reach the necklace.
                var all = fit.fittingSurface.Triangles;
                var near = Near(all, necklace, .04f + farthest);
                faces = all.Where((_, i) => near[i]).ToArray();
                if (faces.Length == 0) return;
                corners = skin.Closest(faces.SelectMany(face => new[] { face.A, face.B, face.C }).ToArray());
                path = skin.Closest(fit.Path);
                if (some.Length > 0) hanging = skin.Closest(some);
                Edges = NecklaceFitter.CordEdges(fit.sections, fit.Triangles, fit.Path.ToArray());
                var still = Layer(faces);
                var points = CordPoints(fit.Vertices);
                atRest = new KnownGaps { Points = points, Mm = still.ClearanceIndex.Probe(points) };
                CordMm = Mathf.Min(fit.RequestedClearanceMm, atRest.Mm.Min());
                ClaspMm = fit.Clasp == null ? 0 : Mathf.Min(fit.Clasp.RequestedMm, Gap(still, fit.Clasp.Vertices));
                pendant = fit.Pendant == null ? some : some.Concat(Facing(fit.Pendant, still)).ToArray();
                PendantMm = fit.Pendant == null ? 0 : Mathf.Min(fit.Pendant.RequestedMm, Gap(still, pendant));
                var arc = LoopCurve.Along(fit.Path.ToArray());
                var normals = fit.Path.Select(point => still.ClearanceIndex.Nearest(point).SurfaceNormal).ToArray();
                Outward = fit.Path.Select((_, i) => normals.Select((normal, j) => normal * Mathf.Exp(-fit.Along(arc, i, j) / .03f)).Aggregate((a, b) => a + b).normalized).ToArray();
                CharmMm = fit.Charms.Select(charm => Mathf.Min(charm.Parts[0].RequestedMm, Gap(still, PointsOf(charm)))).ToArray();
            }

            static bool[] Near(IReadOnlyList<FittingSurfaceTriangle> all, Vector3[] necklace, float reach)
            {
                var near = new bool[all.Count];
                // Points that follow each other are close together, so most faces are too far away from a whole group of them.
                const int group = 16;
                var groups = new (Vector3 Min, Vector3 Max)[(necklace.Length + group - 1) / group];
                for (int i = 0; i < groups.Length; i++)
                {
                    Vector3 min = necklace[group * i], max = min;
                    for (int j = group * i; j < Mathf.Min(necklace.Length, group * (i + 1)); j++) (min, max) = (Vector3.Min(min, necklace[j]), Vector3.Max(max, necklace[j]));
                    groups[i] = (min, max);
                }
                Parallel.For(0, near.Length, i =>
                {
                    var triangle = all[i];
                    Vector3 min = Vector3.Min(triangle.A, Vector3.Min(triangle.B, triangle.C)), max = Vector3.Max(triangle.A, Vector3.Max(triangle.B, triangle.C));
                    for (int k = 0; k < groups.Length; k++)
                    {
                        var (low, high) = groups[k];
                        // A bit more than the reach, so rounding never leaves out a face.
                        float far = reach + .001f;
                        if (min.x - high.x > far || low.x - max.x > far || min.y - high.y > far || low.y - max.y > far || min.z - high.z > far || low.z - max.z > far) continue;
                        var face = Around(triangle.A, triangle.B, triangle.C);
                        for (int j = group * k; j < Mathf.Min(necklace.Length, group * (k + 1)); j++)
                            if (face.SqrDistance(necklace[j]) < reach * reach) { near[i] = true; return; }
                    }
                });
                return near;
            }

            /// <summary>There can be many charms, so a few points of each have to do.</summary>
            internal static Vector3[] PointsOf(FittedCharm charm) => NecklaceFitter.Some(charm.Parts.SelectMany(part => part.Vertices).ToArray(), 60).ToArray();

            /// <summary>
            /// Points all over the faces of the pendant that are closest to the skin. Measuring the pendant exactly takes much too long for every
            /// place it goes to, and it always turns the same side to the body.
            /// </summary>
            static IEnumerable<Vector3> Facing(RigidFitPreview part, FittingSurfacePreview still)
            {
                const float spacing = .001f, depthMm = 3;
                var gaps = still.ClearanceIndex.Probe(part.Vertices);
                float close = gaps.Min() + depthMm;
                for (int i = 0; i < gaps.Length; i++) if (gaps[i] <= close) yield return part.Vertices[i];
                for (int i = 0; i < part.Triangles.Count; i += 3)
                {
                    int ia = part.Triangles[i], ib = part.Triangles[i + 1], ic = part.Triangles[i + 2];
                    Vector3 a = part.Vertices[ia], b = part.Vertices[ib], c = part.Vertices[ic];
                    // Rows of points along the longest side, because many faces are long and narrow.
                    float ab = Vector3.Distance(a, b), bc = Vector3.Distance(b, c), ca = Vector3.Distance(c, a), size = Mathf.Max(ab, bc, ca);
                    // The middle of a large face can be closer than its corners.
                    if (size <= spacing || Mathf.Min(gaps[ia], gaps[ib], gaps[ic]) - size * 500 > close) continue;
                    if (size == bc) (a, b, c) = (b, c, a);
                    else if (size == ca) (a, b, c) = (c, a, b);
                    int rows = Mathf.CeilToInt(Vector3.Cross(b - a, c - a).magnitude / size / spacing);
                    for (int j = 0; j < rows; j++)
                    {
                        Vector3 from = Vector3.Lerp(a, c, (float)j / rows), to = Vector3.Lerp(b, c, (float)j / rows);
                        int count = Mathf.CeilToInt(Vector3.Distance(from, to) / spacing);
                        for (int k = 0; k <= count; k++) yield return Vector3.Lerp(from, to, (float)k / count);
                    }
                }
            }

            internal static Bounds Around(Vector3 a, Vector3 b, Vector3 c)
            {
                var bounds = new Bounds(a, Vector3.zero);
                bounds.Encapsulate(b);
                bounds.Encapsulate(c);
                return bounds;
            }

            static float Gap(FittingSurfacePreview body, IReadOnlyList<Vector3> points) => body.ClearanceIndex.Probe(points).Min();

            internal Vector3[] CordPoints(IReadOnlyList<Vector3> vertices) =>
                Edges.Select(edge => Vector3.Lerp(vertices[edge.a], vertices[edge.b], edge.t)).ToArray();

            /// <summary>
            /// A mane or a tuft of fur is often an open sheet, and everything behind it counts as inside, however far away it is.
            /// Skin that moved a few millimeters cannot be deeper than that, so a deeper point hangs free behind such a sheet.
            /// </summary>
            static float Believable(float gapMm, float limitMm, float deepestMm) => gapMm < Mathf.Min(limitMm, 0) - deepestMm ? -gapMm : gapMm;

            /// <param name="deepestMm">How deep the skin can have come since it was known to be outside.</param>
            internal IEnumerable<(int point, float missing)> TooClose(FittingSurfacePreview body, IReadOnlyList<Vector3> points, float limitMm, float deepestMm)
            {
                var gaps = body.ClearanceIndex.Probe(points);
                for (int i = 0; i < gaps.Length; i++) if (Believable(gaps[i], limitMm, deepestMm) is var gap && gap < limitMm) yield return (i, limitMm - gap);
            }

            /// <summary>How far points of the cord are from the skin, or at least are.</summary>
            internal sealed class KnownGaps
            {
                internal Vector3[] Points;
                internal float[] Mm;
            }

            /// <summary>The cord before anything has moved.</summary>
            internal KnownGaps AtRest => atRest;

            /// <summary>
            /// The gaps of the cord at another place. A gap shrinks by no more than the point and the skin moved,
            /// so only a point that can be too close by now is measured again.
            /// </summary>
            /// <param name="skinMm">How far the skin moved since the gaps were known.</param>
            /// <param name="deepestMm">How deep the skin can have come since then.</param>
            /// <param name="fits">The known place fits this body, so a point can only be deeper by what it moved.</param>
            internal KnownGaps Measure(FittingSurfacePreview body, IReadOnlyList<Vector3> vertices, KnownGaps known, float skinMm, float deepestMm, bool fits)
            {
                var points = CordPoints(vertices);
                var gaps = new float[points.Length];
                Parallel.For(0, (points.Length + 255) / 256, part =>
                {
                    for (int i = 256 * part; i < Mathf.Min(points.Length, 256 * (part + 1)); i++)
                    {
                        float moved = Vector3.Distance(points[i], known.Points[i]) * 1000;
                        gaps[i] = known.Mm[i] - moved - skinMm;
                        if (gaps[i] < CordMm + .01f) gaps[i] = Believable((float)body.ClearanceIndex.Nearest(points[i]).MeasuredMm, CordMm, deepestMm + (fits ? moved : 0));
                    }
                });
                return new KnownGaps { Points = points, Mm = gaps };
            }

            /// <summary>How much too close the pendant is, and the way out.</summary>
            internal (float missing, Vector3 normal) PendantTooClose(FittingSurfacePreview body, Vector3 travel, float deepestMm)
            {
                var points = Array.ConvertAll(pendant, point => point + travel);
                var gaps = body.ClearanceIndex.Probe(points);
                int closest = 0;
                for (int i = 0; i < gaps.Length; i++)
                {
                    gaps[i] = Believable(gaps[i], PendantMm, deepestMm);
                    if (gaps[i] < gaps[closest]) closest = i;
                }
                return (PendantMm - gaps[closest], body.ClearanceIndex.Nearest(points[closest]).SurfaceNormal);
            }

            /// <summary>How much closer than at rest the necklace gets on its straight way to another place.</summary>
            /// <param name="stage">What is known about this body.</param>
            internal float Shortfall(FittingSurfacePreview body, CordFitPreview to, float way, in Stage stage)
            {
                var cord = new Vector3[fit.Vertices.Count];
                for (int i = 0; i < cord.Length; i++) cord[i] = Vector3.Lerp(fit.Vertices[i], to.Vertices[i], way);
                float worst = CordMm - Measure(body, cord, stage.Gaps, stage.SkinMm, stage.DeepestMm, true).Mm.Min();
                if (fit.Pendant == null) return Mathf.Max(worst, 0);
                var travel = fit.PendantTravel(to) * way;
                float moved = (travel - fit.PendantTravel(stage.Fit)).magnitude * 1000;
                return Mathf.Max(0, worst, moved < .01f && stage.PendantMm is float known ? known : PendantTooClose(body, travel, stage.DeepestMm + moved).missing);
            }

            /// <summary>A place on the way.</summary>
            internal struct Stage
            {
                internal CordFitPreview Fit;
                internal KnownGaps Gaps;
                /// <summary>How much too close the pendant is there, if that is known.</summary>
                internal float? PendantMm;
                /// <summary>How far the skin moved since that was measured.</summary>
                internal float SkinMm;
                /// <summary>How deep the necklace can be there.</summary>
                internal float DeepestMm;
            }

            /// <summary>The same with only the skin that can reach the necklace when it moves this little.</summary>
            internal MovedSurface Within(float farthest)
            {
                // The necklace can move toward the skin just as far. Skin twice as far away still tells which side of a sheet is the inside.
                float reach = 4 * farthest + .005f;
                var near = Near(faces, necklace, reach);
                var kept = Enumerable.Range(0, faces.Length).Where(i => near[i]).ToArray();
                return kept.Length == 0 ? this : new MovedSurface(this, kept);
            }

            MovedSurface(MovedSurface all, int[] kept)
            {
                (fit, path, hanging, pendant, necklace, atRest) = (all.fit, all.path, all.hanging, all.pendant, all.necklace, all.atRest);
                (Edges, CordMm, ClaspMm, PendantMm, CharmMm, Outward) = (all.Edges, all.CordMm, all.ClaspMm, all.PendantMm, all.CharmMm, all.Outward);
                faces = Array.ConvertAll(kept, i => all.faces[i]);
                corners = kept.SelectMany(i => new[] { all.corners[3 * i], all.corners[3 * i + 1], all.corners[3 * i + 2] }).ToArray();
            }

            /// <summary>The skin after each of these movements, ready to measure.</summary>
            internal FittingSurfacePreview[] After(Vector3[][] motions)
            {
                var moved = Array.ConvertAll(motions, _ => new FittingSurfaceTriangle[faces.Length]);
                Parallel.For(0, motions.Length * faces.Length, at =>
                {
                    var motion = motions[at / faces.Length];
                    int i = at % faces.Length;
                    var a = faces[i].A + SkinMotion.At(corners[3 * i], motion);
                    var b = faces[i].B + SkinMotion.At(corners[3 * i + 1], motion);
                    var c = faces[i].C + SkinMotion.At(corners[3 * i + 2], motion);
                    var normal = Vector3.Cross(b - a, c - a).normalized;
                    moved[at / faces.Length][i] = new FittingSurfaceTriangle(a, b, c, normal == Vector3.zero ? faces[i].Normal : normal);
                });
                var bodies = new FittingSurfacePreview[moved.Length];
                Parallel.For(0, bodies.Length, i => _ = (bodies[i] = Layer(moved[i])).ClearanceIndex);
                return bodies;
            }

            FittingSurfacePreview Layer(FittingSurfaceTriangle[] triangles) => FittingSurfacePreview.Layer(triangles, fit.fittingSurface.Selections[0]);

            /// <summary>The skin's movement where the pendant rests on it.</summary>
            internal Vector3 UnderPendant(Vector3[] motion)
            {
                if (hanging == null) return Vector3.zero;
                float closest = hanging.Min(anchor => anchor.Distance);
                if (float.IsInfinity(closest)) return Vector3.zero;
                var sum = Vector3.zero;
                float total = 0;
                foreach (var anchor in hanging)
                {
                    if (float.IsInfinity(anchor.Distance)) continue;
                    float share = Mathf.Exp(-Mathf.Pow((anchor.Distance - closest) / .004f, 2));
                    sum += SkinMotion.At(anchor, motion) * share;
                    total += share;
                }
                return sum / total;
            }

            /// <summary>The skin's movement along the cord. Where the cord hangs free it follows the parts that rest.</summary>
            internal Vector3[] UnderCord(Vector3[] motion)
            {
                var arc = LoopCurve.Along(fit.Path.ToArray());
                var moves = path.Select(anchor => SkinMotion.At(anchor, motion)).ToArray();
                var contact = path.Select(anchor => float.IsInfinity(anchor.Distance) ? 0
                    : .001f + Mathf.Exp(-Mathf.Pow(anchor.Distance / .015f, 2))).ToArray();
                var result = new Vector3[moves.Length];
                for (int i = 0; i < result.Length; i++)
                {
                    float total = 0;
                    for (int j = 0; j < moves.Length; j++)
                    {
                        float share = contact[j] * Mathf.Exp(-fit.Along(arc, i, j) / .012f);
                        result[i] += moves[j] * share;
                        total += share;
                    }
                    if (total > 0) result[i] /= total;
                }
                return result;
            }
        }

        // Distance along the cord, the shorter way around a closed loop.
        float Along(float[] arc, int a, int b)
        {
            float distance = Mathf.Abs(arc[a] - arc[b]);
            return OpenCord && !EndsAtPendant ? distance : Mathf.Min(distance, arc[^1] - distance);
        }

        /// <summary>
        /// The way of the necklace with the skin under it. It is pushed out wherever it comes closer to the body than it is at rest.
        /// Only Unity's main thread can make the fits for that, so the way stops there. Everything else can run next to other ways.
        /// </summary>
        internal sealed class Way
        {
            readonly CordFitPreview rest;
            readonly MovedSurface surface;
            readonly Vector3[] motion;
            readonly float skinMm, fastestMm;
            readonly IEnumerator<bool> run;
            Vector3[] wantedPath;
            FittingSurfacePreview wantedBody;
            CordFitPreview moved;

            // How far each part of the cord was pushed away from the skin until now, and the last direction of that.
            // Skin that pushes the cord back from the other side pinches it.
            Vector3[] extra, last;
            // The same for the pendant.
            Vector3 lift;
            // How much too close the necklace and its pendant still are.
            float leftMm, pendantMm;
            MovedSurface.KnownGaps gaps;

            internal bool Done { get; private set; }
            /// <summary>Where the necklace ends up.</summary>
            internal CordFitPreview End { get; private set; }
            /// <summary>How much closer than at rest it gets on the way there.</summary>
            internal float ShortfallMm { get; private set; } = float.PositiveInfinity;

            /// <param name="motion">How far the skin moves.</param>
            /// <param name="skinMm">The farthest it moves under the necklace.</param>
            internal Way(CordFitPreview rest, MovedSurface surface, Vector3[] motion, float skinMm)
            {
                (this.rest, this.surface, this.motion, this.skinMm) = (rest, surface, motion, skinMm);
                // Skin a bit farther away can move more.
                fastestMm = Mathf.Sqrt(motion.Max(move => move.sqrMagnitude)) * 1000;
                run = Run().GetEnumerator();
            }

            /// <summary>Go on until the next fit is needed.</summary>
            internal void GoOn() => Done = !run.MoveNext();

            /// <summary>Make that fit.</summary>
            internal void MakeFit(NecklaceFitter fitter) => moved = new CordFitPreview(fitter, wantedPath, rest.sections, rest.landmarkSections, wantedBody, rest.SourceIndices, rest.Triangles,
                rest.pendant?.On(wantedBody), rest.layout, rest, rest.rightShoulderWeights, rest.leftShoulderWeights, true);

            IEnumerable<bool> Run()
            {
                const float stepMm = 4;
                foreach (bool fit in Run(1, 1)) yield return fit;
                // Skin that passes the cord in one jump leaves it inside the body, where the closest way out is often the wrong one.
                // Then the skin has to move in steps.
                if (ShortfallMm < .1f) yield break;
                foreach (bool fit in Run(Mathf.Clamp(Mathf.CeilToInt(skinMm / stepMm), 2, 12), float.PositiveInfinity)) yield return fit;
            }

            /// <param name="mostMm">Give up when the skin comes closer than this.</param>
            IEnumerable<bool> Run(int steps, float mostMm)
            {
                // Look halfway too, because the necklace goes there in a straight line.
                int looks = Mathf.Max(2, steps);
                var motions = Enumerable.Range(1, looks).Select(i => Array.ConvertAll(motion, move => move * (i / (float)looks))).ToArray();
                var bodies = surface.After(motions);
                (extra, last, lift, leftMm, gaps) = (new Vector3[rest.Path.Count], new Vector3[rest.Path.Count], Vector3.zero, 0, surface.AtRest);
                var stages = new MovedSurface.Stage[looks];
                if (steps < looks) stages[0] = new MovedSurface.Stage { Fit = rest, Gaps = gaps, SkinMm = fastestMm / looks, DeepestMm = skinMm / looks + .5f };
                for (int i = looks - steps; i < looks; i++)
                {
                    // The cord follows the average of the skin around it, so it can move against the skin just as far.
                    float deepest = leftMm + 2 * skinMm / steps + .5f;
                    foreach (bool fit in Step(bodies[i], motions[i], fastestMm / steps, deepest, mostMm)) yield return fit;
                    if (leftMm > mostMm) yield break;
                    // From here on it is known to be outside.
                    stages[i] = new MovedSurface.Stage { Fit = moved, Gaps = gaps, PendantMm = pendantMm, DeepestMm = leftMm + .5f };
                }
                End = moved;
                ShortfallMm = Enumerable.Range(0, looks).Max(i => surface.Shortfall(bodies[i], End, (i + 1f) / looks, stages[i]));
            }

            /// <param name="stepMm">How far the skin moved since the last step.</param>
            IEnumerable<bool> Step(FittingSurfacePreview body, Vector3[] motion, float stepMm, float deepest, float mostMm)
            {
                const float front = .06f, ease = .03f, margin = .02f;
                const int passes = 8;
                var moves = surface.UnderCord(motion);
                var under = surface.UnderPendant(motion);
                var arc = LoopCurve.Along(rest.Path.ToArray());
                int middle = rest.LandmarkSection(CordLandmark.Front);
                var toFront = new float[moves.Length];
                for (int i = 0; i < moves.Length; i++)
                {
                    float distance = rest.EndsAtPendant ? Mathf.Min(rest.Along(arc, i, 0), rest.Along(arc, i, moves.Length - 1)) : rest.Along(arc, i, middle);
                    toFront[i] = rest.Pendant == null ? 0 : 1 - Mathf.SmoothStep(0, 1, distance / front);
                }
                (float missing, Vector3 normal) pendant = default;
                var measuredAt = Vector3.positiveInfinity;
                for (int pass = 0; ; pass++)
                {
                    var travel = under + lift;
                    var fitted = new Vector3[moves.Length];
                    for (int i = 0; i < fitted.Length; i++)
                        fitted[i] = rest.Path[i] + Vector3.Lerp(moves[i] + extra[i], travel, toFront[i]);
                    (wantedPath, wantedBody) = (fitted, body);
                    yield return true;
                    var push = new Vector3[moves.Length];
                    float most = 0;
                    void Push(int section, ClearanceReading reading, float missing)
                    {
                        most = Mathf.Max(most, missing);
                        if (missing + margin > push[section].magnitude * 1000) push[section] = reading.SurfaceNormal * ((missing + margin) * .001f);
                    }
                    gaps = surface.Measure(body, moved.Vertices, gaps, pass == 0 ? stepMm : 0, deepest, false);
                    for (int i = 0; i < gaps.Mm.Length; i++)
                    {
                        float missing = surface.CordMm - gaps.Mm[i];
                        if (missing <= 0) continue;
                        var (a, b, t) = surface.Edges[i];
                        var reading = body.ClearanceIndex.Nearest(gaps.Points[i]);
                        if (t < .75f) Push(rest.sections.SectionOf(a), reading, missing);
                        if (t > .25f) Push(rest.sections.SectionOf(b), reading, missing);
                    }
                    if (rest.Clasp != null)
                        foreach (var (i, missing) in surface.TooClose(body, moved.Clasp.Vertices, surface.ClaspMm, deepest))
                            Push(Polyline.Nearest(fitted, moved.Clasp.Vertices[i]), body.ClearanceIndex.Nearest(moved.Clasp.Vertices[i]), missing);
                    for (int k = 0; k < moved.Charms.Count; k++)
                    {
                        var hanging = MovedSurface.PointsOf(moved.Charms[k]);
                        var (a, b, _) = moved.Charms[k].Source.At;
                        foreach (var (i, missing) in surface.TooClose(body, hanging, surface.CharmMm[k], deepest))
                            foreach (int section in new[] { a, b }) Push(section, body.ClearanceIndex.Nearest(hanging[i]), missing);
                    }
                    if (rest.Pendant != null)
                    {
                        // Most of the time only the cord has to move again.
                        if (travel != measuredAt) (pendant, measuredAt) = (surface.PendantTooClose(body, travel, deepest), travel);
                        pendantMm = pendant.missing;
                        if (pendant.missing > 0)
                        {
                            most = Mathf.Max(most, pendant.missing);
                            lift += rest.Forward * ((pendant.missing + margin) * .001f / Mathf.Max(.5f, Vector3.Dot(rest.Forward, pendant.normal)));
                        }
                    }
                    leftMm = most;
                    if (most == 0 || most > mostMm || pass == passes) yield break;
                    // The pendant holds the front of the cord, so only moving both can open a gap there.
                    float held = 0;
                    for (int i = 0; i < push.Length; i++) held = Mathf.Max(held, push[i].magnitude * toFront[i]);
                    lift += rest.Forward * held;
                    for (int i = 0; i < push.Length; i++)
                    {
                        if (push[i] == Vector3.zero) continue;
                        if (Vector3.Dot(push[i], last[i]) < 0) push[i] = surface.Outward[i] * push[i].magnitude;
                        last[i] = push[i];
                    }
                    for (int i = 0; i < push.Length; i++)
                    {
                        var strongest = Vector3.zero;
                        for (int j = 0; j < push.Length; j++)
                        {
                            var reach = push[j] * Mathf.SmoothStep(1, 0, rest.Along(arc, i, j) / ease);
                            if (reach.sqrMagnitude > strongest.sqrMagnitude) strongest = reach;
                        }
                        extra[i] += strongest;
                    }
                }
            }
        }
    }

    public sealed partial class NecklaceFitter
    {
        // How many ways to follow side by side. Each holds the skin of every step until it is done, which can take some 100 megabytes.
        const int AtOnce = 8;

        /// <summary>Work out where this fit goes with each of these shapes. Null when the body under it stays still.</summary>
        internal BodyFollow Follow(CordFitPreview rest, IReadOnlyList<BodyShape> shapes)
        {
            if (shapes.Count == 0) return null;
            var parts = CaptureFittingSurface().Selections.Where(choice => choice.Problem == null)
                .Select(choice => (skin: choice.Source.GetComponent<Renderer>(), faces: choice.Pieces.Where(piece => piece.Included)
                    .Select(piece => piece.SourceFaces).ToArray())).ToArray();
            using var pose = new CandidatePose();
            var copies = parts.Select(part => part.skin is SkinnedMeshRenderer skin && shapes.Any(shape => shape.Skins.Contains(skin))
                ? pose.Still(skin) : null).ToArray();
            Vector3[] Pose(int i)
            {
                var local = copies[i] ? NecklacePiece.CapturePose(copies[i]) : PosedVertices(parts[i].skin);
                var world = parts[i].skin.transform.localToWorldMatrix;
                Parallel.For(0, local.Length, k => local[k] = world.MultiplyPoint3x4(local[k]));
                return local;
            }

            // Only the skin around the necklace matters.
            float farthest = Mathf.Min(shapes.Max(shape => shape.SkinMm) * .001f, .1f);
            var reach = new Bounds(rest.Front, Vector3.zero);
            foreach (var point in rest.Vertices.Concat(rest.RigidParts.SelectMany(part => part.Vertices))) reach.Encapsulate(point);
            reach.Expand(.2f + 2 * farthest);
            var still = Enumerable.Range(0, parts.Length).Select(Pose).ToArray();
            var corners = new List<(int part, int vertex)>();
            for (int i = 0; i < parts.Length; i++)
                foreach (var faces in parts[i].faces)
                {
                    var (part, points) = (i, still[i]);
                    var near = new bool[faces.Count];
                    Parallel.For(0, near.Length, k =>
                    {
                        var (a, b, c) = faces[k];
                        near[k] = reach.Intersects(CordFitPreview.MovedSurface.Around(points[a], points[b], points[c]));
                    });
                    for (int k = 0; k < near.Length; k++)
                    {
                        if (!near[k]) continue;
                        var (a, b, c) = faces[k];
                        corners.Add((part, a));
                        corners.Add((part, b));
                        corners.Add((part, c));
                    }
                }
            var skinMotion = new SkinMotion(corners.Select(corner => still[corner.part][corner.vertex]).ToArray(), reach);
            var surface = new CordFitPreview.MovedSurface(rest, skinMotion, farthest);
            // Nothing under the necklace means nothing to follow.
            if (surface.Empty) return null;
            // Most shapes only move the skin a little, and then much less of it can reach the necklace.
            var smaller = new Dictionary<float, CordFitPreview.MovedSurface>();
            CordFitPreview.MovedSurface For(float skinMm)
            {
                foreach (float most in new[] { 3f, 6, 10 })
                    if (skinMm <= most) return smaller.TryGetValue(most, out var known) ? known : smaller[most] = surface.Within(most * .001f);
                return surface;
            }

            var result = new BodyFollow { Rest = rest, Original = SourceMesh(cord) };
            var waiting = new Queue<(BodyFollow.Channel channel, bool low, CordFitPreview.Way way)>();
            foreach (var shape in shapes)
            {
                float value = shape.Rest;
                // Skin moves in a straight line with the value, so two poses tell all of them.
                var full = new Vector3[corners.Count];
                for (int i = 0; i < parts.Length; i++)
                {
                    if (!copies[i] || !shape.Skins.Contains(parts[i].skin)) continue;
                    int index = copies[i].sharedMesh.GetBlendShapeIndex(shape.Name);
                    float was = copies[i].GetBlendShapeWeight(index);
                    copies[i].SetBlendShapeWeight(index, 0);
                    var none = Pose(i);
                    copies[i].SetBlendShapeWeight(index, 100);
                    var all = Pose(i);
                    copies[i].SetBlendShapeWeight(index, was);
                    int part = i;
                    Parallel.For(0, full.Length, k => { if (corners[k].part == part) full[k] = all[corners[k].vertex] - none[corners[k].vertex]; });
                }
                float under = Mathf.Max(surface.UnderPendant(full).magnitude, surface.UnderCord(full).Max(move => move.magnitude));
                // A quarter of a millimeter cannot be seen, and every shape costs something in the game.
                if (under < .00025f) continue;
                var channel = new BodyFollow.Channel { Shape = shape, Value = value, Low = rest, High = rest };
                foreach (float to in new[] { 0f, 100 })
                    if (Mathf.Abs(to - value) > .01f)
                        waiting.Enqueue((channel, to == 0, new CordFitPreview.Way(rest, For(shape.SkinMm), Array.ConvertAll(full, move => move * ((to - value) * .01f)), shape.SkinMm * Mathf.Abs(to - value) * .01f)));
                result.Channels.Add(channel);
            }

            var going = new List<(BodyFollow.Channel channel, bool low, CordFitPreview.Way way)>();
            int ways = waiting.Count;
            while (waiting.Count + going.Count > 0)
            {
                Progress.Report(.2f + .8f * (ways - waiting.Count - going.Count) / ways);
                while (going.Count < AtOnce && waiting.Count > 0) going.Add(waiting.Dequeue());
                Parallel.For(0, going.Count, i => going[i].way.GoOn());
                foreach (var (channel, low, way) in going)
                {
                    if (!way.Done)
                    {
                        way.MakeFit(this);
                        continue;
                    }
                    if (low) channel.Low = way.End;
                    else channel.High = way.End;
                    channel.TravelMm = Mathf.Max(channel.TravelMm, rest.TravelTo(way.End));
                    channel.ShortfallMm = Mathf.Max(channel.ShortfallMm, way.ShortfallMm);
                }
                going.RemoveAll(item => item.way.Done);
            }
            if (result.Channels.Count == 0) return null;
            // A VRCFury link addresses all the moving meshes with the same name.
            var meshes = FollowingParts(rest).Concat(MeshesToShape(rest)).Select(SharedMesh).Append(result.Original).Distinct().ToArray();
            var names = new HashSet<string>();
            foreach (var channel in result.Channels)
            {
                string name = channel.Shape.Name;
                while (meshes.Any(mesh => mesh.GetBlendShapeIndex(name) >= 0) || !names.Add(name)) name += " (body)";
                channel.NecklaceShape = name;
            }
            result.TravelMm = result.Channels.Sum(channel => channel.TravelMm);
            return result;
        }
    }
}
