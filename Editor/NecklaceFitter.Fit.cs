using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>World-space fitted cord. Triangles index Vertices, with SourceIndices
    /// mapping those vertices back to the original renderer mesh.</summary>
    public sealed class CordFitPreview
    {
        public IReadOnlyList<Vector3> Path { get; }
        public IReadOnlyList<Vector3> Vertices { get; }
        public IReadOnlyList<int> SourceIndices { get; }
        public IReadOnlyList<int> Triangles { get; }
        public bool LockHorizontalPosition => NecklaceFitter.LockHorizontalPosition;
        public float RequestedClearanceMm => NecklaceFitter.RequestedClearanceMm;

        internal CordFitPreview(Vector3[] path, CordSections sections, Vector3[] marks, FittingSurfacePreview surface,
            IReadOnlyList<int> sourceIndices, IReadOnlyList<int> triangles)
        {
            SourceIndices = sourceIndices;
            Triangles = triangles;
            var fitted = new CordDrape(marks, surface).Project(path, marks, sections.Radii, RequestedClearanceMm * .001f);
            Path = System.Array.AsReadOnly(fitted);
            Vertices = System.Array.AsReadOnly(sections.Bend(fitted));
        }
    }

    public sealed partial class NecklaceFitter
    {
        Hash128 fitSignature;
        CordFitPreview automaticFit;

        internal const bool LockHorizontalPosition = true;
        internal const float RequestedClearanceMm = 1;

        // A two-ended fit needs its connector to place the real ends.
        // Dispatch it separately before entering the cyclic projection below.
        public string AutomaticFitProblem => PathConfirmed && OpenCord
            ? "This cord has two real ends. You can keep reviewing them or select a closed loop for automatic fitting."
            : null;

        public CordFitPreview PreviewAutomaticFit() => PreviewAutomaticFit(CaptureFittingSurface());

        internal CordFitPreview PreviewAutomaticFit(FittingSurfacePreview surface)
        {
            if (!PathConfirmed || AutomaticFitProblem != null || !surface.HasUsableSurface) return null;
            // Scene repaints reuse a fit until the actual pose or input changes.
            var signature = surface.Signature;
            var transform = cord.transform.localToWorldMatrix;
            signature.Append(ref transform);
            signature.Append(path);
            signature.Append(landmarks);
            signature.Append(geometry.Surface);
            var tube = pieces[tracedPiece];
            var indices = tube.SourceIndices.ToArray();
            var triangles = tube.Triangles.ToArray();
            signature.Append(indices);
            signature.Append(triangles);
            if (automaticFit != null && fitSignature == signature) return automaticFit;
            Vector3[] World(Vector3[] local) => local.Select(transform.MultiplyPoint3x4).ToArray();
            var sourcePath = World(path);
            var centers = geometry.SectionCentersByVertex.Length > 0
                ? geometry.SectionCentersByVertex : CordTrace.ManualSectionCenters(tube, path);
            var sections = new CordSections(sourcePath, World(geometry.Surface), World(centers));
            automaticFit = new CordFitPreview(sourcePath, sections, World(landmarks), surface,
                System.Array.AsReadOnly(indices), System.Array.AsReadOnly(triangles));
            fitSignature = signature;
            return automaticFit;
        }
    }
}
