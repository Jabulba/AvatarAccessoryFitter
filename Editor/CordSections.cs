using System.Collections.Concurrent;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Each vertex follows a section plane along the path. Length changes
    // move the planes apart without scaling the offsets inside a plane.
    internal sealed class CordSections
    {
        readonly bool open;
        readonly int[] startRim, endRim;
        internal int[] Rim(int index) => !open ? null :
            index == 0 ? startRim : index == path.Length - 1 ? endRim : null;

        readonly Vector3[] path;
        internal readonly Vector3[] SourceVertices;
        internal Vector3[] SourcePath => path;
        readonly Vector3[] tangents;
        readonly (int a, int b, float t)[] positions;
        readonly Vector3[] offsets;
        internal readonly float[] Radii;
        internal int SectionOf(int vertex) => positions[vertex].t > .5f ? positions[vertex].b : positions[vertex].a;

        internal static Vector3 Tangent(Vector3[] curve, int i, bool open = false)
        {
            if (open && i == 0) return (curve[1] - curve[0]).normalized;
            if (open && i == curve.Length - 1) return (curve[^1] - curve[^2]).normalized;
            var previous = curve[(i + curve.Length - 1) % curve.Length];
            var next = curve[(i + 1) % curve.Length];
            return ((curve[i] - previous).normalized + (next - curve[i]).normalized).normalized;
        }

        internal CordSections(Vector3[] path, Vector3[] vertices, Vector3[] sectionCenters, CordGeometry geometry)
        {
            this.path = path;
            SourceVertices = vertices;
            open = geometry.OpenTube;
            startRim = geometry.StartRim;
            endRim = geometry.EndRim;
            tangents = new Vector3[path.Length];
            for (int i = 0; i < path.Length; i++) tangents[i] = Tangent(path, i, open);
            Radii = new float[path.Length];
            positions = new (int, int, float)[vertices.Length];
            offsets = new Vector3[vertices.Length];
            for (int j = 0; j < vertices.Length; j++)
            {
                var point = sectionCenters.Length == 0 ? vertices[j] : sectionCenters[j];
                int i = Polyline.Nearest(path, point);
                // Manual traces need not coincide with mesh rings. Interpolate
                // between the bracketing planes using signed axial distances.
                float d = Vector3.Dot(point - path[i], tangents[i]);
                int next = (i + (d > 0 ? 1 : -1) + path.Length) % path.Length;
                if (open && Mathf.Abs(next - i) > 1) next = i;
                float e = Vector3.Dot(point - path[next], tangents[next]);
                float t = d * e < 0 ? d / (d - e) : 0;
                positions[j] = (i, next, t);
                offsets[j] = vertices[j] - Vector3.Lerp(path[i], path[next], t);
                Radii[i] = Mathf.Max(Radii[i], offsets[j].magnitude);
            }
            // Extra guides and interpolated marks can fall between mesh rings.
            int first = System.Array.FindIndex(Radii, r => r > 0);
            if (first < 0) return;
            int last = first;
            for (int i = first + 1; i <= first + path.Length; i++)
            {
                float radius = Radii[i % path.Length];
                if (radius == 0) continue;
                for (int j = last + 1; j < i; j++)
                    Radii[j % path.Length] = Mathf.Lerp(Radii[last % path.Length], radius, (float)(j - last) / (i - last));
                last = i;
            }
        }

        public Vector3[] Bend(Vector3[] target, out Quaternion[] vertexTurns, Quaternion? endTurn, Quaternion facing)
        {
            var turns = new Quaternion[path.Length];
            for (int i = 0; i < path.Length; i++)
                turns[i] = Quaternion.FromToRotation(facing * tangents[i], Tangent(target, i, open)) * facing;
            if (endTurn.HasValue) turns[0] = turns[^1] = endTurn.Value;
            var turned = vertexTurns = new Quaternion[positions.Length];
            var vertices = new Vector3[positions.Length];
            Parallel.ForEach(Partitioner.Create(0, vertices.Length), range =>
            {
                for (int j = range.Item1; j < range.Item2; j++)
                {
                    var (a, b, t) = positions[j];
                    turned[j] = Quaternion.Slerp(turns[a], turns[b], t);
                    vertices[j] = Vector3.Lerp(target[a], target[b], t) + turned[j] * offsets[j];
                }
            });
            return vertices;
        }
    }
}
