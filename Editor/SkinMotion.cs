using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>The skin near the neck, and how far each part of it moves when the avatar breathes.</summary>
    internal sealed class SkinMotion
    {
        /// <summary>A place on the skin that stays attached to it.</summary>
        internal readonly struct Anchor
        {
            internal readonly int Face;
            internal readonly Vector3 Weights;
            internal readonly float Distance;

            internal Anchor(int face, Vector3 weights, float distance)
            {
                Face = face;
                Weights = weights;
                Distance = distance;
            }
        }

        const float Cell = .008f;
        // Skin farther away than this says nothing about how the necklace should move.
        const int Rings = 12;

        readonly Vector3[] corners;
        readonly Dictionary<Vector3Int, List<int>> grid = new();
        readonly Bounds within;

        /// <param name="corners">Three world positions for every face.</param>
        /// <param name="within">Where skin is looked for.</param>
        internal SkinMotion(Vector3[] corners, Bounds within)
        {
            this.corners = corners;
            this.within = within;
            Vector3Int lowest = CellOf(within.min), highest = CellOf(within.max);
            for (int face = 0; face * 3 < corners.Length; face++)
            {
                Vector3 a = corners[3 * face], b = corners[3 * face + 1], c = corners[3 * face + 2];
                var from = Vector3Int.Max(lowest, CellOf(Vector3.Min(a, Vector3.Min(b, c))));
                var to = Vector3Int.Min(highest, CellOf(Vector3.Max(a, Vector3.Max(b, c))));
                for (int x = from.x; x <= to.x; x++)
                for (int y = from.y; y <= to.y; y++)
                for (int z = from.z; z <= to.z; z++)
                {
                    var cell = new Vector3Int(x, y, z);
                    if (!grid.TryGetValue(cell, out var faces)) grid.Add(cell, faces = new List<int>());
                    faces.Add(face);
                }
            }
        }

        static Vector3Int CellOf(Vector3 p) => Vector3Int.FloorToInt(p / Cell);

        /// <summary>The closest skin, or an anchor at an infinite distance when there is none nearby.</summary>
        internal Anchor Closest(Vector3 point)
        {
            var center = CellOf(point);
            var best = new Anchor(-1, default, float.PositiveInfinity);
            void Consider(int face)
            {
                // Nothing is closer than the skin itself.
                if (best.Distance == 0) return;
                var weights = Nearest(point, corners[3 * face], corners[3 * face + 1], corners[3 * face + 2]);
                float distance = Vector3.Distance(point, Blend(corners, face, weights));
                if (distance < best.Distance) best = new Anchor(face, weights, distance);
            }
            if (!within.Contains(point))
            {
                // Only the far corner of a very large triangle is out here.
                for (int face = 0; face * 3 < corners.Length; face++) Consider(face);
                return best;
            }
            for (int ring = 0; ring <= Rings; ring++)
            {
                // Anything in this ring is at least this far away.
                if (best.Distance <= (ring - 1) * Cell) break;
                for (int x = -ring; x <= ring; x++)
                for (int y = -ring; y <= ring; y++)
                {
                    bool shell = Mathf.Abs(x) == ring || Mathf.Abs(y) == ring;
                    for (int z = -ring; z <= ring; z += shell || ring == 0 ? 1 : 2 * ring)
                    {
                        if (!grid.TryGetValue(center + new Vector3Int(x, y, z), out var faces)) continue;
                        foreach (int face in faces) Consider(face);
                    }
                }
            }
            return best;
        }

        internal Anchor[] Closest(IReadOnlyList<Vector3> points)
        {
            // Neighboring faces share their corners, so look for each place once.
            var (numbers, count) = PlaceTable.Number(points.Count, i => points[i]);
            var places = new Vector3[count];
            for (int i = 0; i < numbers.Length; i++) places[numbers[i]] = points[i];
            var closest = new Anchor[count];
            Parallel.For(0, count, i => closest[i] = Closest(places[i]));
            return System.Array.ConvertAll(numbers, i => closest[i]);
        }

        /// <summary>How far the skin moves here. The values follow the order of the corners.</summary>
        internal static Vector3 At(in Anchor anchor, Vector3[] motion) =>
            anchor.Face < 0 ? Vector3.zero : Blend(motion, anchor.Face, anchor.Weights);

        static Vector3 Blend(Vector3[] values, int face, Vector3 weights) =>
            values[3 * face] * weights.x + values[3 * face + 1] * weights.y + values[3 * face + 2] * weights.z;

        // Closest point on a triangle, as weights of its corners.
        static Vector3 Nearest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0) return new Vector3(1, 0, 0);
            var bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3) return new Vector3(0, 1, 0);
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                float t = d1 / (d1 - d3);
                return new Vector3(1 - t, t, 0);
            }
            var cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6) return new Vector3(0, 0, 1);
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                float t = d2 / (d2 - d6);
                return new Vector3(1 - t, 0, t);
            }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            {
                float t = (d4 - d3) / (d4 - d3 + (d5 - d6));
                return new Vector3(0, 1 - t, t);
            }
            float sum = va + vb + vc;
            // A face without area has no inside.
            if (sum == 0) return new Vector3(1, 0, 0);
            return new Vector3(va / sum, vb / sum, vc / sum);
        }
    }
}
