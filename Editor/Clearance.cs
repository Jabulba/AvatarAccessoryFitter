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
        public double MeasuredMm { get; }
        public float RequestedMm { get; }
        public bool Passes => MeasuredMm >= RequestedMm;
        public double ShortfallMm => Math.Max(0, RequestedMm - MeasuredMm);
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
            MeasuredMm = distance * 1000;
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
            readonly int[] folds;
            readonly HashSet<Vector3> boundary = new();
            readonly HashSet<(Vector3, Vector3)> rim = new();
            readonly byte[] vertexCones;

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
                // Where two outward faces form a valley, a point on
                // their shared edge can be closer than either projection.
                folds = new int[faces.Length * 3];
                var edges = new Dictionary<(Vector3, Vector3), (int face, int edge)>();
                for (int i = 0; i < faces.Length; i++)
                for (int j = 0; j < 3; j++)
                {
                    var a = faces[i].Corner(j).World;
                    var b = faces[i].Corner((j + 1) % 3).World;
                    if (edges.Remove((b, a), out var other))
                    {
                        var opposite = faces[other.face].Corner((other.edge + 2) % 3);
                        if ((opposite - faces[i].A).Dot(faces[i].Normal) > 0)
                        {
                            folds[3 * i + j] = other.face + 1;
                        }
                    }
                    else edges[(a, b)] = (i, j);
                }
                foreach (var edge in edges.Keys)
                {
                    rim.Add(edge);
                    boundary.Add(edge.Item1);
                    boundary.Add(edge.Item2);
                }
                // One cone per interior end of a crease. The nearest-face
                // check below accounts for every other incident triangle.
                vertexCones = new byte[faces.Length];
                var seen = new HashSet<Vector3>();
                for (int index = 0; index < folds.Length; index++)
                {
                    if (folds[index] == 0) continue;
                    for (int j = 0; j < 2; j++)
                    {
                        int corner = (index + j) % 3;
                        var point = faces[index / 3].Corner(corner).World;
                        if (!boundary.Contains(point) && seen.Add(point))
                            vertexCones[index / 3] |= (byte)(1 << corner);
                    }
                }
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

            bool Inside(in Gap gap)
            {
                var face = faces[gap.Face];
                if ((gap.Outside - gap.Surface).Dot(face.Normal) >= 0) return false;
                if (face.ContainsProjection(gap.Outside)) return true;
                // A finite open sheet ends at its rim.
                if (boundary.Contains(gap.Surface.World)) return false;
                for (int i = 0; i < 3; i++)
                {
                    var a = face.Corner(i);
                    var b = face.Corner((i + 1) % 3);
                    if ((b - a).Cross(gap.Outside - a).Dot(face.Normal) < 0 &&
                        rim.Contains((a.World, b.World))) return false;
                }
                return true;
            }

            internal ClearanceReading Nearest(Point point)
            {
                var gap = Closest(point);
                var face = faces[gap.Face];
                bool inside = Inside(gap);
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
                var overlap = new Overlap();
                // Distance to a fixed convex triangle bounds distance to
                // the entire layer. Only faces within this radius can win.
                double limit = double.PositiveInfinity;
                for (int i = 0; i < 3; i++)
                {
                    var corner = Closest(part.Corner(i));
                    if (corner.Squared > overlap.Depth * overlap.Depth && Inside(corner))
                    {
                        overlap.Depth = Math.Sqrt(corner.Squared);
                        overlap.Outside = corner.Outside;
                        overlap.Surface = corner.Surface;
                        overlap.Normal = (corner.Surface - corner.Outside) * (1 / overlap.Depth);
                    }
                    var rival = faces[corner.Face];
                    limit = Math.Min(limit, Math.Max((rival.Closest(part.A) - part.A).Squared,
                        Math.Max((rival.Closest(part.B) - part.B).Squared, (rival.Closest(part.C) - part.C).Squared)));
                }
                if (rim.Count == 0 && overlap.Depth == 0 && (gap.Outside - gap.Surface).Dot(face.Normal) > 0) return best;
                if (Math.Sqrt(limit) > overlap.Depth)
                    Examine(root, part, part.Min, part.Max, limit, ref overlap);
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
                {
                    overlap.Check(part, faces[i], this);
                    for (int j = 0; j < 3; j++)
                    {
                        if ((vertexCones[i] & (1 << j)) != 0)
                            overlap.Check(part, faces[i], this, j);
                        int adjacent = folds[3 * i + j] - 1;
                        if (adjacent >= 0) overlap.Check(part, faces[i], this, j, adjacent);
                    }
                }
            }

            internal struct Overlap
            {
                internal double Depth;
                internal Point Outside, Surface, Normal;

                // Project the entire part triangle into the finite footprint
                // of this surface face, including edge-edge intersections.
                internal void Check(in Triangle part, in Triangle face, Layer layer, int edge = -1, int adjacent = -1)
                {
                    var n = face.Unit;
                    double bound = edge < 0 ? Depth : 0;
                    if ((face.A - part.A).Dot(n) <= bound && (face.A - part.B).Dot(n) <= bound &&
                        (face.A - part.C).Dot(n) <= bound) return;

                    Span<Point> polygon = stackalloc Point[9];
                    polygon[0] = part.A;
                    polygon[1] = part.B;
                    polygon[2] = part.C;
                    int count = Clip(polygon, 3, face.A, n * -1);
                    if (edge >= 0 && adjacent < 0)
                    {
                        var vertex = face.Corner(edge);
                        count = Clip(polygon, count, vertex, vertex - face.Corner((edge + 1) % 3));
                        count = Clip(polygon, count, vertex, vertex - face.Corner((edge + 2) % 3));
                    }
                    else if (edge >= 0)
                    {
                        // Only the wedge between the two inward normals,
                        // bounded by the actual endpoints of the crease.
                        var a = face.Corner(edge);
                        var b = face.Corner((edge + 1) % 3);
                        var other = layer.faces[adjacent].Normal;
                        count = Clip(polygon, count, a, b - a);
                        count = Clip(polygon, count, b, a - b);
                        count = Clip(polygon, count, a, other * -1);
                        count = Clip(polygon, count, a, (b - a).Cross(n));
                        count = Clip(polygon, count, a, other.Cross(b - a));
                    }
                    else
                    {
                        for (int i = 0; i < 3 && count > 0; i++)
                        {
                            var start = face.Corner(i);
                            var inward = n.Cross(face.Corner((i + 1) % 3) - start);
                            count = Clip(polygon, count, start, inward);
                        }
                    }
                    if (count == 0) return;
                    for (int i = 1; i + 1 < count; i++)
                        Deepest(polygon[0], polygon[i], polygon[i + 1], face, layer);
                    if (count < 3)
                        Deepest(polygon[0], polygon[count - 1], polygon[count - 1], face, layer);
                }

                static int Clip(Span<Point> polygon, int count, Point start, Point inward)
                {
                    if (count == 0) return 0;
                    Span<Point> scratch = stackalloc Point[9];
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

                // Distance to a triangle is convex. Its maximum on this
                // polygon is at a corner unless another face becomes closer.
                // The tangent there bounds distance from below, even if the
                // closest point is on a shared edge. Cut away only regions
                // where a rival beats this bound throughout.
                void Deepest(Point a, Point b, Point c, in Triangle face, Layer layer)
                {
                    double da = (a - face.Closest(a)).Squared;
                    double db = (b - face.Closest(b)).Squared;
                    double dc = (c - face.Closest(c)).Squared;
                    if (db > da)
                    {
                        (a, b) = (b, a);
                        da = db;
                    }
                    if (dc > da)
                    {
                        (a, c) = (c, a);
                        da = dc;
                    }
                    double depth = Math.Sqrt(da);
                    if (depth <= Depth) return;
                    var nearest = layer.Closest(a);
                    var origin = face.Closest(a);
                    var n = (origin - a) * (1 / depth);
                    if (depth <= Math.Sqrt(nearest.Squared))
                    {
                        Depth = depth;
                        Outside = a;
                        Surface = origin;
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
                    if (depth <= Depth || !Closer(a, origin, n, rival)) return;
                    if ((rival.Closest(b) - b).Squared <= Depth * Depth &&
                        (rival.Closest(c) - c).Squared <= Depth * Depth && nearest.Squared <= Depth * Depth)
                        return;
                    bool keepB = !Closer(b, origin, n, rival);
                    bool keepC = !Closer(c, origin, n, rival);
                    if (!keepB && !keepC) return;
                    if (!keepB) (b, c) = (c, b);
                    var ab = Bisect(a, b, origin, n, rival);
                    if (keepB && keepC)
                    {
                        var ac = Bisect(a, c, origin, n, rival);
                        if (ab.World.Equals(a.World) && ac.World.Equals(a.World))
                        {
                            // The cut coincides with this corner at mesh
                            // precision. Bisect the rest of the region.
                            var mb = (a + b) * .5;
                            var mc = (a + c) * .5;
                            if (mb.World.Equals(a.World) && mc.World.Equals(a.World)) return;
                            Deepest(mb, b, c, face, layer);
                            Deepest(mb, c, mc, face, layer);
                            Deepest(a, mb, mc, face, layer);
                            return;
                        }
                        Deepest(ab, ac, c, face, layer);
                        Deepest(ab, b, c, face, layer);
                    }
                    else Deepest(ab, b, Bisect(c, b, origin, n, rival), face, layer);
                }

                static bool Closer(Point p, Point origin, Point n, in Triangle rival)
                {
                    double depth = (origin - p).Dot(n);
                    return depth > 0 && (p - rival.Closest(p)).Squared < depth * depth;
                }

                static Point Bisect(Point remove, Point keep, Point origin, Point n, in Triangle rival)
                {
                    while (true)
                    {
                        var mid = (remove + keep) * .5;
                        if ((mid - remove).Squared == 0 || (mid - keep).Squared == 0) return keep;
                        if (Closer(mid, origin, n, rival)) remove = mid;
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
