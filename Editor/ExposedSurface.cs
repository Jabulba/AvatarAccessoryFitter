using System;
using System.Collections.Generic;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    internal sealed partial class ClearanceSurface
    {
        internal sealed partial class Layer
        {
            bool Closed => !hasRim || solids != null;
            Layer[] solids;

            internal static Layer Exposed(FittingSurfacePreview surface)
            {
                var layers = new List<Layer>();
                var patches = new List<Triangle>();
                int pieceIndex = 0;
                Layer single = null;
                foreach (var selection in surface.Selections)
                {
                    var starts = new List<int>();
                    int count = 0;
                    foreach (var piece in selection.Pieces) if (piece.Included && piece.Usable) count += piece.Faces.Count;
                    if (count == 0) continue;
                    var selected = Scratch<Triangle>.Rent(count);
                    count = 0;
                    foreach (var piece in selection.Pieces)
                    {
                        if (!piece.Included || !piece.Usable) continue;
                        starts.Add(count);
                        var (from, group, faces) = (count, ++pieceIndex, piece.Faces);
                        System.Threading.Tasks.Parallel.For(0, faces.Count, i => selected[from + i] = new Triangle(faces[i].A, faces[i].B, faces[i].C, group));
                        count += faces.Count;
                    }
                    var layer = new Layer(selected, count);
                    if (!layer.Closed)
                    {
                        if (surface.Selections.Count == 1) single = layer;
                        if (surface.Selections.Count == 1 && starts.Count == 1)
                        {
                            Scratch<Triangle>.Return(selected);
                            return layer;
                        }
                        patches.AddRange(new ArraySegment<Triangle>(selected, 0, count));
                    }
                    else if (starts.Count == 1) layers.Add(layer);
                    else
                    {
                        starts.Add(count);
                        int before = layers.Count;
                        for (int i = 1; i < starts.Count; i++)
                        {
                            var shell = new Layer(selected.AsSpan(starts[i - 1], starts[i] - starts[i - 1]).ToArray(), starts[i] - starts[i - 1]);
                            if (!shell.Closed)
                            {
                                // A shared seam may close only after welding.
                                layers.RemoveRange(before, layers.Count - before);
                                layers.Add(layer);
                                break;
                            }
                            layers.Add(shell);
                        }
                    }
                    Scratch<Triangle>.Return(selected);
                }
                if (layers.Count == 0)
                {
                    var open = single ?? new Layer(patches);
                    open.panels = open;
                    return open;
                }
                if (layers.Count == 1 && patches.Count == 0) return layers[0];

                // Split each entering triangle along the intersecting planes.
                // Every remaining fragment lies on just one side of the
                // other solid's boundary, so test a point in its interior.
                var exposed = new List<Triangle>();
                for (int i = 0; i <= layers.Count; i++)
                {
                    var fragments = i == layers.Count ? patches : new List<Triangle>(layers[i].faces);
                    for (int j = 0; j < layers.Count; j++)
                    {
                        if (i == j) continue;
                        var outside = new List<Triangle>();
                        foreach (var fragment in fragments)
                            layers[j].Outside(fragment, outside, i < j);
                        fragments = outside;
                    }
                    exposed.AddRange(fragments);
                }
                return patches.Count == 0
                    ? new Layer(exposed) { solids = layers.ToArray() }
                    : new Layer(exposed) { panels = new Layer(patches) };
            }

            Layer panels;
            Layer prepared;
            readonly List<Triangle> visible = new();
            readonly Dictionary<int, (int start, int end)> clipped = new();

            internal Layer ForPart(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> indices)
            {
                if (panels == null) return this;
                int previous = visible.Count;
                for (int i = 0; i < indices.Count; i += 3)
                {
                    var part = new Triangle(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
                    double limit = double.PositiveInfinity;
                    Collect(0, part, part.Min, part.Max, ref limit);
                }
                if (prepared == null || previous != visible.Count)
                    prepared = visible.Count == 0 ? this : new Layer(visible);
                return prepared;
            }

            // Demand-driven coverage keeps unrelated dense areas out of
            // the arrangement. Distance to any one exposed triangle is
            // convex on the part face. Its maximum at the corners bounds
            // the distance to the closest surface everywhere on that face.
            void Collect(int at, in Triangle part, Point min, Point max, ref double limit)
            {
                ref readonly var node = ref nodes[at];
                if (node.Right != 0)
                {
                    int first = at + 1, second = node.Right;
                    double a = nodes[first].Distance(min, max), b = nodes[second].Distance(min, max);
                    if (a > b)
                    {
                        (a, b) = (b, a);
                        (first, second) = (second, first);
                    }
                    if (a <= limit) Collect(first, part, min, max, ref limit);
                    if (b <= limit) Collect(second, part, min, max, ref limit);
                    return;
                }
                for (int i = node.Start; i < node.End; i++)
                {
                    if (Point.Max(Point.Max(faces[i].Min - max, min - faces[i].Max), default).Squared > limit)
                        continue;
                    if (!clipped.TryGetValue(i, out var range))
                    {
                        int start = visible.Count;
                        panels.Expose(faces[i], visible);
                        clipped[i] = range = (start, visible.Count);
                    }
                    for (int j = range.start; j < range.end; j++)
                    {
                        var t = visible[j];
                        limit = Math.Min(limit, Math.Max((t.Closest(part.A) - part.A).Squared,
                            Math.Max((t.Closest(part.B) - part.B).Squared, (t.Closest(part.C) - part.C).Squared)));
                    }
                }
            }

            // Sweep the source triangle outwards. All faces of a folded
            // cover project along this same direction, so they meet at
            // their shared edge. Keep the surviving polygons intact until
            // every candidate has been subtracted.
            internal void Expose(in Triangle source, List<Triangle> outside)
            {
                candidates.Clear();
                Gather(0, source, source.Min, source.Max);
                if (candidates.Count == 0)
                {
                    outside.Add(source);
                    return;
                }

                // Consume large projected areas first. Each cut discards the
                // hidden part immediately. In particular, crossing edges of
                // distant layers cannot subdivide already hidden faces.
                Point direction = source.Normal;
                candidates.Sort((a, b) => faces[b].Normal.Dot(direction).CompareTo(faces[a].Normal.Dot(direction)));
                var polygons = new List<List<Point>> { new() { source.A, source.B, source.C } };
                var rejected = new List<List<Point>>(4);
                foreach (int index in candidates)
                {
                    var face = faces[index];
                    for (int j = polygons.Count - 1; j >= 0; j--)
                    {
                        var polygon = polygons[j];
                        if (Disjoint(polygon, face, direction)) continue;
                        rejected.Clear();
                        for (int k = 0; k < 4 && polygon.Count >= 3; k++)
                        {
                            var origin = k == 3 ? face.A : face.Corner(k);
                            var axis = k == 3 ? face.Normal * -1 : direction.Cross(face.Corner((k + 1) % 3) - origin);
                            if (Split(polygon, origin, axis, out var inside, out var residue))
                                rejected.Add(residue);
                            polygon = inside;
                        }
                        if (polygon.Count < 3) continue;
                        polygons.RemoveAt(j);
                        polygons.AddRange(rejected);
                    }
                    if (polygons.Count == 0) return;
                }
                foreach (var polygon in polygons) Append(polygon, outside, source.Piece);
            }

            readonly List<int> candidates = new();

            static bool Disjoint(List<Point> polygon, in Triangle face, Point direction)
            {
                for (int k = 0; k < 4; k++)
                {
                    var origin = k == 3 ? face.A : face.Corner(k);
                    var axis = k == 3 ? face.Normal * -1 : direction.Cross(face.Corner((k + 1) % 3) - origin);
                    bool apart = true;
                    foreach (var p in polygon)
                        if ((p - origin).Dot(axis) > 0) { apart = false; break; }
                    if (apart) return true;
                }
                var previous = polygon[polygon.Count - 1];
                foreach (var p in polygon)
                {
                    var axis = direction.Cross(p - previous);
                    if ((face.A - p).Dot(axis) <= 0 && (face.B - p).Dot(axis) <= 0 &&
                        (face.C - p).Dot(axis) <= 0 && axis.Squared > 0) return true;
                    previous = p;
                }
                return false;
            }

            static bool Reaches(in Node node, Point min, Point max, Point direction)
            {
                double enter = 0, leave = double.PositiveInfinity;
                for (int i = 0; i < 3; i++)
                {
                    double speed = direction[i];
                    double lo = node.Min[i] - max[i], hi = node.Max[i] - min[i];
                    if (speed == 0)
                    {
                        if (lo > 0 || hi < 0) return false;
                        continue;
                    }
                    if (speed < 0) (lo, hi) = (hi, lo);
                    enter = Math.Max(enter, lo / speed);
                    leave = Math.Min(leave, hi / speed);
                    if (enter > leave) return false;
                }
                return true;
            }

            void Gather(int at, in Triangle source, Point min, Point max)
            {
                ref readonly var node = ref nodes[at];
                if (node.Piece == source.Piece || !Reaches(node, min, max, source.Normal)) return;
                if (node.Right != 0)
                {
                    Gather(at + 1, source, min, max);
                    Gather(node.Right, source, min, max);
                    return;
                }
                for (int i = node.Start; i < node.End; i++)
                {
                    var cover = faces[i];
                    if (source.Piece == cover.Piece || source.Normal.Dot(cover.Normal) <= 0 ||
                        (source.A - cover.A).Dot(cover.Normal) >= 0 &&
                        (source.B - cover.A).Dot(cover.Normal) >= 0 &&
                        (source.C - cover.A).Dot(cover.Normal) >= 0) continue;
                    if (!Separated(source, cover, source.Normal) && !Separated(cover, source, source.Normal))
                        candidates.Add(i);
                }
            }

            static bool Separated(in Triangle first, in Triangle second, Point direction)
            {
                for (int i = 0; i < 3; i++)
                {
                    var start = first.Corner(i);
                    var axis = direction.Cross(first.Corner((i + 1) % 3) - start);
                    if ((second.A - start).Dot(axis) <= 0 && (second.B - start).Dot(axis) <= 0 &&
                        (second.C - start).Dot(axis) <= 0) return true;
                }
                return false;
            }

            static void Append(List<Point> polygon, List<Triangle> result, int group = 0)
            {
                for (int i = 2; i < polygon.Count; i++)
                {
                    var piece = new Triangle(polygon[0], polygon[i - 1], polygon[i], group);
                    // Adjacent cutters can compute the same intersection
                    // through different edges. A fragment collapsed in the
                    // mesh's vertex format has no surface or normal. Keep
                    // double coordinates on all surviving fragments.
                    if (piece.Normal.Squared > 0 &&
                        new Triangle(piece.A.World, piece.B.World, piece.C.World).Normal.Squared > 0)
                        result.Add(piece);
                }
            }

            void Outside(in Triangle triangle, List<Triangle> outside, bool keepCoincident)
            {
                var min = triangle.Min;
                var max = triangle.Max;
                if (Root.Distance(min, max) > 0)
                {
                    outside.Add(triangle);
                    return;
                }

                var polygons = new List<List<Point>> { new() { triangle.A, triangle.B, triangle.C } };
                Partition(0, min, max, polygons);
                foreach (var polygon in polygons)
                {
                    Point center = default;
                    foreach (var p in polygon) center += p;
                    center *= 1d / polygon.Count;
                    var nearest = Closest(center);
                    bool coincident = nearest.Squared == 0;
                    if (coincident ? !keepCoincident || triangle.Normal.Dot(faces[nearest.Face].Normal) < 0 :
                        Winding(0, center) != 0) continue;
                    Append(polygon, outside, triangle.Piece);
                }
            }

            void Partition(int at, Point min, Point max, List<List<Point>> polygons)
            {
                ref readonly var node = ref nodes[at];
                if (node.Distance(min, max) > 0) return;
                if (node.Right != 0)
                {
                    Partition(at + 1, min, max, polygons);
                    Partition(node.Right, min, max, polygons);
                    return;
                }
                for (int i = node.Start; i < node.End; i++)
                {
                    var cutter = faces[i];
                    if (Point.Max(Point.Max(cutter.Min - max, min - cutter.Max), default).Squared > 0) continue;
                    for (int j = polygons.Count - 1; j >= 0; j--)
                    {
                        if (!Split(polygons[j], cutter.A, cutter.Normal, out var positive, out var negative)) continue;
                        polygons[j] = positive;
                        polygons.Add(negative);
                    }
                }
            }

            static bool Split(List<Point> polygon, Point origin, Point normal,
                out List<Point> positive, out List<Point> negative)
            {
                bool above = false, below = false;
                positive = new List<Point>();
                negative = new List<Point>();
                var previous = polygon[polygon.Count - 1];
                double a = (previous - origin).Dot(normal);
                foreach (var p in polygon)
                {
                    double b = (p - origin).Dot(normal);
                    if (a * b < 0)
                    {
                        var intersection = previous + (p - previous) * (a / (a - b));
                        positive.Add(intersection);
                        negative.Add(intersection);
                    }
                    above |= b > 0;
                    below |= b < 0;
                    if (b >= 0) positive.Add(p);
                    if (b <= 0) negative.Add(p);
                    previous = p;
                    a = b;
                }
                return above && below;
            }
        }
    }
}
