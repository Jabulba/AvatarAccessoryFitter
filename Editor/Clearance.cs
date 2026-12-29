using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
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
            // Unity compiles this slowly without the hint, and everything here runs millions of times.
            const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

            [MethodImpl(Inline)] Point(double x, double y, double z) => (this.x, this.y, this.z) = (x, y, z);
            [MethodImpl(Inline)] public static implicit operator Point(Vector3 p) => new Point(p.x, p.y, p.z);
            public Vector3 World => new Vector3((float)x, (float)y, (float)z);
            [MethodImpl(Inline)] public static Point operator +(in Point a, in Point b) => new Point(a.x + b.x, a.y + b.y, a.z + b.z);
            [MethodImpl(Inline)] public static Point operator -(in Point a, in Point b) => new Point(a.x - b.x, a.y - b.y, a.z - b.z);
            [MethodImpl(Inline)] public static Point operator *(in Point a, double t) => new Point(a.x * t, a.y * t, a.z * t);
            [MethodImpl(Inline)] public double Dot(in Point b) => x * b.x + y * b.y + z * b.z;
            [MethodImpl(Inline)] public Point Cross(in Point b) => new Point(y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x);
            public double Squared { [MethodImpl(Inline)] get => x * x + y * y + z * z; }
            public Point ProjectToSegment(in Point a, in Point b)
            {
                var edge = b - a;
                double squared = edge.Squared;
                if (squared == 0) return a;
                double t = (this - a).Dot(edge) / squared;
                return t <= 0 ? a : t >= 1 ? b : a + edge * t;
            }
            public double this[int index] => index == 0 ? x : index == 1 ? y : z;
            public int Longest => x > y ? (x > z ? 0 : 2) : y > z ? 1 : 2;
            [MethodImpl(Inline)] public static Point Min(in Point a, in Point b) => new Point(a.x < b.x ? a.x : b.x, a.y < b.y ? a.y : b.y, a.z < b.z ? a.z : b.z);
            [MethodImpl(Inline)] public static Point Max(in Point a, in Point b) => new Point(a.x > b.x ? a.x : b.x, a.y > b.y ? a.y : b.y, a.z > b.z ? a.z : b.z);

            /// <summary>The squared distance between two boxes. Zero when they touch.</summary>
            internal static double Between(in Point low, in Point high, in Point otherLow, in Point otherHigh)
            {
                double x = low.x > otherHigh.x ? low.x - otherHigh.x : otherLow.x > high.x ? otherLow.x - high.x : 0;
                double y = low.y > otherHigh.y ? low.y - otherHigh.y : otherLow.y > high.y ? otherLow.y - high.y : 0;
                double z = low.z > otherHigh.z ? low.z - otherHigh.z : otherLow.z > high.z ? otherLow.z - high.z : 0;
                return x * x + y * y + z * z;
            }

            /// <summary>The box around some of these boxes.</summary>
            internal static (Point Min, Point Max) Around(Point[] lows, Point[] highs, int[] order, int start, int end)
            {
                double ax = double.PositiveInfinity, ay = ax, az = ax, bx = double.NegativeInfinity, by = bx, bz = bx;
                for (int i = start; i < end; i++)
                {
                    ref readonly var low = ref lows[order[i]];
                    ref readonly var high = ref highs[order[i]];
                    if (low.x < ax) ax = low.x;
                    if (low.y < ay) ay = low.y;
                    if (low.z < az) az = low.z;
                    if (high.x > bx) bx = high.x;
                    if (high.y > by) by = high.y;
                    if (high.z > bz) bz = high.z;
                }
                return (new Point(ax, ay, az), new Point(bx, by, bz));
            }

            /// <summary>The point is not outside any edge of the triangle, seen along its normal.</summary>
            internal static bool Over(in Triangle t, in Point p)
            {
                double nx = t.Normal.x, ny = t.Normal.y, nz = t.Normal.z;
                return Beside(t.A, t.B, p) && Beside(t.B, t.C, p) && Beside(t.C, t.A, p);

                bool Beside(in Point a, in Point b, in Point p)
                {
                    double ex = b.x - a.x, ey = b.y - a.y, ez = b.z - a.z, px = p.x - a.x, py = p.y - a.y, pz = p.z - a.z;
                    return (ey * pz - ez * py) * nx + (ez * px - ex * pz) * ny + (ex * py - ey * px) * nz >= 0;
                }
            }
        }

        internal readonly struct Triangle
        {
            internal readonly Point A, B, C, Normal;
            internal readonly int Piece;
            internal Triangle(in Point a, in Point b, in Point c, int piece = 0)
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

            internal Point Closest(in Point p)
            {
                if (ContainsProjection(p)) return p - Normal * ((p - A).Dot(Normal) / Normal.Squared);
                var best = A;
                double least = (best - p).Squared;
                Try(p.ProjectToSegment(A, B), p);
                Try(p.ProjectToSegment(B, C), p);
                Try(p.ProjectToSegment(C, A), p);
                return best;

                void Try(in Point q, in Point p)
                {
                    double squared = (q - p).Squared;
                    if (squared < least) (best, least) = (q, squared);
                }
            }

            internal Point Corner(int i) => i == 0 ? A : i == 1 ? B : C;

            internal bool ContainsProjection(in Point p) => Point.Over(this, p);
        }

        internal struct Gap
        {
            internal double Squared;
            internal Point Outside, Surface;

            internal int Face;

            internal void Consider(in Point a, in Point b)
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

            void CheckFace(in Point a, in Point b, in Triangle triangle, bool reverse)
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

            void CheckEdges(in Point a, in Point b, in Point c, in Point d)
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
        internal sealed partial class Layer
        {
            readonly Triangle[] faces;
            // The box around each face. Looking at it first saves most of the exact tests.
            readonly Point[] lows, highs;
            // The tree. The first node holds everything, and the left half of a node comes right after it.
            readonly Node[] nodes;
            ref readonly Node Root => ref nodes[0];
            readonly int[] folds;
            // A number for the place of every corner. Faces that meet there share it.
            readonly int[] places;
            // By place: whether the surface ends there, and otherwise which way is out.
            readonly bool[] boundary;
            readonly Point[] vertexNormals;
            // Edges with a face on one side only.
            readonly bool[] rim;
            readonly bool hasRim;
            readonly byte[] vertexCones;

            readonly struct Node
            {
                internal readonly Point Min, Max;
                /// <summary>Where the right half is, or 0 for a node with a few faces.</summary>
                internal readonly int Right;
                internal readonly int Start, End, Piece;

                internal Node(in Point min, in Point max, int right, int start, int end, int piece) =>
                    (Min, Max, Right, Start, End, Piece) = (min, max, right, start, end, piece);

                internal double Distance(in Point min, in Point max) => Point.Between(Min, Max, min, max);
            }

            // Only finds the nearest point. It cannot tell inside from outside.
            internal Layer(List<FittingSurfaceTriangle> source)
            {
                var unsorted = Scratch<Triangle>.Rent(source.Count);
                Parallel.For(0, source.Count, i => unsorted[i] = new Triangle(source[i].A, source[i].B, source[i].C, 1));
                (nodes, faces, lows, highs) = Sort(unsorted, source.Count);
                Scratch<Triangle>.Return(unsorted);
            }

            internal Vector3 NearestPoint(Point point) => Closest(point).Surface.World;

            internal Layer(List<Triangle> source) : this(source.ToArray(), source.Count) { }

            internal Layer(Triangle[] source, int length)
            {
                (nodes, faces, lows, highs) = Sort(source, length);
                int count;
                (places, count) = PlaceTable.Number(faces.Length * 3, i => faces[i / 3].Corner(i % 3).World);
                static int Next(int corner) => corner % 3 == 2 ? corner - 2 : corner + 1;
                // Where two outward faces form a valley, a point on
                // their shared edge can be closer than either projection.
                folds = new int[places.Length];
                boundary = new bool[count];
                rim = new bool[places.Length];
                // Both directions of an edge belong to the same part, so the parts can work side by side.
                int parts = PlaceTable.Parts(places.Length);
                Parallel.For(0, parts, part =>
                {
                    int most = 0;
                    for (int i = 0; i < places.Length; i++) if (Part(i) == part) most++;
                    using var edges = new EdgeTable(most);
                    for (int i = 0; i < places.Length; i++)
                    {
                        if (Part(i) != part) continue;
                        int from = places[i], to = places[Next(i)], other = edges[to, from] - 1;
                        if (other < 0)
                        {
                            edges[from, to] = i + 1;
                            continue;
                        }
                        edges[to, from] = 0;
                        ref readonly var face = ref faces[i / 3];
                        if ((faces[other / 3].Corner((other + 2) % 3) - face.A).Dot(face.Normal) <= 0) continue;
                        folds[i] = other / 3 + 1;
                        folds[other] = i / 3 + 1;
                    }
                    for (int i = 0; i < places.Length; i++)
                        if (Part(i) == part && edges[places[i], places[Next(i)]] != 0) rim[i] = true;
                });
                int Part(int i) => (places[i] + places[Next(i)]) % parts;
                for (int i = 0; i < places.Length; i++)
                    if (rim[i]) hasRim = boundary[places[i]] = boundary[places[Next(i)]] = true;
                // At a shared tip, incident faces tie for nearest even
                // when their normals disagree on the sign. Weight each
                // normal by its corner angle so splitting a face leaves
                // the sign unchanged.
                if (!Closed)
                {
                    var shares = Scratch<Point>.Rent(places.Length);
                    Parallel.For(0, faces.Length, i =>
                    {
                        ref readonly var face = ref faces[i];
                        var unit = face.Unit;
                        for (int j = 0; j < 3; j++)
                        {
                            if (boundary[places[3 * i + j]])
                            {
                                shares[3 * i + j] = default;
                                continue;
                            }
                            var vertex = face.Corner(j);
                            var a = face.Corner((j + 1) % 3) - vertex;
                            var b = face.Corner((j + 2) % 3) - vertex;
                            shares[3 * i + j] = unit * Math.Atan2(Math.Sqrt(face.Normal.Squared), a.Dot(b));
                        }
                    });
                    vertexNormals = new Point[count];
                    for (int i = 0; i < places.Length; i++) vertexNormals[places[i]] += shares[i];
                    Scratch<Point>.Return(shares);
                }
                // One cone per interior end of a crease. The nearest-face
                // check below accounts for every other incident triangle.
                vertexCones = new byte[faces.Length];
                var seen = new bool[count];
                for (int index = 0; index < folds.Length; index++)
                {
                    if (folds[index] == 0) continue;
                    AddCone(index);
                    AddCone(Next(index));
                }

                void AddCone(int corner)
                {
                    int place = places[corner];
                    if (boundary[place] || seen[place]) return;
                    seen[place] = true;
                    vertexCones[corner / 3] |= (byte)(1 << corner % 3);
                }
            }

            static (Node[] nodes, Triangle[] sorted, Point[] lows, Point[] highs) Sort(Triangle[] source, int count)
            {
                if (count == 0) throw new InvalidOperationException("There are no triangles to measure.");
                using var sorting = new Sorting(source, count);
                var nodes = sorting.Build();
                var sorted = new Triangle[count];
                Point[] lows = new Point[count], highs = new Point[count];
                Parallel.For(0, count, i =>
                {
                    int face = sorting.Order[i];
                    (sorted[i], lows[i], highs[i]) = (source[face], sorting.Lows[face], sorting.Highs[face]);
                });
                return (nodes, sorted, lows, highs);
            }

            // Moving whole faces around takes most of the time, so sort their numbers and move each face once.
            sealed class Sorting : IDisposable
            {
                readonly int count;
                internal readonly int[] Order;
                internal readonly Point[] Lows, Highs;
                readonly int[] pieces;
                // The sum of the corners along each axis.
                readonly double[][] sums;
                // A tree of n faces has less than 2n nodes. The first of its slots is the node itself, then come those of both halves.
                readonly Node[] made;

                internal Sorting(Triangle[] source, int count)
                {
                    this.count = count;
                    (Order, pieces) = (Scratch<int>.Rent(count), Scratch<int>.Rent(count));
                    (Lows, Highs) = (Scratch<Point>.Rent(count), Scratch<Point>.Rent(count));
                    sums = new[] { Scratch<double>.Rent(count), Scratch<double>.Rent(count), Scratch<double>.Rent(count) };
                    made = Scratch<Node>.Rent(2 * count);
                    Parallel.For(0, count, i =>
                    {
                        ref readonly var face = ref source[i];
                        Order[i] = i;
                        pieces[i] = face.Piece;
                        Lows[i] = face.Min;
                        Highs[i] = face.Max;
                        var sum = face.A + face.B + face.C;
                        for (int axis = 0; axis < 3; axis++) sums[axis][i] = sum[axis];
                    });
                }

                public void Dispose()
                {
                    Scratch<int>.Return(Order);
                    Scratch<int>.Return(pieces);
                    Scratch<Point>.Return(Lows);
                    Scratch<Point>.Return(Highs);
                    foreach (var sum in sums) Scratch<double>.Return(sum);
                    Scratch<Node>.Return(made);
                }

                internal Node[] Build()
                {
                    int most = Build(0, 0, count), next = 0;
                    var nodes = new Node[most];
                    Move(0);
                    return nodes;

                    void Move(int from)
                    {
                        ref readonly var node = ref made[from];
                        int at = next++;
                        if (node.Right != 0) Move(from + 1);
                        nodes[at] = new Node(node.Min, node.Max, node.Right == 0 ? 0 : next, node.Start, node.End, node.Piece);
                        if (node.Right != 0) Move(node.Right);
                    }
                }

                // Returns how many nodes it made.
                int Build(int slot, int start, int end)
                {
                    const int part = 8192;
                    Point min, max;
                    int piece;
                    if (end - start < 2 * part) (min, max, piece) = Around(start, end);
                    else
                    {
                        var around = new (Point Min, Point Max, int Piece)[(end - start + part - 1) / part];
                        Parallel.For(0, around.Length, k => around[k] = Around(start + k * part, Math.Min(end, start + (k + 1) * part)));
                        (min, max, piece) = around[0];
                        foreach (var box in around) (min, max, piece) = (Point.Min(min, box.Min), Point.Max(max, box.Max), piece == box.Piece ? piece : -1);
                    }
                    int right = 0, left = 0, second = 0;
                    if (end - start > 6)
                    {
                        int axis = (max - min).Longest, cut = start;
                        double limit = 3 * ((max[axis] + min[axis]) * .5);
                        var order = Order;
                        var sum = sums[axis];
                        for (int i = start; i < end; i++)
                        {
                            int face = order[i];
                            if (sum[face] >= limit) continue;
                            order[i] = order[cut];
                            order[cut++] = face;
                        }
                        if (cut == start || cut == end) cut = (start + end) / 2;
                        right = slot + 2 * (cut - start);
                        if (end - start < 4000) (left, second) = (Build(slot + 1, start, cut), Build(right, cut, end));
                        else Parallel.Invoke(() => left = Build(slot + 1, start, cut), () => second = Build(right, cut, end));
                    }
                    made[slot] = new Node(min, max, right, start, end, piece);
                    return left + second + 1;
                }

                // The box around these faces, and the piece they all belong to or -1.
                (Point Min, Point Max, int Piece) Around(int start, int end)
                {
                    var (min, max) = Point.Around(Lows, Highs, Order, start, end);
                    int piece = pieces[Order[start]];
                    for (int i = start + 1; i < end && piece != -1; i++) if (pieces[Order[i]] != piece) piece = -1;
                    return (min, max, piece);
                }
            }

            void Search(int at, in Triangle part, in Point min, in Point max, ref Gap gap)
            {
                ref readonly var node = ref nodes[at];
                if (node.Right == 0)
                {
                    for (int i = node.Start; i < node.End; i++)
                    {
                        double previous = gap.Squared;
                        if (Point.Between(lows[i], highs[i], min, max) > Rounded(previous)) continue;
                        gap.Check(part, faces[i]);
                        if (gap.Squared < previous) gap.Face = i;
                    }
                    return;
                }
                int first = at + 1, second = node.Right;
                double a = nodes[first].Distance(min, max), b = nodes[second].Distance(min, max);
                if (a > b)
                {
                    (a, b) = (b, a);
                    (first, second) = (second, first);
                }
                if (a < gap.Squared) Search(first, part, min, max, ref gap);
                if (b < gap.Squared) Search(second, part, min, max, ref gap);
            }

            // A face at the very edge of its box can be measured a little closer than the box.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static double Rounded(double squared) => squared * 1.000001 + 1e-20;

            // The same for a single point.
            void Search(int at, in Point point, ref Gap gap)
            {
                ref readonly var node = ref nodes[at];
                if (node.Right == 0)
                {
                    for (int i = node.Start; i < node.End; i++)
                    {
                        if (Point.Between(lows[i], highs[i], point, point) > Rounded(gap.Squared)) continue;
                        var closest = faces[i].Closest(point);
                        double squared = (point - closest).Squared;
                        if (squared >= gap.Squared) continue;
                        gap.Squared = squared;
                        gap.Surface = closest;
                        gap.Face = i;
                    }
                    return;
                }
                int first = at + 1, second = node.Right;
                double a = nodes[first].Distance(point, point), b = nodes[second].Distance(point, point);
                if (a > b)
                {
                    (a, b) = (b, a);
                    (first, second) = (second, first);
                }
                if (a < gap.Squared) Search(first, point, ref gap);
                if (b < gap.Squared) Search(second, point, ref gap);
            }

            Gap Closest(in Point p)
            {
                var result = new Gap { Squared = double.PositiveInfinity, Outside = p };
                Search(0, p, ref result);
                return result;
            }

            /// <summary>The same when a face at this squared distance is known already. That leaves out most of the tree.</summary>
            Gap Closest(in Point p, double known)
            {
                // Leave some room for rounding.
                var result = new Gap { Face = -1, Squared = known * 1.000001 + 1e-18, Outside = p };
                Search(0, p, ref result);
                return result.Face < 0 ? Closest(p) : result;
            }

            // Count oriented crossings of the positive X ray. Half-open
            // projected edges count a shared diagonal once even if the
            // closest feature is a ridge with two different normal signs.
            int Winding(int at, Point p)
            {
                ref readonly var node = ref nodes[at];
                if (p[0] > node.Max[0] || p[1] < node.Min[1] || p[1] > node.Max[1] ||
                    p[2] < node.Min[2] || p[2] > node.Max[2]) return 0;
                if (node.Right != 0) return Winding(at + 1, p) + Winding(node.Right, p);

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
                        if (solid.Winding(0, gap.Outside) != 0) return true;
                    return false;
                }
                if (Closed) return Winding(0, gap.Outside) != 0;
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
                    {
                        int place = places[3 * gap.Face + ((nearest - a).Squared == 0 ? i : (i + 1) % 3)];
                        return !boundary[place] && offset.Dot(vertexNormals[place]) < 0;
                    }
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
                var span = Root.Max - Root.Min;
                double width = Math.Min(Math.Min(span[0], span[1]), span[2]);
                if (solids != null)
                    for (int i = 0; i < 3; i++)
                    {
                        int u = (i + 1) % 3, v = (i + 2) % 3;
                        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                        foreach (var solid in solids)
                        {
                            ref readonly var box = ref solid.Root;
                            if (min[u] > box.Max[u] || max[u] < box.Min[u] ||
                                min[v] > box.Max[v] || max[v] < box.Min[v]) continue;
                            lo = Math.Min(lo, box.Min[i]);
                            hi = Math.Max(hi, box.Max[i]);
                        }
                        width = Math.Min(width, hi - lo);
                    }
                return width * .5;
            }

            /// <summary>The surface closest to a corner of the part. Its faces share their corners, so look once for each.</summary>
            internal readonly struct Corner
            {
                internal readonly Gap Gap;
                internal readonly bool Inside;
                internal Corner(in Gap gap, bool inside) => (Gap, Inside) = (gap, inside);
            }

            internal Corner CornerAt(in Point point)
            {
                var gap = Closest(point);
                return new Corner(gap, Inside(gap));
            }

            /// <param name="most">Null comes back for a part that is farther away than this many millimeters.</param>
            internal ClearanceReading? Measure(in Triangle part, in Corner a, in Corner b, in Corner c, float request, double most = double.PositiveInfinity)
            {
                var overlap = new Overlap { Maximum = DepthLimit(part.Min, part.Max) };
                // Distance to a fixed convex triangle bounds distance to
                // the entire layer. Only faces within this radius can win.
                double limit = double.PositiveInfinity;
                Start(a, part);
                Start(b, part);
                Start(c, part);
                ClearanceReading? best = null;
                // The gap matters only outside. Deep inside, most of the surface is about equally far and searching it is slow.
                if (Closed && overlap.Depth == 0)
                {
                    best = Outside(part, a, b, c, out bool front);
                    if (front) return best;
                }
                // Nearly every part is outside, and it is faster to first find out just that.
                bool outside = false;
                if (overlap.Depth == 0)
                {
                    var trial = new Overlap { Maximum = overlap.Maximum, Trial = true };
                    trial.Remember(a.Gap.Face);
                    trial.Remember(b.Gap.Face);
                    trial.Remember(c.Gap.Face);
                    Examine(0, part, part.Min, part.Max, limit, ref trial);
                    outside = trial.Depth == 0;
                }
                if (!outside && Math.Sqrt(limit) > overlap.Depth)
                    Examine(0, part, part.Min, part.Max, limit, ref overlap);
                if (overlap.Depth > 0)
                    return new ClearanceReading(overlap.Outside.World, overlap.Surface.World,
                        overlap.Normal.World, -overlap.Depth, request);
                if (best.HasValue) return best;
                // No point of the part can be closer to the surface than a corner is, minus the way to that corner.
                double ab = (part.A - part.B).Squared, bc = (part.B - part.C).Squared, ca = (part.C - part.A).Squared;
                double least = Math.Max(Math.Sqrt(a.Gap.Squared) - Math.Sqrt(Math.Max(ab, ca)),
                    Math.Max(Math.Sqrt(b.Gap.Squared) - Math.Sqrt(Math.Max(ab, bc)), Math.Sqrt(c.Gap.Squared) - Math.Sqrt(Math.Max(bc, ca))));
                if (least * 1000 > most + .000001) return null;
                return Outside(part, a, b, c, out _);

                void Start(in Corner corner, in Triangle part)
                {
                    ref readonly var gap = ref corner.Gap;
                    if (gap.Squared > overlap.Depth * overlap.Depth && corner.Inside)
                    {
                        overlap.Depth = Math.Sqrt(gap.Squared);
                        overlap.Outside = gap.Outside;
                        overlap.Surface = gap.Surface;
                        overlap.Normal = (gap.Surface - gap.Outside) * (1 / overlap.Depth);
                    }
                    overlap.Remember(gap.Face);
                    ref readonly var rival = ref faces[gap.Face];
                    limit = Math.Min(limit, Math.Max((rival.Closest(part.A) - part.A).Squared,
                        Math.Max((rival.Closest(part.B) - part.B).Squared, (rival.Closest(part.C) - part.C).Squared)));
                }

                ClearanceReading Outside(in Triangle part, in Corner a, in Corner b, in Corner c, out bool front)
                {
                    // The part is at least as close as its closest corner. Leave some room for rounding.
                    var gap = new Gap { Face = -1, Squared = Math.Min(a.Gap.Squared, Math.Min(b.Gap.Squared, c.Gap.Squared)) * 1.000001 + 1e-18 };
                    Search(0, part, part.Min, part.Max, ref gap);
                    if (gap.Face < 0)
                    {
                        gap = new Gap { Squared = double.PositiveInfinity };
                        Search(0, part, part.Min, part.Max, ref gap);
                    }
                    ref readonly var face = ref faces[gap.Face];
                    front = (gap.Outside - gap.Surface).Dot(face.Normal) > 0;
                    return new ClearanceReading(gap.Outside.World, gap.Surface.World, face.Unit.World, Math.Sqrt(gap.Squared), request);
                }
            }

            // Nothing of the part is behind this plane, so there is nothing to clip.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static bool InFront(in Triangle part, in Point origin, in Point normal) =>
                (part.A - origin).Dot(normal) > 0 && (part.B - origin).Dot(normal) > 0 && (part.C - origin).Dot(normal) > 0;

            void Examine(int at, in Triangle part, in Point min, in Point max, double radiusSquared, ref Overlap overlap)
            {
                ref readonly var node = ref nodes[at];
                if (overlap.Trial && overlap.Depth > 0 || node.Distance(min, max) > radiusSquared) return;
                if (node.Right != 0)
                {
                    Examine(at + 1, part, min, max, radiusSquared, ref overlap);
                    Examine(node.Right, part, min, max, radiusSquared, ref overlap);
                    return;
                }
                for (int i = node.Start; i < node.End; i++)
                {
                    bool front = InFront(part, faces[i].A, faces[i].Normal);
                    if (front && vertexCones[i] == 0) continue;
                    if (!front) overlap.CheckFace(part, faces[i], this);
                    for (int j = 0; j < 3; j++)
                    {
                        if ((vertexCones[i] & (1 << j)) != 0)
                            overlap.CheckVertex(part, i, j, this);
                        if (front) continue;
                        int adjacent = folds[3 * i + j] - 1;
                        if (adjacent > i) overlap.CheckEdge(part, faces[i], j, this, faces[adjacent].Normal);
                        else if (solids != null && rim[3 * i + j])
                            overlap.CheckEdge(part, faces[i], j, this);
                    }
                }
            }

            internal struct Overlap
            {
                internal double Depth, Maximum;
                internal Point Outside, Surface, Normal;
                /// <summary>Only find out whether anything is inside, not how deep.</summary>
                internal bool Trial;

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

                internal void CheckVertex(in Triangle part, int index, int corner, Layer layer)
                {
                    ref readonly var face = ref layer.faces[index];
                    Span<Point> polygon = stackalloc Point[6];
                    var vertex = face.Corner(corner);
                    var normal = layer.Closed ? face.Normal : layer.vertexNormals[layer.places[3 * index + corner]];
                    if (InFront(part, vertex, normal)) return;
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

                const int MostCuts = 1000;

                void Deepest(Span<Point> polygon, in Triangle face, Layer layer)
                {
                    region ??= new List<Point>(12);
                    retained ??= new List<Point>(12);
                    region.Clear();
                    trimmed?.Clear();
                    foreach (var p in polygon) region.Add(p);

                    for (int step = 0; region.Count > 0 && Depth < Maximum; step++)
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
                        // Very uneven skin can leave more corners after every cut. Nothing that is left is deeper than this one,
                        // so the part is never said to be less deep than it is. Other skin needs far fewer steps.
                        if (step == MostCuts)
                        {
                            Depth = depth;
                            Outside = a;
                            Surface = origin;
                            Normal = n;
                            return;
                        }
                        // A known face will do if it shows that this corner is not deeper than the best so far.
                        int closer = -1;
                        double least = squared;
                        for (int i = 0; i < rivals.Count && closer < 0; i++)
                        {
                            ref readonly var known = ref layer.faces[rivals[i]];
                            double away = (a - known.Closest(a)).Squared;
                            least = Math.Min(least, away);
                            if (away <= Depth * Depth && Closer(a, origin, n, known)) closer = rivals[i];
                        }
                        if (closer < 0)
                        {
                            var nearest = layer.Closest(a, least);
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

                static bool Closer(in Point p, in Point origin, in Point n, in Triangle rival)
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
            Parallel.For(0, result.Length, i => result[i] = (float)source.Nearest(points[i]).MeasuredMm);
            return result;
        }

        internal ClearanceReading Measure(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> indices,
            float request, out ClearanceReading[] readings)
        {
            var measured = Measure(vertices, indices, request);
            readings = measured.Faces;
            return measured.Least;
        }

        internal Measurement Measure(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> indices, float request) =>
            new(exposed = source.ForPart(vertices, indices), vertices, indices, request);

        /// <summary>The exact gap of a part. The closest face takes a fraction of the time that all of them do, so those wait until someone asks.</summary>
        internal sealed class Measurement
        {
            readonly Layer layer;
            readonly IReadOnlyList<Vector3> vertices;
            readonly IReadOnlyList<int> indices;
            readonly float request;
            readonly Layer.Corner[] corners;
            readonly ClearanceReading?[] readings;
            ClearanceReading[] faces;
            IReadOnlyList<ClearanceReading> listed;
            double least = double.PositiveInfinity;

            internal ClearanceReading Least { get; }
            internal IEnumerable<FittingSurfaceTriangle> ExposedTriangles => layer.Triangles;

            internal ClearanceReading[] Faces
            {
                get
                {
                    if (faces != null) return faces;
                    Parallel.For(0, readings.Length, i => readings[i] ??= Read(i, double.PositiveInfinity));
                    return faces = Array.ConvertAll(readings, reading => reading.Value);
                }
            }

            /// <summary>The same for everyone else. It is always the same list, so that drawings of it can be kept.</summary>
            internal IReadOnlyList<ClearanceReading> Readings => listed ??= Array.AsReadOnly(Faces);

            internal Measurement(Layer layer, IReadOnlyList<Vector3> vertices, IReadOnlyList<int> indices, float request)
            {
                (this.layer, this.vertices, this.indices, this.request) = (layer, vertices, indices, request);
                readings = new ClearanceReading?[indices.Count / 3];
                corners = new Layer.Corner[vertices.Count];
                var used = new bool[corners.Length];
                for (int i = 0; i < indices.Count; i++) used[indices[i]] = true;
                Parallel.For(0, used.Length, i => { if (used[i]) corners[i] = layer.CornerAt(vertices[i]); });

                // Start with the face that has the closest corner. Most others are then too far away to matter.
                int worst = 0;
                double closest = double.PositiveInfinity;
                for (int i = 0; i < 3 * readings.Length; i++)
                {
                    ref readonly var corner = ref corners[indices[i]];
                    double distance = corner.Inside ? -corner.Gap.Squared : corner.Gap.Squared;
                    if (distance < closest) (closest, worst) = (distance, i / 3);
                }
                Compare(worst);
                Parallel.For(0, readings.Length, i => { if (!readings[i].HasValue) Compare(i); });
                for (int i = 0; i < readings.Length; i++)
                    if (readings[i] is { } reading && reading.MeasuredMm == least)
                    {
                        Least = reading;
                        break;
                    }
            }

            void Compare(int i)
            {
                var reading = readings[i] = Read(i, System.Threading.Volatile.Read(ref least));
                if (!(reading?.MeasuredMm < System.Threading.Volatile.Read(ref least))) return;
                lock (readings) least = Math.Min(least, reading.Value.MeasuredMm);
            }

            ClearanceReading? Read(int i, double most)
            {
                int a = indices[3 * i], b = indices[3 * i + 1], c = indices[3 * i + 2];
                return layer.Measure(new Triangle(vertices[a], vertices[b], vertices[c]), corners[a], corners[b], corners[c], request, most);
            }
        }
    }
}
