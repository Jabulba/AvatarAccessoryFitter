using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>World-space fitted cord. Triangles index Vertices, with SourceIndices
    /// mapping those vertices back to the original renderer mesh.</summary>
    public sealed partial class CordFitPreview
    {
        public bool OpenCord { get; }
        public IReadOnlyList<Vector3> Path { get; }
        public IReadOnlyList<Vector3> Vertices { get; }
        public IReadOnlyList<int> SourceIndices { get; }
        public IReadOnlyList<int> Triangles { get; }
        public bool LockHorizontalPosition => NecklaceFitter.LockHorizontalPosition;
        public float RequestedClearanceMm { get; }
        public ClearanceReading Clearance { get; }
        public IReadOnlyList<ClearanceReading> FaceClearances { get; }

        internal int NearestSection(Vector3 point)
        {
            int nearest = 0;
            for (int i = 1; i < Path.Count; i++)
                if ((point - Path[i]).sqrMagnitude < (point - Path[nearest]).sqrMagnitude)
                    nearest = i;
            return nearest;
        }

        readonly FittingSurfacePreview fittingSurface;
        readonly float[] radii;
        CordClearanceSection inspectedSection;
        int inspectedIndex = int.MinValue;

        public ClearanceReading SectionClearance(int section) => InspectSection(section).Reading
            ?? throw new System.InvalidOperationException("This section does not cross the fitted cord.");

        internal CordClearanceSection InspectSection(int section)
        {
            if (section < -1 || section >= Path.Count)
                throw new System.ArgumentOutOfRangeException(nameof(section));
            if (section == inspectedIndex) return inspectedSection;
            bool minimum = section == -1;
            int index = minimum ? NearestSection(Clearance.OutsidePoint) : section;
            inspectedSection = new CordClearanceSection(this, fittingSurface, index, radii[index], minimum);
            inspectedIndex = section;
            return inspectedSection;
        }

        internal CordFitPreview(NecklaceFitter fitter, Vector3[] path, CordSections sections, Vector3[] marks, FittingSurfacePreview surface,
            IReadOnlyList<int> sourceIndices, IReadOnlyList<int> triangles, float clearanceMm)
        {
            fittingSurface = surface;
            radii = sections.Radii;
            RequestedClearanceMm = clearanceMm;
            SourceIndices = sourceIndices;
            Triangles = triangles;
            OpenCord = fitter.OpenCord;
            if (OpenCord)
            {
                int back = (int)CordLandmark.Back;
                if (marks[back] == path[0] || marks[back] == path[^1])
                    marks[back] = (path[0] + path[^1]) * .5f;
            }
            var front = marks[(int)CordLandmark.Front];
            var pendant = fitter.PendantAt(front, surface);
            var fitted = new CordDrape(marks, surface, pendant, fitter.FrontDropMm)
                .Project(path, sections.Radii, RequestedClearanceMm * .001f, OpenCord);
            fitter.FitClasp(this, path, fitted, surface);
            if (pendant != null)
            {
                int index = Enumerable.Range(0, path.Length).OrderBy(i => (path[i] - front).sqrMagnitude).First();
                Pendant = pendant.At(fitted[index]);
            }
            Path = System.Array.AsReadOnly(fitted);
            Vertices = System.Array.AsReadOnly(sections.Bend(fitted, OpenCord ? Clasp?.Displacement.rotation : null));
            Clearance = surface.ClearanceIndex.Measure(Vertices, Triangles, clearanceMm, out var readings);
            FaceClearances = System.Array.AsReadOnly(readings);
        }
    }

    public sealed partial class NecklaceFitter
    {
        Hash128 fitSignature;
        CordFitPreview automaticFit;

        internal const bool LockHorizontalPosition = true;
        [SerializeField] float requestedClearanceMm = 1;
        public float RequestedClearanceMm => requestedClearanceMm;

        public void SetCordClearance(float millimeters)
        {
            if (!float.IsFinite(millimeters) || millimeters == requestedClearanceMm) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Set cord clearance");
            requestedClearanceMm = millimeters;
        }

        public string AutomaticFitProblem => null;

        public CordFitPreview PreviewAutomaticFit() => PreviewAutomaticFit(CaptureFittingSurface());

        internal CordFitPreview PreviewAutomaticFit(FittingSurfacePreview surface)
        {
            if (!PathConfirmed || AutomaticFitProblem != null || !surface.HasUsableSurface) return null;
            // Scene repaints reuse a fit until the actual pose or input changes.
            var signature = surface.Signature;
            var transform = cord.transform.localToWorldMatrix;
            signature.Append(ref transform);
            signature.Append(requestedClearanceMm);
            AppendPendantSignature(ref signature);
            AppendClaspSignature(ref signature);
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
            var sections = new CordSections(sourcePath, World(geometry.Surface), World(centers), OpenCord);
            automaticFit = new CordFitPreview(this, sourcePath, sections, World(landmarks), surface,
                System.Array.AsReadOnly(indices), System.Array.AsReadOnly(triangles), requestedClearanceMm);
            fitSignature = signature;
            return automaticFit;
        }
    }
}
