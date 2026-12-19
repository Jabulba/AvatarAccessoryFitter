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

    public readonly struct FittingSurfaceSelection
    {
        public GameObject Source { get; }
        public string Label { get; }
        public string Problem { get; }

        internal FittingSurfaceSelection(GameObject source, string label, string problem)
        {
            Source = source;
            Label = label;
            Problem = problem;
        }
    }

    public sealed class FittingSurfacePreview
    {
        public IReadOnlyList<FittingSurfaceTriangle> Triangles { get; }
        public IReadOnlyList<FittingSurfaceSelection> Selections { get; }
        public bool HasUsableSurface { get; }

        internal FittingSurfacePreview(List<FittingSurfaceTriangle> triangles, List<FittingSurfaceSelection> selections)
        {
            Triangles = triangles.AsReadOnly();
            Selections = selections.AsReadOnly();
            HasUsableSurface = triangles.Count != 0 && !selections.Exists(selection => selection.Problem != null);
        }
    }

    static class FittingSurfaceCapture
    {
        internal static string Append(GameObject source, List<FittingSurfaceTriangle> triangles)
        {
            if (!source) return "The selected mesh is missing. Replace or remove it.";

            var transform = source.transform.localToWorldMatrix;
            float determinant = transform.determinant;
            if (determinant == 0 || !float.IsFinite(determinant))
                return "Give the mesh and its parents finite, nonzero scale, or remove this choice.";

            bool mirrored = determinant < 0;
            if (source.TryGetComponent<SkinnedMeshRenderer>(out var skinned))
                return AppendSkinnedMesh(skinned, transform, mirrored, triangles);
            if (!source.TryGetComponent<MeshRenderer>(out _) || !source.TryGetComponent(out MeshFilter filter))
                return "Select a scene object with a static or skinned mesh, or remove this choice.";
            if (!filter.sharedMesh) return "Assign a mesh to the Mesh Filter, replace this choice, or remove it.";

            return AppendMesh(filter.sharedMesh, transform, mirrored, triangles);
        }

        static string AppendSkinnedMesh(SkinnedMeshRenderer renderer, Matrix4x4 transform, bool mirrored,
            List<FittingSurfaceTriangle> triangles)
        {
            if (!renderer.sharedMesh)
                return "Assign a mesh to the Skinned Mesh Renderer, replace this choice, or remove it.";

            var snapshot = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                // Scale compensation leaves renderer-local vertices. The full matrix applies scale once.
                renderer.BakeMesh(snapshot, useScale: true);
                return AppendMesh(snapshot, transform, mirrored, triangles);
            }
            finally
            {
                Object.DestroyImmediate(snapshot);
            }
        }

        static string AppendMesh(Mesh mesh, Matrix4x4 transform, bool mirrored,
            List<FittingSurfaceTriangle> triangles)
        {
            int firstTriangle = triangles.Count;
            using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
            ReadTriangles(data[0], transform, mirrored, triangles);
            return triangles.Count > firstTriangle ? null :
                "The mesh has no usable triangles. Replace it with a surface mesh or remove it.";
        }

        static void ReadTriangles(Mesh.MeshData mesh, Matrix4x4 transform, bool mirrored,
            List<FittingSurfaceTriangle> triangles)
        {
            if (!mesh.HasVertexAttribute(VertexAttribute.Position)) return;
            using var vertices = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
            mesh.GetVertices(vertices);
            var posed = vertices.Slice();
            for (int i = 0; i < posed.Length; i++) posed[i] = transform.MultiplyPoint3x4(posed[i]);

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
                    AppendTriangle(posed, indices[i], indices[i + 1], indices[i + 2], mirrored, triangles);
                    // Unity's quad conversion splits along the first-to-third vertex diagonal.
                    if (faceSize == 4)
                        AppendTriangle(posed, indices[i], indices[i + 2], indices[i + 3], mirrored, triangles);
                }
            }
        }

        static void AppendTriangle(NativeSlice<Vector3> vertices, int a, int b, int c, bool mirrored,
            List<FittingSurfaceTriangle> triangles)
        {
            if ((uint)a >= (uint)vertices.Length || (uint)b >= (uint)vertices.Length ||
                (uint)c >= (uint)vertices.Length) return;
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
