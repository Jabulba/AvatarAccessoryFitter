using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>
    /// Finds how a necklace hangs on a body. A loop starts wider than the neck and tightens
    /// around it, pulled down by its own weight, with its front held at the attachment point.
    /// The length of the loop is an outcome, so any necklace fits any neck.
    /// </summary>
    internal sealed class NecklaceDrape
    {
        readonly BodyVolume body;
        readonly AvatarNeck frame;
        readonly bool pendant;
        readonly Vector3 center;
        readonly float girth;
        // Share of the weight that lets a plain cord rest at the chosen height. Found while settling.
        float heft = 1;
        // How much of its height the fur has while the loop settles.
        float grown = 1;

        /// <summary>The narrowest slice of the neck, where a tight loop would sit.</summary>
        internal Vector3 NeckCenter => center;
        internal float NeckRadius => girth;
        /// <summary>False when the surface has no neck to go around, such as a lone piece of clothing.</summary>
        internal bool HasNeck { get; }
        internal float Shoulders => frame.Shoulders;

        internal NecklaceDrape(BodyVolume body, bool pendant)
        {
            this.body = body;
            this.pendant = pendant;
            frame = body.Frame;
            if (!body.Size.Known) (body.Size.Neck, body.Size.Known) = (Narrowest(), true);
            var neck = body.Size.Neck;
            HasNeck = neck.HasValue;
            (center, girth) = neck ?? (frame.Neck, frame.Shoulders * .2f);
        }

        // Measured without thin clothing, so that choosing a collar does not move the necklace up or down.
        (Vector3 center, float radius)? Narrowest()
        {
            var axis = (frame.Head - frame.Neck).normalized;
            if (axis.y < .3f) axis = Vector3.up;
            float height = Mathf.Max(Vector3.Distance(frame.Neck, frame.Head), frame.Shoulders * .2f);
            var forward = Vector3.ProjectOnPlane(frame.Forward, axis).normalized;
            const int angles = 48;
            Vector3 best = frame.Neck;
            float smallest = float.PositiveInfinity;
            for (int step = 0; step <= 12; step++)
            {
                var slice = frame.Neck + axis * (height * Mathf.Lerp(-.3f, .9f, step / 12f));
                float total = 0;
                var middle = Vector3.zero;
                int hits = 0;
                for (int i = 0; i < angles; i++)
                {
                    var direction = Quaternion.AngleAxis(360f * i / angles, axis) * forward;
                    if (body.ExitBare(slice, direction, frame.Shoulders) is not Vector3 edge) continue;
                    total += Vector3.Distance(slice, edge);
                    middle += edge;
                    hits++;
                }
                if (hits < angles * 3 / 4 || total / hits >= smallest) continue;
                smallest = total / hits;
                best = middle / hits;
            }
            return float.IsInfinity(smallest) ? null : (best, smallest);
        }

        /// <summary>The attachment point on the chest at this height, resting on the body.</summary>
        internal Vector3 Attachment(float height, float sideways, float offset)
        {
            // Look forward from the spine so that arms and muzzle stay out of the way.
            float t = Mathf.InverseLerp(frame.Neck.y, frame.Hips.y, height);
            var start = height > frame.Neck.y ? center : Vector3.Lerp(frame.Neck, frame.Hips, t);
            start.y = height;
            start += frame.Right * (sideways - Vector3.Dot(start - frame.Neck, frame.Right));
            return body.Exit(start, frame.Forward, offset, frame.Shoulders) ?? start + frame.Forward * (girth + offset);
        }

        /// <summary>
        /// Closed loop starting at the attachment and running over the avatar's right shoulder first.
        /// The offset is the distance from the body to the centerline at a fraction of the loop.
        /// </summary>
        internal Vector3[] Solve(Vector3 attachment, Func<float, float> offset)
        {
            // Tightening from the outside lays the cord over the tips. On long, sparse fur it can slip off them and fall
            // around the body. Then tighten it around the neck first and let the fur grow under it.
            var loop = Tighten(attachment, offset, 1);
            return body.HasFur && Fell(loop) ? Tighten(attachment, offset, 0) : loop;
        }

        // Behind the neck a cord rests at the base of it.
        bool Fell(Vector3[] loop) =>
            Array.Exists(loop, point => Vector3.Dot(point - center, frame.Forward) < 0 && point.y < center.y - girth * 1.5f);

        Vector3[] Tighten(Vector3 attachment, Func<float, float> offset, float grownAtFirst)
        {
            grown = grownAtFirst;
            int count = 24;
            var loop = new Vector3[count];
            float wide = girth * 1.7f;
            for (int i = 0; i < count; i++)
            {
                float angle = 2 * Mathf.PI * i / count;
                float front = (1 + Mathf.Cos(angle)) * .5f;
                var around = center + (frame.Right * Mathf.Sin(angle) + frame.Forward * Mathf.Cos(angle)) * wide;
                around.y = Mathf.Lerp(center.y, attachment.y, front * front);
                loop[i] = around;
            }
            loop[0] = attachment;
            heft = 1;
            Relax(loop, offset, 400);
            while (loop.Length < 192)
            {
                loop = Refine(loop);
                Relax(loop, offset, loop.Length < 100 ? 300 : 240);
            }
            while (grown < 1)
            {
                grown = Mathf.Min(1, grown + .125f);
                Relax(loop, offset, grown < 1 ? 40 : 160);
            }
            return loop;
        }

        /// <summary>Settle the loop under tension, weight, and a little stiffness. Point 0 is the attachment.</summary>
        internal void Relax(Vector3[] loop, Func<float, float> offset, int passes)
        {
            int n = loop.Length;
            var curve = loop;
            var next = new Vector3[n];
            var clear = new float[n];
            for (int i = 0; i < n; i++) clear[i] = offset((float)i / n);
            // Weigh a fixed length so that a sagging loop cannot grow heavier and run away.
            float spacing = 2 * Mathf.PI * girth * 1.5f / n;
            // In free air the curve settles where its bend radius equals the slack.
            // A pendant pulls its cord into a V. An unweighted cord sags into a U.
            float slack = girth * (pendant ? 5f : 1.6f);
            var weight = Vector3.down * (spacing * spacing / slack);
            // Stiffness spreads a bend over about this length instead of creasing.
            float spread = girth * .12f, stiff = (float)(spread * spread / (spacing * spacing)), firm = (float)(2 + 6 * stiff);
            float height = curve[0].y;
            var load = weight;
            const int part = 24;
            // The curve before this pass and after it.
            (curve, next) = (next, curve);
            Rounds.Run(passes, (n - 1 + part - 1) / part, () =>
            {
                (curve, next) = (next, curve);
                next[0] = curve[0];
                if (!pendant)
                {
                    // The front keeps its height. Balance the weight until that is
                    // where the cord would settle, or it would peak at the front.
                    load = weight * heft;
                    var rest = Bent(0);
                    float pull = weight.magnitude * .5f;
                    heft = Mathf.Clamp(heft * (1 + Mathf.Clamp((rest.y - height) / pull, -1, 1) * .02f), .02f, 3);
                    rest.y = height;
                    rest += frame.Right * Vector3.Dot(curve[0] - rest, frame.Right);
                    float buried = clear[0] - body.Distance(rest, grown);
                    if (buried > 0) rest += frame.Forward * buried;
                    next[0] = rest;
                }
                load = weight * heft;
            }, piece =>
            {
                for (int i = 1 + piece * part, end = Mathf.Min(n, i + part); i < end; i++)
                {
                    // A loaded pendant makes a real corner. Do not stiffen across it.
                    var p = !pendant || i > 1 && i < n - 1 ? Bent(i) : (curve[i - 1] + curve[i == n - 1 ? 0 : i + 1] + load) / 2;
                    float depth = clear[i] - body.Distance(p, grown);
                    if (depth > 0) p += body.Outward(p, grown) * depth;
                    next[i] = p;
                }
            });
            curve = next;
            if (curve != loop) curve.CopyTo(loop, 0);

            Vector3 Bent(int i)
            {
                ref readonly var at = ref curve[i];
                ref readonly var a = ref curve[i == 0 ? n - 1 : i - 1];
                ref readonly var b = ref curve[i == n - 1 ? 0 : i + 1];
                ref readonly var c = ref curve[i < 2 ? i + n - 2 : i - 2];
                ref readonly var d = ref curve[i >= n - 2 ? i + 2 - n : i + 2];
                return new Vector3(Bend(at.x, a.x, b.x, c.x, d.x, load.x), Bend(at.y, a.y, b.y, c.y, d.y, load.y), Bend(at.z, a.z, b.z, c.z, d.z, load.z));
            }

            // Where one coordinate of a point settles between its neighbors and the ones after them.
            // This is most of the work, so it does without vectors. The casts round where a vector would.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            float Bend(float at, float before, float after, float beforeThat, float afterThat, float load)
            {
                float near = (float)(before + after);
                float far = (float)((float)((float)(4 * near) - beforeThat) - afterThat);
                float rest = (float)((float)((float)(near + (float)(stiff * far)) + load) / firm);
                // Stiffness overshoots unless it moves halfway.
                return (float)(at + (rest - at) * .6f);
            }
        }

        static Vector3[] Refine(Vector3[] loop)
        {
            int n = loop.Length;
            var result = new Vector3[n * 2];
            for (int i = 0; i < n; i++)
            {
                result[2 * i] = loop[i];
                result[2 * i + 1] = (loop[i] + loop[(i + 1) % n]) * .5f;
            }
            return result;
        }
    }

    /// <summary>Points at even or uneven distances along a closed loop.</summary>
    internal sealed class LoopCurve
    {
        readonly Vector3[] points;
        readonly float[] lengths;
        internal float Length => lengths[^1];

        internal LoopCurve(Vector3[] points)
        {
            this.points = points;
            lengths = Along(points);
        }

        internal Vector3 At(float distance)
        {
            distance = Mathf.Repeat(distance, Length);
            int i = Array.BinarySearch(lengths, distance);
            if (i < 0) i = ~i - 1;
            i = Mathf.Clamp(i, 0, points.Length - 1);
            float t = Mathf.InverseLerp(lengths[i], lengths[i + 1], distance);
            int n = points.Length;
            Vector3 a = points[(i + n - 1) % n], b = points[i], c = points[(i + 1) % n], d = points[(i + 2) % n];
            // The attachment is a real corner under load. Do not round it past the body.
            if (i == 0) a = b;
            if (i == n - 1) d = c;
            return .5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * (t * t) + (3 * b - a - 3 * c + d) * (t * t * t));
        }

        internal static float[] Along(IReadOnlyList<Vector3> loop)
        {
            var result = new float[loop.Count + 1];
            for (int i = 0; i < loop.Count; i++) result[i + 1] = result[i] + Vector3.Distance(loop[i], loop[(i + 1) % loop.Count]);
            return result;
        }
    }
}
