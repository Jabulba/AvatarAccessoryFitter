using System.Collections.Generic;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    internal sealed partial class ClearanceSurface
    {
        sealed partial class Layer
        {
            bool Closed => rim.Count == 0 || solids != null;
            Layer[] solids;

            internal static Layer Exposed(FittingSurfacePreview surface)
            {
                var layers = new List<Layer>();
                var patches = new List<Triangle>();
                var sheets = new List<Layer>();
                foreach (var selection in surface.Selections)
                {
                    var selected = new List<Triangle>();
                    var starts = new List<int>();
                    foreach (var piece in selection.Pieces)
                    {
                        if (!piece.Included || !piece.Usable) continue;
                        starts.Add(selected.Count);
                        foreach (var f in piece.Faces) selected.Add(new Triangle(f.A, f.B, f.C));
                    }
                    if (selected.Count == 0) continue;
                    var layer = new Layer(selected);
                    if (!layer.Closed)
                    {
                        // Many imported skins have thousands of connected
                        // patches. Their open rims do not enclose volumes.
                        if (surface.Selections.Count == 1) return layer;
                        sheets.Add(layer);
                    }
                    else if (starts.Count == 1) layers.Add(layer);
                    else
                    {
                        starts.Add(selected.Count);
                        int before = layers.Count;
                        for (int i = 1; i < starts.Count; i++)
                        {
                            var shell = new Layer(selected.GetRange(starts[i - 1], starts[i] - starts[i - 1]));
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
                }
                foreach (var sheet in sheets)
                {
                    var fragments = new List<Triangle>(sheet.faces);
                    foreach (var cover in sheets)
                    {
                        if (cover == sheet || !cover.Planar()) continue;
                        var outside = new List<Triangle>();
                        foreach (var triangle in fragments) cover.ExposePatch(triangle, outside);
                        fragments = outside;
                    }
                    patches.AddRange(fragments);
                }
                if (layers.Count == 0) return new Layer(patches);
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
                return new Layer(exposed) { solids = patches.Count == 0 ? layers.ToArray() : null };
            }

            bool Planar()
            {
                var first = faces[0];
                foreach (var f in faces)
                    if ((f.A - first.A).Dot(first.Normal) != 0 ||
                        f.Normal.Cross(first.Normal).Squared != 0 || f.Normal.Dot(first.Normal) <= 0)
                        return false;
                return true;
            }

            // A finite open panel covers only its projected footprint.
            // Subtract the inward prism of each overlapping panel triangle.
            void ExposePatch(in Triangle source, List<Triangle> outside)
            {
                var sheet = faces[0];
                if (source.Normal.Dot(sheet.Normal) <= 0)
                {
                    outside.Add(source);
                    return;
                }
                var projected = new Triangle(Project(source.A), Project(source.B), Project(source.C));
                var fragments = new List<Triangle> { source };
                Trim(root, projected.Min, projected.Max, fragments);
                outside.AddRange(fragments);

                Point Project(Point p) => p - sheet.Normal * ((p - sheet.A).Dot(sheet.Normal) / sheet.Normal.Squared);
            }

            void Trim(Node node, Point min, Point max, List<Triangle> fragments)
            {
                if (node.Distance(min, max) > 0 || fragments.Count == 0) return;
                if (node.Left != null)
                {
                    Trim(node.Left, min, max, fragments);
                    Trim(node.Right, min, max, fragments);
                    return;
                }
                for (int i = node.Start; i < node.End; i++)
                {
                    var face = faces[i];
                    for (int j = fragments.Count - 1; j >= 0; j--)
                    {
                        var f = fragments[j];
                        if ((f.A - face.A).Dot(face.Normal) >= 0 && (f.B - face.A).Dot(face.Normal) >= 0 &&
                            (f.C - face.A).Dot(face.Normal) >= 0) continue;
                        var polygon = new List<Point> { f.A, f.B, f.C };
                        var remaining = new List<Triangle>();
                        for (int side = 0; side < 4 && polygon.Count >= 3; side++)
                        {
                            var origin = side == 3 ? face.A : face.Corner(side);
                            var normal = side == 3 ? face.Normal * -1 :
                                face.Normal.Cross(face.Corner((side + 1) % 3) - origin);
                            if (!Split(polygon, origin, normal, out var inside, out var outside))
                            {
                                if (inside.Count < 3) polygon.Clear();
                                continue;
                            }
                            Append(outside, remaining);
                            polygon = inside;
                        }
                        if (polygon.Count < 3) continue;
                        fragments.RemoveAt(j);
                        fragments.AddRange(remaining);
                    }
                }
            }

            static void Append(List<Point> polygon, List<Triangle> result)
            {
                for (int i = 2; i < polygon.Count; i++)
                {
                    var piece = new Triangle(polygon[0], polygon[i - 1], polygon[i]);
                    if (piece.Normal.Squared > 0) result.Add(piece);
                }
            }

            void Outside(in Triangle triangle, List<Triangle> outside, bool keepCoincident)
            {
                var min = triangle.Min;
                var max = triangle.Max;
                if (root.Distance(min, max) > 0)
                {
                    outside.Add(triangle);
                    return;
                }

                var polygons = new List<List<Point>> { new() { triangle.A, triangle.B, triangle.C } };
                Partition(root, min, max, polygons);
                foreach (var polygon in polygons)
                {
                    Point center = default;
                    foreach (var p in polygon) center += p;
                    center *= 1d / polygon.Count;
                    var nearest = Closest(center);
                    bool coincident = nearest.Squared == 0;
                    if (coincident ? !keepCoincident || triangle.Normal.Dot(faces[nearest.Face].Normal) < 0 :
                        Winding(root, center) != 0) continue;
                    Append(polygon, outside);
                }
            }

            void Partition(Node node, Point min, Point max, List<List<Point>> polygons)
            {
                if (node.Distance(min, max) > 0) return;
                if (node.Left != null)
                {
                    Partition(node.Left, min, max, polygons);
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
