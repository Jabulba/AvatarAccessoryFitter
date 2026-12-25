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
        internal Hash128 Signature => connected.SignatureOf(island);
        internal Hash128 SourceIdentity => connected.SourceIdentityOf(island);
        readonly SurfaceTopology connected;
        readonly int island;
        internal readonly PosedFaces Posed;
        internal List<FittingSurfaceTriangle> Faces => Posed.Faces;
        /// <summary>Vertex indices in the source mesh.</summary>
        internal IReadOnlyList<(int, int, int)> SourceFaces => connected == null ? System.Array.Empty<(int, int, int)>() : connected.FacesOf(island);
        internal bool Usable => Faces.Count != 0;
        internal bool CanRepair => Usable && ChoiceIndex < 0;
        public bool Included { get; internal set; }
        public Bounds Bounds => Posed.Bounds;

        internal FittingSurfacePiece(PosedFaces posed, SurfaceTopology connected = null, int island = 0) =>
            (Posed, this.connected, this.island) = (posed, connected, island);
    }

    /// <summary>The faces of a piece in one pose. Every look at the same pose shares them.</summary>
    internal sealed class PosedFaces
    {
        internal readonly List<FittingSurfaceTriangle> Faces;
        // Several threads can ask at the same time, and this is either there or not.
        System.Tuple<Bounds> measured;

        internal PosedFaces(List<FittingSurfaceTriangle> faces) => Faces = faces;

        internal Bounds Bounds
        {
            get
            {
                if (measured is { } known) return known.Item1;
                if (Faces.Count == 0) return default;
                var bounds = new Bounds(Faces[0].A, Vector3.zero);
                Vector3 low = bounds.min, high = bounds.max;
                // Every corner rounds the box a little, and meshes are compared by it. So add one after the other,
                // but skip those inside once such a corner changes nothing any more.
                bool settled = false;
                foreach (var face in Faces)
                {
                    Add(face.A);
                    Add(face.B);
                    Add(face.C);
                }
                void Add(Vector3 point)
                {
                    bool inside = point.x >= low.x && point.y >= low.y && point.z >= low.z && point.x <= high.x && point.y <= high.y && point.z <= high.z;
                    if (inside && settled) return;
                    var before = bounds;
                    bounds.Encapsulate(point);
                    settled = inside && bounds.Equals(before);
                    (low, high) = (bounds.min, bounds.max);
                }
                measured = System.Tuple.Create(bounds);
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

        // Without asking Unity anything.
        internal FittingSurfaceSelection(in FittingSurfaceSelection like, FittingSurfacePiece only)
        {
            (Source, Label, Hidden) = (like.Source, like.Label ?? "", like.Hidden);
            Problem = null;
            pose = null;
            issues = System.Array.Empty<(int, string)>();
            Unresolved = System.Array.Empty<string>();
            Pieces = new[] { only };
        }

        /// <summary>Nothing about this mesh or what was chosen on it has changed.</summary>
        internal bool Same(in FittingSurfaceSelection other)
        {
            if (pose == null || pose != other.pose || Source != other.Source || Label != other.Label || Hidden != other.Hidden || Problem != other.Problem ||
                Pieces.Count != other.Pieces.Count || !issues.SequenceEqual(other.issues)) return false;
            for (int i = 0; i < Pieces.Count; i++)
                if (Pieces[i].Included != other.Pieces[i].Included || Pieces[i].ChoiceIndex != other.Pieces[i].ChoiceIndex ||
                    Pieces[i].SourceMesh != other.Pieces[i].SourceMesh) return false;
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
            if (other == this) return true;
            return other != null && Signature == other.Signature && Shows(other.Selections);
        }

        /// <summary>These are the same, unchanged meshes with the same choices.</summary>
        internal bool Shows(IReadOnlyList<FittingSurfaceSelection> selections)
        {
            if (Selections.Count != selections.Count) return false;
            for (int i = 0; i < Selections.Count; i++) if (!Selections[i].Same(selections[i])) return false;
            return true;
        }

        ClearanceSurface clearanceIndex;
        internal ClearanceSurface ClearanceIndex => clearanceIndex ??= new ClearanceSurface(this);
        /// <summary>The exact gap between this surface and a part in world space.</summary>
        public ClearanceReading Measure(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, float requestedMm) =>
            ClearanceIndex.Measure(vertices, triangles, requestedMm).Least;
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

        /// <summary>One continuous layer, already reduced to its visible outside. It can be made on any thread.</summary>
        /// <param name="like">A mesh that this layer stands for.</param>
        internal static FittingSurfacePreview Layer(IReadOnlyList<FittingSurfaceTriangle> triangles, in FittingSurfaceSelection like)
        {
            var faces = new List<FittingSurfaceTriangle>(triangles);
            var piece = new FittingSurfacePiece(new PosedFaces(faces)) { Included = true };
            return new FittingSurfacePreview(faces, new List<FittingSurfaceSelection> { new(like, piece) });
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
                var signature = SignatureOf(mesh, source, rest, snapshot);
                if (topology == null || signature != previousSignature)
                {
                    topology = SurfaceTopology.For(reading?.Signature == signature ? reading : new SurfaceTopology.Reading(signature, source, rest.ToArray(), snapshot ? mesh : null));
                    previousSignature = signature;
                    previousPose = null;
                }
                reading = null;
                // Keep the exact pose of the last time unless it really moved. Each new pose needs a new fit.
                if (previousPose == null || mirrored != previouslyMirrored || !SamePose(previousPose, posed))
                    (previousPose, previouslyMirrored, faces) = (posed, mirrored, topology.Pose(posed, mirrored));
                for (int i = 0; i < faces.Length; i++) pieces.Add(new FittingSurfacePiece(faces[i], topology, i) { SourceMesh = mesh });
            }
            return pieces.Exists(piece => piece.Usable) ? null :
                "The mesh has no usable triangles. Replace it with a surface mesh or remove it.";
        }

        static Hash128 SignatureOf(Mesh mesh, Mesh.MeshData source, NativeArray<Vector3> rest, bool skinned)
        {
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
            if (!skinned) return signature;
            signature.Append(mesh.GetInstanceID());
            signature.Append(EditorUtility.GetDirtyCount(mesh));
            signature.Append(mesh.blendShapeCount);
            var weights = mesh.GetAllBoneWeights();
            if (weights.Length != 0)
            {
                signature.Append(mesh.GetBonesPerVertex());
                signature.Append(weights);
            }
            return signature;
        }

        /// <summary>Get ready for the first look at this mesh, which takes longer than all others, without stopping the editor for longer than this.
        /// Returns true until that is done.</summary>
        internal bool IsPreparing(GameObject source, double seconds)
        {
            if (topology != null || !source) return false;
            if (reading == null)
            {
                bool skinned = source.TryGetComponent<SkinnedMeshRenderer>(out var renderer);
                var mesh = skinned ? renderer.sharedMesh : source.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
                if (!mesh) return false;
                using var meshes = MeshUtility.AcquireReadOnlyMeshData(mesh);
                var data = meshes[0];
                if (!data.HasVertexAttribute(VertexAttribute.Position)) return false;
                using var rest = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
                data.GetVertices(rest);
                var signature = SignatureOf(mesh, data, rest, skinned);
                if (SurfaceTopology.Knows(signature)) return false;
                reading = new SurfaceTopology.Reading(signature, data, rest.ToArray(), skinned ? mesh : null);
            }
            if (!reading.Outdated) return reading.GoesOn(seconds);
            // The mesh changed in the middle, so the first look has to start over.
            reading = null;
            return false;
        }

        // Only until the first look.
        SurfaceTopology.Reading reading;
        // Visibility and the pose are sampled on every preview.
        SurfaceTopology topology;
        Hash128 previousSignature;
        PosedFaces[] faces;
        bool previouslyMirrored;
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
    }
}
