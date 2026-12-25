using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>How the fitted necklace moves while the avatar breathes.</summary>
    public sealed class BreathFit
    {
        /// <summary>The necklace at each value that the animation gives to one shape of the body.</summary>
        internal sealed class Channel
        {
            internal BreathShape Shape;
            internal CordFitPreview[] Steps;
        }

        public BreathClip Clip { get; internal set; }
        internal CordFitPreview Rest;
        /// <summary>The cord before any fit. The necklace may already wear the fitted one.</summary>
        internal Mesh Original;
        internal List<Channel> Channels = new();
        /// <summary>The farthest any part of the necklace moves.</summary>
        public float TravelMm { get; internal set; }
        /// <summary>How much closer to the body than at rest the necklace gets, at the worst moment.</summary>
        public float ShortfallMm { get; internal set; }

        /// <summary>The cord's movement and the pendant's at one moment of the animation.</summary>
        internal (Vector3[] cord, Vector3 pendant) At(float time)
        {
            var cord = new Vector3[Rest.Vertices.Count];
            var pendant = Vector3.zero;
            foreach (var channel in Channels)
            {
                float weight = channel.Shape.Curve.Evaluate(time);
                var weights = channel.Shape.Weights;
                // Between two steps a blend shape moves in a straight line.
                int next = 0;
                while (next < weights.Count - 1 && weights[next] < weight) next++;
                float start = next == 0 ? 0 : weights[next - 1];
                float t = (weight - start) / (weights[next] - start);
                Add(channel.Steps[next], t);
                if (next > 0) Add(channel.Steps[next - 1], 1 - t);
            }
            return (cord, pendant);

            void Add(CordFitPreview step, float share)
            {
                for (int i = 0; i < cord.Length; i++) cord[i] += (step.Vertices[i] - Rest.Vertices[i]) * share;
                pendant += Rest.PendantTravel(step) * share;
            }
        }
    }

    public sealed partial class CordFitPreview
    {
        internal Vector3 PendantTravel(CordFitPreview moved) => Pendant == null ? Vector3.zero
            : (Vector3)(moved.Pendant.Displacement.GetColumn(3) - Pendant.Displacement.GetColumn(3));

        /// <summary>The surface under the necklace after the skin has moved.</summary>
        internal sealed class MovedSurface
        {
            readonly CordFitPreview fit;
            readonly SkinMotion.Anchor[] corners, path, hanging;
            readonly FittingSurfaceTriangle[] faces;
            internal bool Empty => faces.Length == 0;

            /// <summary>Points close enough together along the cord that the body cannot poke through between them.</summary>
            internal readonly List<(int a, int b, float t)> Edges;
            /// <summary>The gap each part has at rest. A fit that was accepted with a smaller gap only has to keep that one.</summary>
            internal readonly float CordMm, ClaspMm, PendantMm;
            internal readonly float[] CharmMm;

            internal MovedSurface(CordFitPreview fit, SkinMotion skin)
            {
                this.fit = fit;
                // A few hundred points say enough about where a pendant touches.
                int step = Mathf.Max(1, (fit.Pendant?.Vertices.Count ?? 0) / 400);
                var pendant = fit.Pendant?.Vertices.Where((_, i) => i % step == 0).ToArray() ?? Array.Empty<Vector3>();
                var necklace = fit.Path.Concat(pendant).Concat(fit.Clasp?.Vertices ?? Array.Empty<Vector3>()).Concat(fit.Charms.SelectMany(PointsOf)).ToArray();
                // Skin farther away cannot reach the necklace during a breath.
                const float reach = .05f;
                var all = fit.fittingSurface.Triangles;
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
                        const float far = reach + .001f;
                        if (min.x - high.x > far || low.x - max.x > far || min.y - high.y > far || low.y - max.y > far || min.z - high.z > far || low.z - max.z > far) continue;
                        var face = Around(triangle.A, triangle.B, triangle.C);
                        for (int j = group * k; j < Mathf.Min(necklace.Length, group * (k + 1)); j++)
                            if (face.SqrDistance(necklace[j]) < reach * reach) { near[i] = true; return; }
                    }
                });
                faces = all.Where((_, i) => near[i]).ToArray();
                if (faces.Length == 0) return;
                corners = skin.Closest(faces.SelectMany(face => new[] { face.A, face.B, face.C }).ToArray());
                path = skin.Closest(fit.Path);
                if (pendant.Length > 0) hanging = skin.Closest(pendant);
                Edges = NecklaceFitter.CordEdges(fit.sections, fit.Triangles, fit.Path.ToArray());
                var still = Layer(faces);
                CordMm = Mathf.Min(fit.RequestedClearanceMm, Gap(still, CordPoints(fit.Vertices)));
                ClaspMm = fit.Clasp == null ? 0 : Mathf.Min(fit.Clasp.RequestedMm, Gap(still, fit.Clasp.Vertices));
                PendantMm = fit.Pendant == null ? 0 : Mathf.Min(fit.Pendant.RequestedMm, (float)Measure(still, fit.Pendant.Vertices, fit.Pendant).MeasuredMm);
                CharmMm = fit.Charms.Select(charm => Mathf.Min(charm.Parts[0].RequestedMm, Gap(still, PointsOf(charm)))).ToArray();
                ExactCordMm = Mathf.Min(fit.RequestedClearanceMm,
                    (float)still.ClearanceIndex.Measure(fit.Vertices, fit.Triangles, fit.RequestedClearanceMm).Least.MeasuredMm);
            }

            readonly float ExactCordMm;

            /// <summary>There can be many charms, so a few points of each have to do.</summary>
            internal static Vector3[] PointsOf(FittedCharm charm) => NecklaceFitter.Some(charm.Parts.SelectMany(part => part.Vertices).ToArray(), 60).ToArray();

            /// <summary>The exact gap of the pendant. Its faces are large, so skin can poke through between its corners.</summary>
            internal static ClearanceReading Measure(FittingSurfacePreview body, IReadOnlyList<Vector3> vertices, RigidFitPreview part) =>
                body.ClearanceIndex.Measure(vertices, part.Triangles, part.RequestedMm).Least;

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

            internal IEnumerable<(int point, float missing)> TooClose(FittingSurfacePreview body, IReadOnlyList<Vector3> points, float limitMm)
            {
                var gaps = body.ClearanceIndex.Probe(points);
                for (int i = 0; i < gaps.Length; i++) if (gaps[i] < limitMm) yield return (i, limitMm - gaps[i]);
            }

            /// <summary>How much closer than at rest the necklace gets when it moves like this.</summary>
            internal float Shortfall(FittingSurfacePreview body, Vector3[] cord, Vector3 pendant)
            {
                float worst = ExactCordMm - (float)body.ClearanceIndex.Measure(cord.Select((move, i) => fit.Vertices[i] + move).ToArray(),
                    fit.Triangles, fit.RequestedClearanceMm).Least.MeasuredMm;
                return fit.Pendant == null ? worst : Mathf.Max(worst,
                    PendantMm - (float)Measure(body, fit.Pendant.Vertices.Select(point => point + pendant).ToArray(), fit.Pendant).MeasuredMm);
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

        /// <summary>Move this fit with the skin under it, then push it out wherever it comes closer to the body than it is at rest.</summary>
        internal CordFitPreview Follow(NecklaceFitter fitter, MovedSurface surface, FittingSurfacePreview body, Vector3[] motion, bool holdClasp)
        {
            const float front = .06f, back = .05f, ease = .03f, margin = .02f;
            const int passes = 8;
            var moves = surface.UnderCord(motion);
            var travel = surface.UnderPendant(motion);
            var arc = LoopCurve.Along(Path.ToArray());
            int middle = LandmarkSection(CordLandmark.Front);
            var toFront = new float[moves.Length];
            var free = Enumerable.Repeat(1f, moves.Length).ToArray();
            for (int i = 0; i < moves.Length; i++)
            {
                float distance = EndsAtPendant ? Mathf.Min(Along(arc, i, 0), Along(arc, i, moves.Length - 1)) : Along(arc, i, middle);
                toFront[i] = Pendant == null ? 0 : 1 - Mathf.SmoothStep(0, 1, distance / front);
                if (holdClasp && Clasp != null)
                {
                    // A clasp with its own mesh cannot follow, so neither does the cord inside it.
                    float near = Clasp.Vertices.Min(point => Vector3.Distance(point, Path[i]));
                    free[i] = Mathf.SmoothStep(0, 1, (near - .005f) / back);
                }
            }
            var extra = new Vector3[moves.Length];
            for (int pass = 0; ; pass++)
            {
                var fitted = new Vector3[moves.Length];
                for (int i = 0; i < fitted.Length; i++)
                    fitted[i] = Path[i] + Vector3.Lerp(moves[i] + extra[i], travel, toFront[i]) * free[i];
                var moved = new CordFitPreview(fitter, fitted, sections, landmarkSections, body, SourceIndices, Triangles,
                    pendant?.On(body), layout, this, rightShoulderWeights, leftShoulderWeights, true);
                if (pass == passes) return moved;
                var push = new Vector3[moves.Length];
                bool passed = true;
                void Push(int section, ClearanceReading reading, float missing)
                {
                    passed = false;
                    if (missing + margin > push[section].magnitude * 1000) push[section] = reading.SurfaceNormal * ((missing + margin) * .001f);
                }
                var points = surface.CordPoints(moved.Vertices);
                foreach (var (i, missing) in surface.TooClose(body, points, surface.CordMm))
                {
                    var (a, b, t) = surface.Edges[i];
                    var reading = body.ClearanceIndex.Nearest(points[i]);
                    if (t < .75f) Push(sections.SectionOf(a), reading, missing);
                    if (t > .25f) Push(sections.SectionOf(b), reading, missing);
                }
                if (Clasp != null && !holdClasp)
                    foreach (var (i, missing) in surface.TooClose(body, moved.Clasp.Vertices, surface.ClaspMm))
                        Push(Polyline.Nearest(fitted, moved.Clasp.Vertices[i]), body.ClearanceIndex.Nearest(moved.Clasp.Vertices[i]), missing);
                for (int k = 0; k < moved.Charms.Count; k++)
                {
                    var hanging = MovedSurface.PointsOf(moved.Charms[k]);
                    var (a, b, _) = moved.Charms[k].Source.At;
                    foreach (var (i, missing) in surface.TooClose(body, hanging, surface.CharmMm[k]))
                        foreach (int section in new[] { a, b }) Push(section, body.ClearanceIndex.Nearest(hanging[i]), missing);
                }
                if (Pendant != null)
                {
                    var reading = MovedSurface.Measure(body, moved.Pendant.Vertices, moved.Pendant);
                    float missing = surface.PendantMm - (float)reading.MeasuredMm;
                    if (missing > 0)
                    {
                        passed = false;
                        travel += Forward * ((missing + margin) * .001f / Mathf.Max(.3f, Vector3.Dot(Forward, reading.SurfaceNormal)));
                    }
                }
                if (passed) return moved;
                // The pendant holds the front of the cord, so only moving both can open a gap there.
                float held = 0;
                for (int i = 0; i < push.Length; i++) held = Mathf.Max(held, push[i].magnitude * toFront[i]);
                travel += Forward * held;
                for (int i = 0; i < push.Length; i++)
                {
                    var strongest = Vector3.zero;
                    for (int j = 0; j < push.Length; j++)
                    {
                        var reach = push[j] * Mathf.SmoothStep(1, 0, Along(arc, i, j) / ease);
                        if (reach.sqrMagnitude > strongest.sqrMagnitude) strongest = reach;
                    }
                    extra[i] += strongest;
                }
            }
        }
    }

    public sealed partial class NecklaceFitter
    {
        // How many poses of the body to measure side by side. Each can take more than 20 megabytes until it is done.
        const int AtOnce = 16;

        /// <summary>Work out how this fit moves with an animation of the body. Null when the body under it stays still.</summary>
        internal BreathFit Breathe(CordFitPreview rest, BreathClip clip)
        {
            var parts = CaptureFittingSurface().Selections.Where(choice => choice.Problem == null)
                .Select(choice => (skin: choice.Source.GetComponent<Renderer>(), faces: choice.Pieces.Where(piece => piece.Included)
                    .Select(piece => piece.SourceFaces).ToArray())).ToArray();
            using var pose = new CandidatePose();
            var copies = parts.Select(part => part.skin is SkinnedMeshRenderer skin && clip.Shapes.Any(shape => shape.Skins.Contains(skin))
                ? pose.Still(skin) : null).ToArray();
            void Set(BreathShape shape, float weight)
            {
                for (int i = 0; i < parts.Length; i++)
                    if (copies[i] && shape.Skins.Contains(parts[i].skin))
                        copies[i].SetBlendShapeWeight(copies[i].sharedMesh.GetBlendShapeIndex(shape.Name), weight);
            }
            foreach (var shape in clip.Shapes) Set(shape, 0);
            Vector3[][] Pose(bool movingOnly) => parts.Select((part, i) =>
            {
                if (movingOnly && !copies[i]) return null;
                var local = copies[i] ? NecklacePiece.CapturePose(copies[i]) : PosedVertices(part.skin);
                var world = part.skin.transform.localToWorldMatrix;
                Parallel.For(0, local.Length, k => local[k] = world.MultiplyPoint3x4(local[k]));
                return local;
            }).ToArray();

            // Only the skin around the necklace matters.
            var reach = new Bounds(rest.Front, Vector3.zero);
            foreach (var point in rest.Vertices.Concat(rest.RigidParts.SelectMany(part => part.Vertices))) reach.Encapsulate(point);
            reach.Expand(.24f);
            var still = Pose(false);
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
            var surface = new CordFitPreview.MovedSurface(rest, skinMotion);
            // Nothing under the necklace means nothing to follow.
            if (surface.Empty) return null;
            Vector3[] Motion()
            {
                var moved = Pose(true);
                var motion = new Vector3[corners.Count];
                Parallel.For(0, motion.Length, i =>
                {
                    var (part, vertex) = corners[i];
                    if (moved[part] != null) motion[i] = moved[part][vertex] - still[part][vertex];
                });
                return motion;
            }

            var result = new BreathFit { Clip = clip, Rest = rest, Original = SourceMesh(cord) };
            bool holdClasp = ClaspRoot(rest);
            int followed = 0;
            foreach (var shape in clip.Shapes)
            {
                Progress.Report(.1f + .5f * followed++ / clip.Shapes.Count);
                Set(shape, shape.Weights[^1]);
                var full = Motion();
                float under = Mathf.Max(surface.UnderPendant(full).magnitude, surface.UnderCord(full).Max(move => move.magnitude));
                // A quarter of a millimeter cannot be seen, and every shape costs something in the game.
                if (under >= .00025f)
                {
                    var channel = new BreathFit.Channel { Shape = shape, Steps = new CordFitPreview[shape.Weights.Count] };
                    for (int from = 0; from < channel.Steps.Length; from += AtOnce)
                    {
                        Progress.Report(.1f + .5f * (followed - 1 + (float)from / channel.Steps.Length) / clip.Shapes.Count);
                        var motions = new Vector3[Mathf.Min(AtOnce, channel.Steps.Length - from)][];
                        for (int i = 0; i < motions.Length; i++)
                        {
                            Set(shape, shape.Weights[from + i]);
                            motions[i] = Motion();
                        }
                        var bodies = surface.After(motions);
                        for (int i = 0; i < motions.Length; i++) channel.Steps[from + i] = rest.Follow(this, surface, bodies[i], motions[i], holdClasp);
                    }
                    result.Channels.Add(channel);
                }
                Set(shape, 0);
            }
            if (result.Channels.Count == 0) return null;

            // Several shapes can overlap, and the necklace moves in straight lines between two keys. Check the real mix.
            var times = clip.KeyTimes.ToArray();
            int looked = 0;
            var seen = new HashSet<string>();
            var moments = new List<(Vector3[] motion, Vector3[] cord, Vector3 pendant)>();
            // Unity only poses the skin here, but several moments can be checked at the same time.
            void Check()
            {
                var bodies = surface.After(moments.Select(moment => moment.motion).ToArray());
                var shortfalls = new float[bodies.Length];
                Parallel.For(0, bodies.Length, i => shortfalls[i] = surface.Shortfall(bodies[i], moments[i].cord, moments[i].pendant));
                foreach (float shortfall in shortfalls) result.ShortfallMm = Mathf.Max(result.ShortfallMm, shortfall);
                moments.Clear();
            }
            foreach (float time in times.Concat(times.Zip(times.Skip(1), (a, b) => (a + b) * .5f)))
            {
                Progress.Report(.6f + .4f * looked++ / (2 * times.Length));
                // A long clip repeats the same breath. One look at each stage of it is enough.
                if (!seen.Add(string.Join(" ", clip.Shapes.Select(shape => Mathf.RoundToInt(shape.Curve.Evaluate(time) / shape.Weights[^1] * 12))))) continue;
                foreach (var shape in clip.Shapes) Set(shape, shape.Curve.Evaluate(time));
                var (cord, pendant) = result.At(time);
                result.TravelMm = Mathf.Max(result.TravelMm, cord.Max(move => move.magnitude) * 1000, pendant.magnitude * 1000);
                moments.Add((Motion(), cord, pendant));
                if (moments.Count == AtOnce) Check();
            }
            Check();
            return result;
        }
    }
}
