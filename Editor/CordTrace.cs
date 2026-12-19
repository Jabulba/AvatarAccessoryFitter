using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    [Serializable]
    internal sealed class CordGeometry
    {
        public Mesh Mesh;
        public Hash128 Signature;
        public Vector3[] Surface = {};
        public Vector3[] Sections = {};
        public float[] Radii = {};
        public bool ClosedTube;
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

        internal static CordGeometry Analyze(Mesh mesh)
        {
            var geometry = new CordGeometry { Mesh = mesh, Signature = Signature(mesh) };
            if (mesh) geometry.Sections = TraceSections(mesh, geometry);
            return geometry;
        }

        // In a long, thin tube the shortest side of each triangle runs around the
        // section. Group those edges, then follow the sections in mesh order.
        static Vector3[] TraceSections(Mesh mesh, CordGeometry geometry)
        {
            using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
            var data = snapshot[0];
            using var vertices = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
            data.GetVertices(vertices);
            var welded = new Dictionary<Vector3, int>();
            var group = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!welded.TryGetValue(vertices[i], out int first))
                    welded.Add(vertices[i], first = i);
                group[i] = first;
            }

            geometry.Surface = welded.Keys.ToArray();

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
            for (int submesh = 0; submesh < data.subMeshCount; ++submesh)
            {
                var sub = data.GetSubMesh(submesh);
                if (sub.topology != MeshTopology.Triangles) continue;
                using var indices = new NativeArray<int>(sub.indexCount, Allocator.Temp);
                data.GetIndices(indices, submesh);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    a = welded[vertices[a]];
                    b = welded[vertices[b]];
                    c = welded[vertices[c]];
                    Connect(a, b);
                    Connect(b, c);
                    Connect(c, a);
                    float ab = (vertices[a] - vertices[b]).sqrMagnitude;
                    float bc = (vertices[b] - vertices[c]).sqrMagnitude;
                    float ca = (vertices[c] - vertices[a]).sqrMagnitude;
                    if (bc < ab && bc <= ca) (a, b, c) = (b, c, a);
                    else if (ca < ab && ca < bc) (a, b, c) = (c, a, b);
                    group[Section(b)] = Section(a);
                    links.Add((a, c));
                }
            }

            // A single closed tube is a connected torus (Euler characteristic zero).
            geometry.ClosedTube = edges.Values.All(n => n == 2) && geometry.Surface.Length - edges.Count + links.Count == 0
                && welded.Values.Select(Root).Distinct().Count() == 1;
            if (!geometry.ClosedTube) return Array.Empty<Vector3>();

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

            var rings = welded.ToLookup(kv => Section(kv.Value), kv => kv.Key);
            var centers = rings.ToDictionary(g => g.Key, g => g.Aggregate(Vector3.zero, (sum, v) => sum + v) / g.Count());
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
            if (order.Count != neighbors.Count || bounds.size.magnitude <= mesh.bounds.extents.magnitude)
                return Array.Empty<Vector3>();
            geometry.Radii = order.Select(i => rings[i].Average(p => Vector3.Distance(p, centers[i]))).ToArray();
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

        internal static Vector3[] ApplyMarks(Vector3[] path, IEnumerable<Vector3> marks, out bool conflict)
        {
            conflict = false;
            var offsets = new SortedDictionary<float, Vector3>();
            float front = 0;
            Vector3 Sample(float t)
            {
                int i = (int)t;
                return Vector3.Lerp(path[i % path.Length], path[(i + 1) % path.Length], t - i);
            }

            // Keep fractional positions along each segment so a nearby guide
            // does not displace the adjacent landmark or a preceding guide.
            foreach (Vector3 point in marks)
            {
                Distance(point, path, out float position);
                // Coordinate conversion can leave a mark a few ulps from a ring.
                if (Mathf.Abs(position - Mathf.Round(position)) < .0001f) position = Mathf.Round(position);
                if (position >= path.Length) position = 0;
                if (offsets.Count == 0) front = position;
                if (position < front) position += path.Length;
                if (offsets.ContainsKey(position))
                {
                    conflict = true;
                    continue;
                }
                offsets.Add(position, point - Sample(position));
            }
            // Interpolate across the seam too, starting at the actual front.
            offsets[front + path.Length] = offsets[front];
            var result = new List<Vector3>();
            float start = front;
            foreach (float end in offsets.Keys)
            {
                if (end == start) continue;
                result.Add(Sample(start) + offsets[start]);
                for (int i = (int)start + 1; i < end; i++)
                    result.Add(path[i % path.Length] + Vector3.Lerp(offsets[start], offsets[end], (i - start) / (end - start)));
                start = end;
            }
            return result.ToArray();
        }

        static float Distance(Vector3 point, Vector3[] polyline) => Distance(point, polyline, out _);

        static float Distance(Vector3 point, Vector3[] polyline, out float position)
        {
            float best = float.PositiveInfinity;
            position = 0;
            for (int i = 0; i < polyline.Length; ++i)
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

        internal static string Check(Vector3[] path, CordGeometry geometry)
        {
            const string repair = "Path leaves the cord. Move the mark or add a guide on the tube.";
            var sections = geometry.Sections;
            if (sections.Length != 0)
            {
                // Compare both directions using the local thickness. A tapered
                // cord can change size while its centerline remains correct.
                for (int i = 0; i < sections.Length; i++)
                    if (Distance(sections[i], path) > geometry.Radii[i] * .5f) return repair;
                foreach (var point in path)
                {
                    float distance = Distance(point, sections, out float t);
                    int i = (int)t;
                    float radius = Mathf.Lerp(geometry.Radii[i % sections.Length],
                        geometry.Radii[(i + 1) % sections.Length], t - i);
                    if (distance > radius * .5f) return repair;
                }
                return null;
            }

            // With no identifiable rings, compare the surface around each
            // manual sample, including coverage of the closing segment.
            if (geometry.Surface.Length == 0) return "Select a mesh with a continuous cord.";
            var widths = new List<float>[path.Length];
            foreach (var point in geometry.Surface)
            {
                float distance = Distance(point, path, out float t);
                int i = Mathf.RoundToInt(t) % path.Length;
                (widths[i] ??= new List<float>()).Add(distance);
            }
            foreach (var local in widths)
            {
                if (local == null) return repair;
                local.Sort();
                float radius = local[local.Count / 2];
                if (radius <= 0 || local[0] < radius * .4f || local[^1] > radius * 2.1f) return repair;
            }
            return null;
        }
    }
}
