using System;
using System.Collections.Generic;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Minimum on the actual fitted exterior, with both witness points in world space.</summary>
    public readonly struct ClearanceReading
    {
        public Vector3 OutsidePoint { get; }
        public Vector3 SurfacePoint { get; }
        public Vector3 SurfaceNormal { get; }
        public float MeasuredMm { get; }
        public float RequestedMm { get; }
        public bool Passes => MeasuredMm >= RequestedMm;
        public float ShortfallMm => Mathf.Max(0, RequestedMm - MeasuredMm);
        public Color Color => !Passes ? Color.red : MeasuredMm < 0 ? new Color(1, .68f, .1f) : Color.white;
        public string Label
        {
            get
            {
                string status = !Passes ? ShortfallMm < .001f ? "! <0.001 mm short" :
                    FormattableString.Invariant($"! {ShortfallMm:0.###} mm short") :
                    MeasuredMm < 0 ? "~ Permitted overlap" : MeasuredMm == 0 ? "= Contact" : "+ Clear";
                return FormattableString.Invariant($"{MeasuredMm:+0.###;-0.###;0} mm / minimum {RequestedMm:+0.###;-0.###;0} mm  {status}");
            }
        }

        internal ClearanceReading(Vector3 outside, Vector3 surface, Vector3 normal, double distance, float request)
        {
            OutsidePoint = outside;
            SurfacePoint = surface;
            SurfaceNormal = normal;
            MeasuredMm = (float)(distance * 1000);
            RequestedMm = request;
        }
    }

    internal sealed class ClearanceSurface
    {
        // Perform feature tests in double precision. A cord face can be much
        // smaller than either the body triangle or its world coordinates.
        readonly struct Point
        {
            readonly double x, y, z;
            Point(double x, double y, double z) => (this.x, this.y, this.z) = (x, y, z);
            public static implicit operator Point(Vector3 p) => new Point(p.x, p.y, p.z);
            public Vector3 World => new Vector3((float)x, (float)y, (float)z);
            public static Point operator +(Point a, Point b) => new Point(a.x + b.x, a.y + b.y, a.z + b.z);
            public static Point operator -(Point a, Point b) => new Point(a.x - b.x, a.y - b.y, a.z - b.z);
            public static Point operator *(Point a, double t) => new Point(a.x * t, a.y * t, a.z * t);
            public double Dot(Point b) => x * b.x + y * b.y + z * b.z;
            public Point Cross(Point b) => new Point(y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x);
            public double Squared => Dot(this);
            public double this[int index] => index == 0 ? x : index == 1 ? y : z;
            public int Longest => x > y ? (x > z ? 0 : 2) : y > z ? 1 : 2;
            public static Point Min(Point a, Point b) => new Point(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
            public static Point Max(Point a, Point b) => new Point(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));
        }

        readonly struct Triangle
        {
            internal readonly Point A, B, C, Normal;
            internal Triangle(Point a, Point b, Point c)
            {
                A = a;
                B = b;
                C = c;
                Normal = (b - a).Cross(c - a);
            }

            internal Point Min => Point.Min(A, Point.Min(B, C));
            internal Point Max => Point.Max(A, Point.Max(B, C));
            internal Point Unit => Normal * (1 / Math.Sqrt(Normal.Squared));

            internal Point Closest(Point p)
            {
                if (ContainsProjection(p)) return p - Normal * ((p - A).Dot(Normal) / Normal.Squared);
                var best = A;
                for (int i = 0; i < 3; i++)
                {
                    var a = Corner(i);
                    var edge = Corner((i + 1) % 3) - a;
                    var q = a + edge * Math.Clamp((p - a).Dot(edge) / edge.Squared, 0, 1);
                    if ((q - p).Squared < (best - p).Squared) best = q;
                }
                return best;
            }

            internal Point Corner(int i) => i == 0 ? A : i == 1 ? B : C;

            internal bool ContainsProjection(Point p) =>
                (B - A).Cross(p - A).Dot(Normal) >= 0 &&
                (C - B).Cross(p - B).Dot(Normal) >= 0 &&
                (A - C).Cross(p - C).Dot(Normal) >= 0;
        }

        struct Gap
        {
            internal double Squared;
            internal Point Outside, Surface;

            internal int Face;

            internal void Consider(Point a, Point b)
            {
                double squared = (a - b).Squared;
                if (squared >= Squared) return;
                Squared = squared;
                Outside = a;
                Surface = b;
            }

            // Each pair of triangles attains its separation at a vertex
            // projected into the opposite face or along a pair of edges.
            internal void Check(in Triangle part, in Triangle face)
            {
                for (int i = 0; i < 3; i++)
                {
                    var a = part.Corner(i);
                    var b = part.Corner((i + 1) % 3);
                    var c = face.Corner(i);
                    var d = face.Corner((i + 1) % 3);
                    CheckFace(a, b, face, false);
                    CheckFace(c, d, part, true);
                    for (int j = 0; j < 3; j++)
                        CheckEdges(a, b, face.Corner(j), face.Corner((j + 1) % 3));
                }
            }

            void CheckFace(Point a, Point b, in Triangle triangle, bool reverse)
            {
                var n = triangle.Normal;
                if (n.Squared == 0) return;
                double h = (a - triangle.A).Dot(n);
                if (triangle.ContainsProjection(a))
                {
                    var q = a - n * (h / n.Squared);
                    if (reverse) Consider(q, a);
                    else Consider(a, q);
                }
                double end = (b - triangle.A).Dot(n);
                if (h * end >= 0) return;
                var crossing = a + (b - a) * (h / (h - end));
                if (triangle.ContainsProjection(crossing)) Consider(crossing, crossing);
            }

            void CheckEdges(Point a, Point b, Point c, Point d)
            {
                var u = b - a;
                var v = d - c;
                var w = c - a;
                // Each endpoint is the start of its triangle's next edge.
                Consider(a, c + v * Math.Clamp(-w.Dot(v) / v.Squared, 0, 1));
                if (u.Squared == 0) return;
                Consider(a + u * Math.Clamp(w.Dot(u) / u.Squared, 0, 1), c);
                var normal = u.Cross(v);
                if (normal.Squared == 0) return;
                double s = w.Cross(v).Dot(normal) / normal.Squared;
                double t = w.Cross(u).Dot(normal) / normal.Squared;
                if (s > 0 && s < 1 && t > 0 && t < 1) Consider(a + u * s, c + v * t);
            }
        }

        // The hierarchy belongs to one captured pose. Keep selected layers
        // separate so skin cannot hide a deeper penetration of clothing.
        sealed class Layer
        {
            readonly Triangle[] faces;
            readonly Node root;

            sealed class Node
            {
                internal Point Min, Max;
                internal Node Left, Right;
                internal int Start, End;

                internal double Distance(Point min, Point max)
                {
                    var delta = Point.Max(Point.Max(Min - max, min - Max), default);
                    return delta.Squared;
                }
            }

            internal Layer(List<FittingSurfaceTriangle> source)
            {
                faces = new Triangle[source.Count];
                for (int i = 0; i < source.Count; i++)
                {
                    var f = source[i];
                    faces[i] = new Triangle(f.A, f.B, f.C);
                }
                root = Build(0, source.Count);
            }

            Node Build(int start, int end)
            {
                var node = new Node { Min = faces[start].Min, Max = faces[start].Max, Start = start, End = end };
                for (int i = start + 1; i < end; i++)
                {
                    node.Min = Point.Min(node.Min, faces[i].Min);
                    node.Max = Point.Max(node.Max, faces[i].Max);
                }
                if (end - start <= 6) return node;
                int axis = (node.Max - node.Min).Longest;
                double mid = (node.Max[axis] + node.Min[axis]) * .5;
                int cut = start;
                for (int i = start; i < end; i++)
                {
                    var f = faces[i];
                    if (f.A[axis] + f.B[axis] + f.C[axis] >= 3 * mid) continue;
                    faces[i] = faces[cut];
                    faces[cut++] = f;
                }
                if (cut == start || cut == end) cut = (start + end) / 2;
                node.Left = Build(start, cut);
                node.Right = Build(cut, end);
                return node;
            }

            void Search(Node node, in Triangle part, Point min, Point max, bool point, ref Gap gap)
            {
                if (node.Left == null)
                {
                    for (int i = node.Start; i < node.End; i++)
                    {
                        double previous = gap.Squared;
                        if (point) gap.Consider(part.A, faces[i].Closest(part.A));
                        else gap.Check(part, faces[i]);
                        if (gap.Squared < previous) gap.Face = i;
                    }
                    return;
                }
                var first = node.Left;
                var second = node.Right;
                double a = first.Distance(min, max), b = second.Distance(min, max);
                if (a > b)
                {
                    (a, b) = (b, a);
                    (first, second) = (second, first);
                }
                if (a < gap.Squared) Search(first, part, min, max, point, ref gap);
                if (b < gap.Squared) Search(second, part, min, max, point, ref gap);
            }

            Gap Closest(Point p)
            {
                var result = new Gap { Squared = double.PositiveInfinity };
                Search(root, new Triangle(p, p, p), p, p, true, ref result);
                return result;
            }

            internal ClearanceReading Nearest(Point point)
            {
                var gap = Closest(point);
                var face = faces[gap.Face];
                bool inside = (point - gap.Surface).Dot(face.Normal) < 0 &&
                    (face.ContainsProjection(point) || root.Distance(point, point) == 0);
                return new ClearanceReading(point.World, gap.Surface.World, face.Unit.World,
                    (inside ? -1 : 1) * Math.Sqrt(gap.Squared), 0);
            }

            internal ClearanceReading Measure(in Triangle part, float request)
            {
                var gap = new Gap { Squared = double.PositiveInfinity };
                Search(root, part, part.Min, part.Max, false, ref gap);
                var face = faces[gap.Face];
                double distance = Math.Sqrt(gap.Squared);
                var best = new ClearanceReading(gap.Outside.World, gap.Surface.World, face.Unit.World, distance, request);
                // On a connected exterior a completely disjoint triangle
                // cannot switch sides without crossing the surface.
                if ((gap.Outside - gap.Surface).Dot(face.Normal) > 0) return best;
                var overlap = new Overlap();
                // Distance to the nearest face is 1-Lipschitz. Only faces
                // within this bound could be closest anywhere on the part.
                double radius = Math.Sqrt(gap.Squared) + Math.Sqrt(Math.Max((gap.Outside - part.A).Squared,
                    Math.Max((gap.Outside - part.B).Squared, (gap.Outside - part.C).Squared)));
                Examine(root, part, part.Min, part.Max, radius * radius, ref overlap);
                if (overlap.Depth > 0)
                    return new ClearanceReading(overlap.Outside.World, overlap.Surface.World,
                        overlap.Normal.World, -overlap.Depth, request);
                return best;
            }

            void Examine(Node node, in Triangle part, Point min, Point max, double radiusSquared, ref Overlap overlap)
            {
                if (node.Distance(min, max) > radiusSquared) return;
                if (node.Left != null)
                {
                    Examine(node.Left, part, min, max, radiusSquared, ref overlap);
                    Examine(node.Right, part, min, max, radiusSquared, ref overlap);
                    return;
                }
                for (int i = node.Start; i < node.End; i++)
                    overlap.Check(part, faces[i], this);
            }

            internal struct Overlap
            {
                internal double Depth;
                internal Point Outside, Surface, Normal;

                // Project the entire part triangle into the finite footprint
                // of this surface face, including edge-edge intersections.
                internal void Check(in Triangle part, in Triangle face, Layer layer)
                {
                    var n = face.Unit;
                    if ((face.A - part.A).Dot(n) <= Depth && (face.A - part.B).Dot(n) <= Depth &&
                        (face.A - part.C).Dot(n) <= Depth) return;

                    Span<Point> polygon = stackalloc Point[6];
                    polygon[0] = part.A;
                    polygon[1] = part.B;
                    polygon[2] = part.C;
                    int count = 3;
                    for (int i = 0; i < 3; i++)
                    {
                        var start = face.Corner(i);
                        var inward = n.Cross(face.Corner((i + 1) % 3) - start);
                        count = Clip(polygon, count, start, inward);
                        if (count == 0) return;
                    }
                    for (int i = 1; i + 1 < count; i++)
                        Deepest(polygon[0], polygon[i], polygon[i + 1], face, layer);
                    if (count < 3)
                        Deepest(polygon[0], polygon[count - 1], polygon[count - 1], face, layer);
                }

                static int Clip(Span<Point> polygon, int count, Point start, Point inward)
                {
                    Span<Point> scratch = stackalloc Point[6];
                    var prev = polygon[count - 1];
                    double a = (prev - start).Dot(inward);
                    int size = 0;
                    for (int j = 0; j < count; j++)
                    {
                        var point = polygon[j];
                        double b = (point - start).Dot(inward);
                        if (a * b < 0) scratch[size++] = prev + (point - prev) * (a / (a - b));
                        if (b >= 0) scratch[size++] = point;
                        prev = point;
                        a = b;
                    }
                    scratch.Slice(0, size).CopyTo(polygon);
                    return size;
                }

                // Depth to a plane is linear, but a nearer face can take
                // over between vertices. Distance to that competing triangle
                // is convex. Its chord bounds the entire interval from above.
                // Remove only the corner where this face cannot be nearest.
                void Deepest(Point a, Point b, Point c, in Triangle face, Layer layer)
                {
                    var n = face.Unit;
                    if (b.Dot(n) < a.Dot(n)) (a, b) = (b, a);
                    if (c.Dot(n) < a.Dot(n)) (a, c) = (c, a);
                    double depth = (face.A - a).Dot(n);
                    if ((float)(depth * 1000) <= (float)(Depth * 1000)) return;
                    var nearest = layer.Closest(a);
                    if ((float)(depth * 1000) <= (float)(Math.Sqrt(nearest.Squared) * 1000))
                    {
                        Depth = depth;
                        Outside = a;
                        Surface = a + n * depth;
                        Normal = n;
                        return;
                    }
                    var rival = layer.faces[nearest.Face];
                    // A rival can itself give a deeper admissible point.
                    if (nearest.Squared > Depth * Depth && (rival.A - a).Dot(rival.Normal) > 0 &&
                        rival.ContainsProjection(a))
                    {
                        Depth = Math.Sqrt(nearest.Squared);
                        Outside = a;
                        Surface = nearest.Surface;
                        Normal = rival.Unit;
                    }
                    // Once all corners round to one world point, any
                    // further split would inspect the same posed geometry.
                    if (a.World.Equals(b.World) && a.World.Equals(c.World)) return;
                    bool keepB = !Closer(b, face, rival);
                    bool keepC = !Closer(c, face, rival);
                    if (!keepB && !keepC) return;
                    if (!keepB) (b, c) = (c, b);
                    var ab = Bisect(a, b, face, rival);
                    if (keepB && keepC)
                    {
                        var ac = Bisect(a, c, face, rival);
                        Deepest(ab, ac, c, face, layer);
                        Deepest(ab, b, c, face, layer);
                    }
                    else Deepest(ab, b, Bisect(c, b, face, rival), face, layer);
                }

                static bool Closer(Point p, in Triangle face, in Triangle rival)
                {
                    double depth = (face.A - p).Dot(face.Unit);
                    return depth > 0 && (p - rival.Closest(p)).Squared < depth * depth;
                }

                static Point Bisect(Point remove, Point keep, in Triangle face, in Triangle rival)
                {
                    while (true)
                    {
                        var mid = (remove + keep) * .5;
                        if ((mid - remove).Squared == 0 || (mid - keep).Squared == 0) return keep;
                        if (Closer(mid, face, rival)) remove = mid;
                        else keep = mid;
                    }
                }
            }
        }

        readonly List<Layer> layers = new();

        internal ClearanceSurface(FittingSurfacePreview surface)
        {
            foreach (var selection in surface.Selections)
            {
                var selected = new List<FittingSurfaceTriangle>();
                foreach (var piece in selection.Pieces)
                    if (piece.Included) selected.AddRange(piece.Faces);
                if (selected.Count > 0) layers.Add(new Layer(selected));
            }
        }

        internal ClearanceReading Nearest(Vector3 point)
        {
            var best = layers[0].Nearest(point);
            for (int i = 1; i < layers.Count; i++)
            {
                var next = layers[i].Nearest(point);
                if (next.MeasuredMm < best.MeasuredMm) best = next;
            }
            return best;
        }

        internal ClearanceReading Measure(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> indices,
            float request, out ClearanceReading[] readings)
        {
            readings = new ClearanceReading[indices.Count / 3];
            int worst = 0;
            for (int i = 0; i < readings.Length; i++)
            {
                var part = new Triangle(vertices[indices[3 * i]], vertices[indices[3 * i + 1]], vertices[indices[3 * i + 2]]);
                var best = layers[0].Measure(part, request);
                for (int j = 1; j < layers.Count; j++)
                {
                    var next = layers[j].Measure(part, request);
                    if (next.MeasuredMm < best.MeasuredMm) best = next;
                }
                readings[i] = best;
                if (best.MeasuredMm < readings[worst].MeasuredMm) worst = i;
            }
            return readings[worst];
        }
    }
}
