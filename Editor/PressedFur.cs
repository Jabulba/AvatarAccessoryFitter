using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Fur that covers a fitted necklace, and how far each point of it has to move to end up under the necklace.</summary>
    internal sealed class PressedFur
    {
        /// <summary>One mesh with fur. Only the faces that may move are listed.</summary>
        internal sealed class Coat
        {
            internal SkinnedMeshRenderer Skin;
            internal Vector3[] Points;
            internal (int A, int B, int C)[] Faces;
            /// <summary>World-space moves by vertex.</summary>
            internal readonly Dictionary<int, Vector3> Moves = new();
        }

        // All as shares of the shoulder width. Fur that would have to move farther than this is a mane or a ruff. Pressing it tears it open.
        const float Most = .1f;
        // Whatever is farther above the necklace than this, such as an arm or the chin, has nothing to do with it.
        const float Reach = .2f;
        // Where the body bulges, a flat piece of fur only gets under the necklace if its ends go a little into the body.
        const float Into = .02f;
        const float Step = .004f, Cell = .02f, Margin = .003f;

        internal readonly List<Coat> Coats = new();
        // Where fur still lies over the necklace, as small cells on its back.
        readonly HashSet<Vector3Int> left = new();
        readonly float grid;
        /// <summary>Some of the fur stays as it is, because it is too thick.</summary>
        internal bool TooThick => left.Count > 0;

        /// <summary>Fur stays over the necklace around this point on its back.</summary>
        internal bool Stays(Vector3 point)
        {
            var place = Vector3Int.FloorToInt(point / grid);
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
                if (left.Contains(place + new Vector3Int(x, y, z))) return true;
            return false;
        }

        /// <summary>A face over the necklace: a place on it, and how far that has to move.</summary>
        readonly struct Cover
        {
            internal readonly int Face;
            internal readonly Vector3 Weights;
            internal readonly float Need;
            internal Cover(int face, Vector3 weights, float need) => (Face, Weights, Need) = (face, weights, need);
        }

        /// <param name="outward">Which way is away from the body at a point.</param>
        /// <param name="room">How far fur can be pressed here before it reaches the body, or 0 to leave it alone.</param>
        internal PressedFur(CordFitPreview fit, IEnumerable<Coat> coats, float shoulders, Func<Vector3, Vector3> outward, Func<Vector3, float> room)
        {
            float most = shoulders * Most;
            grid = shoulders * Cell * .5f;
            Necklace necklace = null;
            foreach (var coat in coats)
            {
                if (coat.Faces.Length == 0) continue;
                necklace ??= new Necklace(fit, shoulders * Cell, shoulders * Reach, outward);
                var shaded = new bool[coat.Faces.Length];
                Parallel.ForEach(Partitioner.Create(0, shaded.Length), range =>
                {
                    for (int i = range.Item1; i < range.Item2; i++)
                    {
                        var (a, b, c) = coat.Faces[i];
                        shaded[i] = necklace.Shades(coat.Points[a], coat.Points[b], coat.Points[c]);
                    }
                });
                var near = coat.Faces.Where((_, i) => shaded[i]).ToArray();
                if (near.Length == 0) continue;

                // The vertices of these faces. Where the texture has a seam, several share a place and have to stay together.
                var vertices = new List<int>();
                var numbers = new Dictionary<int, int>();
                var same = new Dictionary<Vector3, int>();
                var twins = new List<int>();
                int Number(int vertex)
                {
                    if (numbers.TryGetValue(vertex, out int known)) return known;
                    known = numbers[vertex] = vertices.Count;
                    vertices.Add(vertex);
                    if (!same.TryGetValue(coat.Points[vertex], out int first)) same[coat.Points[vertex]] = first = known;
                    twins.Add(first);
                    return known;
                }
                var faces = Array.ConvertAll(near, face => (A: Number(face.A), B: Number(face.B), C: Number(face.C)));
                int count = vertices.Count;
                Vector3[] places = new Vector3[count], outwards = new Vector3[count], now = new Vector3[count];
                Parallel.For(0, count, i => outwards[i] = outward(places[i] = coat.Points[vertices[i]]));
                var moves = new float[count];
                var moved = new bool[count];
                Array.Copy(places, now, count);
                var over = new List<Cover>[faces.Length];
                List<Cover> Covering()
                {
                    // Faces that stayed in place cover the same as before.
                    for (int i = 0; i < count; i++) if (moved[twins[i]]) now[i] = places[i] - outwards[i] * moves[twins[i]];
                    Parallel.ForEach(Partitioner.Create(0, faces.Length), range =>
                    {
                        for (int i = range.Item1; i < range.Item2; i++)
                        {
                            var (a, b, c) = faces[i];
                            if (over[i] != null && !moved[twins[a]] && !moved[twins[b]] && !moved[twins[c]]) continue;
                            Over(i, now[a], now[b], now[c], over[i] = new List<Cover>());
                        }
                    });
                    return over.SelectMany(covers => covers).ToList();
                }
                void Over(int face, Vector3 a, Vector3 b, Vector3 c, List<Cover> covers)
                {
                    float side = Mathf.Max((a - b).magnitude, Mathf.Max((b - c).magnitude, (c - a).magnitude));
                    int steps = Mathf.Clamp(Mathf.CeilToInt(side / (shoulders * Step)), 1, 60);
                    for (int u = 0; u <= steps; u++)
                    for (int v = 0; u + v <= steps; v++)
                    {
                        var weights = new Vector3(u, v, steps - u - v) / steps;
                        var point = a * weights.x + b * weights.y + c * weights.z;
                        if (necklace.Shades(point) && room(point) > 0 && necklace.Below(point) is float depth) covers.Add(new Cover(face, weights, depth + shoulders * Margin));
                    }
                }

                // A tuft is pressed as a whole or not at all.
                var covering = Covering();
                var group = Enumerable.Range(0, count).ToArray();
                int Root(int i)
                {
                    while (group[i] != i) i = group[i] = group[group[i]];
                    return i;
                }
                int Tuft(int face) => Root(twins[faces[face].A]);
                foreach (int face in covering.Select(cover => cover.Face).Distinct())
                {
                    group[Root(twins[faces[face].B])] = Tuft(face);
                    group[Root(twins[faces[face].C])] = Tuft(face);
                }
                var thick = covering.Where(cover => cover.Need > most).Select(cover => Tuft(cover.Face)).ToHashSet();
                var limits = new float[count];
                for (int i = 0; i < count; i++) if (twins[i] == i) limits[i] = Mathf.Clamp(room(places[i]) + shoulders * Into, 0, most * 1.5f);
                var last = covering.ToArray();
                for (int round = 0; round < 5; round++)
                {
                    covering.RemoveAll(cover => thick.Contains(Tuft(cover.Face)) || cover.Need > most);
                    if (covering.Count == 0) break;
                    // Every place on a face moves with its three corners. Move those just enough.
                    var more = new float[count];
                    float Move(int i, float by) => Mathf.Clamp(by, 0, limits[i] - moves[i]);
                    for (int pass = 0; pass < 25; pass++)
                        foreach (var cover in covering)
                        {
                            var (a, b, c) = faces[cover.Face];
                            (a, b, c) = (twins[a], twins[b], twins[c]);
                            var by = new Vector3(more[a], more[b], more[c]);
                            float missing = cover.Need - Vector3.Dot(by, cover.Weights);
                            if (missing <= 0) continue;
                            by += cover.Weights * (missing / cover.Weights.sqrMagnitude);
                            (more[a], more[b], more[c]) = (Move(a, by.x), Move(b, by.y), Move(c, by.z));
                            moved[a] = moved[b] = moved[c] = true;
                        }
                    for (int i = 0; i < count; i++) moves[i] += more[i];
                    covering = Covering();
                    last = covering.ToArray();
                }
                foreach (var cover in last)
                {
                    var (a, b, c) = faces[cover.Face];
                    var point = now[a] * cover.Weights.x + now[b] * cover.Weights.y + now[c] * cover.Weights.z;
                    left.Add(Vector3Int.FloorToInt((point - outward(point) * (cover.Need - shoulders * Margin)) / grid));
                }
                for (int i = 0; i < count; i++)
                    if (moves[twins[i]] > 0) coat.Moves[vertices[i]] = outwards[i] * -moves[twins[i]];
                if (coat.Moves.Count > 0) Coats.Add(coat);
            }
        }

        /// <summary>The same mesh with one more blend shape that presses the fur.</summary>
        internal static void AddShape(Mesh mesh, Coat coat, string name)
        {
            var toLocal = coat.Skin.transform.worldToLocalMatrix;
            var skin = CordSkin.Matrices(coat.Skin, mesh);
            var moves = new Vector3[mesh.vertexCount];
            foreach (var (i, move) in coat.Moves)
            {
                var local = toLocal.MultiplyVector(move);
                if (skin != null) local = skin[i].inverse.MultiplyVector(local);
                if (float.IsFinite(local.sqrMagnitude)) moves[i] = local;
            }
            mesh.AddBlendShapeFrame(name, 100, moves, null, null);
        }

        /// <summary>The triangles of the necklace, sorted by place.</summary>
        sealed class Necklace
        {
            readonly (Vector3 A, Vector3 B, Vector3 C)[] faces;
            readonly float cell, reach;
            readonly Func<Vector3, Vector3> outward;
            readonly Bounds bounds;
            // The cells around the necklace, and how many of them there are along each axis.
            readonly Vector3Int low, size;
            // The numbers of the cells that matter, or null when every cell has one.
            readonly Dictionary<Vector3Int, int> numbers;
            // The faces in each cell, sorted by cell. Where each cell starts, and the end of the last one.
            readonly int[] starts, sorted;
            // Everything above the necklace.
            readonly bool[] shade;

            internal Necklace(CordFitPreview fit, float cell, float reach, Func<Vector3, Vector3> outward)
            {
                (this.cell, this.reach, this.outward) = (cell, reach, outward);
                bounds = new Bounds(fit.Vertices[0], Vector3.zero);
                var parts = fit.RigidParts.Select(part => (part.Vertices, part.Triangles)).Prepend((fit.Vertices, fit.Triangles)).ToArray();
                faces = new (Vector3, Vector3, Vector3)[parts.Sum(part => part.Triangles.Count / 3)];
                int count = 0;
                foreach (var (vertices, triangles) in parts)
                    for (int i = 0; i < triangles.Count; i += 3)
                    {
                        Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                        Vector3 min = Vector3.Min(a, Vector3.Min(b, c)), max = Vector3.Max(a, Vector3.Max(b, c));
                        bounds.Encapsulate(min);
                        bounds.Encapsulate(max);
                        faces[count++] = (a, b, c);
                    }
                var cells = Array.ConvertAll(faces, face => (From: CellOf(Vector3.Min(face.A, Vector3.Min(face.B, face.C))), To: CellOf(Vector3.Max(face.A, Vector3.Max(face.B, face.C)))));
                // Room for everything the shade can reach.
                int around = Mathf.CeilToInt(reach / cell) + 2;
                low = CellOf(bounds.min) - Vector3Int.one * around;
                size = CellOf(bounds.max) + Vector3Int.one * (around + 1) - low;
                double all = (double)size.x * size.y * size.z;
                if (all > 1 << 22)
                {
                    // A part of the necklace is somewhere far away, and all the cells in between would need too much memory.
                    // Larger cells are no way out: Below looks as far as its last cell goes.
                    numbers = new Dictionary<Vector3Int, int>();
                    foreach (var (from, to) in cells)
                        foreach (var place in Between(from, to)) numbers.TryAdd(place, numbers.Count);
                    foreach (var place in numbers.Keys.ToArray())
                        foreach (var above in Above(place)) numbers.TryAdd(above, numbers.Count);
                    all = numbers.Count;
                }

                starts = new int[(int)all + 1];
                var used = new List<Vector3Int>();
                foreach (var (from, to) in cells)
                    foreach (var place in Between(from, to)) if (starts[Number(place) + 1]++ == 0) used.Add(place);
                for (int i = 1; i < starts.Length; i++) starts[i] += starts[i - 1];
                sorted = new int[starts[^1]];
                var next = (int[])starts.Clone();
                for (int i = 0; i < cells.Length; i++)
                    foreach (var place in Between(cells[i].From, cells[i].To)) sorted[next[Number(place)]++] = i;

                shade = new bool[starts.Length - 1];
                // Several threads can set the same cell, but never to anything else.
                Parallel.For(0, used.Count, i =>
                {
                    foreach (var above in Above(used[i])) if (Number(above) is >= 0 and int number) shade[number] = true;
                });
                bounds.Expand(2 * reach);
            }

            Vector3Int CellOf(Vector3 point) => Vector3Int.FloorToInt(point / cell);

            /// <summary>The cells above this one, as far as the fur there can cover it. Some come more than once.</summary>
            IEnumerable<Vector3Int> Above(Vector3Int place)
            {
                var middle = (place + Vector3.one * .5f) * cell;
                var up = outward(middle);
                for (float height = 0; height <= reach; height += cell)
                {
                    var above = CellOf(middle + up * height);
                    foreach (var near in Between(above - Vector3Int.one, above + Vector3Int.one)) yield return near;
                }
            }

            /// <summary>The number of this cell, or -1 when it is too far from the necklace to matter.</summary>
            int Number(Vector3Int place)
            {
                if (numbers != null) return numbers.TryGetValue(place, out int known) ? known : -1;
                int x = place.x - low.x, y = place.y - low.y, z = place.z - low.z;
                return (uint)x < (uint)size.x && (uint)y < (uint)size.y && (uint)z < (uint)size.z ? x + size.x * (y + size.y * z) : -1;
            }

            Block Between(Vector3Int from, Vector3Int to) => new(Vector3Int.Max(from, low), Vector3Int.Min(to, low + size - Vector3Int.one));

            /// <summary>All cells in a box.</summary>
            struct Block
            {
                readonly Vector3Int from, to;
                int x, y, z;
                public readonly Vector3Int Current => new(x, y, z);

                internal Block(Vector3Int from, Vector3Int to)
                {
                    (this.from, this.to) = (from, to);
                    (x, y, z) = (from.x - 1, from.y, from.z);
                    // An empty box ends right away.
                    if (from.x > to.x || from.y > to.y) z = to.z + 1;
                }

                public readonly Block GetEnumerator() => this;

                public bool MoveNext()
                {
                    if (++x > to.x)
                    {
                        x = from.x;
                        if (++y > to.y)
                        {
                            y = from.y;
                            z++;
                        }
                    }
                    return z <= to.z;
                }
            }

            /// <summary>This face may be above the necklace.</summary>
            internal bool Shades(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 min = Vector3.Min(a, Vector3.Min(b, c)), max = Vector3.Max(a, Vector3.Max(b, c));
                if (min.x > bounds.max.x || min.y > bounds.max.y || min.z > bounds.max.z ||
                    max.x < bounds.min.x || max.y < bounds.min.y || max.z < bounds.min.z) return false;
                foreach (var place in Between(CellOf(min), CellOf(max))) if (Number(place) is >= 0 and int number && shade[number]) return true;
                return false;
            }

            internal bool Shades(Vector3 point) => Number(CellOf(point)) is >= 0 and int place && shade[place];

            /// <summary>How far down it is from here to the back of the necklace, or null when the necklace is not under this point.</summary>
            internal float? Below(Vector3 point)
            {
                var down = -outward(point);
                float first = float.PositiveInfinity, last = 0;
                bool enters = false;
                int hits = 0;
                var place = CellOf(point);
                // Follow the ray from cell to cell. The casts keep the rounding the same everywhere.
                for (float from = 0, to; from < reach; from = to)
                {
                    to = float.PositiveInfinity;
                    int axis = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        if (down[i] == 0) continue;
                        float edge = ((down[i] > 0 ? place[i] + 1 : place[i]) * cell - point[i]) / down[i];
                        if (edge < to) (to, axis) = ((float)edge, i);
                    }
                    if (Number(place) is >= 0 and int number)
                        // Neighboring steps can meet the same face, so each cell only counts what is hit within it.
                        for (int k = starts[number]; k < starts[number + 1]; k++)
                        {
                            var (a, b, c) = faces[sorted[k]];
                            float at = Hit(point, down, a, b, c);
                            if (at < 0 || at < from || at >= to) continue;
                            hits++;
                            last = Mathf.Max(last, at);
                            if (at >= first) continue;
                            first = at;
                            enters = Vector3.Dot(Vector3.Cross(b - a, c - a), down) < 0;
                        }
                    place[axis] += down[axis] > 0 ? 1 : -1;
                }
                // An odd number means that this point is inside the necklace, or that a part of it has no back.
                return hits > 0 && (enters || hits % 2 == 0) ? last : null;
            }

            /// <summary>How far away the ray hits this face, or -1.</summary>
            static float Hit(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 ab = b - a, ac = c - a, across = Vector3.Cross(direction, ac);
                float area = Vector3.Dot(ab, across);
                // Meters make tiny areas.
                if (Mathf.Abs(area) < 1e-14f) return -1;
                var offset = origin - a;
                float u = Vector3.Dot(offset, across) / area;
                if (u < 0 || u > 1) return -1;
                var around = Vector3.Cross(offset, ab);
                float v = Vector3.Dot(direction, around) / area;
                if (v < 0 || u + v > 1) return -1;
                float at = Vector3.Dot(ac, around) / area;
                return at >= 0 ? (float)at : -1;
            }
        }
    }
}
