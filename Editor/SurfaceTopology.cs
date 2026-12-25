using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Which faces of a mesh are connected into one piece, whatever the pose.</summary>
    internal sealed class SurfaceTopology
    {
        // Reading a detailed avatar takes a while. Another window, or choosing the same avatar again, can use the same result.
        static readonly List<(Hash128 Signature, SurfaceTopology Topology)> recent = new();
        const int Kept = 12;

        // A mesh that is imported again can keep its identity.
        [InitializeOnLoadMethod]
        static void ForgetChangedMeshes() => EditorApplication.projectChanged += recent.Clear;

        internal static SurfaceTopology For(Reading reading)
        {
            int known = recent.FindIndex(item => item.Signature == reading.Signature);
            var topology = known >= 0 ? recent[known].Topology : reading.Finish();
            if (known >= 0) recent.RemoveAt(known);
            else if (recent.Count == Kept) recent.RemoveAt(0);
            recent.Add((reading.Signature, topology));
            return topology;
        }

        internal static bool Knows(Hash128 signature) => recent.Exists(item => item.Signature == signature);

        /// <summary>Everything that the result depends on. Only the main thread can read a mesh, but it can do that a little at a time.</summary>
        internal sealed class Reading
        {
            /// <summary>Changes with the mesh.</summary>
            internal readonly Hash128 Signature;
            internal readonly Vector3[] Rest;
            internal readonly List<(int[] Corners, int FaceSize)> Submeshes = new();
            // What moves each vertex, when bones or blend shapes can move them apart.
            internal readonly Hash128[] Motion;
            readonly Mesh skinned;
            readonly int shapes, changes;
            readonly List<(int Shape, int Frame)> frames = new();
            Vector3[][] deltas;
            int next;
            Task<SurfaceTopology> work;

            internal Reading(Hash128 signature, Mesh.MeshData data, Vector3[] rest, Mesh skinned)
            {
                (Signature, Rest, this.skinned) = (signature, rest, skinned);
                if (skinned) (shapes, changes) = (skinned.blendShapeCount, EditorUtility.GetDirtyCount(skinned));
                if (Knows(signature)) return;
                for (int i = 0; i < data.subMeshCount; i++)
                {
                    var submesh = data.GetSubMesh(i);
                    int faceSize = submesh.topology switch
                    {
                        MeshTopology.Triangles => 3,
                        MeshTopology.Quads => 4,
                        _ => 0
                    };
                    if (faceSize == 0) continue;
                    using var buffer = new NativeArray<int>(submesh.indexCount, Allocator.Temp);
                    data.GetIndices(buffer, i);
                    Submeshes.Add((buffer.ToArray(), faceSize));
                }
                if (!skinned) return;
                Motion = new Hash128[rest.Length];
                var counts = skinned.GetBonesPerVertex().ToArray();
                var weights = skinned.GetAllBoneWeights().ToArray();
                var offsets = new int[counts.Length + 1];
                for (int i = 0; i < counts.Length; i++) offsets[i + 1] = offsets[i] + counts[i];
                Parallel.For(0, counts.Length, i =>
                {
                    if (counts[i] > 0) Motion[i].Append(weights, offsets[i], counts[i]);
                });
                for (int shape = 0; shape < skinned.blendShapeCount; shape++)
                    for (int frame = 0; frame < skinned.GetBlendShapeFrameCount(shape); frame++) frames.Add((shape, frame));
            }

            /// <summary>There is more to read, but the mesh is not the same any more.</summary>
            internal bool Outdated => next < frames.Count &&
                (!skinned || skinned.vertexCount != Rest.Length || skinned.blendShapeCount != shapes || EditorUtility.GetDirtyCount(skinned) != changes);

            /// <summary>Spend about this long on the main thread. Returns true until another thread has finished the rest too.</summary>
            internal bool GoesOn(double seconds)
            {
                if (Knows(Signature)) return false;
                if (work == null && Read(EditorApplication.timeSinceStartup + seconds)) work = Task.Run(() => new SurfaceTopology(this));
                return work is not { IsCompleted: true };
            }

            internal SurfaceTopology Finish()
            {
                if (work != null)
                    try { return work.Result; }
                    // Nobody would notice, because the same is worked out again here.
                    catch (AggregateException error) { Debug.LogException(error.InnerException); }
                Read(double.PositiveInfinity);
                return new SurfaceTopology(this);
            }

            bool Read(double until)
            {
                // Read a few shapes at a time and let the other threads hash them.
                const int batch = 16;
                while (next < frames.Count)
                {
                    int count = Mathf.Min(batch, frames.Count - next), from = next;
                    deltas ??= Enumerable.Range(0, count).Select(_ => new Vector3[Rest.Length]).ToArray();
                    for (int k = 0; k < count; k++) skinned.GetBlendShapeFrameVertices(frames[from + k].Shape, frames[from + k].Frame, deltas[k], null, null);
                    Parallel.ForEach(Partitioner.Create(0, Motion.Length), range =>
                    {
                        for (int k = 0; k < count; k++)
                        {
                            var (shape, frame) = frames[from + k];
                            var delta = deltas[k];
                            for (int i = range.Item1; i < range.Item2; i++)
                            {
                                if (delta[i].Equals(Vector3.zero)) continue;
                                Motion[i].Append(shape);
                                Motion[i].Append(frame);
                                Motion[i].Append(ref delta[i]);
                            }
                        }
                    });
                    next += count;
                    if (EditorApplication.timeSinceStartup >= until) break;
                }
                if (next < frames.Count) return false;
                deltas = null;
                return true;
            }
        }

        readonly Vector3[] rest;
        readonly Hash128[] motion;
        // All faces, sorted by piece. Each piece keeps the order of the mesh.
        readonly (int A, int B, int C)[] faces;
        // Where each piece starts, and the end of the last one.
        readonly int[] starts;
        // Only needed when somebody chooses single pieces.
        Hash128[] signatures, identities;

        int Count => starts.Length - 1;
        internal IReadOnlyList<(int, int, int)> FacesOf(int island) => new ArraySegment<(int, int, int)>(faces, starts[island], starts[island + 1] - starts[island]);

        /// <summary>The shape of a piece, whatever its vertices are numbered.</summary>
        internal Hash128 SignatureOf(int island)
        {
            if (signatures == null) Identify();
            return signatures[island];
        }

        /// <summary>Tells pieces with the same shape apart.</summary>
        internal Hash128 SourceIdentityOf(int island)
        {
            if (identities == null) Identify();
            return identities[island];
        }

        SurfaceTopology(Reading mesh)
        {
            rest = mesh.Rest;
            // A seam is continuous only if both copies move together in every pose.
            motion = mesh.Motion;
            // A piece is connected by source indices, even across material slots.
            var parents = new int[rest.Length];
            for (int i = 0; i < parents.Length; i++) parents[i] = i;
            int Root(int i)
            {
                while (parents[i] != i) i = parents[i] = parents[parents[i]];
                return i;
            }

            var found = new List<(int A, int B, int C)>();
            void Connect(int a, int b, int c)
            {
                if ((uint)a >= (uint)parents.Length || (uint)b >= (uint)parents.Length ||
                    (uint)c >= (uint)parents.Length) return;
                int root = Root(a);
                parents[Root(b)] = root;
                parents[Root(c)] = root;
                found.Add((a, b, c));
            }

            foreach (var (indices, faceSize) in mesh.Submeshes)
                for (int i = 0; i + faceSize <= indices.Length; i += faceSize)
                {
                    Connect(indices[i], indices[i + 1], indices[i + 2]);
                    // Unity's quad conversion splits along the first-to-third vertex diagonal.
                    if (faceSize == 4)
                        Connect(indices[i], indices[i + 2], indices[i + 3]);
                }

            // Only a unique pair of opposite boundary edges can close a UV or normal seam.
            // Count all occurrences first so coincident copies cannot join along a shared diagonal.
            var numbers = new PlaceTable();
            var places = Array.ConvertAll(rest, numbers.Number);
            // An edge that is there more than once holds no vertices.
            var edges = new List<(int a, int b)>(found.Count * 3);
            using var table = new EdgeTable(found.Count * 3);
            void CountEdge(int a, int b)
            {
                int known = table[places[a], places[b]];
                if (known != 0)
                {
                    edges[known - 1] = (-1, -1);
                    return;
                }
                edges.Add((a, b));
                table[places[a], places[b]] = edges.Count;
            }
            foreach (var (a, b, c) in found)
            {
                CountEdge(a, b);
                CountEdge(b, c);
                CountEdge(c, a);
            }
            foreach (var (a, b) in edges)
            {
                if (a < 0 || ComparePosition(rest[a], rest[b]) >= 0) continue;
                int opposite = table[places[b], places[a]];
                if (opposite == 0) continue;
                var other = edges[opposite - 1];
                if (other.a < 0) continue;
                if (motion != null && (motion[a] != motion[other.b] || motion[b] != motion[other.a])) continue;
                parents[Root(a)] = Root(other.a);
            }

            var islands = new int[parents.Length];
            var sizes = new List<int>();
            foreach (var (a, _, _) in found)
            {
                int root = Root(a);
                if (islands[root] == 0)
                {
                    sizes.Add(0);
                    islands[root] = sizes.Count;
                }
                sizes[islands[root] - 1]++;
            }
            starts = new int[sizes.Count + 1];
            for (int i = 0; i < sizes.Count; i++) starts[i + 1] = starts[i] + sizes[i];
            var next = (int[])starts.Clone();
            faces = new (int, int, int)[found.Count];
            foreach (var face in found) faces[next[islands[Root(face.A)] - 1]++] = face;
        }

        /// <summary>The usable faces of every piece in this pose.</summary>
        internal PosedFaces[] Pose(Vector3[] vertices, bool mirrored)
        {
            var posed = new FittingSurfaceTriangle[faces.Length];
            var usable = new bool[faces.Length];
            if (faces.Length > 0) Parallel.ForEach(Partitioner.Create(0, faces.Length), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    var (a, b, c) = faces[i];
                    var first = vertices[a];
                    // Mirroring reverses winding. Keep the triangle facing the source exterior.
                    var second = vertices[mirrored ? c : b];
                    var third = vertices[mirrored ? b : c];
                    var normal = Vector3.Cross(second - first, third - first);
                    float normalLength = normal.magnitude;
                    if (!(normalLength > 0 && float.IsFinite(normalLength))) continue;
                    posed[i] = new FittingSurfaceTriangle(first, second, third, normal / normalLength);
                    usable[i] = true;
                }
            });
            var result = new PosedFaces[Count];
            Parallel.For(0, result.Length, island =>
            {
                int start = starts[island], end = starts[island + 1];
                List<FittingSurfaceTriangle> kept;
                if (Array.IndexOf(usable, false, start, end - start) < 0)
                    kept = new List<FittingSurfaceTriangle>(new ArraySegment<FittingSurfaceTriangle>(posed, start, end - start));
                else
                {
                    kept = new List<FittingSurfaceTriangle>(end - start);
                    for (int i = start; i < end; i++) if (usable[i]) kept.Add(posed[i]);
                }
                result[island] = new PosedFaces(kept);
            });
            return result;
        }

        void Identify()
        {
            // Hash rest geometry independently of vertex numbers and triangle order.
            var shapes = new Hash128[faces.Length];
            Parallel.For(0, faces.Length, i => shapes[i] = FaceSignature(rest[faces[i].A], rest[faces[i].B], rest[faces[i].C]));
            // Identical shapes on the same mesh can still use different vertices and bones. Every vertex belongs to one piece.
            var uses = new int[rest.Length];
            var pieceOf = new int[rest.Length];
            for (int island = 0; island < Count; island++)
                for (int i = starts[island]; i < starts[island + 1]; i++)
                {
                    var (a, b, c) = faces[i];
                    uses[a]++;
                    uses[b]++;
                    uses[c]++;
                    pieceOf[a] = pieceOf[b] = pieceOf[c] = island;
                }
            var vertices = new int[faces.Length * 3];
            var next = Array.ConvertAll(starts, start => start * 3);
            for (int i = 0; i < uses.Length; i++)
                for (int use = 0; use < uses[i]; use++) vertices[next[pieceOf[i]]++] = i;

            var (shapeOf, identityOf) = (new Hash128[Count], new Hash128[Count]);
            Parallel.For(0, Count, island =>
            {
                int start = starts[island], count = starts[island + 1] - start;
                Array.Sort(shapes, start, count);
                shapeOf[island] = Hash128.Compute(shapes, start, count);
                var identity = Hash128.Compute(vertices, start * 3, count * 3);
                if (motion != null)
                    for (int i = start * 3; i < (start + count) * 3; i++) identity.Append(ref motion[vertices[i]]);
                identityOf[island] = identity;
            });
            (signatures, identities) = (shapeOf, identityOf);
        }

        static int ComparePosition(Vector3 a, Vector3 b)
        {
            int order = a.x.CompareTo(b.x);
            if (order == 0) order = a.y.CompareTo(b.y);
            return order == 0 ? a.z.CompareTo(b.z) : order;
        }

        static Hash128 FaceSignature(Vector3 a, Vector3 b, Vector3 c)
        {
            // Rotate to a consistent starting corner without reversing the winding.
            if (ComparePosition(b, a) < 0 && ComparePosition(b, c) <= 0) (a, b, c) = (b, c, a);
            else if (ComparePosition(c, a) < 0) (a, b, c) = (c, a, b);
            var signature = Hash128.Compute(ref a);
            signature.Append(ref b);
            signature.Append(ref c);
            return signature;
        }
    }
}
