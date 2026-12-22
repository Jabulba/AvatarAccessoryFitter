using System.Collections.Generic;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    internal static class Polyline
    {
        /// <summary>The first of the closest points.</summary>
        internal static int Nearest(IReadOnlyList<Vector3> points, Vector3 target)
        {
            int nearest = 0;
            for (int i = 1; i < points.Count; i++)
                if ((target - points[i]).sqrMagnitude < (target - points[nearest]).sqrMagnitude) nearest = i;
            return nearest;
        }

        /// <summary>The closest place along the line: a fraction t of the way from point a to point b.
        /// An open line has no span between its ends.</summary>
        internal static (int a, int b, float t) Locate(IReadOnlyList<Vector3> points, Vector3 target, bool open, out float squaredDistance)
        {
            squaredDistance = float.PositiveInfinity;
            (int, int, float) nearest = default;
            for (int i = 0; i < points.Count - (open ? 1 : 0); i++)
            {
                int next = (i + 1) % points.Count;
                var span = points[next] - points[i];
                float t = span.sqrMagnitude > 0 ? Mathf.Clamp01(Vector3.Dot(target - points[i], span) / span.sqrMagnitude) : 0;
                float squared = (target - points[i] - t * span).sqrMagnitude;
                if (squared >= squaredDistance) continue;
                squaredDistance = squared;
                nearest = (i, next, t);
            }
            return nearest;
        }
    }
}
