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
        public bool CanFit { get; }

        internal FittingSurfacePreview(List<FittingSurfaceTriangle> triangles, List<FittingSurfaceSelection> selections)
        {
            Triangles = triangles.AsReadOnly();
            Selections = selections.AsReadOnly();
            CanFit = triangles.Count != 0 && !selections.Exists(selection => selection.Problem != null);
        }
    }

    static class FittingSurfaceCapture
    {
        internal static string Append(GameObject source, List<FittingSurfaceTriangle> triangles)
        {
            if (!source) return "The selected mesh is missing. Replace or remove it.";
            if (!source.TryGetComponent<MeshRenderer>(out _) || !source.TryGetComponent(out MeshFilter filter))
                return "Select a scene object with a static mesh, or remove this choice.";
            if (!filter.sharedMesh) return "Assign a mesh to the Mesh Filter, replace this choice, or remove it.";

            var transform = filter.transform.localToWorldMatrix;
            float determinant = transform.determinant;
            if (determinant == 0 || !float.IsFinite(determinant))
                return "Give the mesh and its parents finite, nonzero scale, or remove this choice.";

            int firstTriangle = triangles.Count;
            using var data = MeshUtility.AcquireReadOnlyMeshData(filter.sharedMesh);
            ReadTriangles(data[0], transform, determinant < 0, triangles);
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
                if (descriptor.topology != MeshTopology.Triangles) continue;
                using var indices = new NativeArray<int>(descriptor.indexCount, Allocator.Temp);
                mesh.GetIndices(indices, submesh);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    int a = indices[i];
                    int b = indices[i + 1];
                    int c = indices[i + 2];
                    if ((uint)a >= (uint)vertices.Length || (uint)b >= (uint)vertices.Length ||
                        (uint)c >= (uint)vertices.Length) continue;
                    var first = posed[a];
                    // Mirroring reverses winding. Keep the triangle facing the source exterior.
                    var second = posed[mirrored ? c : b];
                    var third = posed[mirrored ? b : c];
                    var cross = Vector3.Cross(second - first, third - first);
                    float area = cross.magnitude;
                    if (area > 0 && float.IsFinite(area))
                        triangles.Add(new FittingSurfaceTriangle(first, second, third, cross / area));
                }
            }
        }
    }
}
