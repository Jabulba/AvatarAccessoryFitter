using System;
using System.Collections.Generic;
using Point = Jabulba.AvatarAccessoryFitter.ClearanceSurface.Point;
using Triangle = Jabulba.AvatarAccessoryFitter.ClearanceSurface.Triangle;

namespace Jabulba.AvatarAccessoryFitter
{
    internal static class CordCrossings
    {
        // Sweep the fitted faces along the widest world axis. Ring membership
        // survives UV seams, where two vertex indices can share one position.
        internal static void Find(CordSections sections, CordFitPreview fit, List<CordPathFinding> findings)
        {
            var faces = new (Triangle face, Point min, Point max, int index)[fit.Triangles.Count / 3];
            Point min = fit.Vertices[0], max = min;
            for (int i = 0; i < faces.Length; ++i)
            {
                var face = new Triangle(fit.Vertices[fit.Triangles[3 * i]], fit.Vertices[fit.Triangles[3 * i + 1]],
                    fit.Vertices[fit.Triangles[3 * i + 2]]);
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
                if (!Pierces(a.face, b.face, out var hit) && !Pierces(b.face, a.face, out hit)) continue;
                Mark(a.index, hit);
                Mark(b.index, hit);
            }

            int Ring(int face, int corner) => sections.SectionOf(fit.Triangles[3 * face + corner]);

            bool Adjacent(int a, int b)
            {
                for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    if (Ring(a, i) == Ring(b, j)) return true;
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
        }

        // Require an actual crossing of a face, excluding tangential contact.
        static bool Pierces(in Triangle edges, in Triangle face, out Point hit)
        {
            for (int i = 0; i < 3; i++)
            {
                var a = edges.Corner(i);
                var b = edges.Corner((i + 1) % 3);
                double first = (a - face.A).Dot(face.Normal);
                double last = (b - face.A).Dot(face.Normal);
                if (first * last >= 0) continue;
                hit = a + (b - a) * (first / (first - last));
                if (face.ContainsProjection(hit)) return true;
            }
            hit = default;
            return false;
        }
    }
}
