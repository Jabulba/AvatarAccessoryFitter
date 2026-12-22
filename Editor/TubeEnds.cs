using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Open rims identify the ends independently of the sampling density.
    // For capped tubes, find the rims on the side surface only.
    internal static class TubeEnds
    {
        internal static Vector3[] Trace(CordGeometry geometry, bool capped)
        {
            var vertices = geometry.Surface;
            var faces = geometry.Triangles;
            if (capped)
            {
                faces = RemoveCaps(vertices, faces);
                if (faces.Length == 0) return System.Array.Empty<Vector3>();
            }

            var edges = new Dictionary<(int, int), int>();
            var neighbors = new Dictionary<int, HashSet<int>>();
            foreach (int i in faces) neighbors.TryAdd(i, new HashSet<int>());
            for (int i = 0; i < faces.Length; i++)
            {
                int a = faces[i], b = faces[i % 3 == 2 ? i - 2 : i + 1];
                var edge = a < b ? (a, b) : (b, a);
                edges.TryGetValue(edge, out int count);
                edges[edge] = count + 1;
                neighbors[a].Add(b);
                neighbors[b].Add(a);
            }
            var boundary = edges.Where(pair => pair.Value == 1).Select(pair => pair.Key).ToList();
            var rims = new List<HashSet<int>>();
            var contours = new List<int[]>();
            while (boundary.Count != 0)
            {
                var rim = new HashSet<int>();
                var contour = new List<int>();
                int start = boundary[0].Item1, current = start;
                do
                {
                    if (!rim.Add(current)) return System.Array.Empty<Vector3>();
                    contour.Add(current);
                    int i = boundary.FindIndex(edge => edge.Item1 == current || edge.Item2 == current);
                    if (i < 0) return System.Array.Empty<Vector3>();
                    var (a, b) = boundary[i];
                    current = a == current ? b : a;
                    boundary.RemoveAt(i);
                } while (current != start);
                if (rim.Count < 3 || rims.Any(set => set.Overlaps(rim))) return System.Array.Empty<Vector3>();
                rims.Add(rim);
                contours.Add(contour.ToArray());
            }
            if (rims.Count != 2) return System.Array.Empty<Vector3>();

            bool Center(HashSet<int> ring, out Vector3 center)
            {
                center = default;
                Vector3 moment = Vector3.zero;
                float perimeter = 0;
                foreach (int u in ring)
                {
                    if (neighbors[u].Count(ring.Contains) != 2) return false;
                    foreach (int v in neighbors[u].Where(v => v > u && ring.Contains(v)))
                    {
                        float length = Vector3.Distance(vertices[u], vertices[v]);
                        perimeter += length;
                        moment += (vertices[u] + vertices[v]) * (.5f * length);
                    }
                }
                if (perimeter == 0) return false;
                center = moment / perimeter;
                return true;
            }

            if (!Center(rims[0], out var first) || !Center(rims[1], out var last))
                return System.Array.Empty<Vector3>();
            if (first.x < last.x)
            {
                (first, last) = (last, first);
                rims.Reverse();
                contours.Reverse();
            }
            geometry.StartRim = contours[0];
            geometry.EndRim = contours[1];
            geometry.Start = first;
            geometry.End = last;
            geometry.StartDiameter = 2 * rims[0].Max(i => Vector3.Distance(vertices[i], first));
            geometry.EndDiameter = 2 * rims[1].Max(i => Vector3.Distance(vertices[i], last));
            geometry.Topology = CordTopology.TwoEnds;
            geometry.Triangles = faces;

            // Walking one edge at a time from a whole rim follows transverse
            // sections, even when the shortest edges point along the tube.
            var samples = new List<Vector3>();
            var sections = new Dictionary<Vector3, Vector3>();
            var visited = new HashSet<int>();
            var ring = rims[0];
            while (ring.Count != 0)
            {
                if (!Center(ring, out var point)) return System.Array.Empty<Vector3>();
                samples.Add(point);
                foreach (int index in ring) sections[vertices[index]] = point;
                visited.UnionWith(ring);
                if (ring.SetEquals(rims[1])) break;
                ring = ring.SelectMany(i => neighbors[i]).Where(i => !visited.Contains(i)).ToHashSet();
            }
            if (!ring.SetEquals(rims[1]) || samples.Count < 4 || visited.Count != neighbors.Count)
                return System.Array.Empty<Vector3>();

            // Preserve the section for seam duplicates, including on flat caps.
            geometry.SectionCentersByVertex = vertices.Select(p => sections.TryGetValue(p, out var center)
                ? center : (p - first).sqrMagnitude < (p - last).sqrMagnitude ? first : last).ToArray();
            return samples.ToArray();
        }

        static int[] RemoveCaps(Vector3[] vertices, int[] faces)
        {
            // A triangulated flat end disk forms one coplanar patch.
            var patches = Enumerable.Range(0, faces.Length / 3).ToArray();
            int Root(int i)
            {
                while (patches[i] != i) i = patches[i] = patches[patches[i]];
                return i;
            }
            var normals = new Vector3[patches.Length];
            var adjacent = new Dictionary<(int, int), int>();
            var sideFaces = new HashSet<int>();
            for (int f = 0; f < patches.Length; f++)
            {
                int j = f * 3;
                var a = vertices[faces[j]];
                var normal = Vector3.Cross(vertices[faces[j + 1]] - a, vertices[faces[j + 2]] - a);
                if (normal.magnitude == 0) return System.Array.Empty<int>();
                normals[f] = normal / normal.magnitude;
                for (int i = 0; i < 3; i++)
                {
                    int u = faces[j + i], v = faces[j + (i + 1) % 3];
                    var edge = u < v ? (u, v) : (v, u);
                    if (adjacent.TryGetValue(edge, out int other))
                    {
                        float alignment = Mathf.Abs(Vector3.Dot(normals[other], normals[f]));
                        if (alignment > .999999f) patches[Root(f)] = Root(other);
                        else if (alignment * alignment > .5f)
                        {
                            // A shallow bend (under 45°) continues a side wall.
                            // At a flat cap the wall turns across the tube along
                            // the entire rim, even for a single triangular face.
                            sideFaces.Add(f);
                            sideFaces.Add(other);
                        }
                    }
                    adjacent[edge] = f;
                }
            }
            // Flat side panels can continue along the entire tube. Prefer
            // local patches, then require a full sequence of rings between them.
            float Span(IEnumerable<int> patch)
            {
                var box = new Bounds(vertices[faces[3 * patch.First()]], Vector3.zero);
                foreach (int f in patch)
                    for (int j = 0; j < 3; j++) box.Encapsulate(vertices[faces[3 * f + j]]);
                return box.size.sqrMagnitude;
            }
            var disks = Enumerable.Range(0, patches.Length).GroupBy(Root)
                .Where(g => !g.Any(sideFaces.Contains)).OrderBy(Span).Take(2).ToArray();
            if (disks.Length != 2) return System.Array.Empty<int>();
            var caps = disks.SelectMany(g => g).ToHashSet();
            return faces.Where((_, i) => !caps.Contains(i / 3)).ToArray();
        }
    }
}
