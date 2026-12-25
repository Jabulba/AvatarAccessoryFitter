using System;
using System.Collections.Generic;
using System.Linq;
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
            internal IReadOnlyList<(int A, int B, int C)> Faces;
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
        /// <summary>Some of the fur stays as it is, because it is too thick.</summary>
        internal bool TooThick { get; private set; }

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
            var necklace = new Necklace(fit, shoulders * Cell, shoulders * Reach, outward);
            foreach (var coat in coats)
            {
                var near = Enumerable.Range(0, coat.Faces.Count).AsParallel().AsOrdered().Where(i =>
                {
                    var (a, b, c) = coat.Faces[i];
                    return necklace.Shades(coat.Points[a], coat.Points[b], coat.Points[c]);
                }).Select(i => coat.Faces[i]).ToArray();
                if (near.Length == 0) continue;

                // Where the texture has a seam, several vertices share a place and have to stay together.
                var same = new Dictionary<Vector3, int>();
                var twins = new Dictionary<int, int>();
                foreach (var (a, b, c) in near)
                    foreach (int i in new[] { a, b, c })
                        if (!twins.ContainsKey(i)) twins[i] = same.TryGetValue(coat.Points[i], out int first) ? first : same[coat.Points[i]] = i;
                var moves = new Dictionary<int, float>();
                Vector3 Now(int i) => moves.TryGetValue(twins[i], out float by) ? coat.Points[i] - outward(coat.Points[i]) * by : coat.Points[i];
                List<Cover> Covering()
                {
                    var now = twins.Keys.ToDictionary(i => i, Now);
                    return Enumerable.Range(0, near.Length).AsParallel().AsOrdered().SelectMany(i =>
                    {
                        var (a, b, c) = near[i];
                        return Over(i, now[a], now[b], now[c]);
                    }).ToList();
                }
                IEnumerable<Cover> Over(int face, Vector3 a, Vector3 b, Vector3 c)
                {
                    float side = Mathf.Max((a - b).magnitude, Mathf.Max((b - c).magnitude, (c - a).magnitude));
                    int steps = Mathf.Clamp(Mathf.CeilToInt(side / (shoulders * Step)), 1, 60);
                    for (int u = 0; u <= steps; u++)
                    for (int v = 0; u + v <= steps; v++)
                    {
                        var weights = new Vector3(u, v, steps - u - v) / steps;
                        var point = a * weights.x + b * weights.y + c * weights.z;
                        if (necklace.Shades(point) && room(point) > 0 && necklace.Below(point) is float depth) yield return new Cover(face, weights, depth + shoulders * Margin);
                    }
                }

                // A tuft is pressed as a whole or not at all.
                var covering = Covering();
                var group = twins.Values.Distinct().ToDictionary(i => i, i => i);
                int Root(int i)
                {
                    while (group[i] != i) i = group[i] = group[group[i]];
                    return i;
                }
                int Tuft(int face) => Root(twins[near[face].A]);
                foreach (int face in covering.Select(cover => cover.Face).Distinct())
                {
                    group[Root(twins[near[face].B])] = Tuft(face);
                    group[Root(twins[near[face].C])] = Tuft(face);
                }
                var thick = covering.Where(cover => cover.Need > most).Select(cover => Tuft(cover.Face)).ToHashSet();
                TooThick |= thick.Count > 0;
                var limits = twins.Values.Distinct().ToDictionary(i => i, i => Mathf.Clamp(room(coat.Points[i]) + shoulders * Into, 0, most * 1.5f));
                for (int round = 0; round < 5; round++)
                {
                    covering.RemoveAll(cover => thick.Contains(Tuft(cover.Face)) || cover.Need > most);
                    if (covering.Count == 0) break;
                    // Every place on a face moves with its three corners. Move those just enough.
                    var more = new Dictionary<int, float>();
                    float Move(int i, float by) => Mathf.Clamp(by, 0, limits[i] - moves.GetValueOrDefault(i));
                    for (int pass = 0; pass < 25; pass++)
                        foreach (var cover in covering)
                        {
                            var (a, b, c) = near[cover.Face];
                            (a, b, c) = (twins[a], twins[b], twins[c]);
                            var by = new Vector3(more.GetValueOrDefault(a), more.GetValueOrDefault(b), more.GetValueOrDefault(c));
                            float missing = cover.Need - Vector3.Dot(by, cover.Weights);
                            if (missing <= 0) continue;
                            by += cover.Weights * (missing / cover.Weights.sqrMagnitude);
                            (more[a], more[b], more[c]) = (Move(a, by.x), Move(b, by.y), Move(c, by.z));
                        }
                    foreach (var (i, by) in more) moves[i] = moves.GetValueOrDefault(i) + by;
                    covering = Covering();
                }
                foreach (var (i, twin) in twins)
                    if (moves.TryGetValue(twin, out float by) && by > 0) coat.Moves[i] = outward(coat.Points[i]) * -by;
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
            readonly List<(Vector3 A, Vector3 B, Vector3 C)> faces = new();
            readonly Dictionary<Vector3Int, List<int>> grid = new();
            // Everything above the necklace.
            readonly HashSet<Vector3Int> shade = new();
            readonly float cell, reach;
            readonly Func<Vector3, Vector3> outward;
            Bounds bounds;

            internal Necklace(CordFitPreview fit, float cell, float reach, Func<Vector3, Vector3> outward)
            {
                (this.cell, this.reach, this.outward) = (cell, reach, outward);
                bounds = new Bounds(fit.Vertices[0], Vector3.zero);
                Add(fit.Vertices, fit.Triangles);
                foreach (var part in new[] { fit.Pendant, fit.Clasp })
                    if (part != null) Add(part.Vertices, part.Triangles);
                foreach (var place in grid.Keys)
                {
                    var middle = (place + Vector3.one * .5f) * cell;
                    var up = outward(middle);
                    for (float height = 0; height <= reach; height += cell)
                        foreach (var around in Around) shade.Add(CellOf(middle + up * height) + around);
                }
                bounds.Expand(2 * reach);
            }

            static readonly Vector3Int[] Around = (from x in Enumerable.Range(-1, 3) from y in Enumerable.Range(-1, 3) from z in Enumerable.Range(-1, 3)
                select new Vector3Int(x, y, z)).ToArray();

            Vector3Int CellOf(Vector3 point) => Vector3Int.FloorToInt(point / cell);

            void Add(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles)
            {
                for (int i = 0; i < triangles.Count; i += 3)
                {
                    Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                    Vector3 low = Vector3.Min(a, Vector3.Min(b, c)), high = Vector3.Max(a, Vector3.Max(b, c));
                    bounds.Encapsulate(low);
                    bounds.Encapsulate(high);
                    Vector3Int from = CellOf(low), to = CellOf(high);
                    for (int x = from.x; x <= to.x; x++)
                    for (int y = from.y; y <= to.y; y++)
                    for (int z = from.z; z <= to.z; z++)
                    {
                        var place = new Vector3Int(x, y, z);
                        if (!grid.TryGetValue(place, out var list)) grid[place] = list = new List<int>();
                        list.Add(faces.Count);
                    }
                    faces.Add((a, b, c));
                }
            }

            /// <summary>This face may be above the necklace.</summary>
            internal bool Shades(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 low = Vector3.Min(a, Vector3.Min(b, c)), high = Vector3.Max(a, Vector3.Max(b, c));
                if (low.x > bounds.max.x || low.y > bounds.max.y || low.z > bounds.max.z ||
                    high.x < bounds.min.x || high.y < bounds.min.y || high.z < bounds.min.z) return false;
                Vector3Int from = CellOf(low), to = CellOf(high);
                for (int x = from.x; x <= to.x; x++)
                for (int y = from.y; y <= to.y; y++)
                for (int z = from.z; z <= to.z; z++)
                    if (shade.Contains(new Vector3Int(x, y, z))) return true;
                return false;
            }

            internal bool Shades(Vector3 point) => shade.Contains(CellOf(point));

            /// <summary>How far down it is from here to the back of the necklace, or null when the necklace is not under this point.</summary>
            internal float? Below(Vector3 point)
            {
                var down = -outward(point);
                float first = float.PositiveInfinity, last = 0;
                bool enters = false;
                int hits = 0;
                // Neighboring steps can meet the same face, so each cell only counts what is hit within it.
                foreach (var (place, from, to) in Cells(point, down))
                {
                    if (!grid.TryGetValue(place, out var list)) continue;
                    foreach (int i in list)
                    {
                        var (a, b, c) = faces[i];
                        if (Hit(point, down, a, b, c) is not float at || at < from || at >= to) continue;
                        hits++;
                        last = Mathf.Max(last, at);
                        if (at >= first) continue;
                        first = at;
                        enters = Vector3.Dot(Vector3.Cross(b - a, c - a), down) < 0;
                    }
                }
                // An odd number means that this point is inside the necklace, or that a part of it has no back.
                return hits > 0 && (enters || hits % 2 == 0) ? last : null;
            }

            /// <summary>The cells that a ray passes, and where it enters and leaves each of them.</summary>
            IEnumerable<(Vector3Int place, float from, float to)> Cells(Vector3 origin, Vector3 direction)
            {
                var place = CellOf(origin);
                float from = 0;
                while (from < reach)
                {
                    float to = float.PositiveInfinity;
                    int axis = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        if (direction[i] == 0) continue;
                        float edge = ((direction[i] > 0 ? place[i] + 1 : place[i]) * cell - origin[i]) / direction[i];
                        if (edge < to) (to, axis) = (edge, i);
                    }
                    yield return (place, from, to);
                    from = to;
                    place[axis] += direction[axis] > 0 ? 1 : -1;
                }
            }

            static float? Hit(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 ab = b - a, ac = c - a, across = Vector3.Cross(direction, ac);
                float area = Vector3.Dot(ab, across);
                // Meters make tiny areas.
                if (Mathf.Abs(area) < 1e-14f) return null;
                var offset = origin - a;
                float u = Vector3.Dot(offset, across) / area;
                if (u < 0 || u > 1) return null;
                var around = Vector3.Cross(offset, ab);
                float v = Vector3.Dot(direction, around) / area;
                if (v < 0 || u + v > 1) return null;
                float at = Vector3.Dot(ac, around) / area;
                return at >= 0 ? at : null;
            }
        }
    }
}
