using System;
using System.Collections.Generic;
using Point = Jabulba.AvatarAccessoryFitter.ClearanceSurface.Point;
using Triangle = Jabulba.AvatarAccessoryFitter.ClearanceSurface.Triangle;

namespace Jabulba.AvatarAccessoryFitter
{
    internal static class CordCrossings
    {
        // Sweep the fitted faces along the widest world axis. Weld on source
        // positions so a UV seam cannot make a face its own collision.
        internal static void Find(CordSections sections, CordFitPreview fit, List<CordPathFinding> findings)
        {
            var faces = new (Triangle face, Point min, Point max, int index)[fit.Triangles.Count / 3];
            var welded = new Dictionary<UnityEngine.Vector3, int>();
            var ids = new int[fit.Vertices.Count];
            for (int i = 0; i < ids.Length; i++)
            {
                var point = sections.SourceVertices[i];
                welded.TryAdd(point, i);
                ids[i] = welded[point];
            }
            var neighbors = new Dictionary<(int, int), int>();
            int Id(int face, int corner) => ids[fit.Triangles[3 * face + corner]];
            Point min = fit.Vertices[0], max = min;
            for (int i = 0; i < faces.Length; ++i)
            {
                var face = new Triangle(fit.Vertices[fit.Triangles[3 * i]], fit.Vertices[fit.Triangles[3 * i + 1]],
                    fit.Vertices[fit.Triangles[3 * i + 2]]);
                for (int j = 0; j < 3; j++)
                    neighbors[(Id(i, j), Id(i, (j + 1) % 3))] = Id(i, (j + 2) % 3);
                faces[i] = (face, face.Min, face.Max, i);
                min = Point.Min(min, face.Min);
                max = Point.Max(max, face.Max);
            }
            int axis = (max - min).Longest;
            Array.Sort(faces, (a, b) => a.min[axis].CompareTo(b.min[axis]));
            var marked = new HashSet<int>();
            for (int i = 0; i < faces.Length; ++i)
            for (int j = i + 1; j < faces.Length; ++j)
            {
                ref var a = ref faces[i];
                ref var b = ref faces[j];
                if (a.max[axis] < b.min[axis]) break;
                if (a.max[0] < b.min[0] || a.min[0] > b.max[0] ||
                    a.max[1] < b.min[1] || a.min[1] > b.max[1] ||
                    a.max[2] < b.min[2] || a.min[2] > b.max[2] || Adjacent(a.index, b.index)) continue;
                var line = a.face.Normal.Cross(b.face.Normal);
                if (line.Squared == 0) continue;
                int along = Point.Max(line, line * -1).Longest;
                if (!Cut(a.face, a.index, b.face, along, out var start, out var end) ||
                    !Cut(b.face, b.index, a.face, along, out var low, out var high)) continue;
                // A single common point is contact, not penetration.
                double from = Math.Max(start[along], low[along]), to = Math.Min(end[along], high[along]);
                if (to - from <= 1e-10) continue;
                var hit = start + (end - start) * (((from + to) * .5 - start[along]) / (end[along] - start[along]));
                Mark(a.index, hit);
                Mark(b.index, hit);
            }

            int Ring(int face, int corner) => sections.SectionOf(fit.Triangles[3 * face + corner]);

            bool Adjacent(int a, int b)
            {
                for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    if (Id(a, i) == Id(b, j)) return true;
                return false;
            }

            void Mark(int face, Point hit)
            {
                int section = Ring(face, 0);
                for (int i = 1; i < 3; i++)
                {
                    int candidate = Ring(face, i);
                    if ((hit - fit.Path[candidate]).Squared < (hit - fit.Path[section]).Squared)
                        section = candidate;
                }
                if (marked.Add(section))
                    findings.Add(new CordPathFinding(CordPathIssue.SelfIntersection, section, "Cord passes through itself"));
            }

            // Clip a triangle to the other face's plane. For an on-plane
            // edge, the adjoining face must continue across that plane.
            bool Cut(in Triangle triangle, int face, in Triangle plane, int along, out Point start, out Point end)
            {
                start = end = default;
                int count = 0;
                double epsilon = Math.Sqrt(plane.Normal.Squared) * 1e-10;
                for (int i = 0; i < 3; i++)
                {
                    int next = (i + 1) % 3;
                    var a = triangle.Corner(i);
                    var b = triangle.Corner(next);
                    double first = (a - plane.A).Dot(plane.Normal);
                    double last = (b - plane.A).Dot(plane.Normal);
                    Point point;
                    if (Math.Abs(first) <= epsilon)
                    {
                        if (Math.Abs(last) <= epsilon)
                        {
                            if (!neighbors.TryGetValue((Id(face, next), Id(face, i)), out int opposite)) return false;
                            double before = (triangle.Corner((i + 2) % 3) - plane.A).Dot(plane.Normal);
                            double after = ((Point)fit.Vertices[opposite] - plane.A).Dot(plane.Normal);
                            if (before * after >= 0) return false;
                        }
                        point = a;
                    }
                    else if (Math.Abs(last) > epsilon && first * last < 0)
                        point = a + (b - a) * (first / (first - last));
                    else continue;
                    if (count++ == 0) start = point;
                    else end = point;
                }
                if (start[along] > end[along]) (start, end) = (end, start);
                return count == 2;
            }
        }
    }
}
