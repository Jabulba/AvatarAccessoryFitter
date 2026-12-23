using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>A posed triangle in world space, wound toward the surface exterior.</summary>
    public readonly struct FittingSurfaceTriangle
    {
        public Vector3 A { get; }
        public Vector3 B { get; }
        public Vector3 C { get; }
        public Vector3 Normal { get; }

        internal FittingSurfaceTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
        {
            A = a;
            B = b;
            C = c;
            Normal = normal;
        }
    }

    public sealed class FittingSurfacePiece
    {
        internal int ChoiceIndex = -1;
        internal Mesh SourceMesh;
        internal Hash128 Signature;
        internal Hash128 SourceIdentity;
        internal readonly List<FittingSurfaceTriangle> Faces = new();
        /// <summary>Vertex indices in the source mesh.</summary>
        internal IReadOnlyList<(int, int, int)> SourceFaces = System.Array.Empty<(int, int, int)>();
        internal bool Usable => Faces.Count != 0;
        internal bool CanRepair => Usable && ChoiceIndex < 0;
        public bool Included { get; internal set; }
        Bounds? measured;
        public Bounds Bounds
        {
            get
            {
                if (measured is Bounds known) return known;
                if (Faces.Count == 0) return default;
                var bounds = new Bounds(Faces[0].A, Vector3.zero);
                foreach (var face in Faces)
                {
                    bounds.Encapsulate(face.A);
                    bounds.Encapsulate(face.B);
                    bounds.Encapsulate(face.C);
                }
                measured = bounds;
                return bounds;
            }
        }
    }

    public readonly struct FittingSurfaceSelection
    {
        public GameObject Source { get; }
        public string Label { get; }
        public bool Hidden { get; }
        public string Problem { get; }

        public IReadOnlyList<string> Unresolved { get; }
        readonly IReadOnlyList<(int ChoiceIndex, string Message)> issues;
        internal int ChoiceIndexForIssue(int issue) => issues[issue].ChoiceIndex;

        public IReadOnlyList<FittingSurfacePiece> Pieces { get; }

        readonly object pose;

        internal FittingSurfaceSelection(GameObject source, string label, string problem,
            List<FittingSurfacePiece> pieces, List<(int ChoiceIndex, string Message)> issues, object pose = null)
        {
            this.pose = pose;
            this.issues = issues.AsReadOnly();
            Unresolved = issues.ConvertAll(issue => issue.Message).AsReadOnly();
            Source = source;
            Label = label;
            var renderer = source ? source.GetComponent<Renderer>() : null;
            // Ignore forceRenderingOff, which this tool uses to swap in its own previews.
            Hidden = source && (!source.activeInHierarchy || SceneVisibilityManager.instance.IsHidden(source)
                || (renderer && !renderer.enabled));
            Problem = problem;
            Pieces = pieces.AsReadOnly();
        }

        /// <summary>Nothing about this mesh or what was chosen on it has changed.</summary>
        internal bool Same(in FittingSurfaceSelection other)
        {
            if (pose == null || pose != other.pose || Source != other.Source || Label != other.Label || Hidden != other.Hidden || Problem != other.Problem ||
                Pieces.Count != other.Pieces.Count || !issues.SequenceEqual(other.issues)) return false;
            for (int i = 0; i < Pieces.Count; i++)
                if (Pieces[i].Included != other.Pieces[i].Included || Pieces[i].ChoiceIndex != other.Pieces[i].ChoiceIndex) return false;
            return true;
        }
    }

    public sealed class FittingSurfacePreview
    {
        public IReadOnlyList<FittingSurfaceTriangle> Triangles { get; }
        public IReadOnlyList<FittingSurfaceSelection> Selections { get; }
        public bool HasUsableSurface { get; }
        /// <summary>A new look at the same, unchanged meshes. What was worked out for one is true for the other.</summary>
        internal bool Same(FittingSurfacePreview other)
        {
            if (other == null || Signature != other.Signature || Selections.Count != other.Selections.Count) return false;
            for (int i = 0; i < Selections.Count; i++) if (!Selections[i].Same(other.Selections[i])) return false;
            return true;
        }

        ClearanceSurface clearanceIndex;
        internal ClearanceSurface ClearanceIndex => clearanceIndex ??= new ClearanceSurface(this);
        internal Hash128 Signature { get; }

        /// <summary>Last selected layer along a ray from inside the avatar, in world space.</summary>
        public bool TryGetOutermostPoint(Ray outward, out Vector3 point, float maxDistance = float.PositiveInfinity) =>
            TryGetOutermostPoint(outward, out point, out _, maxDistance);

        // Drape queries lie in horizontal or vertical slices. Index each
        // triangle in every slab it crosses so repeated probes over a large
        // avatar only inspect faces near the ray.
        sealed class Slices
        {
            const int Count = 128;
            readonly List<FittingSurfaceTriangle>[] slabs = new List<FittingSurfaceTriangle>[Count];
            readonly int axis;
            readonly float start, scale;

            internal Slices(IReadOnlyList<FittingSurfaceTriangle> triangles, int axis)
            {
                this.axis = axis;
                float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
                foreach (var t in triangles)
                {
                    lo = Mathf.Min(lo, Mathf.Min(t.A[axis], Mathf.Min(t.B[axis], t.C[axis])));
                    hi = Mathf.Max(hi, Mathf.Max(t.A[axis], Mathf.Max(t.B[axis], t.C[axis])));
                }
                start = lo;
                scale = hi > lo ? Count / (hi - lo) : 0;
                for (int i = 0; i < Count; i++) slabs[i] = new List<FittingSurfaceTriangle>();
                foreach (var t in triangles)
                {
                    int a = Bin(t.A), b = Bin(t.B), c = Bin(t.C);
                    int first = Mathf.Min(a, Mathf.Min(b, c)), last = Mathf.Max(a, Mathf.Max(b, c));
                    for (int i = first; i <= last; i++) slabs[i].Add(t);
                }
            }

            int Bin(Vector3 p) => Mathf.Clamp((int)((p[axis] - start) * scale), 0, Count - 1);
            internal List<FittingSurfaceTriangle> At(Vector3 p) => slabs[Bin(p)];
        }

        Slices horizontal, vertical;

        internal bool TryGetOutermostPoint(Ray outward, out Vector3 point, out FittingSurfaceTriangle support, float maxDistance)
        {
            var triangles = Triangles;
            if (outward.direction.y == 0) triangles = (horizontal ??= new Slices(Triangles, 1)).At(outward.origin);
            else if (outward.direction.x == 0) triangles = (vertical ??= new Slices(Triangles, 0)).At(outward.origin);
            support = default;
            float farthest = -1;
            for (int i = 0; i < triangles.Count; i++)
            {
                var face = triangles[i];
                var ab = face.B - face.A;
                var ac = face.C - face.A;
                var p = Vector3.Cross(outward.direction, ac);
                float det = Vector3.Dot(ab, p);
                if (det == 0) continue;
                var offset = outward.origin - face.A;
                float u = Vector3.Dot(offset, p) / det;
                const float edgeTolerance = .000001f;
                if (u < -edgeTolerance || u > 1 + edgeTolerance) continue;
                var q = Vector3.Cross(offset, ab);
                float v = Vector3.Dot(outward.direction, q) / det;
                if (v < -edgeTolerance || u + v > 1 + edgeTolerance) continue;
                float distance = Vector3.Dot(ac, q) / det;
                if (distance >= 0 && distance <= maxDistance && distance > farthest)
                {
                    farthest = distance;
                    support = face;
                }
            }
            point = farthest >= 0 ? outward.GetPoint(farthest) : default;
            return farthest >= 0;
        }

        /// <summary>The first piece this ray meets, whether or not it is included.</summary>
        public bool TryPick(Ray ray, out int selection, out int piece)
        {
            selection = piece = -1;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < Selections.Count; i++)
                for (int j = 0; j < Selections[i].Pieces.Count; j++)
                {
                    var candidate = Selections[i].Pieces[j];
                    if (!candidate.Usable || !candidate.Bounds.IntersectRay(ray)) continue;
                    foreach (var face in candidate.Faces)
                    {
                        Vector3 ab = face.B - face.A, ac = face.C - face.A, p = Vector3.Cross(ray.direction, ac);
                        float det = Vector3.Dot(ab, p);
                        if (det == 0) continue;
                        var offset = ray.origin - face.A;
                        float u = Vector3.Dot(offset, p) / det;
                        if (u < 0 || u > 1) continue;
                        var q = Vector3.Cross(offset, ab);
                        float v = Vector3.Dot(ray.direction, q) / det, distance = Vector3.Dot(ac, q) / det;
                        if (v < 0 || u + v > 1 || distance <= 0 || distance >= nearest) continue;
                        (nearest, selection, piece) = (distance, i, j);
                    }
                }
            return piece >= 0;
        }

        /// <summary>This piece and the others built like it, such as every tuft of one mane.</summary>
        public IReadOnlyList<int> LookAlikes(int selection, int piece)
        {
            var pieces = Selections[selection].Pieces;
            float size = pieces[piece].Bounds.size.magnitude;
            var alike = new List<int>();
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Faces.Count != pieces[piece].Faces.Count) continue;
                float other = pieces[i].Bounds.size.magnitude;
                if (i == piece || other < size * 3 && size < other * 3 && !IsBody(selection, i)) alike.Add(i);
            }
            return alike;
        }

        /// <summary>The largest piece holds the necklace up, so it cannot be left out.</summary>
        public bool IsBody(int selection, int piece)
        {
            if (body == null)
            {
                float largest = -1;
                for (int i = 0; i < Selections.Count; i++)
                    for (int j = 0; j < Selections[i].Pieces.Count; j++)
                        if (Selections[i].Pieces[j] is { Usable: true } candidate && candidate.Bounds.size.sqrMagnitude > largest)
                            (largest, body) = (candidate.Bounds.size.sqrMagnitude, (i, j));
            }
            return body == (selection, piece);
        }

        (int selection, int piece)? body;

        /// <summary>One continuous layer, already reduced to its visible outside.</summary>
        internal static FittingSurfacePreview Layer(IReadOnlyList<FittingSurfaceTriangle> triangles, GameObject source)
        {
            var piece = new FittingSurfacePiece { Included = true };
            piece.Faces.AddRange(triangles);
            return new FittingSurfacePreview(new List<FittingSurfaceTriangle>(triangles), new List<FittingSurfaceSelection>
            {
                new(source, source ? source.name : "", null, new List<FittingSurfacePiece> { piece }, new List<(int, string)>())
            });
        }

        internal FittingSurfacePreview(List<FittingSurfaceTriangle> triangles, List<FittingSurfaceSelection> selections)
        {
            var signature = Hash128.Compute(triangles);
            // Identical flattened triangles can form different open and
            // closed layers when a renderer is split or replaced.
            foreach (var selection in selections)
            {
                int count = 0;
                foreach (var piece in selection.Pieces)
                {
                    if (!piece.Included || !piece.Usable) continue;
                    signature.Append(piece.Faces.Count);
                    count += piece.Faces.Count;
                }
                signature.Append(count);
            }
            Signature = signature;
            Triangles = triangles.AsReadOnly();
            Selections = selections.AsReadOnly();
            HasUsableSurface = triangles.Count != 0 && !selections.Exists(selection =>
                selection.Problem != null || selection.Unresolved.Count != 0);
        }
    }

    sealed class FittingSurfaceCapture
    {
        internal string Append(GameObject source, List<FittingSurfacePiece> pieces)
        {
            if (!source) return "The selected mesh is missing. Replace or remove it.";

            var transform = source.transform.localToWorldMatrix;
            float determinant = transform.determinant;
            if (determinant == 0 || !float.IsFinite(determinant))
                return "Give the mesh and its parents finite, nonzero scale, or remove this choice.";

            bool mirrored = determinant < 0;
            if (source.TryGetComponent<SkinnedMeshRenderer>(out var skinned))
                return AppendSkinnedMesh(skinned, transform, mirrored, pieces);
            if (!source.TryGetComponent<MeshRenderer>(out _) || !source.TryGetComponent(out MeshFilter filter))
                return "Select a scene object with a static or skinned mesh, or remove this choice.";
            if (!filter.sharedMesh) return "Assign a mesh to the Mesh Filter, replace this choice, or remove it.";

            return AppendMesh(filter.sharedMesh, null, transform, mirrored, pieces);
        }

        string AppendSkinnedMesh(SkinnedMeshRenderer renderer, Matrix4x4 transform, bool mirrored,
            List<FittingSurfacePiece> pieces)
        {
            if (!renderer.sharedMesh)
                return "Assign a mesh to the Skinned Mesh Renderer, replace this choice, or remove it.";

            var snapshot = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                // Scale compensation leaves renderer-local vertices. The full matrix applies scale once.
                renderer.BakeMesh(snapshot, useScale: true);
                return AppendMesh(renderer.sharedMesh, snapshot, transform, mirrored, pieces);
            }
            finally
            {
                Object.DestroyImmediate(snapshot);
            }
        }

        string AppendMesh(Mesh mesh, Mesh snapshot, Matrix4x4 transform, bool mirrored,
            List<FittingSurfacePiece> pieces)
        {
            using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
            var source = data[0];
            if (source.HasVertexAttribute(VertexAttribute.Position) &&
                (!snapshot || source.vertexCount == snapshot.vertexCount))
            {
                using var rest = new NativeArray<Vector3>(source.vertexCount, Allocator.Temp);
                source.GetVertices(rest);
                var posed = snapshot ? snapshot.vertices : rest.ToArray();
                for (int i = 0; i < posed.Length; i++) posed[i] = transform.MultiplyPoint3x4(posed[i]);
                var signature = Hash128.Compute(rest);
                if (source.indexFormat == IndexFormat.UInt16) signature.Append(source.GetIndexData<ushort>());
                else signature.Append(source.GetIndexData<int>());
                for (int i = 0; i < source.subMeshCount; i++)
                {
                    var submesh = source.GetSubMesh(i);
                    signature.Append(submesh.indexStart);
                    signature.Append(submesh.indexCount);
                    signature.Append(submesh.baseVertex);
                    signature.Append((int)submesh.topology);
                }
                if (snapshot)
                {
                    signature.Append(mesh.GetInstanceID());
                    signature.Append(EditorUtility.GetDirtyCount(mesh));
                    signature.Append(mesh.blendShapeCount);
                    var weights = mesh.GetAllBoneWeights();
                    if (weights.Length != 0)
                    {
                        signature.Append(mesh.GetBonesPerVertex());
                        signature.Append(weights);
                    }
                }
                if (topology == null || signature != previousSignature)
                {
                    topology = ReadTopology(source, rest, snapshot ? Deformation(mesh) : null);
                    previousSignature = signature;
                    previousPose = null;
                }
                // Keep the exact pose of the last time unless it really moved. Each new pose needs a new fit.
                if (previousPose != null && SamePose(previousPose, posed)) posed = previousPose;
                else previousPose = posed;
                foreach (var island in topology)
                {
                    var piece = new FittingSurfacePiece
                    {
                        SourceMesh = mesh,
                        Signature = island.Signature,
                        SourceIdentity = island.SourceIdentity,
                        SourceFaces = island.Faces
                    };
                    piece.Faces.Capacity = island.Faces.Count;
                    foreach (var (a, b, c) in island.Faces)
                        AppendTriangle(posed, a, b, c, mirrored, piece.Faces);
                    pieces.Add(piece);
                }
            }
            return pieces.Exists(piece => piece.Usable) ? null :
                "The mesh has no usable triangles. Replace it with a surface mesh or remove it.";
        }

        // Only connectivity is reusable. Pose and visibility are sampled on every preview.
        Vector3[] previousPose;
        /// <summary>Stays the same object while the mesh and its pose do not change.</summary>
        internal object Pose => previousPose;

        static bool SamePose(Vector3[] before, Vector3[] now)
        {
            if (before.Length != now.Length) return false;
            const float limit = NecklaceFitter.SamePlace * NecklaceFitter.SamePlace;
            for (int i = 0; i < now.Length; i++) if (!((now[i] - before[i]).sqrMagnitude <= limit)) return false;
            return true;
        }

        Hash128 previousSignature;
        List<Island> topology;

        sealed class Island
        {
            internal readonly List<(int, int, int)> Faces = new();
            internal Hash128 Signature;
            internal Hash128 SourceIdentity;
        }

        // A seam is continuous only if both copies move together in every pose.
        static Hash128[] Deformation(Mesh mesh)
        {
            var motion = new Hash128[mesh.vertexCount];
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            int offset = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] > 0) motion[i].Append(weights, offset, counts[i]);
                offset += counts[i];
            }
            if (mesh.blendShapeCount == 0) return motion;
            var deltas = new Vector3[mesh.vertexCount];
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
            {
                for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                {
                    mesh.GetBlendShapeFrameVertices(shape, frame, deltas, null, null);
                    for (int i = 0; i < motion.Length; i++)
                    {
                        if (deltas[i].Equals(Vector3.zero)) continue;
                        motion[i].Append(shape);
                        motion[i].Append(frame);
                        motion[i].Append(ref deltas[i]);
                    }
                }
            }
            return motion;
        }

        static List<Island> ReadTopology(Mesh.MeshData mesh, NativeArray<Vector3> rest, Hash128[] motion)
        {
            // A piece is connected by source indices, even across material slots.
            var parents = new int[mesh.vertexCount];
            for (int i = 0; i < parents.Length; i++) parents[i] = i;
            int Root(int i)
            {
                while (parents[i] != i) i = parents[i] = parents[parents[i]];
                return i;
            }

            var faces = new List<(int, int, int)>();
            void Connect(int a, int b, int c)
            {
                if ((uint)a >= (uint)parents.Length || (uint)b >= (uint)parents.Length ||
                    (uint)c >= (uint)parents.Length) return;
                int root = Root(a);
                parents[Root(b)] = root;
                parents[Root(c)] = root;
                faces.Add((a, b, c));
            }

            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                var descriptor = mesh.GetSubMesh(submesh);
                int faceSize = descriptor.topology switch
                {
                    MeshTopology.Triangles => 3,
                    MeshTopology.Quads => 4,
                    _ => 0
                };
                if (faceSize == 0) continue;
                using var indices = new NativeArray<int>(descriptor.indexCount, Allocator.Temp);
                mesh.GetIndices(indices, submesh);
                for (int i = 0; i + faceSize <= indices.Length; i += faceSize)
                {
                    Connect(indices[i], indices[i + 1], indices[i + 2]);
                    // Unity's quad conversion splits along the first-to-third vertex diagonal.
                    if (faceSize == 4)
                        Connect(indices[i], indices[i + 2], indices[i + 3]);
                }
            }

            // Only a unique pair of opposite boundary edges can close a UV or normal seam.
            // Count all occurrences first so coincident copies cannot join along a shared diagonal.
            var edges = new Dictionary<(Vector3, Vector3), (int a, int b)>();
            void CountEdge(int a, int b)
            {
                var key = (rest[a], rest[b]);
                if (!edges.TryAdd(key, (a, b))) edges[key] = (-1, -1);
            }
            foreach (var (a, b, c) in faces)
            {
                CountEdge(a, b);
                CountEdge(b, c);
                CountEdge(c, a);
            }
            foreach (var (a, b) in edges.Values)
            {
                if (a < 0 || ComparePosition(rest[a], rest[b]) >= 0) continue;
                if (!edges.TryGetValue((rest[b], rest[a]), out var other) || other.a < 0) continue;
                if (motion != null && (motion[a] != motion[other.b] || motion[b] != motion[other.a])) continue;
                parents[Root(a)] = Root(other.a);
            }

            var islands = new List<Island>();
            var byRoot = new Dictionary<int, Island>();
            foreach (var (a, b, c) in faces)
            {
                int root = Root(a);
                if (!byRoot.TryGetValue(root, out var island))
                {
                    byRoot[root] = island = new Island();
                    islands.Add(island);
                }
                island.Faces.Add((a, b, c));
            }
            // Hash rest geometry independently of vertex numbers and triangle order.
            var shape = new List<Hash128>();
            var vertices = new List<int>();
            foreach (var island in islands)
            {
                shape.Clear();
                vertices.Clear();
                foreach (var (a, b, c) in island.Faces)
                {
                    shape.Add(FaceSignature(rest[a], rest[b], rest[c]));
                    vertices.Add(a);
                    vertices.Add(b);
                    vertices.Add(c);
                }
                shape.Sort();
                island.Signature = Hash128.Compute(shape);

                // Identical shapes on the same mesh can still use different vertices and bones.
                vertices.Sort();
                island.SourceIdentity = Hash128.Compute(vertices);
                if (motion != null)
                    foreach (int vertex in vertices)
                        island.SourceIdentity.Append(ref motion[vertex]);
            }
            return islands;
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

        static void AppendTriangle(Vector3[] vertices, int a, int b, int c, bool mirrored,
            List<FittingSurfaceTriangle> triangles)
        {
            var first = vertices[a];
            // Mirroring reverses winding. Keep the triangle facing the source exterior.
            var second = vertices[mirrored ? c : b];
            var third = vertices[mirrored ? b : c];
            var normal = Vector3.Cross(second - first, third - first);
            float normalLength = normal.magnitude;
            if (normalLength > 0 && float.IsFinite(normalLength))
                triangles.Add(new FittingSurfaceTriangle(first, second, third, normal / normalLength));
        }
    }
}
