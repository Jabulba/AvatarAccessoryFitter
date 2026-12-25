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
        readonly Vector3 neck, right, forward, origin;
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
            (neck, right, forward) = (frame.Neck, frame.Right, frame.Forward);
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
            cover.AddRange(Keep(clothes, FacesOut));
            if (tufts == null) return cover;
            bool Under(Vector3 point) => Distance(point, body) <= rise * Beside(Ahead(point), back);
            cover.AddRange(Keep(tufts.Triangles, t => FacesOut(t) && Under(t.A) && Under(t.B) && Under(t.C)));
            return cover;

            bool FacesOut(FittingSurfaceTriangle t)
            {
                var middle = (t.A + t.B + t.C) / 3;
                return InGrid(ToGrid(middle)) && Vector3.Dot(t.Normal, Outward(middle)) > 0;
            }
        }

        static List<FittingSurfaceTriangle> Keep(IReadOnlyList<FittingSurfaceTriangle> triangles, Func<FittingSurfaceTriangle, bool> wanted)
        {
            var kept = new bool[triangles.Count];
            Parallel.For(0, kept.Length, i => kept[i] = wanted(triangles[i]));
            var result = new List<FittingSurfaceTriangle>();
            for (int i = 0; i < kept.Length; i++) if (kept[i]) result.Add(triangles[i]);
            return result;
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
            Slices(z => { for (int i = z * nx * ny, end = i + nx * ny; i < end; i++) core[i] |= filled[i]; });
            var limits = new Vector3(nx, ny, nz);
            Parallel.For(0, clothes.Count, i =>
            {
                Vector3 a = corners[3 * i], b = corners[3 * i + 1], c = corners[3 * i + 2];
                var low = Vector3.Min(a, Vector3.Min(b, c));
                var high = Vector3.Max(a, Vector3.Max(b, c));
                if (high.x < 0 || high.y < 0 || high.z < 0 || low.x > limits.x || low.y > limits.y || low.z > limits.z) return;
                var t = clothes[i];
                if (Vector3.Dot(t.Normal, Outward((t.A + t.B + t.C) / 3)) <= 0) return;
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
            });
        }

        void Slices(Action<int> work) => Parallel.For(0, nz, work);

        // Grid axes follow the avatar, so facing away from world forward changes nothing.
        Vector3 ToGrid(Vector3 world)
        {
            var p = world - neck;
            return (new Vector3(Vector3.Dot(p, right), p.y, Vector3.Dot(p, forward)) - origin) / cell;
        }

        Vector3 Direction(Vector3 grid) => frame.Right * grid.x + Vector3.up * grid.y + frame.Forward * grid.z;

        int Index(int x, int y, int z) => x + nx * (y + ny * z);

        bool[] Fill(Vector3[] corners)
        {
            var votes = Scratch<byte>.Rent(nx * ny * nz);
            Array.Clear(votes, 0, votes.Length);
            for (int axis = 0; axis < 3; axis++) Cross(corners, axis, votes);
            var solid = new bool[nx * ny * nz];
            Slices(z => { for (int i = z * nx * ny, end = i + nx * ny; i < end; i++) solid[i] = votes[i] >= Majority; });
            Scratch<byte>.Return(votes);
            return solid;
        }

        // Count signed crossings along every grid line parallel to one axis.
        void Cross(Vector3[] corners, int axis, byte[] votes)
        {
            var size = new Vector3Int(nx, ny, nz);
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            int width = size[u], height = size[v], length = size[axis];
            // Every part of the triangles collects its own crossings. They are sorted by line afterwards.
            const int part = 4096;
            int faces = corners.Length / 3;
            var parts = new List<(int line, float depth, int sign)>[(faces + part - 1) / part];
            Parallel.For(0, parts.Length, k =>
            {
                var found = parts[k] = new List<(int, float, int)>();
                for (int i = 3 * k * part, last = Mathf.Min(3 * faces, i + 3 * part); i < last; i += 3)
                {
                    Vector3 a = corners[i], b = corners[i + 1], c = corners[i + 2];
                    float au = a[u], av = a[v], bu = b[u], bv = b[v], cu = c[u], cv = c[v];
                    float area = (bu - au) * (cv - av) - (bv - av) * (cu - au);
                    if (area == 0) continue;
                    // Off-center sample lines keep authored symmetry planes and
                    // shared edges from lying exactly on a line.
                    const float du = .50137f, dv = .49871f;
                    int u0 = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(au, Mathf.Min(bu, cu)) - du));
                    int u1 = Mathf.Min(width - 1, Mathf.FloorToInt(Mathf.Max(au, Mathf.Max(bu, cu)) - du));
                    int v0 = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(av, Mathf.Min(bv, cv)) - dv));
                    int v1 = Mathf.Min(height - 1, Mathf.FloorToInt(Mathf.Max(av, Mathf.Max(bv, cv)) - dv));
                    for (int q = v0; q <= v1; q++)
                    for (int p = u0; p <= u1; p++)
                    {
                        float x = p + du, y = q + dv;
                        float s = ((x - au) * (cv - av) - (y - av) * (cu - au)) / area;
                        float t = ((bu - au) * (y - av) - (bv - av) * (x - au)) / area;
                        if (s < 0 || t < 0 || s + t > 1) continue;
                        found.Add((p + width * q, a[axis] + s * (b[axis] - a[axis]) + t * (c[axis] - a[axis]), area > 0 ? 1 : -1));
                    }
                }
            });
            var starts = new int[width * height + 1];
            foreach (var found in parts) foreach (var hit in found) starts[hit.line + 1]++;
            for (int i = 0; i < starts.Length - 1; i++) starts[i + 1] += starts[i];
            var next = (int[])starts.Clone();
            var depths = new float[starts[^1]];
            var signs = new int[depths.Length];
            foreach (var found in parts)
                foreach (var (line, depth, sign) in found) (depths[next[line]], signs[next[line]++]) = (depth, sign);

            var stride = new Vector3Int(1, nx, nx * ny);
            int step = stride[axis];
            Parallel.For(0, height, q =>
            {
                for (int p = 0; p < width; p++)
                {
                    int hit = starts[p + width * q], last = starts[p + width * q + 1];
                    if (hit == last) continue;
                    Array.Sort(depths, signs, hit, last - hit);
                    int above = 0, below = 0;
                    for (int i = hit; i < last; i++) above += signs[i];
                    int index = p * stride[u] + q * stride[v];
                    for (int i = 0; i < length; i++, index += step)
                    {
                        for (; hit < last && depths[hit] <= i + .5f; hit++)
                        {
                            above -= signs[hit];
                            below -= signs[hit];
                        }
                        votes[index] += (byte)((above > 0 ? 1 : 0) + (below > 0 ? 1 : 0));
                    }
                }
            });
        }

        // Keep what a ball can reach without leaving the solid.
        bool[] Open(bool[] solid)
        {
            int count = solid.Length, slice = nx * ny;
            float[] depth = Scratch<float>.Rent(count), reach = Scratch<float>.Rent(count);
            Transform(solid, false, depth);
            var kept = new bool[count];
            var centers = new bool[count];
            foreach (var (size, behind) in Shaving)
            {
                float radius = frame.Shoulders * size / cell, squared = radius * radius;
                int first = Mathf.Clamp(Mathf.CeilToInt((-frame.Shoulders * behind - origin.z) / cell), 0, nz);
                Slices(z => { for (int i = z * slice, end = i + slice; i < end; i++) centers[i] = z >= first && depth[i] > squared; });
                Transform(centers, true, reach);
                Slices(z => { for (int i = z * slice, end = i + slice; i < end; i++) if (reach[i] <= squared) kept[i] = true; });
            }
            Scratch<float>.Return(depth);
            Scratch<float>.Return(reach);
            return kept;
        }

        bool[] Close(bool[] solid, float radius)
        {
            int count = solid.Length, slice = nx * ny;
            var distance = Scratch<float>.Rent(count);
            var filled = new bool[count];
            float squared = radius * radius;
            Transform(solid, true, distance);
            Slices(z => { for (int i = z * slice, end = i + slice; i < end; i++) filled[i] = distance[i] <= squared; });
            Transform(filled, false, distance);
            Slices(z => { for (int i = z * slice, end = i + slice; i < end; i++) filled[i] = solid[i] || distance[i] > squared; });
            Scratch<float>.Return(distance);
            return filled;
        }

        // Drop anything the opening detached from the torso, such as the end of a thick tuft.
        void KeepBody(bool[] solid)
        {
            var seen = new bool[solid.Length];
            var waiting = new Stack<int>();
            var start = ToGrid(frame.Neck);
            var end = ToGrid(Vector3.Lerp(frame.Neck, frame.Hips, .5f));
            for (int i = 0; i <= 100; i++)
            {
                var p = Vector3Int.FloorToInt(Vector3.Lerp(start, end, i / 100f));
                if (p.x < 0 || p.y < 0 || p.z < 0 || p.x >= nx || p.y >= ny || p.z >= nz) continue;
                int index = Index(p.x, p.y, p.z);
                if (solid[index]) waiting.Push(index);
            }
            if (waiting.Count == 0) return;
            while (waiting.Count > 0)
            {
                int index = waiting.Pop();
                if (seen[index]) continue;
                // Take the whole run of solid cells along the row, and look for one start of every run beside it.
                int row = index / nx, y = row % ny, z = row / ny, from = index, to = index;
                while (from > row * nx && solid[from - 1]) from--;
                while (to < row * nx + nx - 1 && solid[to + 1]) to++;
                for (int i = from; i <= to; i++) seen[i] = true;
                if (y > 0) Beside(-nx);
                if (y < ny - 1) Beside(nx);
                if (z > 0) Beside(-nx * ny);
                if (z < nz - 1) Beside(nx * ny);

                void Beside(int offset)
                {
                    bool before = false;
                    for (int i = from + offset; i <= to + offset; i++)
                    {
                        bool open = solid[i] && !seen[i];
                        if (open && !before) waiting.Push(i);
                        before = open;
                    }
                }
            }
            Array.Copy(seen, solid, solid.Length);
        }

        float[] Signed(bool[] solid)
        {
            var outside = new float[solid.Length];
            var inside = Scratch<float>.Rent(solid.Length);
            Transform(solid, true, outside);
            Transform(solid, false, inside);
            Slices(z =>
            {
                for (int i = z * nx * ny, end = i + nx * ny; i < end; i++)
                    outside[i] = (outside[i] > 0 ? Mathf.Sqrt(outside[i]) - .5f : .5f - Mathf.Sqrt(inside[i])) * cell;
            });
            Scratch<float>.Return(inside);
            return outside;
        }

        // Squared distance in cells to the nearest cell with this value.
        // Felzenszwalb and Huttenlocher's lower envelope, one axis at a time.
        void Transform(bool[] cells, bool target, float[] field)
        {
            const float far = 1e9f;
            // Along a row the nearest cell is simply the last one that was passed.
            Parallel.For(0, nz * ny, row =>
            {
                int first = row * nx, end = first + nx, last = -1;
                for (int i = first; i < end; i++)
                {
                    if (cells[i] == target) last = i;
                    float d = i - last;
                    field[i] = last < 0 ? far : d * d;
                }
                if (last < 0) return;
                last = -1;
                for (int i = end - 1; i >= first; i--)
                {
                    if (cells[i] == target) last = i;
                    float d = last - i;
                    if (last >= 0 && d * d < field[i]) field[i] = d * d;
                }
            });
            Pass(ny, nx, nz, nx * ny);
            Pass(nz, nx * ny, ny, nx);

            // Lines next to each other are also next to each other in memory. Read several at once.
            void Pass(int length, int stride, int rows, int rowStride)
            {
                const int together = 16;
                Parallel.For(0, rows, () => (new float[length * together], new int[length], new float[length + 1]), (row, _, buffers) =>
                {
                    var (values, sites, starts) = buffers;
                    for (int x = 0; x < nx; x += together)
                    {
                        int lines = Mathf.Min(together, nx - x), offset = row * rowStride + x;
                        for (int q = 0, at = offset; q < length; q++, at += stride)
                            for (int line = 0; line < lines; line++) values[line * length + q] = field[at + line];
                        for (int line = 0; line < lines; line++) Envelope(values, line * length, length, offset + line, stride, sites, starts);
                    }
                    return buffers;
                }, _ => { });
            }

            void Envelope(float[] values, int from, int length, int offset, int stride, int[] sites, float[] starts)
            {
                bool uniform = true;
                for (int i = 1; i < length && uniform; i++) uniform = values[from + i] == values[from];
                // Every cell is then its own nearest one.
                if (uniform) return;
                int k = 0;
                sites[0] = 0;
                starts[0] = float.NegativeInfinity;
                starts[1] = float.PositiveInfinity;
                for (int q = 1; q < length; q++)
                {
                    float s, value = values[from + q];
                    while (true)
                    {
                        int site = sites[k];
                        s = (value + (float)q * q - values[from + site] - (float)site * site) / (2f * (q - site));
                        if (s > starts[k]) break;
                        k--;
                    }
                    sites[++k] = q;
                    starts[k] = s;
                    starts[k + 1] = float.PositiveInfinity;
                }
                k = 0;
                for (int q = 0; q < length; q++)
                {
                    while (starts[k + 1] < q) k++;
                    float d = q - sites[k];
                    field[offset + q * stride] = d * d + values[from + sites[k]];
                }
            }
        }

        // Cells quantize the distance into steps. A small blur restores usable slopes.
        void Blur(float[] field)
        {
            Slices(z =>
            {
                for (int y = 0; y < ny; y++)
                    for (int pass = 0; pass < 2; pass++)
                    {
                        int offset = nx * (y + ny * z);
                        float previous = field[offset];
                        for (int i = 0; i < nx; i++)
                        {
                            float current = field[offset + i], next = i + 1 < nx ? field[offset + i + 1] : current;
                            field[offset + i] = previous * .25f + current * .5f + next * .25f;
                            previous = current;
                        }
                    }
            });
            Across(ny, nx, nz, nx * ny);
            Across(nz, nx * ny, ny, nx);

            // The same for a whole row of lines at once.
            void Across(int length, int stride, int rows, int rowStride) => Parallel.For(0, rows, () => new float[nx], (row, _, previous) =>
            {
                int offset = row * rowStride;
                for (int pass = 0; pass < 2; pass++)
                {
                    Array.Copy(field, offset, previous, 0, nx);
                    for (int i = 0; i < length; i++)
                    {
                        int index = offset + i * stride, after = i + 1 < length ? index + stride : index;
                        for (int x = 0; x < nx; x++)
                        {
                            float current = field[index + x], next = field[after + x];
                            field[index + x] = previous[x] * .25f + current * .5f + next * .25f;
                            previous[x] = current;
                        }
                    }
                }
                return previous;
            }, _ => { });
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
            // This runs millions of times for one fit, so it does without vectors and calls. Unity calculates in double precision
            // and only rounds where a vector would hold the value. Without the casts the same fit would come out a little different.
            float px = (float)(world.x - neck.x), py = (float)(world.y - neck.y), pz = (float)(world.z - neck.z);
            float x = (float)((float)((float)((float)(px * right.x + py * right.y + pz * right.z) - origin.x) / cell) - .5f);
            float y = (float)((float)((float)(py - origin.y) / cell) - .5f);
            float z = (float)((float)((float)((float)(px * forward.x + py * forward.y + pz * forward.z) - origin.z) / cell) - .5f);
            // Clamping keeps the nearest known distance beyond the grid.
            float endX = (float)(nx - 1.001f), endY = (float)(ny - 1.001f), endZ = (float)(nz - 1.001f);
            x = x < 0 ? 0 : x > endX ? endX : x;
            y = y < 0 ? 0 : y > endY ? endY : y;
            z = z < 0 ? 0 : z > endZ ? endZ : z;
            int i = (int)x, j = (int)y, k = (int)z;
            x -= i;
            y -= j;
            z -= k;
            int a = i + nx * (j + ny * k), b = a + nx, c = a + nx * ny, d = c + nx;
            float la = (float)(distance[a] + (distance[a + 1] - distance[a]) * x), lb = (float)(distance[b] + (distance[b + 1] - distance[b]) * x);
            float lc = (float)(distance[c] + (distance[c + 1] - distance[c]) * x), ld = (float)(distance[d] + (distance[d + 1] - distance[d]) * x);
            float near = la + (lb - la) * y, deep = lc + (ld - lc) * y;
            return (float)(near + (deep - near) * z);
        }

        /// <summary>Kept with the body, because every fit asks for the same.</summary>
        internal readonly NeckSize Size = new();

        internal sealed class NeckSize
        {
            internal bool Known;
            internal (Vector3 center, float radius)? Neck;
        }

        internal Vector3 Outward(Vector3 world, float grown = 1)
        {
            float d = cell;
            Vector3 right = this.right * d, up = Vector3.up * d, forward = this.forward * d;
            Vector3 slope;
            if (grown >= 1 || !HasFur)
                slope = new Vector3(Distance(world + right, distance) - Distance(world - right, distance),
                    Distance(world + up, distance) - Distance(world - up, distance), Distance(world + forward, distance) - Distance(world - forward, distance));
            else
                slope = new Vector3(Distance(world + right, grown) - Distance(world - right, grown),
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
            var distance = this.distance;
            int slice = nx * ny;
            // Every slice of the grid finds its own points and faces. Together they keep the order of the grid.
            var found = new List<(int cell, Vector3 point)>[nz - 1];
            Slices(z =>
            {
                if (z == nz - 1) return;
                var own = found[z] = new List<(int, Vector3)>();
                for (int y = 0; y < ny - 1; y++)
                for (int x = 0; x < nx - 1; x++)
                {
                    int corner = Index(x, y, z), above = corner + nx, behind = corner + slice, both = behind + nx;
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
                        Edge(alongZ, alongZ + slice, new Vector3(u, v, 0), Vector3.forward);
                    }
                    if (crossings > 0) own.Add((corner, sum / crossings + new Vector3(x + .5f, y + .5f, z + .5f)));
                }
            });
            int[] ids = Scratch<int>.Rent(distance.Length);
            System.Array.Clear(ids, 0, distance.Length);
            var points = new List<Vector3>();
            foreach (var own in found)
                foreach (var (at, point) in own)
                {
                    ids[at] = points.Count;
                    points.Add(point);
                }

            var parts = new List<int>[nz];
            Slices(z =>
            {
                var own = parts[z] = new List<int>();
                if (z == 0 || z == nz - 1) return;
                for (int y = 1; y < ny - 1; y++)
                for (int x = 1; x < nx - 1; x++)
                {
                    int at = Index(x, y, z);
                    bool solid = distance[at] < 0;
                    if (distance[at + 1] < 0 == solid && distance[at + nx] < 0 == solid && distance[at + slice] < 0 == solid) continue;
                    Quad(at, 1, nx, slice);
                    Quad(at, nx, slice, 1);
                    Quad(at, slice, 1, nx);
                }
                void Quad(int at, int along, int u, int v)
                {
                    bool inside = distance[at] < 0;
                    if (inside == distance[at + along] < 0) return;
                    int a = ids[at - u - v], b = ids[at - v], c = ids[at], d = ids[at - u];
                    if (!inside) (b, d) = (d, b);
                    own.Add(a);
                    own.Add(b);
                    own.Add(c);
                    own.Add(a);
                    own.Add(c);
                    own.Add(d);
                }
            });
            var faces = new List<int>();
            foreach (var own in parts) faces.AddRange(own);
            Scratch<int>.Return(ids);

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
            // The neighbors of each point, one after the other.
            int count = points.Length;
            var starts = new int[count + 1];
            for (int i = 0; i < faces.Count; i++) starts[faces[i] + 1]++;
            for (int i = 0; i < count; i++) starts[i + 1] += starts[i];
            var next = (int[])starts.Clone();
            var neighbors = new int[faces.Count];
            for (int i = 0; i < neighbors.Length; i++) neighbors[next[faces[i]]++] = faces[i % 3 == 2 ? i - 2 : i + 1];

            var agreed = new bool[count];
            Parallel.For(0, count, i =>
            {
                float total = 0;
                int known = 0;
                for (int k = starts[i]; k < starts[i + 1]; k++)
                {
                    float move = moves[neighbors[k]];
                    if (float.IsNaN(move)) continue;
                    total = (float)(total + move);
                    known++;
                }
                agreed[i] = known > 0 && Mathf.Abs(moves[i] - total / known) < cell * .2f;
            });
            var open = new List<int>();
            for (int i = 0; i < count; i++)
                if (!agreed[i])
                {
                    moves[i] = 0;
                    if (starts[i + 1] > starts[i]) open.Add(i);
                }
            var settled = new float[open.Count];
            for (int pass = 0; pass < 12; pass++)
            {
                Parallel.For(0, settled.Length, n =>
                {
                    float total = 0;
                    int i = open[n];
                    for (int k = starts[i]; k < starts[i + 1]; k++) total = (float)(total + moves[neighbors[k]]);
                    settled[n] = total / (starts[i + 1] - starts[i]);
                });
                for (int n = 0; n < settled.Length; n++) moves[open[n]] = settled[n];
            }
            for (int i = 0; i < count; i++) points[i] += outward[i] * moves[i];
        }
    }
}
