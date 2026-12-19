using System.Collections.Generic;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    internal sealed class CordClearanceSection
    {
        internal readonly struct Edge
        {
            internal readonly Vector3 Start, End, FaceNormal;
            internal Edge(Vector3 start, Vector3 end, Vector3 faceNormal) =>
                (Start, End, FaceNormal) = (start, end, faceNormal);
        }

        internal readonly int Index;
        internal readonly Vector3 Origin, Normal;
        internal readonly ClearanceReading? Reading;
        internal readonly List<Edge> Cord = new();
        internal readonly List<Edge> Surface = new();

        internal CordClearanceSection(CordFitPreview fit, FittingSurfacePreview surface, int index, float radius, bool minimum)
        {
            Index = index;
            int count = fit.Path.Count;
            var center = fit.Path[index];
            var previous = fit.Path[(index + count - 1) % count];
            var next = fit.Path[(index + 1) % count];
            var tangent = ((center - previous).normalized + (next - center).normalized).normalized;
            if (tangent == Vector3.zero) tangent = (next - center).normalized;
            if (tangent == Vector3.zero) tangent = Vector3.right;
            Origin = minimum ? fit.Clearance.OutsidePoint : center;
            Normal = minimum ? ThroughWitness(tangent, fit.Clearance) : tangent;

            // An infinite plane may also cut the far side of the loop. Keep
            // the cord outline local to the inspected center or witness.
            float extent = Mathf.Max(4 * radius, .002f);
            for (int i = 0; i < fit.Triangles.Count; i += 3)
                Cut(fit.Vertices[fit.Triangles[i]], fit.Vertices[fit.Triangles[i + 1]],
                    fit.Vertices[fit.Triangles[i + 2]], Vector3.zero, Cord);
            Cord.RemoveAll(edge => ((edge.Start + edge.End) * .5f - Origin).sqrMagnitude > extent * extent);

            var exposed = fit.ExposedTriangles;
            if (minimum) Reading = fit.Clearance;
            else if (Cord.Count > 0)
            {
                // A degenerate triangle measures the entire intersected
                // edge with the same signed-distance rules as a cord face.
                var vertices = new Vector3[2 * Cord.Count];
                var triangles = new int[3 * Cord.Count];
                for (int i = 0; i < Cord.Count; i++)
                {
                    vertices[2 * i] = Cord[i].Start;
                    vertices[2 * i + 1] = Cord[i].End;
                    triangles[3 * i] = 2 * i;
                    triangles[3 * i + 1] = triangles[3 * i + 2] = 2 * i + 1;
                }
                Reading = surface.ClearanceIndex.Measure(vertices, triangles, fit.RequestedClearanceMm, out _);
                exposed = surface.ClearanceIndex.ExposedTriangles;
            }
            foreach (var face in exposed)
                Cut(face.A, face.B, face.C, face.Normal, Surface);
        }

        static Vector3 ThroughWitness(Vector3 tangent, ClearanceReading reading)
        {
            var across = reading.OutsidePoint - reading.SurfacePoint;
            if (across.sqrMagnitude == 0) across = reading.SurfaceNormal;
            // Normalize in millimetres so very small but nonzero gaps still
            // give a stable direction for the cut.
            var axis = (across * 1000).normalized;
            var normal = Vector3.ProjectOnPlane(tangent, axis).normalized;
            if (normal != Vector3.zero) return normal;
            normal = Vector3.Cross(axis, Vector3.up).normalized;
            return normal != Vector3.zero ? normal : Vector3.right;
        }

        void Cut(Vector3 a, Vector3 b, Vector3 c, Vector3 faceNormal, List<Edge> edges)
        {
            float da = Vector3.Dot(a - Origin, Normal);
            float db = Vector3.Dot(b - Origin, Normal);
            float dc = Vector3.Dot(c - Origin, Normal);
            if (da == 0 && db == 0 && dc == 0)
            {
                edges.Add(new Edge(a, b, faceNormal));
                edges.Add(new Edge(b, c, faceNormal));
                edges.Add(new Edge(c, a, faceNormal));
                return;
            }

            Vector3 first = default, last = default;
            int points = 0;
            AddEdge(a, b, da, db);
            AddEdge(b, c, db, dc);
            AddEdge(c, a, dc, da);
            if (points != 0) edges.Add(new Edge(first, last, faceNormal));

            void AddEdge(Vector3 start, Vector3 end, float from, float to)
            {
                if (from != 0 && (to == 0 || (from > 0) == (to > 0))) return;
                var point = from == 0 ? start : Vector3.LerpUnclamped(start, end, from / (from - to));
                if (points++ == 0) first = point;
                last = point;
            }
        }
    }
}
