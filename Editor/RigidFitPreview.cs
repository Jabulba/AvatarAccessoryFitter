using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>One rigid part, possibly made of several islands in a renderer.
    /// Displacement maps its posed world points to their fitted world positions.</summary>
    public sealed class RigidFitPreview
    {
        public Renderer Renderer { get; }
        public IReadOnlyList<Vector3> Vertices { get; }
        public IReadOnlyList<int> SourceIndices { get; }
        public IReadOnlyList<int> Triangles { get; }
        public Matrix4x4 Displacement { get; }
        public Matrix4x4 RendererToWorld { get; }
        // Measuring every face against the body is slow. Wait until someone asks.
        readonly FittingSurfacePreview surface;
        internal ClearanceSurface ClearanceIndex => surface.ClearanceIndex;
        internal bool RestsOn(FittingSurfacePreview other) => surface == other || surface.Signature == other.Signature;
        internal float RequestedMm { get; }
        ClearanceReading? clearance;
        IReadOnlyList<ClearanceReading> faceClearances;
        public ClearanceReading Clearance { get { Measure(); return clearance.Value; } }
        public IReadOnlyList<ClearanceReading> FaceClearances { get { Measure(); return faceClearances; } }

        void Measure()
        {
            if (clearance.HasValue) return;
            clearance = surface.ClearanceIndex.Measure(Vertices, Triangles, RequestedMm, out var readings);
            faceClearances = System.Array.AsReadOnly(readings);
        }

        internal RigidFitPreview(IEnumerable<NecklacePiece> pieces, Matrix4x4 displacement,
            FittingSurfacePreview surface, float clearanceMm, Matrix4x4? sourceToWorld = null)
        {
            Displacement = displacement;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var indices = new List<int>();
            foreach (var piece in pieces)
            {
                Renderer = piece.Renderer;
                int start = vertices.Count;
                triangles.AddRange(piece.Triangles.Select(i => start + i));
                indices.AddRange(piece.SourceIndices);
                RendererToWorld = displacement * (sourceToWorld ?? Renderer.transform.localToWorldMatrix);
                vertices.AddRange(piece.Vertices.Select(RendererToWorld.MultiplyPoint3x4));
            }
            Vertices = vertices.AsReadOnly();
            Triangles = triangles.AsReadOnly();
            SourceIndices = indices.AsReadOnly();
            this.surface = surface;
            RequestedMm = clearanceMm;
        }
    }
}
