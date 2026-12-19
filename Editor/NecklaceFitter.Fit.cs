using System.Collections.Generic;
using System.Linq;
using UnityEditor;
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
        public float RequestedClearanceMm { get; }
        public ClearanceReading Clearance { get; }
        public IReadOnlyList<ClearanceReading> FaceClearances { get; }
        internal IEnumerable<FittingSurfaceTriangle> ExposedTriangles { get; }

        internal int NearestSection(Vector3 point)
        {
            int nearest = 0;
            for (int i = 1; i < Path.Count; i++)
                if ((point - Path[i]).sqrMagnitude < (point - Path[nearest]).sqrMagnitude)
                    nearest = i;
            return nearest;
        }

        readonly FittingSurfacePreview fittingSurface;
        readonly CordSections sections;
        readonly Vector3[] sourcePath, marks;
        CordClearanceSection inspectedSection;
        int inspectedIndex = int.MinValue;
        ClearanceReading? rightShoulderClearance, leftShoulderClearance;

        public ClearanceReading SectionClearance(int section) => InspectSection(section).Reading
            ?? throw new System.InvalidOperationException("This section does not cross the fitted cord.");

        internal CordClearanceSection InspectSection(int section)
        {
            if (section < -1 || section >= Path.Count)
                throw new System.ArgumentOutOfRangeException(nameof(section));
            if (section == inspectedIndex) return inspectedSection;
            bool minimum = section == -1;
            int index = minimum ? NearestSection(Clearance.OutsidePoint) : section;
            inspectedSection = new CordClearanceSection(this, fittingSurface, index, sections.Radii[index], minimum);
            inspectedIndex = section;
            return inspectedSection;
        }

        internal CordFitPreview(Vector3[] sourcePath, Vector3[] fitted, CordSections sections, Vector3[] marks, FittingSurfacePreview surface,
            IReadOnlyList<int> sourceIndices, IReadOnlyList<int> triangles, float clearanceMm)
        {
            fittingSurface = surface;
            this.sections = sections;
            this.sourcePath = sourcePath;
            this.marks = marks;
            RequestedClearanceMm = clearanceMm;
            SourceIndices = sourceIndices;
            Triangles = triangles;
            Path = System.Array.AsReadOnly(fitted);
            Vertices = System.Array.AsReadOnly(sections.Bend(fitted));
            Clearance = surface.ClearanceIndex.Measure(Vertices, Triangles, clearanceMm, out var readings);
            ExposedTriangles = surface.ClearanceIndex.ExposedTriangles;
            FaceClearances = System.Array.AsReadOnly(readings);
        }

        internal ClearanceReading? ShoulderClearance(CordLandmark shoulder)
        {
            ref var cached = ref (shoulder == CordLandmark.RightShoulder ? ref rightShoulderClearance : ref leftShoulderClearance);
            if (cached.HasValue) return cached;
            int index = LandmarkSection(shoulder);
            foreach (var reading in FaceClearances)
            {
                if (cached.HasValue && reading.MeasuredMm >= cached.Value.MeasuredMm) continue;
                if (NearestSection(reading.OutsidePoint) == index) cached = reading;
            }
            return cached;
        }

        internal int LandmarkSection(CordLandmark landmark)
        {
            var mark = marks[(int)landmark];
            int nearest = 0;
            for (int i = 1; i < sourcePath.Length; i++)
                if ((mark - sourcePath[i]).sqrMagnitude < (mark - sourcePath[nearest]).sqrMagnitude)
                    nearest = i;
            return nearest;
        }

        internal CordFitPreview WithShoulderLifts(float rightMm, float leftMm)
        {
            var fitted = Path.ToArray();
            Lift(CordLandmark.RightShoulder, rightMm);
            Lift(CordLandmark.LeftShoulder, leftMm);
            return new CordFitPreview(sourcePath, fitted, sections, marks, fittingSurface, SourceIndices, Triangles,
                RequestedClearanceMm);

            void Lift(CordLandmark shoulder, float mm)
            {
                if (mm == 0) return;
                int center = LandmarkSection(shoulder);
                int front = LandmarkSection(CordLandmark.Front);
                int back = LandmarkSection(CordLandmark.Back);
                int opposite = LandmarkSection(shoulder == CordLandmark.RightShoulder
                    ? CordLandmark.LeftShoulder : CordLandmark.RightShoulder);
                if (center == front || center == back || center == opposite) return;
                var lift = Vector3.up * (mm * .001f);
                fitted[center] += lift;
                for (int step = -1; step <= 1; step += 2)
                {
                    int Next(int index) => (index + step + Path.Count) % Path.Count;
                    bool Anchor(int index) => index == front || index == back || index == opposite;
                    // Reserve the rings beside each anchor as well, so its
                    // section orientation and the rigid junction stay fixed.
                    int end = center;
                    float available = 0;
                    while (!Anchor(Next(end)))
                    {
                        int next = Next(end);
                        available += Vector3.Distance(Path[end], Path[next]);
                        end = next;
                    }
                    float radius = Mathf.Min(.04f, available);
                    float plateau = Mathf.Min(Vector3.Distance(Path[center], Path[Next(center)]), radius * .5f);
                    int current = center;
                    float distance = 0;
                    while (current != end)
                    {
                        int next = Next(current);
                        distance += Vector3.Distance(Path[current], Path[next]);
                        if (distance >= radius) break;
                        float weight = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(plateau, radius, distance));
                        fitted[next] += lift * weight;
                        current = next;
                    }
                }
            }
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
            signature.Append(requestedClearanceMm);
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
            var marks = World(landmarks);
            var fitted = new CordDrape(marks, surface).Project(sourcePath, sections.Radii, requestedClearanceMm * .001f);
            automaticFit = new CordFitPreview(sourcePath, fitted, sections, marks, surface,
                System.Array.AsReadOnly(indices), System.Array.AsReadOnly(triangles), requestedClearanceMm);
            fitSignature = signature;
            return automaticFit;
        }
    }
}
