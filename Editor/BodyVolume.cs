using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>
    /// A solid model of the body around the neck. Clothes and skin merge into one volume.
    /// Anything thinner than twice the opening radius, such as a fur tuft, is shaved off
    /// so that a cord rests on the body underneath it. Chosen clothing stays whole, however thin it is.
    /// <see cref="With"/> adds fur back, up to a chosen height.
    /// </summary>
    internal sealed class BodyVolume
    {
        // Bodies are often open at the neck or hidden under clothes. A cell is
        // solid if most of the six axis directions leave the mesh through a face.
        const int Majority = 4;
        // Fractions of the shoulder width. Tufts thinner than twice the shaving radius are shaved off,
        // and gaps between tufts narrower than twice the filling radius are filled, as a cord would bridge them.
        // A mane hangs far behind the neck and its tufts are thick. A necklace goes under it,
        // so shave more the farther back it gets. A solid back is thick enough to remain.
        static readonly (float Radius, float Behind)[] Shaving =
            { (.035f, .22f), (.07f, .3f), (.11f, .38f), (.15f, 10) };
        const float Filling = .06f;

        readonly AvatarNeck frame;
        readonly Vector3 origin;
        readonly float cell;
        // How far the back of the neck is behind its bone.
        readonly float nape;
        readonly int nx, ny, nz;
        readonly float[] bare;
        readonly IReadOnlyList<FittingSurfaceTriangle> triangles, clothes;
        readonly Vector3[] corners;
        readonly bool[] core;
        float[] distance, body;
        // Fur of the body that holds the necklace, and how high it may lift it.
        Fur tufts;
        float rise;
        bool back;
        List<FittingSurfaceTriangle> skin;

        internal float Cell => cell;
        internal AvatarNeck Frame => frame;

        /// <summary>One continuous surface around the shaved body, in world space.
        /// It follows the original mesh on bare skin and clothing, and runs underneath fur that does not hold the necklace.</summary>
        internal IReadOnlyList<FittingSurfaceTriangle> Skin => skin ??= Cover();

        /// <summary>How far fur reaches out of the body.</summary>
        internal sealed class Fur
        {
            internal IReadOnlyList<FittingSurfaceTriangle> Triangles;
            internal float[] Distance;
        }

        /// <param name="clothes">The part of the triangles that is clothing.</param>
        /// <param name="whole">The triangles together with fur that the necklace sinks into. The neck is measured with it,
        /// so that sinking in does not move the necklace up or down.</param>
        internal BodyVolume(AvatarNeck frame, IReadOnlyList<FittingSurfaceTriangle> triangles, IReadOnlyList<FittingSurfaceTriangle> clothes,
            IReadOnlyList<FittingSurfaceTriangle> whole)
        {
            this.frame = frame;
            this.triangles = triangles;
            this.clothes = clothes;
            float width = frame.Shoulders;
            cell = width / 80;
            float bottom = Mathf.Min(width * .9f, (frame.Neck.y - frame.Hips.y) * .85f);
            float top = Mathf.Max(width * .3f, frame.Head.y - frame.Neck.y + width * .1f);
            origin = new Vector3(-width * .75f, -bottom, -width * .8f);
            nx = Mathf.CeilToInt(width * 1.5f / cell);
            ny = Mathf.CeilToInt((bottom + top) / cell);
            nz = Mathf.CeilToInt(width * 1.8f / cell);

            corners = Corners(triangles);
            core = Solid(corners);
            distance = body = bare = Field(core);
            if (whole != triangles) bare = Field(Solid(Corners(whole)));
            nape = Mathf.Clamp(ExitBare(frame.Neck, -frame.Forward, width) is Vector3 back ? -Ahead(back) : width, width * .12f, width * .25f);
            if (clothes.Count == 0) return;
            Dress(core, clothes);
            distance = body = Field(core);
        }

        /// <summary>Measure fur, or the whole furry body, to use it in <see cref="With"/>.</summary>
        internal Fur Measure(IReadOnlyList<FittingSurfaceTriangle> fur)
        {
            var solid = (bool[])core.Clone();
            Dress(solid, fur);
            return new Fur { Triangles = fur, Distance = Field(solid) };
        }

        /// <summary>The same body with fur on it.</summary>
        /// <param name="tufts">Fur of the body itself. It lifts the necklace by up to <paramref name="rise"/> meters, and higher fur
        /// goes through. That hides small tufts and leaves big ones alone.</param>
        /// <param name="back">Fur also counts behind the neck.</param>
        /// <param name="sunk">Other fur, and how much of its thickness is above the body, from 0 to 1.</param>
        internal BodyVolume With(Fur tufts, float rise, bool back, IReadOnlyList<(Fur Fur, float Share)> sunk)
        {
            if (rise <= 0) tufts = null;
            if (tufts == null && sunk.Count == 0) return this;
            var result = (BodyVolume)MemberwiseClone();
            (result.tufts, result.rise, result.back, result.skin) = (tufts, rise, back, null);
            var raised = result.distance = (float[])body.Clone();
            Parallel.For(0, nz, z =>
            {
                int first = z * nx * ny, end = first + nx * ny;
                foreach (var (fur, share) in sunk)
                    for (int i = first; i < end; i++) raised[i] = Mathf.Min(raised[i], Mathf.Lerp(body[i], fur.Distance[i], share));
                float limit = tufts == null ? 0 : rise * Beside(origin.z + (z + .5f) * cell, back);
                if (limit <= 0) return;
                for (int i = first; i < end; i++) raised[i] = Mathf.Min(raised[i], Mathf.Max(tufts.Distance[i], body[i] - limit));
            });
            return result;
        }

        // A mane behind the neck would push the cord far away. Beside the neck this fades out, so that the cord dives under it smoothly.
        float Beside(float ahead, bool back) => back ? 1 : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-nape, 0, ahead));

        float Ahead(Vector3 world) => Vector3.Dot(world - frame.Neck, frame.Forward);

        /// <summary>Fur counts here. Behind the neck it only does when asked.</summary>
        internal bool Holds(Vector3 point, bool back) => Beside(Ahead(point), back) > .5f;

        /// <summary>Any of these points would be lifted if the necklace lay on top of this fur.</summary>
        internal bool Lifts(Fur fur, IEnumerable<Vector3> points, bool back)
        {
            foreach (var point in points)
                if (Holds(point, back) &&
                    Distance(point, body) - Distance(point, fur.Distance) > cell) return true;
            return false;
        }

        List<FittingSurfaceTriangle> Cover()
        {
            var cover = Wrap(Shave(triangles, corners));
            // The wrap rounds off buckles, edges and the tips of fur. Keep the real outside of them as well.
            foreach (var t in clothes) if (FacesOut(t)) cover.Add(t);
            if (tufts == null) return cover;
            bool Under(Vector3 point) => Distance(point, body) <= rise * Beside(Ahead(point), back);
            foreach (var t in tufts.Triangles) if (FacesOut(t) && Under(t.A) && Under(t.B) && Under(t.C)) cover.Add(t);
            return cover;

            bool FacesOut(FittingSurfaceTriangle t)
            {
                var middle = (t.A + t.B + t.C) / 3;
                return InGrid(ToGrid(middle)) && Vector3.Dot(t.Normal, Outward(middle)) > 0;
            }
        }

        Vector3[] Corners(IReadOnlyList<FittingSurfaceTriangle> triangles)
        {
            var corners = new Vector3[triangles.Count * 3];
            Parallel.For(0, triangles.Count, i =>
            {
                var t = triangles[i];
                corners[3 * i] = ToGrid(t.A);
                corners[3 * i + 1] = ToGrid(t.B);
                corners[3 * i + 2] = ToGrid(t.C);
            });
            return corners;
        }

        bool[] Solid(Vector3[] corners)
        {
            var solid = Open(Fill(corners));
            KeepBody(solid);
            return solid;
        }

        float[] Field(bool[] core)
        {
            var field = Signed(Close(core, frame.Shoulders * Filling / cell));
            Blur(field);
            return field;
        }

        bool InGrid(Vector3 p) => p.x >= 0 && p.y >= 0 && p.z >= 0 && p.x < nx && p.y < ny && p.z < nz;

        // A strap can be thinner than a cell and slip between the samples.
        // Fill the cells right behind every face that looks away from the body. The distance is still that of the body without them here.
        void Dress(bool[] core, IReadOnlyList<FittingSurfaceTriangle> clothes)
        {
            var corners = Corners(clothes);
            var filled = Fill(corners);
            for (int i = 0; i < core.Length; i++) core[i] |= filled[i];
            var limits = new Vector3(nx, ny, nz);
            for (int i = 0; i < clothes.Count; i++)
            {
                Vector3 a = corners[3 * i], b = corners[3 * i + 1], c = corners[3 * i + 2];
                var low = Vector3.Min(a, Vector3.Min(b, c));
                var high = Vector3.Max(a, Vector3.Max(b, c));
                if (high.x < 0 || high.y < 0 || high.z < 0 || low.x > limits.x || low.y > limits.y || low.z > limits.z) continue;
                var t = clothes[i];
                if (Vector3.Dot(t.Normal, Outward((t.A + t.B + t.C) / 3)) <= 0) continue;
                var normal = new Vector3(Vector3.Dot(t.Normal, frame.Right), t.Normal.y, Vector3.Dot(t.Normal, frame.Forward));
                int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude)) * 2));
                for (int u = 0; u <= steps; u++)
                for (int v = 0; u + v <= steps; v++)
                {
                    var p = a + (b - a) * ((float)u / steps) + (c - a) * ((float)v / steps) - normal * .5f;
                    if (!InGrid(p)) continue;
                    var at = Vector3Int.FloorToInt(p);
                    // Only cells whose center is behind the face, or the clothing would grow.
                    if (Vector3.Dot(at + new Vector3(.5f, .5f, .5f) - a, normal) <= 0) core[Index(at.x, at.y, at.z)] = true;
                }
            }
        }

        // Grid axes follow the avatar, so facing away from world forward changes nothing.
        Vector3 ToGrid(Vector3 world)
        {
            var p = world - frame.Neck;
            return (new Vector3(Vector3.Dot(p, frame.Right), p.y, Vector3.Dot(p, frame.Forward)) - origin) / cell;
        }

        Vector3 Direction(Vector3 grid) => frame.Right * grid.x + Vector3.up * grid.y + frame.Forward * grid.z;

        int Index(int x, int y, int z) => x + nx * (y + ny * z);

        bool[] Fill(Vector3[] corners)
        {
            var votes = new byte[3][];
            Parallel.For(0, 3, axis => votes[axis] = Cross(corners, axis));
            var solid = new bool[nx * ny * nz];
            for (int i = 0; i < solid.Length; i++) solid[i] = votes[0][i] + votes[1][i] + votes[2][i] >= Majority;
            return solid;
        }

        // Count signed crossings along every grid line parallel to one axis.
        byte[] Cross(Vector3[] corners, int axis)
        {
            var size = new Vector3Int(nx, ny, nz);
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            int width = size[u], height = size[v], length = size[axis];
            var lines = new List<(float depth, int sign)>[width * height];
            for (int i = 0; i < corners.Length; i += 3)
            {
                Vector3 a = corners[i], b = corners[i + 1], c = corners[i + 2];
                float area = (b[u] - a[u]) * (c[v] - a[v]) - (b[v] - a[v]) * (c[u] - a[u]);
                if (area == 0) continue;
                // Off-center sample lines keep authored symmetry planes and
                // shared edges from lying exactly on a line.
                const float du = .50137f, dv = .49871f;
                int u0 = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(a[u], Mathf.Min(b[u], c[u])) - du));
                int u1 = Mathf.Min(width - 1, Mathf.FloorToInt(Mathf.Max(a[u], Mathf.Max(b[u], c[u])) - du));
                int v0 = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(a[v], Mathf.Min(b[v], c[v])) - dv));
                int v1 = Mathf.Min(height - 1, Mathf.FloorToInt(Mathf.Max(a[v], Mathf.Max(b[v], c[v])) - dv));
                for (int q = v0; q <= v1; q++)
                for (int p = u0; p <= u1; p++)
                {
                    float x = p + du, y = q + dv;
                    float s = ((x - a[u]) * (c[v] - a[v]) - (y - a[v]) * (c[u] - a[u])) / area;
                    float t = ((b[u] - a[u]) * (y - a[v]) - (b[v] - a[v]) * (x - a[u])) / area;
                    if (s < 0 || t < 0 || s + t > 1) continue;
                    (lines[p + width * q] ??= new List<(float, int)>(4))
                        .Add((a[axis] + s * (b[axis] - a[axis]) + t * (c[axis] - a[axis]), area > 0 ? 1 : -1));
                }
            }

            var votes = new byte[nx * ny * nz];
            var stride = new Vector3Int(1, nx, nx * ny);
            for (int q = 0; q < height; q++)
            for (int p = 0; p < width; p++)
            {
                var hits = lines[p + width * q];
                if (hits == null) continue;
                hits.Sort((g, h) => g.depth.CompareTo(h.depth));
                int above = 0, below = 0, next = 0;
                foreach (var hit in hits) above += hit.sign;
                int index = p * stride[u] + q * stride[v];
                for (int i = 0; i < length; i++, index += stride[axis])
                {
                    for (; next < hits.Count && hits[next].depth <= i + .5f; next++)
                    {
                        above -= hits[next].sign;
                        below -= hits[next].sign;
                    }
                    votes[index] = (byte)((above > 0 ? 1 : 0) + (below > 0 ? 1 : 0));
                }
            }
            return votes;
        }

        // Keep what a ball can reach without leaving the solid.
        bool[] Open(bool[] solid)
        {
            var depth = Transform(solid, false);
            var kept = new bool[solid.Length];
            foreach (var (size, behind) in Shaving)
            {
                float radius = frame.Shoulders * size / cell, squared = radius * radius;
                int first = Mathf.Clamp(Mathf.CeilToInt((-frame.Shoulders * behind - origin.z) / cell), 0, nz);
                var centers = new bool[solid.Length];
                for (int i = first * nx * ny; i < centers.Length; i++) centers[i] = depth[i] > squared;
                var reach = Transform(centers, true);
                Parallel.For(0, nz, z =>
                {
                    for (int i = z * nx * ny, end = i + nx * ny; i < end; i++) if (reach[i] <= squared) kept[i] = true;
                });
            }
            return kept;
        }

        bool[] Close(bool[] solid, float radius)
        {
            var reach = Transform(solid, true);
            var filled = new bool[solid.Length];
            float squared = radius * radius;
            for (int i = 0; i < filled.Length; i++) filled[i] = reach[i] <= squared;
            var depth = Transform(filled, false);
            for (int i = 0; i < filled.Length; i++) filled[i] = solid[i] || depth[i] > squared;
            return filled;
        }

        // Drop anything the opening detached from the torso, such as the end of a thick tuft.
        void KeepBody(bool[] solid)
        {
            var seen = new bool[solid.Length];
            var queue = new Queue<int>();
            var start = ToGrid(frame.Neck);
            var end = ToGrid(Vector3.Lerp(frame.Neck, frame.Hips, .5f));
            for (int i = 0; i <= 100; i++)
            {
                var p = Vector3Int.FloorToInt(Vector3.Lerp(start, end, i / 100f));
                if (p.x < 0 || p.y < 0 || p.z < 0 || p.x >= nx || p.y >= ny || p.z >= nz) continue;
                int index = Index(p.x, p.y, p.z);
                if (!solid[index] || seen[index]) continue;
                seen[index] = true;
                queue.Enqueue(index);
            }
            if (queue.Count == 0) return;
            void Visit(int index)
            {
                if (seen[index] || !solid[index]) return;
                seen[index] = true;
                queue.Enqueue(index);
            }
            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                int x = index % nx, y = index / nx % ny, z = index / (nx * ny);
                if (x > 0) Visit(index - 1);
                if (x < nx - 1) Visit(index + 1);
                if (y > 0) Visit(index - nx);
                if (y < ny - 1) Visit(index + nx);
                if (z > 0) Visit(index - nx * ny);
                if (z < nz - 1) Visit(index + nx * ny);
            }
            Array.Copy(seen, solid, solid.Length);
        }

        float[] Signed(bool[] solid)
        {
            var outside = Transform(solid, true);
            var inside = Transform(solid, false);
            Parallel.For(0, nz, z =>
            {
                for (int i = z * nx * ny, end = i + nx * ny; i < end; i++)
                    outside[i] = (outside[i] > 0 ? Mathf.Sqrt(outside[i]) - .5f : .5f - Mathf.Sqrt(inside[i])) * cell;
            });
            return outside;
        }

        // Squared distance in cells to the nearest cell with this value.
        // Felzenszwalb and Huttenlocher's lower envelope, one axis at a time.
        float[] Transform(bool[] cells, bool target)
        {
            const float far = 1e9f;
            var field = new float[cells.Length];
            Parallel.For(0, nz, z =>
            {
                for (int i = z * nx * ny, end = i + nx * ny; i < end; i++) field[i] = cells[i] == target ? 0 : far;
            });
            Pass(nx, 1, ny * nz, i => i * nx);
            Pass(ny, nx, nx * nz, i => i % nx + i / nx * nx * ny);
            Pass(nz, nx * ny, nx * ny, i => i);
            return field;

            void Pass(int length, int stride, int lines, Func<int, int> first)
            {
                Parallel.For(0, lines, () => (new float[length], new int[length], new float[length + 1]), (line, _, buffers) =>
                {
                    var (values, sites, starts) = buffers;
                    int offset = first(line);
                    bool uniform = true;
                    for (int i = 0; i < length; i++)
                    {
                        values[i] = field[offset + i * stride];
                        uniform &= values[i] == values[0];
                    }
                    // Every cell is then its own nearest one.
                    if (uniform) return buffers;
                    int k = 0;
                    sites[0] = 0;
                    starts[0] = float.NegativeInfinity;
                    starts[1] = float.PositiveInfinity;
                    for (int q = 1; q < length; q++)
                    {
                        float s;
                        while ((s = (values[q] + (float)q * q - values[sites[k]] - (float)sites[k] * sites[k]) /
                                   (2f * (q - sites[k]))) <= starts[k]) k--;
                        sites[++k] = q;
                        starts[k] = s;
                        starts[k + 1] = float.PositiveInfinity;
                    }
                    k = 0;
                    for (int q = 0; q < length; q++)
                    {
                        while (starts[k + 1] < q) k++;
                        float d = q - sites[k];
                        field[offset + q * stride] = d * d + values[sites[k]];
                    }
                    return buffers;
                }, _ => { });
            }
        }

        // Cells quantize the distance into steps. A small blur restores usable slopes.
        void Blur(float[] field)
        {
            foreach (var (length, stride, lines, first) in new (int, int, int, Func<int, int>)[]
                     { (nx, 1, ny * nz, i => i * nx), (ny, nx, nx * nz, i => i % nx + i / nx * nx * ny), (nz, nx * ny, nx * ny, i => i) })
                for (int pass = 0; pass < 2; pass++)
                    Parallel.For(0, lines, line =>
                    {
                        int offset = first(line);
                        float previous = field[offset];
                        for (int i = 0; i < length; i++)
                        {
                            int index = offset + i * stride;
                            float current = field[index], next = i + 1 < length ? field[index + stride] : current;
                            field[index] = previous * .25f + current * .5f + next * .25f;
                            previous = current;
                        }
                    });
        }

        /// <summary>Approximate signed distance to the body, with the fur that holds the necklace. Negative inside.</summary>
        internal float Distance(Vector3 world) => Distance(world, distance);

        /// <summary>This body has fur that can lift the necklace.</summary>
        internal bool HasFur => distance != body;

        /// <summary>The same while the fur has only grown to a share of its height.</summary>
        internal float Distance(Vector3 world, float grown) =>
            grown >= 1 || !HasFur ? Distance(world) : Mathf.Lerp(Distance(world, body), Distance(world), grown);

        float Distance(Vector3 world, float[] distance)
        {
            var p = ToGrid(world) - new Vector3(.5f, .5f, .5f);
            // Clamping keeps the nearest known distance beyond the grid.
            float x = Mathf.Clamp(p.x, 0, nx - 1.001f), y = Mathf.Clamp(p.y, 0, ny - 1.001f), z = Mathf.Clamp(p.z, 0, nz - 1.001f);
            int i = (int)x, j = (int)y, k = (int)z;
            x -= i;
            y -= j;
            z -= k;
            int index = Index(i, j, k), up = nx, back = nx * ny;
            float Line(int start) => distance[start] + (distance[start + 1] - distance[start]) * x;
            float near = Line(index) + (Line(index + up) - Line(index)) * y;
            float deep = Line(index + back) + (Line(index + back + up) - Line(index + back)) * y;
            return near + (deep - near) * z;
        }

        internal Vector3 Outward(Vector3 world, float grown = 1)
        {
            float d = cell;
            Vector3 right = frame.Right * d, up = Vector3.up * d, forward = frame.Forward * d;
            var slope = new Vector3(Distance(world + right, grown) - Distance(world - right, grown),
                Distance(world + up, grown) - Distance(world - up, grown), Distance(world + forward, grown) - Distance(world - forward, grown));
            return Direction(slope).normalized;
        }

        /// <summary>First point outside the body along a direction, starting inside it.</summary>
        internal Vector3? Exit(Vector3 start, Vector3 direction, float offset, float range) => Exit(start, direction, offset, range, distance);

        /// <summary>The same, as if thin clothing were not there.</summary>
        internal Vector3? ExitBare(Vector3 start, Vector3 direction, float range) => Exit(start, direction, 0, range, bare);

        Vector3? Exit(Vector3 start, Vector3 direction, float offset, float range, float[] distance)
        {
            float step = cell * .5f, previous = Distance(start, distance) - offset;
            if (previous > 0) return null;
            for (float travel = step; travel <= range; travel += step)
            {
                float current = Distance(start + direction * travel, distance) - offset;
                if (current > 0) return start + direction * (travel - step * current / (current - previous));
                previous = current;
            }
            return null;
        }

        List<FittingSurfaceTriangle> Shave(IReadOnlyList<FittingSurfaceTriangle> triangles, Vector3[] corners)
        {
            var kept = new bool[triangles.Count];
            var limits = new Vector3(nx, ny, nz);
            Parallel.For(0, triangles.Count, i =>
            {
                Vector3 a = corners[3 * i], b = corners[3 * i + 1], c = corners[3 * i + 2];
                var low = Vector3.Min(a, Vector3.Min(b, c));
                var high = Vector3.Max(a, Vector3.Max(b, c));
                for (int k = 0; k < 3; k++) if (high[k] < 0 || low[k] > limits[k]) return;
                var t = triangles[i];
                // The side of a tuft can touch the body, but faces across it.
                if (Vector3.Dot(t.Normal, Outward((t.A + t.B + t.C) / 3)) < .5f) return;
                int near = 0, count = 0;
                const int steps = 4;
                for (int u = 0; u <= steps; u++)
                for (int v = 0; u + v <= steps; v++)
                {
                    count++;
                    if (Mathf.Abs(Distance(t.A + (t.B - t.A) * ((float)u / steps) + (t.C - t.A) * ((float)v / steps))) < cell * 1.75f) near++;
                }
                kept[i] = near * 2 >= count;
            });
            var skin = new List<FittingSurfaceTriangle>();
            for (int i = 0; i < kept.Length; i++) if (kept[i]) skin.Add(triangles[i]);
            return skin;
        }

        // Naive surface nets: one point in every cube the surface crosses, joined across each crossed edge.
        List<FittingSurfaceTriangle> Wrap(List<FittingSurfaceTriangle> skin)
        {
            var ids = new int[distance.Length];
            Array.Fill(ids, -1);
            var points = new List<Vector3>();
            for (int z = 0; z < nz - 1; z++)
            for (int y = 0; y < ny - 1; y++)
            for (int x = 0; x < nx - 1; x++)
            {
                int corner = Index(x, y, z), above = corner + nx, behind = corner + nx * ny, both = behind + nx;
                bool solid = distance[corner] < 0;
                if (distance[corner + 1] < 0 == solid && distance[above] < 0 == solid && distance[above + 1] < 0 == solid &&
                    distance[behind] < 0 == solid && distance[behind + 1] < 0 == solid && distance[both] < 0 == solid &&
                    distance[both + 1] < 0 == solid) continue;
                var sum = Vector3.zero;
                int crossings = 0;
                void Edge(int a, int b, Vector3 from, Vector3 along)
                {
                    float first = distance[a], second = distance[b];
                    if (first < 0 == second < 0) return;
                    sum += from + along * (first / (first - second));
                    crossings++;
                }
                for (int v = 0; v < 2; v++)
                for (int u = 0; u < 2; u++)
                {
                    int alongX = Index(x, y + u, z + v), alongY = Index(x + u, y, z + v), alongZ = Index(x + u, y + v, z);
                    Edge(alongX, alongX + 1, new Vector3(0, u, v), Vector3.right);
                    Edge(alongY, alongY + nx, new Vector3(u, 0, v), Vector3.up);
                    Edge(alongZ, alongZ + nx * ny, new Vector3(u, v, 0), Vector3.forward);
                }
                if (crossings == 0) continue;
                ids[Index(x, y, z)] = points.Count;
                points.Add(sum / crossings + new Vector3(x + .5f, y + .5f, z + .5f));
            }

            var faces = new List<int>();
            for (int z = 1; z < nz - 1; z++)
            for (int y = 1; y < ny - 1; y++)
            for (int x = 1; x < nx - 1; x++)
            {
                int at = Index(x, y, z);
                bool solid = distance[at] < 0;
                if (distance[at + 1] < 0 == solid && distance[at + nx] < 0 == solid && distance[at + nx * ny] < 0 == solid) continue;
                Quad(at, 1, nx, nx * ny);
                Quad(at, nx, nx * ny, 1);
                Quad(at, nx * ny, 1, nx);
            }
            void Quad(int at, int along, int u, int v)
            {
                bool inside = distance[at] < 0;
                if (inside == distance[at + along] < 0) return;
                int a = ids[at - u - v], b = ids[at - v], c = ids[at], d = ids[at - u];
                if (!inside) (b, d) = (d, b);
                faces.AddRange(new[] { a, b, c, a, c, d });
            }

            var world = new Vector3[points.Count];
            for (int i = 0; i < world.Length; i++) world[i] = frame.Neck + Direction(points[i] * cell + origin);
            Snap(world, faces, skin);

            var wrapped = new List<FittingSurfaceTriangle>(faces.Count / 3);
            // Right-handed grid axes can become left-handed in the world.
            bool flip = Vector3.Dot(Vector3.Cross(frame.Right, Vector3.up), frame.Forward) < 0;
            for (int i = 0; i < faces.Count; i += 3)
            {
                Vector3 a = world[faces[i]], b = world[faces[i + (flip ? 2 : 1)]], c = world[faces[i + (flip ? 1 : 2)]];
                var normal = Vector3.Cross(b - a, c - a);
                float length = normal.magnitude;
                if (length > 1e-12f) wrapped.Add(new FittingSurfaceTriangle(a, b, c, normal / length));
            }
            return wrapped;
        }

        // Cells round the surface off by a few millimeters. Move it onto the original mesh
        // where neighbors agree on how far. They disagree in fur, which keeps the smooth shape.
        void Snap(Vector3[] points, List<int> faces, List<FittingSurfaceTriangle> skin)
        {
            if (skin.Count == 0) return;
            var nearest = ClearanceSurface.NearestPoint(skin);
            var outward = new Vector3[points.Length];
            var moves = new float[points.Length];
            Parallel.For(0, points.Length, i =>
            {
                outward[i] = Outward(points[i]);
                float move = 0;
                for (int step = 0; step < 3; step++)
                    move += Vector3.Dot(nearest(points[i] + outward[i] * move) - points[i] - outward[i] * move, outward[i]);
                moves[i] = Mathf.Abs(move) < cell * 1.75f ? move : float.NaN;
            });
            var agreed = new bool[points.Length];
            var (totals, counts) = Around(i => !float.IsNaN(moves[i]));
            for (int i = 0; i < agreed.Length; i++)
                agreed[i] = counts[i] > 0 && Mathf.Abs(moves[i] - totals[i] / counts[i]) < cell * .2f;
            for (int i = 0; i < moves.Length; i++) if (!agreed[i]) moves[i] = 0;
            for (int pass = 0; pass < 12; pass++)
            {
                (totals, counts) = Around(_ => true);
                for (int i = 0; i < moves.Length; i++) if (!agreed[i] && counts[i] > 0) moves[i] = totals[i] / counts[i];
            }
            for (int i = 0; i < points.Length; i++) points[i] += outward[i] * moves[i];

            (float[], int[]) Around(Func<int, bool> use)
            {
                var total = new float[points.Length];
                var count = new int[points.Length];
                for (int i = 0; i < faces.Count; i++)
                {
                    int a = faces[i], b = faces[i % 3 == 2 ? i - 2 : i + 1];
                    if (!use(b)) continue;
                    total[a] += moves[b];
                    count[a]++;
                }
                return (total, count);
            }
        }
    }
}
