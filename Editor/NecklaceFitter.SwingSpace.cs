using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Find out how far a part can swing before it goes into the body.
    public sealed partial class NecklaceFitter
    {
        // What a PhysBone calls its limit types.
        const int NoLimit = 0, Cone = 1, Hinge = 2;

        /// <summary>A cone around the given direction, as a PhysBone understands it.</summary>
        static SavedLimits ConeOf(Transform node, Vector3 end, Vector3 worldAxis, float degrees)
        {
            // The limit is measured from the direction of the bone.
            var axis = Quaternion.Inverse(Quaternion.FromToRotation(Vector3.up, end)) * node.InverseTransformDirection(worldAxis);
            axis.Normalize();
            return new SavedLimits { type = Cone, x = degrees, z = degrees, turn = new Vector3(Mathf.Asin(Mathf.Clamp(axis.z, -1, 1)), 0, Mathf.Atan2(-axis.x, axis.y)) * Mathf.Rad2Deg };
        }

        /// <summary>The rotation of a limit. A PhysBone turns around x first, then y, then z, which is not Unity's order.</summary>
        static Quaternion LimitTurn(Vector3 degrees) =>
            Quaternion.AngleAxis(degrees.z, Vector3.forward) * Quaternion.AngleAxis(degrees.y, Vector3.up) * Quaternion.AngleAxis(degrees.x, Vector3.right);

        /// <summary>A part of the necklace around a point it turns on, next to the body.</summary>
        sealed class SwingSpace
        {
            /// <summary>Points that keep their distance. A share below 1 only follows part of the turn.</summary>
            struct Group
            {
                internal Vector3[] Points;
                internal float[] Shares;
                internal float ThicknessMm, FloorMm;
                internal BodyVolume Body;
            }

            internal readonly Vector3 Pivot, Hang;
            internal readonly float Length;
            readonly Vector3 outward, aside;
            readonly List<Group> groups = new();

            /// <summary>The pendant or a charm. Without a direction, it hangs along its middle.</summary>
            internal SwingSpace(NecklaceFitter fitter, HangingPart part, BodyCache body, Vector3 pivot, Vector3? direction = null)
            {
                Pivot = pivot;
                var points = Some(part.Vertices, part.IsPendant ? 600 : 150).Select(point => point - pivot).ToArray();
                Hang = direction ?? points.Aggregate(Vector3.zero, (sum, point) => sum + point).normalized;
                if (Hang == Vector3.zero && direction == null) Hang = Vector3.down;
                Length = points.Max(point => point.magnitude);
                (outward, aside) = Sides(part.Outward);
                Add(points, null, 0, body?.PendantVolume, fitter.RequestedPendantClearanceMm, .5f);
            }

            /// <summary>The front of the cord with everything that hangs on it. It turns around the middle between the shoulders.</summary>
            internal SwingSpace(NecklaceFitter fitter, CordFitPreview fit, BodyCache body, float[] shares)
            {
                Pivot = (fit.Path[fit.LandmarkSection(CordLandmark.LeftShoulder)] + fit.Path[fit.LandmarkSection(CordLandmark.RightShoulder)]) / 2;
                Hang = (fit.Front - Pivot).normalized;
                Length = Vector3.Distance(fit.Front, Pivot);
                (outward, aside) = Sides(fit.Forward);
                float radius = fit.Vertices.Min(point => Vector3.Distance(point, fit.Front)) * 1000;
                var moving = Some(Enumerable.Range(0, shares.Length).Where(i => shares[i] > .02f).ToArray(), 200).ToArray();
                Add(moving.Select(i => fit.Path[i] - Pivot).ToArray(), moving.Select(i => shares[i]).ToArray(), radius, body?.Volume, fitter.RequestedClearanceMm, 1.5f);
                foreach (var bead in fit.Charms.Where(charm => !charm.Hangs && ShareOf(charm, shares) > .02f))
                {
                    var points = Some(bead.Parts.SelectMany(part => part.Vertices).ToArray(), 30).Select(point => point - Pivot).ToArray();
                    Add(points, Enumerable.Repeat(ShareOf(bead, shares), points.Length).ToArray(), 0, body?.PendantVolume, fitter.RequestedPendantClearanceMm, 1.5f);
                }
                if (fit.Pendant != null) Add(Some(fit.Pendant.Vertices, 200).Select(point => point - Pivot).ToArray(), null, 0, body?.PendantVolume, fitter.RequestedPendantClearanceMm, 1.5f);
            }

            /// <summary>Away from the body, at a right angle to the way it hangs.</summary>
            internal Vector3 Outward => outward;

            (Vector3 outward, Vector3 aside) Sides(Vector3 away)
            {
                var outward = Vector3.ProjectOnPlane(away, Hang).normalized;
                if (outward == Vector3.zero) outward = Vector3.ProjectOnPlane(Vector3.up, Hang).normalized;
                var aside = Vector3.Cross(Hang, outward);
                return (outward, Vector3.Dot(Quaternion.AngleAxis(10, aside) * Hang, outward) < 0 ? -aside : aside);
            }

            // Movement may take a part a little closer than it rests, but no more than the slack.
            void Add(Vector3[] points, float[] shares, float thickness, BodyVolume body, float requested, float slack)
            {
                if (body == null) return;
                var group = new Group { Points = points, Shares = shares, ThicknessMm = thickness, Body = body };
                group.FloorMm = Mathf.Min(Gap(group, Quaternion.identity, float.NegativeInfinity), requested) - slack;
                groups.Add(group);
            }

            Vector3 Lean(float degrees) => Quaternion.AngleAxis(degrees, aside) * Hang;

            // Stops looking once the gap is too small.
            float Gap(Group group, Quaternion turn, float enough)
            {
                float gap = float.PositiveInfinity;
                for (int i = 0; i < group.Points.Length && gap >= enough; i++)
                {
                    var point = group.Points[i];
                    var moved = group.Shares == null ? turn * point : Vector3.Lerp(point, turn * point, group.Shares[i]);
                    gap = Mathf.Min(gap, group.Body.Distance(Pivot + moved) * 1000 - group.ThicknessMm);
                }
                return gap;
            }

            /// <summary>How much more room there is than needed, in millimeters. Negative when something gets too close.</summary>
            float Spare(Quaternion turn, bool quick)
            {
                float spare = float.PositiveInfinity;
                foreach (var group in groups) spare = Mathf.Min(spare, Gap(group, turn, quick ? group.FloorMm : float.NegativeInfinity) - group.FloorMm);
                return spare;
            }

            /// <summary>The least room anywhere along the edge of this limit.</summary>
            internal float ConeSpare(Vector3 axis, float degrees, bool quick = false)
            {
                var side = Vector3.Cross(axis, Mathf.Abs(Vector3.Dot(axis, aside)) < .9f ? aside : outward).normalized;
                var edge = Quaternion.AngleAxis(degrees, side) * axis;
                float spare = float.PositiveInfinity;
                for (int i = 0; i < 24 && !(quick && spare < 0); i++)
                    spare = Mathf.Min(spare, Spare(Quaternion.FromToRotation(Hang, Quaternion.AngleAxis(i * 15, axis) * edge), quick));
                return spare;
            }

            internal float HingeSpare(Vector3 axis, float degrees) =>
                Mathf.Min(Spare(Quaternion.AngleAxis(degrees, axis), false), Spare(Quaternion.AngleAxis(-degrees, axis), false));

            /// <summary>The widest limit up to the wanted angle that keeps this part off the body. It leans away from the body.</summary>
            internal SwingRoom Widest(float wanted, float least)
            {
                for (float degrees = wanted; degrees > Mathf.Max(least, .7f); degrees *= .85f)
                    if (Clear(degrees, degrees)) return Room(degrees, LeanFor(degrees));
                return Room(least, least);
            }

            internal SwingRoom Room(float degrees, float lean) => new(Pivot, Hang, Lean(lean), degrees);

            internal bool Clear(float degrees, float lean) => ConeSpare(Lean(lean), degrees, true) >= 0;

            /// <summary>Lean no more than needed, so that it can also swing back a little.</summary>
            internal float LeanFor(float degrees)
            {
                float low = 0, high = degrees;
                // Without a body to measure, lean the whole limit away from it.
                for (int i = 0; i < 5 && groups.Count > 0; i++)
                    if (Clear(degrees, (low + high) / 2)) high = (low + high) / 2;
                    else low = (low + high) / 2;
                return high;
            }
        }
    }
}
