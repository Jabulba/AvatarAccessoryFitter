using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    internal enum CordTopology { Unsupported, Loop, TwoEnds }

    [Serializable]
    internal sealed class CordGeometry
    {
        public Mesh Mesh;
        public Vector3[] Surface = {};
        public int[] Triangles = {};
        public Vector3[] Sections = {};
        public Vector3[] SectionCentersByVertex = {};
        public CordTopology Topology;
        public bool ClosedTube => Topology == CordTopology.Loop;
        public bool OpenTube => Topology == CordTopology.TwoEnds;
        public Vector3 Start, End;
        public int[] StartRim = {}, EndRim = {};
        public float StartDiameter, EndDiameter;
        public bool Tube => ClosedTube || OpenTube;
    }

    internal static class CordTrace
    {
        internal static Hash128 Signature(Mesh mesh)
        {
            if (!mesh) return default;
            using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
            var data = snapshot[0];
            using var positions = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
            data.GetVertices(positions);
            var signature = Hash128.Compute(positions);
            for (int i = 0; i < data.subMeshCount; ++i)
            {
                var sub = data.GetSubMesh(i);
                if (sub.topology != MeshTopology.Triangles) continue;
                using var indices = new NativeArray<int>(sub.indexCount, Allocator.Temp);
                data.GetIndices(indices, i);
                signature.Append(indices);
            }
            return signature;
        }

        internal static CordGeometry Analyze(Mesh mesh, NecklacePiece piece)
        {
            var geometry = new CordGeometry { Mesh = mesh };
            if (mesh) geometry.Sections = TraceSections(piece, geometry);
            return geometry;
        }

        // A manual path gives us the longitudinal direction even on a
        // dense tube whose shortest edges run along it. Retry the same
        // connectivity checks with the most transverse edge of each face.
        internal static Vector3[] ManualSectionCenters(NecklacePiece piece, Vector3[] path)
        {
            var trace = new CordGeometry();
            TraceSections(piece, trace, path);
            return trace.SectionCentersByVertex;
        }

        static Vector3[] TraceSections(NecklacePiece piece, CordGeometry geometry, Vector3[] marked = null)
        {
            var vertices = piece.Vertices.ToArray();
            var welded = new Dictionary<Vector3, int>();
            var group = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!welded.TryGetValue(vertices[i], out int first))
                    welded.Add(vertices[i], first = i);
                group[i] = first;
            }

            geometry.Surface = vertices;
            var triangles = new List<int>();

            int Section(int i)
            {
                while (group[i] != i) i = group[i];
                return i;
            }

            // Test connectivity on the welded surface, independently of whether
            // the proposal succeeds. Manual marks cannot repair a branched mesh.
            var edges = new Dictionary<(int, int), int>();
            var component = (int[])group.Clone();
            int Root(int i)
            {
                while (component[i] != i) i = component[i] = component[component[i]];
                return i;
            }
            void Connect(int u, int v)
            {
                var edge = u < v ? (u, v) : (v, u);
                edges.TryGetValue(edge, out int count);
                edges[edge] = count + 1;
                component[Root(u)] = Root(v);
            }
            var links = new List<(int, int)>();
            var indices = piece.Triangles;
            for (int i = 0; i < indices.Count; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                a = welded[vertices[a]];
                b = welded[vertices[b]];
                c = welded[vertices[c]];
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
                Connect(a, b);
                Connect(b, c);
                Connect(c, a);
                Vector3 tangent = default;
                if (marked != null)
                {
                    Distance((vertices[a] + vertices[b] + vertices[c]) / 3, marked, out float t, false);
                    int span = (int)t % marked.Length;
                    tangent = (marked[(span + 1) % marked.Length] - marked[span]).normalized;
                }
                float Score(Vector3 edge) => marked == null ? edge.sqrMagnitude :
                    Mathf.Abs(Vector3.Dot(tangent, edge.normalized));
                float ab = Score(vertices[a] - vertices[b]);
                float bc = Score(vertices[b] - vertices[c]);
                float ca = Score(vertices[c] - vertices[a]);
                if (bc < ab && bc <= ca) (a, b, c) = (b, c, a);
                else if (ca < ab && ca < bc) (a, b, c) = (c, a, b);
                group[Section(b)] = Section(a);
                links.Add((a, c));
            }

            geometry.Triangles = triangles.ToArray();
            if (edges.Values.Any(n => n > 2) || welded.Values.Select(Root).Distinct().Count() != 1)
                return Array.Empty<Vector3>();
            int euler = welded.Count - edges.Count + links.Count;
            bool boundary = edges.Values.Contains(1);
            if (euler == 2 && !boundary) return TubeEnds.Trace(geometry, true);
            if (euler != 0) return Array.Empty<Vector3>();
            if (boundary) return TubeEnds.Trace(geometry, false);
            geometry.Topology = CordTopology.Loop;

            var neighbors = new Dictionary<int, HashSet<int>>();
            foreach (var (a, b) in links)
            {
                int u = Section(a), v = Section(b);
                if (u == v) return Array.Empty<Vector3>();
                if (!neighbors.ContainsKey(u)) neighbors[u] = new HashSet<int>();
                if (!neighbors.ContainsKey(v)) neighbors[v] = new HashSet<int>();
                neighbors[u].Add(v);
                neighbors[v].Add(u);
            }
            if (neighbors.Count < 4 || neighbors.Values.Any(n => n.Count != 2))
                return Array.Empty<Vector3>();

            // Integrate along the actual contour. Subdividing one edge into
            // many short edges should not attract the center toward that side.
            var moments = new Dictionary<int, (Vector3 sum, float length)>();
            foreach (var (u, v) in edges.Keys)
            {
                int ring = Section(u);
                if (ring != Section(v)) continue;
                float length = Vector3.Distance(vertices[u], vertices[v]);
                moments.TryGetValue(ring, out var moment);
                moments[ring] = (moment.sum + (vertices[u] + vertices[v]) * (.5f * length),
                    moment.length + length);
            }
            if (neighbors.Keys.Any(i => !moments.ContainsKey(i) || moments[i].length <= 0))
                return Array.Empty<Vector3>();
            var centers = moments.ToDictionary(entry => entry.Key, entry => entry.Value.sum / entry.Value.length);
            int start = neighbors.Keys.OrderByDescending(i => centers[i].z).First();
            int previous = start;
            int current = neighbors[start].OrderByDescending(i => centers[i].x).First();
            var order = new List<int> { start };
            while (current != start)
            {
                order.Add(current);
                (previous, current) = (current, neighbors[current].First(i => i != previous));
            }
            // On very dense tubing the shortest edges can run along the length
            // instead. Such a trace collapses near the middle of the necklace.
            var path = order.Select(i => centers[i]).ToArray();
            var bounds = new Bounds(path[0], Vector3.zero);
            foreach (var point in path) bounds.Encapsulate(point);
            if (order.Count != neighbors.Count || bounds.size.magnitude <= piece.Bounds.extents.magnitude)
                return Array.Empty<Vector3>();
            // A traced cross-section turns as one unit even if a blend
            // shape or nonuniform scale tilted its plane.
            geometry.SectionCentersByVertex = Enumerable.Range(0, vertices.Length)
                .Select(i => centers[Section(i)]).ToArray();
            return path;
        }

        // Each quadrant spans the two marked radii, allowing an elliptical loop.
        internal static Vector3[] Interpolate(Vector3[] marks)
        {
            const int samples = 32;
            var path = new Vector3[4 * samples];
            var center = (marks[0] + marks[1] + marks[2] + marks[3]) / 4;
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = marks[i] - center, b = marks[(i + 1) % 4] - center;
                for (int j = 0; j < samples; j++)
                {
                    float t = Mathf.PI * .5f * j / samples;
                    path[i * samples + j] = center + a * Mathf.Cos(t) + b * Mathf.Sin(t);
                }
            }
            return path;
        }

        internal static Vector3[] ApplyMarks(Vector3[] path, IEnumerable<Vector3> marks, bool traced, out bool conflict, bool open)
        {
            conflict = false;
            var offsets = new SortedDictionary<float, Vector3>();
            var projections = new List<(Vector3 point, float position, int ring)>();
            var nearby = new int[path.Length];
            float front = 0;
            Vector3 Sample(float t)
            {
                int i = (int)t;
                return Vector3.Lerp(path[i % path.Length], path[(i + 1) % path.Length], t - i);
            }

            // Project all marks before snapping. A correction across a traced
            // ring may project slightly along a neighboring edge. Only replace
            // that ring if no other mark shares its neighborhood.
            foreach (Vector3 point in marks)
            {
                Distance(point, path, out float position, open);
                int nearest = Mathf.RoundToInt(position);
                int ring = nearest % path.Length;
                float separation = Mathf.Abs(position - nearest);
                if (separation < .0001f) position = ring; // Transform roundoff at a ring.
                if (traced && separation < .01f) nearby[ring]++;
                else ring = -1;
                projections.Add((point, position, ring));
            }
            foreach (var (point, projection, ring) in projections)
            {
                float position = ring >= 0 && nearby[ring] == 1 ? ring : projection;
                if (!open && offsets.Count == 0) front = position;
                if (position < front) position += path.Length;
                if (!offsets.TryAdd(position, point - Sample(position))) conflict = true;
            }
            // Interpolate across the seam too, starting at the actual front.
            if (open)
            {
                offsets.TryAdd(0, Vector3.zero);
                offsets.TryAdd(path.Length - 1, Vector3.zero);
                if (offsets[0] != Vector3.zero || offsets[path.Length - 1] != Vector3.zero) conflict = true;
            }
            else offsets[front + path.Length] = offsets[front];
            var result = new List<Vector3>();
            float start = front;
            foreach (float end in offsets.Keys)
            {
                if (end == start) continue;
                result.Add(Sample(start) + offsets[start]);
                for (int i = (int)start + 1; i < end; i++)
                    result.Add(traced ? path[i % path.Length] : path[i % path.Length] +
                        Vector3.Lerp(offsets[start], offsets[end], (i - start) / (end - start)));
                start = end;
            }
            if (open) result.Add(path[^1]);
            return result.ToArray();
        }

        // The four manual landmarks outline a circuit. Keep its long arc
        // between the measured ends, omitting the gap at the connector.
        internal static Vector3[] TrimToEnds(Vector3[] circuit, CordGeometry geometry)
        {
            Distance(geometry.Start, circuit, out float start, false);
            Distance(geometry.End, circuit, out float end, false);
            if (end < start) end += circuit.Length;
            bool reverse = end - start < circuit.Length / 2f;
            if (reverse) (start, end) = (end, start + circuit.Length);
            var path = new List<Vector3> { reverse ? geometry.End : geometry.Start };
            for (int i = Mathf.FloorToInt(start + .0001f) + 1; i < end - .0001f; ++i)
                path.Add(circuit[i % circuit.Length]);
            path.Add(reverse ? geometry.Start : geometry.End);
            if (reverse) path.Reverse();
            return path.ToArray();
        }

        // Store just the two rings bracketing each mark, identified by
        // vertex so a new pose may change the starting ring of the trace.
        [Serializable]
        internal struct MarkAnchor
        {
            [SerializeField] int a, b;
            [SerializeField] float fraction;
            [SerializeField] Vector3 center;
            [SerializeField] bool onSurface;

            internal MarkAnchor(Vector3 point, CordGeometry pose)
            {
                var sections = pose.Sections;
                onSurface = sections.Length == 0;
                if (onSurface)
                {
                    // A manually traced tube may have no measurable rings.
                    // Follow the nearest authored vertex, retaining the offset.
                    a = b = 0;
                    for (int i = 1; i < pose.Surface.Length; i++)
                        if ((point - pose.Surface[i]).sqrMagnitude < (point - pose.Surface[a]).sqrMagnitude) a = b = i;
                    center = pose.Surface[a];
                    fraction = 0;
                    return;
                }
                Distance(point, sections, out float position, pose.OpenTube);
                int start = (int)position;
                fraction = position - start;
                var first = sections[start % sections.Length];
                var last = sections[(start + 1) % sections.Length];
                a = Array.IndexOf(pose.SectionCentersByVertex, first);
                b = Array.IndexOf(pose.SectionCentersByVertex, last);
                center = Vector3.Lerp(first, last, fraction);
            }

            internal Vector3 Follow(Vector3 point, CordGeometry pose)
            {
                var positions = onSurface ? pose.Surface : pose.SectionCentersByVertex;
                if (a < 0 || b < 0 || a >= positions.Length || b >= positions.Length) return point;
                return point + (Vector3.Lerp(positions[a], positions[b], fraction) - center);
            }
        }

        static float Distance(Vector3 point, Vector3[] polyline, out float position, bool open)
        {
            float best = float.PositiveInfinity;
            position = 0;
            for (int i = 0; i < polyline.Length - (open ? 1 : 0); ++i)
            {
                var a = polyline[i];
                var ab = polyline[(i + 1) % polyline.Length] - a;
                float t = ab.sqrMagnitude > 0 ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab.sqrMagnitude) : 0;
                float distance = (point - a - t * ab).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                position = i + t;
            }
            return Mathf.Sqrt(best);
        }

        // The oriented solid angle of a closed mesh is ±4π inside, zero
        // outside. Work from the triangles, independently of the proposal.
        internal static bool Inside(Vector3 point, IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles)
        {
            double angle = 0;
            for (int i = 0; i < triangles.Count; i += 3)
            {
                var a = vertices[triangles[i]] - point;
                var b = vertices[triangles[i + 1]] - point;
                var c = vertices[triangles[i + 2]] - point;
                double x = a.magnitude, y = b.magnitude, z = c.magnitude;
                angle += 2 * Math.Atan2(Vector3.Dot(a, Vector3.Cross(b, c)),
                    x * y * z + Vector3.Dot(a, b) * z + Vector3.Dot(b, c) * x + Vector3.Dot(c, a) * y);
            }
            return Math.Abs(angle) > 2 * Math.PI;
        }

        internal static string Check(Vector3[] path, CordGeometry geometry, out Vector3 problemPoint)
        {
            problemPoint = path[0];
            const string repair = "Path leaves the cord. Move the mark or add a guide at the highlighted spot.";
            if (!geometry.OpenTube && !Inside(path[0], geometry.Surface, geometry.Triangles)) return repair;
            // A continuous path starting inside stays there if no span
            // crosses a triangle. This includes the closing span.
            var diameters = new float[path.Length];
            for (int i = 0; i < path.Length; ++i)
            {
                Vector3 point = path[i], next = path[(i + 1) % path.Length];
                if (geometry.OpenTube && i == path.Length - 1)
                {
                    diameters[i] = geometry.EndDiameter;
                    break;
                }
                problemPoint = point;
                if (Hits(point, next - point, geometry, out float distance, out _) && distance <= 1)
                {
                    problemPoint = Vector3.Lerp(point, next, distance);
                    return repair;
                }

                if (geometry.OpenTube && i == 0)
                {
                    diameters[i] = geometry.StartDiameter;
                    continue;
                }
                // Compare opposing wall distances on two axes perpendicular
                // to the path. Use the original surface even for a traced path.
                var previous = path[(i + path.Length - 1) % path.Length];
                // Bisect the incident directions. Subdividing one span must
                // not turn the section plane toward the longer span.
                var incoming = point - previous;
                var outgoing = next - point;
                if (incoming.sqrMagnitude == 0 || outgoing.sqrMagnitude == 0) return repair;
                var tangent = (incoming / incoming.magnitude + outgoing / outgoing.magnitude).normalized;
                var across = Vector3.Cross(tangent, Mathf.Abs(tangent.y) < .9f ? Vector3.up : Vector3.forward).normalized;
                if (!Centered(point, across, geometry, out float width) ||
                    !Centered(point, Vector3.Cross(tangent, across), geometry, out float height))
                    return repair;
                diameters[i] = Mathf.Max(width, height);
            }

            // The inverse check catches a small closed path that stays inside
            // one section. Every part of the tube must have a nearby path span.
            foreach (var vertex in geometry.Surface)
            {
                float gap = Distance(vertex, path, out float t, geometry.OpenTube);
                int i = (int)t;
                float diameter = Mathf.Lerp(diameters[i % path.Length], diameters[(i + 1) % path.Length], t - i);
                if (gap > diameter)
                {
                    problemPoint = vertex;
                    return "Path misses part of the tube. Mark the whole cord once, adding a guide where needed.";
                }
            }
            return null;
        }

        static bool Centered(Vector3 point, Vector3 axis, CordGeometry geometry, out float diameter)
        {
            Hits(point, axis, geometry, out float a, out float b);
            diameter = a + b;
            if (float.IsInfinity(diameter)) return false;
            // The middle half of the local diameter has at most a 3:1 ratio.
            return Mathf.Max(a, b) <= 3 * Mathf.Min(a, b);
        }

        // Intersect a line in both directions. The signed parameter is in
        // units of the direction vector, so a span ends at parameter one.
        static bool Hits(Vector3 origin, Vector3 direction, CordGeometry geometry,
            out float forward, out float backward)
        {
            return Hits(origin, direction, geometry.Surface, geometry.Triangles, out forward, out backward);
        }

        internal static bool Hits(Vector3 origin, Vector3 direction, Vector3[] vertices, int[] indices,
            out float forward, out float backward)
        {
            forward = backward = float.PositiveInfinity;
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = vertices[indices[i]];
                var ab = vertices[indices[i + 1]] - a;
                var ac = vertices[indices[i + 2]] - a;
                var normal = Vector3.Cross(direction, ac);
                float determinant = Vector3.Dot(ab, normal);
                if (determinant == 0) continue;
                var offset = origin - a;
                float u = Vector3.Dot(offset, normal) / determinant;
                if (u < -1e-5f || u > 1.00001f) continue;
                var second = Vector3.Cross(offset, ab);
                float v = Vector3.Dot(direction, second) / determinant;
                if (v < -1e-5f || u + v > 1.00001f) continue;
                float t = Vector3.Dot(ac, second) / determinant;
                if (t >= 0) forward = Mathf.Min(t, forward);
                else backward = Mathf.Min(-t, backward);
            }
            return !float.IsInfinity(forward);
        }
    }
}
