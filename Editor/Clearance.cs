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

    internal sealed partial class ClearanceSurface
    {
        // Perform feature tests in double precision. A cord face can be much
        // smaller than either the body triangle or its world coordinates.
        internal readonly struct Point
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
            public Point ProjectToSegment(Point a, Point b)
            {
                var edge = b - a;
                if (edge.Squared == 0) return a;
                double t = (this - a).Dot(edge) / edge.Squared;
                return t <= 0 ? a : t >= 1 ? b : a + edge * t;
            }
            public double this[int index] => index == 0 ? x : index == 1 ? y : z;
            public int Longest => x > y ? (x > z ? 0 : 2) : y > z ? 1 : 2;
            public static Point Min(Point a, Point b) => new Point(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
            public static Point Max(Point a, Point b) => new Point(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));
        }

        internal readonly struct Triangle
        {
            internal readonly Point A, B, C, Normal;
            internal readonly int Piece;
            internal Triangle(Point a, Point b, Point c, int piece = 0)
            {
                Piece = piece;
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
                    var q = p.ProjectToSegment(a, Corner((i + 1) % 3));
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
                Consider(a, a.ProjectToSegment(c, d));
                Consider(c.ProjectToSegment(a, b), c);
                var normal = u.Cross(v);
                if (normal.Squared == 0) return;
                double s = w.Cross(v).Dot(normal) / normal.Squared;
                double t = w.Cross(u).Dot(normal) / normal.Squared;
                if (s > 0 && s < 1 && t > 0 && t < 1) Consider(a + u * s, c + v * t);
            }
        }

        // The hierarchy belongs to one captured pose. Keep selected layers
        // separate so skin cannot hide a deeper penetration of clothing.
        sealed partial class Layer
        {
            readonly Triangle[] faces;
            readonly Node root;
            readonly int[] folds;
            readonly HashSet<Vector3> boundary = new();
            readonly HashSet<(Vector3, Vector3)> rim = new();
            readonly byte[] vertexCones;
            readonly Dictionary<Vector3, Point> vertexNormals = new();

            sealed class Node
            {
                internal Point Min, Max;
                internal Node Left, Right;
                internal int Start, End, Piece;

                internal double Distance(Point min, Point max)
                {
                    var delta = Point.Max(Point.Max(Min - max, min - Max), default);
                    return delta.Squared;
                }
            }

            // Only finds the nearest point. It cannot tell inside from outside.
            internal Layer(List<FittingSurfaceTriangle> source)
            {
                faces = new Triangle[source.Count];
                for (int i = 0; i < faces.Length; i++) faces[i] = new Triangle(source[i].A, source[i].B, source[i].C, 1);
                root = Build(0, faces.Length);
            }

            internal Vector3 NearestPoint(Point point) => Closest(point).Surface.World;

            internal Layer(List<Triangle> source)
            {
                faces = source.ToArray();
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
                            folds[3 * other.face + other.edge] = i + 1;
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
                // At a shared tip, incident faces tie for nearest even
                // when their normals disagree on the sign. Weight each
                // normal by its corner angle so splitting a face leaves
                // the sign unchanged.
                if (!Closed)
                {
                    foreach (var face in faces)
                    for (int j = 0; j < 3; j++)
                    {
                        var vertex = face.Corner(j);
                        if (boundary.Contains(vertex.World)) continue;
                        var a = face.Corner((j + 1) % 3) - vertex;
                        var b = face.Corner((j + 2) % 3) - vertex;
                        var angle = Math.Atan2(Math.Sqrt(face.Normal.Squared), a.Dot(b));
                        vertexNormals.TryGetValue(vertex.World, out var sum);
                        vertexNormals[vertex.World] = sum + face.Unit * angle;
                    }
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
                var node = new Node { Min = faces[start].Min, Max = faces[start].Max, Start = start, End = end, Piece = faces[start].Piece };
                for (int i = start + 1; i < end; i++)
                {
                    if (node.Piece != faces[i].Piece) node.Piece = -1;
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

            // Count oriented crossings of the positive X ray. Half-open
            // projected edges count a shared diagonal once even if the
            // closest feature is a ridge with two different normal signs.
            int Winding(Node node, Point p)
            {
                if (p[0] > node.Max[0] || p[1] < node.Min[1] || p[1] > node.Max[1] ||
                    p[2] < node.Min[2] || p[2] > node.Max[2]) return 0;
                if (node.Left != null) return Winding(node.Left, p) + Winding(node.Right, p);

                int hits = 0;
                for (int i = node.Start; i < node.End; i++)
                {
                    var f = faces[i];
                    int sign = Math.Sign(f.Normal[0]);
                    if (sign == 0 || (f.A - p).Dot(f.Normal) * sign <= 0) continue;
                    var a = f.A - p;
                    var b = f.B - p;
                    var c = f.C - p;
                    if (sign < 0) (b, c) = (c, b);
                    if (Covers(a, b) && Covers(b, c) && Covers(c, a)) hits += sign;
                }
                return hits;

                static bool Covers(Point a, Point b)
                {
                    double cross = a[1] * b[2] - a[2] * b[1];
                    return cross > 0 || (cross == 0 && (a[1] < b[1] || a[1] == b[1] && a[2] < b[2]));
                }
            }

            bool Inside(in Gap gap)
            {
                if (gap.Squared == 0) return false;
                if (solids != null)
                {
                    foreach (var solid in solids)
                        if (solid.Winding(solid.root, gap.Outside) != 0) return true;
                    return false;
                }
                if (Closed) return Winding(root, gap.Outside) != 0;
                var face = faces[gap.Face];
                var offset = gap.Outside - gap.Surface;
                if (face.ContainsProjection(gap.Outside)) return offset.Dot(face.Normal) < 0;
                // A finite open sheet ends at its rim. Only a shared valley
                // has a negative distance in the wedge between projections.
                for (int i = 0; i < 3; i++)
                {
                    var a = face.Corner(i);
                    var b = face.Corner((i + 1) % 3);
                    var nearest = gap.Outside.ProjectToSegment(a, b);
                    if ((nearest - gap.Surface).Squared != 0) continue;
                    if ((nearest - a).Squared == 0 || (nearest - b).Squared == 0)
                        return vertexNormals.TryGetValue(nearest.World, out var normal) && offset.Dot(normal) < 0;
                    int adjacent = folds[3 * gap.Face + i] - 1;
                    return adjacent >= 0 && offset.Dot(face.Normal) < 0 &&
                        offset.Dot(faces[adjacent].Normal) < 0;
                }
                return false;
            }

            internal IEnumerable<FittingSurfaceTriangle> Triangles
            {
                get
                {
                    foreach (var face in faces)
                        yield return new FittingSurfaceTriangle(face.A.World, face.B.World, face.C.World, face.Unit.World);
                }
            }

            internal ClearanceReading Nearest(Point point)
            {
                var gap = Closest(point);
                var face = faces[gap.Face];
                bool inside = Inside(gap);
                return new ClearanceReading(point.World, gap.Surface.World, face.Unit.World,
                    (inside ? -1 : 1) * Math.Sqrt(gap.Squared), 0);
            }

            // Any inward point can escape a closed volume by moving
            // along an axis. Bound that distance with the enclosing
            // boxes of only the solids intersecting that axis line.
            double DepthLimit(Point min, Point max)
            {
                if (!Closed) return double.PositiveInfinity;
                var span = root.Max - root.Min;
                double width = Math.Min(Math.Min(span[0], span[1]), span[2]);
                if (solids != null)
                    for (int i = 0; i < 3; i++)
                    {
                        int u = (i + 1) % 3, v = (i + 2) % 3;
                        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                        foreach (var solid in solids)
                        {
                            var box = solid.root;
                            if (min[u] > box.Max[u] || max[u] < box.Min[u] ||
                                min[v] > box.Max[v] || max[v] < box.Min[v]) continue;
                            lo = Math.Min(lo, box.Min[i]);
                            hi = Math.Max(hi, box.Max[i]);
                        }
                        width = Math.Min(width, hi - lo);
                    }
                return width * .5;
            }

            internal ClearanceReading Measure(in Triangle part, float request)
            {
                var overlap = new Overlap { Maximum = DepthLimit(part.Min, part.Max) };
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
                    overlap.Remember(corner.Face);
                    var rival = faces[corner.Face];
                    limit = Math.Min(limit, Math.Max((rival.Closest(part.A) - part.A).Squared,
                        Math.Max((rival.Closest(part.B) - part.B).Squared, (rival.Closest(part.C) - part.C).Squared)));
                }
                ClearanceReading best = default;
                // The gap matters only outside. Deep inside, most of the surface is about equally far and searching it is slow.
                if (overlap.Depth == 0)
                {
                    var gap = new Gap { Squared = double.PositiveInfinity };
                    Search(root, part, part.Min, part.Max, false, ref gap);
                    var face = faces[gap.Face];
                    best = new ClearanceReading(gap.Outside.World, gap.Surface.World, face.Unit.World, Math.Sqrt(gap.Squared), request);
                    if (Closed && (gap.Outside - gap.Surface).Dot(face.Normal) > 0) return best;
                }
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
                    overlap.CheckFace(part, faces[i], this);
                    for (int j = 0; j < 3; j++)
                    {
                        if ((vertexCones[i] & (1 << j)) != 0)
                            overlap.CheckVertex(part, faces[i], j, this);
                        int adjacent = folds[3 * i + j] - 1;
                        if (adjacent > i) overlap.CheckEdge(part, faces[i], j, this, faces[adjacent].Normal);
                        else if (solids != null && rim.Contains((faces[i].Corner(j).World, faces[i].Corner((j + 1) % 3).World)))
                            overlap.CheckEdge(part, faces[i], j, this);
                    }
                }
            }

            internal struct Overlap
            {
                internal double Depth, Maximum;
                internal Point Outside, Surface, Normal;

                static int Behind(Span<Point> polygon, in Triangle part, Point origin, Point normal)
                {
                    polygon[0] = part.A;
                    polygon[1] = part.B;
                    polygon[2] = part.C;
                    return Clip(polygon, 3, origin, normal * -1);
                }

                internal void CheckFace(in Triangle part, in Triangle face, Layer layer)
                {
                    var n = face.Unit;
                    if ((face.A - part.A).Dot(n) <= Depth && (face.A - part.B).Dot(n) <= Depth &&
                        (face.A - part.C).Dot(n) <= Depth) return;
                    Span<Point> polygon = stackalloc Point[7];
                    int count = Behind(polygon, part, face.A, face.Normal);
                    for (int i = 0; i < 3 && count > 0; i++)
                    {
                        var start = face.Corner(i);
                        var inward = n.Cross(face.Corner((i + 1) % 3) - start);
                        count = Clip(polygon, count, start, inward);
                    }
                    if (count > 0) Deepest(polygon.Slice(0, count), face, layer);
                }

                internal void CheckVertex(in Triangle part, in Triangle face, int corner, Layer layer)
                {
                    Span<Point> polygon = stackalloc Point[6];
                    var vertex = face.Corner(corner);
                    var normal = layer.Closed ? face.Normal : layer.vertexNormals[vertex.World];
                    int count = Behind(polygon, part, vertex, normal);
                    count = Clip(polygon, count, vertex, vertex - face.Corner((corner + 1) % 3));
                    count = Clip(polygon, count, vertex, vertex - face.Corner((corner + 2) % 3));
                    if (count > 0) Deepest(polygon.Slice(0, count), face, layer);
                }

                internal void CheckEdge(in Triangle part, in Triangle face, int edge, Layer layer, Point? neighbor = null)
                {
                    // Bound the wedge by the crease endpoints. At a union
                    // cut the opposing face may be split across several
                    // triangles. The exposed index resolves those rivals.
                    Span<Point> polygon = stackalloc Point[9];
                    int count = Behind(polygon, part, face.A, face.Normal);
                    var a = face.Corner(edge);
                    var b = face.Corner((edge + 1) % 3);
                    count = Clip(polygon, count, a, b - a);
                    count = Clip(polygon, count, b, a - b);
                    count = Clip(polygon, count, a, (b - a).Cross(face.Normal));
                    if (neighbor is Point other)
                    {
                        count = Clip(polygon, count, a, other * -1);
                        count = Clip(polygon, count, a, other.Cross(b - a));
                    }
                    if (count > 0) Deepest(polygon.Slice(0, count), face, layer);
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
                List<Point> region, retained;
                HashSet<(double, double, double)> trimmed;

                // The faces that were closest so far. Around one small triangle it is nearly always one of these again,
                // and trying them is far faster than searching the whole layer.
                List<int> rivals;

                internal void Remember(int face)
                {
                    rivals ??= new List<int>(8);
                    int known = rivals.IndexOf(face);
                    if (known < 0 && rivals.Count == 8) known = 7;
                    if (known >= 0) rivals.RemoveAt(known);
                    rivals.Insert(0, face);
                }

                void Deepest(Span<Point> polygon, in Triangle face, Layer layer)
                {
                    region ??= new List<Point>(12);
                    retained ??= new List<Point>(12);
                    region.Clear();
                    trimmed?.Clear();
                    foreach (var p in polygon) region.Add(p);

                    while (region.Count > 0 && Depth < Maximum)
                    {
                        if (layer.solids != null)
                        {
                            var min = region[0];
                            var max = min;
                            foreach (var p in region)
                            {
                                min = Point.Min(min, p);
                                max = Point.Max(max, p);
                            }
                            if (Depth >= layer.DepthLimit(min, max)) return;
                        }
                        int peak = 0;
                        double squared = 0;
                        for (int i = 0; i < region.Count; i++)
                        {
                            var p = region[i];
                            double distance = (p - face.Closest(p)).Squared;
                            if (distance <= squared) continue;
                            squared = distance;
                            peak = i;
                        }
                        double depth = Math.Sqrt(squared);
                        if (depth <= Depth) return;
                        var a = region[peak];
                        var origin = face.Closest(a);
                        var n = (origin - a) * (1 / depth);
                        // A known face will do if it shows that this corner is not deeper than the best so far.
                        int closer = -1;
                        for (int i = 0; i < rivals.Count && closer < 0; i++)
                        {
                            ref readonly var known = ref layer.faces[rivals[i]];
                            if ((a - known.Closest(a)).Squared <= Depth * Depth && Closer(a, origin, n, known)) closer = rivals[i];
                        }
                        if (closer < 0)
                        {
                            var nearest = layer.Closest(a);
                            if (depth <= Math.Sqrt(nearest.Squared))
                            {
                                Depth = depth;
                                Outside = a;
                                Surface = origin;
                                Normal = n;
                                return;
                            }

                            if (nearest.Squared > Depth * Depth && layer.Inside(nearest))
                            {
                                Depth = Math.Sqrt(nearest.Squared);
                                Outside = a;
                                Surface = nearest.Surface;
                                Normal = (Surface - a) * (1 / Depth);
                            }
                            if (!Closer(a, origin, n, layer.faces[nearest.Face])) return;
                            closer = nearest.Face;
                            Remember(closer);
                        }
                        var rival = layer.faces[closer];

                        // At a medial tie two successive cuts can round
                        // back to each other's discarded corner. Its true
                        // nearest distance was already considered. Keep
                        // refining the remaining corners without reusing it.
                        trimmed ??= new HashSet<(double, double, double)>();
                        trimmed.Add((a[0], a[1], a[2]));

                        // The rival wins on a convex set. Remove one whole
                        // contiguous run of dominated corners, replacing it
                        // with the chord between its two transition points.
                        int size = region.Count;
                        int prev = peak;
                        int next = peak;
                        do
                        {
                            prev = (prev + size - 1) % size;
                            if (prev == peak) return;
                        } while (Closer(region[prev], origin, n, rival));
                        do next = (next + 1) % size;
                        while (Closer(region[next], origin, n, rival));

                        var last = Bisect(region[(prev + 1) % size], region[prev], origin, n, rival);
                        var first = Bisect(region[(next + size - 1) % size], region[next], origin, n, rival);
                        retained.Clear();
                        if ((first - region[next]).Squared != 0 &&
                            !trimmed.Contains((first[0], first[1], first[2]))) retained.Add(first);
                        for (int i = next; ; i = (i + 1) % size)
                        {
                            retained.Add(region[i]);
                            if (i == prev) break;
                        }
                        if ((last - region[prev]).Squared != 0 &&
                            !trimmed.Contains((last[0], last[1], last[2]))) retained.Add(last);
                        (region, retained) = (retained, region);
                    }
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

        internal static Func<Vector3, Vector3> NearestPoint(List<FittingSurfaceTriangle> faces)
        {
            var layer = new Layer(faces);
            return point => layer.NearestPoint(point);
        }

        readonly Layer source;
        Layer exposed;

        internal ClearanceSurface(FittingSurfacePreview surface) => exposed = source = Layer.Exposed(surface);

        internal IEnumerable<FittingSurfaceTriangle> ExposedTriangles => exposed.Triangles;

        // The drape pass precedes measurement and may move outside the
        // cached neighborhood of a previously measured part.
        internal ClearanceReading Nearest(Vector3 point) => source.Nearest(point);

        /// <summary>Shortest signed distance from each point, in millimeters. Fast enough to fit with.
        /// Points should be dense, because faces between them are not checked.</summary>
        internal float[] Probe(IReadOnlyList<Vector3> points)
        {
            var result = new float[points.Count];
            System.Threading.Tasks.Parallel.For(0, result.Length, i => result[i] = (float)source.Nearest(points[i]).MeasuredMm);
            return result;
        }

        internal ClearanceReading Measure(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> indices,
            float request, out ClearanceReading[] readings)
        {
            var layer = exposed = source.ForPart(vertices, indices);
            var results = new ClearanceReading[indices.Count / 3];
            System.Threading.Tasks.Parallel.For(0, results.Length, i => results[i] = layer.Measure(
                new Triangle(vertices[indices[3 * i]], vertices[indices[3 * i + 1]], vertices[indices[3 * i + 2]]), request));
            readings = results;
            int worst = 0;
            for (int i = 1; i < readings.Length; i++)
                if (readings[i].MeasuredMm < readings[worst].MeasuredMm) worst = i;
            return readings[worst];
        }
    }
}
