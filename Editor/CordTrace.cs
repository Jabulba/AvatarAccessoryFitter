using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    internal static class CordTrace
    {
        // In a long, thin tube the shortest side of each triangle runs around the
        // section. Group those edges, then follow the sections in mesh order.
        internal static Vector3[] Propose(Mesh mesh, out Vector3[] surface, out bool closedTube)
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

            surface = welded.Keys.ToArray();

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
            closedTube = edges.Values.All(n => n == 2) && surface.Length - edges.Count + links.Count == 0
                && welded.Values.Select(Root).Distinct().Count() == 1;
            if (!closedTube) return Array.Empty<Vector3>();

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

            var centers = welded.GroupBy(kv => Section(kv.Value)).ToDictionary(
                g => g.Key, g => g.Aggregate(Vector3.zero, (sum, kv) => sum + kv.Key) / g.Count());
            int start = neighbors.Keys.OrderByDescending(i => centers[i].z).First();
            int previous = start;
            int current = neighbors[start].OrderByDescending(i => centers[i].x).First();
            var path = new List<Vector3> { centers[start] };
            while (current != start)
            {
                path.Add(centers[current]);
                (previous, current) = (current, neighbors[current].First(i => i != previous));
            }
            // On very dense tubing the shortest edges can run along the length
            // instead. Such a trace collapses near the middle of the necklace.
            var bounds = new Bounds(path[0], Vector3.zero);
            foreach (var point in path) bounds.Encapsulate(point);
            return path.Count == neighbors.Count && bounds.size.magnitude > mesh.bounds.extents.magnitude
                ? path.ToArray() : Array.Empty<Vector3>();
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

        internal static Vector3[] ApplyGuides(Vector3[] path, List<Vector3> guides)
        {
            if (guides.Count == 0) return path;
            var offsets = new SortedDictionary<float, Vector3> { [path.Length] = Vector3.zero };
            for (int i = 0; i < 4; i++) offsets[i * path.Length / 4] = Vector3.zero;
            Vector3 Sample(float t)
            {
                int i = (int)t;
                return Vector3.Lerp(path[i % path.Length], path[(i + 1) % path.Length], t - i);
            }

            // Keep fractional positions along each segment so a nearby guide
            // does not displace the adjacent landmark or a preceding guide.
            foreach (Vector3 point in guides)
            {
                Distance(point, path, out float position);
                if (position >= path.Length) position = 0;
                while (offsets.ContainsKey(position)) position = (position + Mathf.Max(.001f, position * 1e-6f)) % path.Length;
                offsets.Add(position, point - Sample(position));
            }
            var result = new List<Vector3>();
            float start = 0;
            foreach (float end in offsets.Keys)
            {
                if (end == start) continue;
                result.Add(Sample(start) + offsets[start]);
                for (int i = (int)start + 1; i < end; i++)
                    result.Add(path[i] + Vector3.Lerp(offsets[start], offsets[end], (i - start) / (end - start)));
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

        internal static string Check(Vector3[] path, Vector3[] sections, Vector3[] surface)
        {
            const string repair = "Path leaves the cord. Move the mark or add a guide on the tube.";
            if (surface.Length == 0) return "Select a mesh with a continuous cord.";
            var radii = surface.Select(point => Distance(point, path)).ToArray();
            Array.Sort(radii);
            float radius = radii[radii.Length / 2];
            if (radius <= 0 || radii[0] < radius * .4f || radii[^1] > radius * 1.6f)
                return repair;
            if (sections.Length != 0)
            {
                if (sections.Any(p => Distance(p, path) > radius * .5f) ||
                    path.Any(p => Distance(p, sections) > radius * .5f))
                    return repair;
            }
            else if (path.Any(p => !surface.Any(v => (p - v).sqrMagnitude < 4 * radius * radius)))
                return repair;
            return null;
        }
    }
}
