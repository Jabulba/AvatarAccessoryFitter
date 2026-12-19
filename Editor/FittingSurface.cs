using System.Collections.Generic;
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
        internal readonly List<FittingSurfaceTriangle> Faces = new();
        public bool Included { get; internal set; }
        public Bounds Bounds
        {
            get
            {
                if (Faces.Count == 0) return default;
                var bounds = new Bounds(Faces[0].A, Vector3.zero);
                foreach (var face in Faces)
                {
                    bounds.Encapsulate(face.A);
                    bounds.Encapsulate(face.B);
                    bounds.Encapsulate(face.C);
                }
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
        internal readonly List<int> UnresolvedIndices;

        public IReadOnlyList<FittingSurfacePiece> Pieces { get; }

        internal FittingSurfaceSelection(GameObject source, string label, string problem,
            List<FittingSurfacePiece> pieces, List<string> unresolved, List<int> unresolvedIndices)
        {
            Unresolved = unresolved.AsReadOnly();
            UnresolvedIndices = unresolvedIndices;
            Source = source;
            Label = label;
            var renderer = source ? source.GetComponent<Renderer>() : null;
            Hidden = source && (!source.activeInHierarchy || SceneVisibilityManager.instance.IsHidden(source)
                || (renderer && (!renderer.enabled || renderer.forceRenderingOff)));
            Problem = problem;
            Pieces = pieces.AsReadOnly();
        }
    }

    public sealed class FittingSurfacePreview
    {
        public IReadOnlyList<FittingSurfaceTriangle> Triangles { get; }
        public IReadOnlyList<FittingSurfaceSelection> Selections { get; }
        public bool HasUsableSurface { get; }

        /// <summary>Last selected layer along a ray from inside the avatar, in world space.</summary>
        public bool TryGetOutermostPoint(Ray outward, out Vector3 point, float maxDistance = float.PositiveInfinity) =>
            TryGetOutermostPoint(Triangles, outward, out point, maxDistance);

        internal static bool TryGetOutermostPoint(IReadOnlyList<FittingSurfaceTriangle> triangles,
            Ray outward, out Vector3 point, float maxDistance = float.PositiveInfinity)
        {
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
                if (distance >= 0 && distance <= maxDistance && distance > farthest) farthest = distance;
            }
            point = farthest >= 0 ? outward.GetPoint(farthest) : default;
            return farthest >= 0;
        }

        internal FittingSurfacePreview(List<FittingSurfaceTriangle> triangles, List<FittingSurfaceSelection> selections)
        {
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
                if (topology == null || signature != previousSignature)
                {
                    topology = ReadTopology(source, rest);
                    previousSignature = signature;
                }
                foreach (var island in topology)
                {
                    var piece = new FittingSurfacePiece { SourceMesh = mesh, Signature = island.Signature };
                    piece.Faces.Capacity = island.Faces.Count;
                    foreach (var (a, b, c) in island.Faces)
                        AppendTriangle(posed, a, b, c, mirrored, piece.Faces);
                    pieces.Add(piece);
                }
            }
            return pieces.Exists(piece => piece.Faces.Count != 0) ? null :
                "The mesh has no usable triangles. Replace it with a surface mesh or remove it.";
        }

        // Only connectivity is reusable. Pose and visibility are sampled on every preview.
        Hash128 previousSignature;
        List<Island> topology;

        sealed class Island
        {
            internal readonly List<(int, int, int)> Faces = new();
            internal Hash128 Signature;
        }

        static List<Island> ReadTopology(Mesh.MeshData mesh, NativeArray<Vector3> rest)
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

            // Reconnect UV and normal splits across an oppositely wound shared edge.
            // Keep coincident copies with the same winding distinct.
            var edges = new Dictionary<(Vector3, Vector3), int>();
            void JoinSeam(int a, int b)
            {
                if (edges.Remove((rest[b], rest[a]), out int other)) parents[Root(a)] = Root(other);
                else edges[(rest[a], rest[b])] = a;
            }
            foreach (var (a, b, c) in faces)
            {
                JoinSeam(a, b);
                JoinSeam(b, c);
                JoinSeam(c, a);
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
            foreach (var island in islands)
            {
                shape.Clear();
                foreach (var (a, b, c) in island.Faces)
                {
                    var face = new Matrix4x4(rest[a], rest[b], rest[c], Vector4.zero);
                    shape.Add(Hash128.Compute(ref face));
                }
                shape.Sort();
                island.Signature = Hash128.Compute(shape);
            }
            return islands;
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
