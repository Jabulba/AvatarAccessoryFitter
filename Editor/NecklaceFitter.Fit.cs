using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed class CordFitPreview
    {
        public IReadOnlyList<Vector3> Path { get; }
        public IReadOnlyList<Vector3> Vertices { get; }
        public IReadOnlyList<int> SourceIndices { get; }
        public IReadOnlyList<int> Triangles { get; }
        public bool LockHorizontalPosition => true;
        public float RequestedClearanceMm => 1;

        internal CordFitPreview(Vector3[] path, Vector3[] vertices, Vector3[] marks, FittingSurfacePreview surface,
            IReadOnlyList<int> sourceIndices, IReadOnlyList<int> triangles)
        {
            SourceIndices = sourceIndices;
            Triangles = triangles;
            var sections = new CordSections(path, vertices);
            var fitted = new CordDrape(marks, surface).Project(path, marks, sections.Radii, RequestedClearanceMm * .001f);
            Path = fitted;
            Vertices = sections.Bend(fitted);
        }
    }

    public sealed partial class NecklaceFitter
    {
        public CordFitPreview PreviewAutomaticFit()
        {
            if (!PathConfirmed) return null;
            var surface = CaptureFittingSurface();
            if (!surface.HasUsableSurface) return null;
            Vector3[] World(Vector3[] local) => local.Select(cord.transform.TransformPoint).ToArray();
            return new CordFitPreview(World(path), World(geometry.Surface), World(landmarks), surface,
                Enumerable.Range(0, geometry.Surface.Length).ToArray(), geometry.Triangles);
        }
    }
}
