using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum PieceRole { Unknown, Cord, Clasp, Pendant, Ignore, Charm }

    [Serializable]
    public sealed class NecklacePiece
    {
        [SerializeField] Renderer renderer;
        [SerializeField] Vector3[] vertices;
        [SerializeField] int[] triangles;
        [SerializeField] int[] sourceIndices;

        [SerializeField] PieceRole role;
        [SerializeField] string problem;

        public string Problem { get => string.IsNullOrEmpty(problem) ? null : problem; internal set => problem = value; }

        public PieceRole Role { get => role; internal set => role = value; }
        public Renderer Renderer => renderer;
        public IReadOnlyList<Vector3> Vertices => vertices;
        public IReadOnlyList<int> Triangles => triangles;
        public IReadOnlyList<int> SourceIndices => sourceIndices;

        public Color Color => role switch
        {
            PieceRole.Cord => Color.cyan,
            PieceRole.Clasp => new Color(1, .55f, .12f),
            PieceRole.Pendant => new Color(.84f, .47f, 1),
            PieceRole.Charm => new Color(.45f, .9f, .55f),
            PieceRole.Ignore => Color.gray,
            _ => Color.red
        };

        internal bool Connects(Vector3 a, Vector3 b)
        {
            // Test the bore in a plane perpendicular to the gap. A threaded
            // end is surrounded by the connector even in its hollow interior.
            var axis = (b - a).normalized;
            bool Surrounds(Vector3 end)
            {
                if (!Bounds.Contains(end)) return false;
                if (CordTrace.Inside(end, vertices, triangles)) return true;
                return ThroughEye(end, axis);
            }
            return Surrounds(a) && Surrounds(b);
        }

        internal NecklacePiece Posed(Vector3[] pose)
        {
            var copy = (NecklacePiece)MemberwiseClone();
            copy.vertices = sourceIndices.Select(i => pose[i]).ToArray();
            return copy;
        }

        internal bool ThreadsLoop(Vector3 center, Vector3 tangent, NecklacePiece[] assembly)
        {
            var bounds = Bounds;
            if (!bounds.Contains(center) || CordTrace.Inside(center, vertices, triangles)) return false;
            // A narrow loop can meet the cord obliquely at the swing limits.
            var size = bounds.size;
            var normal = size.x <= Mathf.Min(size.y, size.z) ? Vector3.right :
                size.y <= size.z ? Vector3.up : Vector3.forward;
            return ThroughEye(center, normal, assembly) || ThroughEye(center, tangent, assembly);
        }

        internal bool ThroughEye(Vector3 center, Vector3 axis, NecklacePiece[] assembly = null)
        {
            var u = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.forward).normalized;
            var v = Vector3.Cross(axis, u);
            bool Hits(Vector3 direction) =>
                CordTrace.Hits(center, direction, vertices, triangles, out _, out float back) && !float.IsInfinity(back);
            bool Across(Vector3 direction) => assembly == null ? Hits(direction) :
                assembly.Any(part => CordTrace.Hits(center, direction, part.vertices, part.triangles, out _, out _)) &&
                assembly.Any(part => CordTrace.Hits(center, -direction, part.vertices, part.triangles, out _, out _));
            return Across(u) && Across(v) && Across(u + v) && Across(u - v);
        }

        internal float Distance(Ray ray)
        {
            var local = renderer.transform.worldToLocalMatrix;
            CordTrace.Hits(local.MultiplyPoint3x4(ray.origin), local.MultiplyVector(ray.direction),
                vertices, triangles, out float distance, out _);
            return distance;
        }

        // Compare the piece with its own span. A second strand can be much
        // smaller than the main cord. A compact ring or sleeve can be rigid.
        internal bool IsSlender
        {
            get
            {
                float doubleArea = 0;
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    var a = vertices[triangles[i]];
                    doubleArea += Vector3.Cross(vertices[triangles[i + 1]] - a,
                        vertices[triangles[i + 2]] - a).magnitude;
                }
                return doubleArea < Bounds.size.sqrMagnitude;
            }
        }

        internal float Size => renderer.transform.TransformVector(Bounds.size).magnitude;

        internal Bounds Bounds
        {
            get
            {
                var bounds = new Bounds(vertices[0], Vector3.zero);
                foreach (var point in vertices) bounds.Encapsulate(point);
                return bounds;
            }
        }

        /// <param name="binds">Ties a mesh to its bones where a fit moved them, for a part that a copy draws.</param>
        internal static Vector3[] CapturePose(SkinnedMeshRenderer skinned, Mesh source = null, Matrix4x4[] binds = null)
        {
            var posed = new Mesh();
            try
            {
                skinned.BakeMesh(posed, true);
                var positions = posed.vertices;
                if (binds != null)
                {
                    Matrix4x4[] moved = CordSkin.Matrices(skinned, skinned.sharedMesh), still = CordSkin.Matrices(skinned, skinned.sharedMesh, binds);
                    for (int i = 0; i < positions.Length; i++) positions[i] = still[i].MultiplyPoint3x4(moved[i].inverse.MultiplyPoint3x4(positions[i]));
                    return positions;
                }
                if (!source || source == skinned.sharedMesh) return positions;

                // A retained fit differs from the source by base displacements.
                // Undo those in the live pose without swapping the scene mesh.
                var skin = CordSkin.Matrices(skinned, source);
                var original = source.vertices;
                var assigned = skinned.sharedMesh.vertices;
                for (int i = 0; i < positions.Length; i++)
                {
                    var delta = original[i] - assigned[i];
                    positions[i] += skin == null ? delta : skin[i].MultiplyVector(delta);
                }
                return positions;
            }
            finally { UnityEngine.Object.DestroyImmediate(posed); }
        }

        internal void ApplyPose(Vector3[] positions)
        {
            for (int i = 0; i < sourceIndices.Length; i++) vertices[i] = positions[sourceIndices[i]];
        }

        internal static IEnumerable<NecklacePiece> Capture(Renderer renderer, Mesh mesh, Matrix4x4[] binds = null)
        {
            using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
            var data = snapshot[0];
            using var source = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
            data.GetVertices(source);
            var positions = renderer is SkinnedMeshRenderer skinned ? CapturePose(skinned, mesh, binds) : source.ToArray();

            // Connect on the original surface, before skinning. Keep separate
            // attribute vertices at UV and normal seams in the captured piece.
            var parent = new int[source.Length];
            var welded = new Dictionary<Vector3, int>();
            for (int i = 0; i < source.Length; i++)
            {
                welded.TryAdd(source[i], i);
                parent[i] = welded[source[i]];
            }
            int Root(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
                return i;
            }
            var indices = new List<int>();
            for (int i = 0; i < data.subMeshCount; i++)
            {
                var sub = data.GetSubMesh(i);
                if (sub.topology != MeshTopology.Triangles) continue;
                using var buffer = new NativeArray<int>(sub.indexCount, Allocator.Temp);
                data.GetIndices(buffer, i);
                indices.AddRange(buffer);
            }
            for (int i = 0; i < indices.Count; i += 3)
            {
                int a = Root(indices[i]);
                parent[Root(indices[i + 1])] = a;
                parent[Root(indices[i + 2])] = a;
            }
            var hint = AuthoredRole(renderer);
            foreach (var island in indices.GroupBy(Root))
            {
                int[] ids = island.Distinct().ToArray();
                var local = ids.Select((id, i) => (id, i)).ToDictionary(pair => pair.id, pair => pair.i);
                yield return new NecklacePiece
                {
                    renderer = renderer,
                    role = hint,
                    vertices = ids.Select(i => positions[i]).ToArray(),
                    triangles = island.Select(id => local[id]).ToArray(),
                    sourceIndices = ids
                };
            }
        }

        internal static bool AuthoredSwing(Transform node) =>
            node.name.Equals("Swing", StringComparison.OrdinalIgnoreCase) && node.parent &&
            node.parent.name.Equals("Pendant", StringComparison.OrdinalIgnoreCase);

        internal static PieceRole AuthoredRole(Renderer renderer)
        {
            // The hanging loop, ornament and gems move as one assembly.
            bool pendant = renderer.name.Equals("Pendant", StringComparison.OrdinalIgnoreCase) ||
                AuthoredSwing(renderer.transform);
            return pendant ? PieceRole.Pendant : renderer.name.ToLowerInvariant() switch
            {
                "ignore" => PieceRole.Ignore,
                "clasp" => PieceRole.Clasp,
                "charm" or "charms" or "bead" or "beads" => PieceRole.Charm,
                _ => PieceRole.Unknown
            };
        }
    }
}
