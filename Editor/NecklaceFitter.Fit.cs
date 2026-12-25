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
        public IReadOnlyList<Vector3> Path { get; private set; }
        internal bool EndsAtPendant { get; }
        public IReadOnlyList<CordPathFinding> PathFindings => pathFindings ??= CordPathReview.Check(sections, this);
        IReadOnlyList<CordPathFinding> pathFindings;
        internal IReadOnlyList<Quaternion> VertexTurns { get; }
        public IReadOnlyList<Vector3> Vertices { get; private set; }
        public IReadOnlyList<int> SourceIndices { get; }
        public IReadOnlyList<int> Triangles { get; }
        public Vector3 Front { get; private set; }
        public float HorizontalShiftMm => Vector3.Dot(Front - layout.Origin, Right) * 1000;
        readonly Layout layout;
        internal Vector3 Forward => layout.Forward;
        internal Vector3 Right => layout.Right;

        /// <summary>What a fit keeps while its cord is edited or its front is moved.</summary>
        internal sealed class Layout
        {
            internal Vector3 Origin, Right, Forward;
            /// <summary>The front of the original necklace, before any fit.</summary>
            internal Vector3 Source;
            /// <summary>Turns the original necklace to face the same way as the avatar.</summary>
            internal Quaternion Facing = Quaternion.identity;
            internal Quaternion? EndTurn;
            /// <summary>What hangs or sits on the cord besides the pendant, and the body it stays off.</summary>
            internal IReadOnlyList<NecklaceFitter.Charm> Charms = System.Array.Empty<NecklaceFitter.Charm>();
            internal BodyVolume Under;
            /// <summary>Extra room in millimeters that each charm asks of <see cref="Under"/>, which is only accurate to a fraction of a cell.</summary>
            internal float[] CharmRoom;
            internal FittingSurfacePreview UnderSurface;
            /// <summary>Repeat this fit quickly with another front drop and sideways shift.
            /// It may touch the body by a fraction of a millimeter. On other fur, if there is any, it is only a rough picture.</summary>
            internal System.Func<float, float, (BodyVolume cord, BodyVolume pendant)?, CordFitPreview> Drag;
        }
        public float RequestedClearanceMm { get; }
        // Measuring every face against the body is slow. Wait until someone asks.
        ClearanceReading? clearance;
        IReadOnlyList<ClearanceReading> faceClearances;
        IEnumerable<FittingSurfaceTriangle> exposedTriangles;
        public ClearanceReading Clearance { get { Measure(); return clearance.Value; } }
        public IReadOnlyList<ClearanceReading> FaceClearances { get { Measure(); return faceClearances; } }

        internal void Measured(ClearanceReading least, ClearanceReading[] faces)
        {
            clearance = least;
            faceClearances = System.Array.AsReadOnly(faces);
            exposedTriangles = fittingSurface.ClearanceIndex.ExposedTriangles;
        }

        void Measure()
        {
            if (clearance.HasValue) return;
            clearance = fittingSurface.ClearanceIndex.Measure(Vertices, Triangles, RequestedClearanceMm, out var readings);
            faceClearances = System.Array.AsReadOnly(readings);
            exposedTriangles = fittingSurface.ClearanceIndex.ExposedTriangles;
        }
        internal IEnumerable<FittingSurfaceTriangle> ExposedTriangles { get { Measure(); return exposedTriangles; } }

        // Recheck the path on the generated skin. Carry the measured
        // displacement of each section, preserving off-center guide marks.
        internal CordFitPreview MeasuredPath(Vector3[] world)
        {
            var result = (CordFitPreview)MemberwiseClone();
            var path = Path.ToArray();
            foreach (var group in Enumerable.Range(0, world.Length).GroupBy(sections.SectionOf))
            {
                var delta = Vector3.zero;
                foreach (int i in group) delta += world[i] - Vertices[i];
                path[group.Key] += delta / group.Count();
            }
            if (OpenCord)
            {
                path[0] = RimCenter(sections.Rim(0));
                path[^1] = RimCenter(sections.Rim(path.Length - 1));
            }
            result.Path = path;
            result.Vertices = world;
            result.Front = EndsAtPendant ? (path[0] + path[^1]) * .5f : path[LandmarkSection(CordLandmark.Front)];
            result.pathFindings = null;
            return result;

            Vector3 RimCenter(int[] rim)
            {
                float total = 0;
                var moment = Vector3.zero;
                for (int i = 0; i < rim.Length; ++i)
                {
                    var a = world[rim[i]];
                    var b = world[rim[(i + 1) % rim.Length]];
                    float length = Vector3.Distance(a, b);
                    moment += (a + b) * (.5f * length);
                    total += length;
                }
                if (total == 0) throw new System.InvalidOperationException("The cord end collapsed. Check the scale.");
                return moment / total;
            }
        }

        internal ClearanceSurface ClearanceIndex => fittingSurface.ClearanceIndex;
        internal bool RestsOn(FittingSurfacePreview surface) => surface == fittingSurface || surface.Signature == fittingSurface.Signature;
        readonly FittingSurfacePreview fittingSurface;
        readonly CordSections sections;
        readonly PendantPlacement pendant;
        readonly int[] landmarkSections;
        readonly float[] rightShoulderWeights, leftShoulderWeights, widthWeights;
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
            int index = minimum ? Polyline.Nearest(Path, Clearance.OutsidePoint) : section;
            inspectedSection = new CordClearanceSection(this, fittingSurface, index, sections.Radii[index], minimum, sections.Rim(index));
            inspectedIndex = section;
            return inspectedSection;
        }

        internal CordFitPreview DragFront(float dropMm, float shiftMm, (BodyVolume cord, BodyVolume pendant)? fur = null) => layout.Drag(dropMm, shiftMm, fur);

        internal static CordFitPreview Project(NecklaceFitter fitter, CordSections sections, FittingSurfacePreview surface,
            IReadOnlyList<int> indices, IReadOnlyList<int> triangles, Vector3[] marks, PendantPlacement pendant,
            float dropMm, float shiftMm)
        {
            var drape = new CordDrape(marks, surface, pendant, dropMm, shiftMm);
            var fitted = drape.Project(sections.SourcePath, sections.Radii, fitter.RequestedClearanceMm * .001f,
                fitter.RearClaspOffset(marks[(int)CordLandmark.Back], drape.Forward), out var landmarkSections, fitter.OpenCord);
            var layout = new Layout
            {
                Origin = marks[(int)CordLandmark.Front],
                Right = drape.Right,
                Forward = drape.Forward,
                Charms = fitter.SourceCharms(sections.SourcePath),
                Drag = (drop, shift, _) => Project(fitter, sections, surface, indices, triangles, marks, pendant, drop, shift)
            };
            return new CordFitPreview(fitter, fitted, sections, landmarkSections, surface, indices, triangles, pendant, layout);
        }

        internal CordFitPreview(NecklaceFitter fitter, Vector3[] fitted, CordSections sections, int[] landmarkSections, FittingSurfacePreview surface,
            IReadOnlyList<int> sourceIndices, IReadOnlyList<int> triangles, PendantPlacement pendant,
            Layout layout, CordFitPreview baseline = null,
            float[] rightWeights = null, float[] leftWeights = null, bool breathes = false)
        {
            fittingSurface = surface;
            this.sections = sections;
            this.landmarkSections = landmarkSections;
            RequestedClearanceMm = fitter.RequestedClearanceMm;
            SourceIndices = sourceIndices;
            Triangles = triangles;
            OpenCord = fitter.OpenCord;
            fitter.FitClasp(this, sections.SourcePath, fitted, surface, layout.Facing, layout.EndTurn.HasValue);
            fitter.FitCharms(this, sections.SourcePath, fitted, breathes ? surface : layout.UnderSurface ?? surface, layout, breathes ? baseline : null);
            this.pendant = pendant;
            this.layout = layout;
            EndsAtPendant = fitter.EndsAtPendant;
            Front = EndsAtPendant ? (fitted[0] + fitted[^1]) * .5f :
                fitted[LandmarkSection(CordLandmark.Front)];
            Pendant = pendant?.At(Front);
            SwingPivot = pendant?.SwingPivot;
            if (SwingPivot) SwingPivotToWorld = Pendant.Displacement * SwingPivot.localToWorldMatrix;
            Path = System.Array.AsReadOnly(fitted);
            // The handle stays on the ring whose weight is one even
            // when the edited curve has a different arc-length midpoint.
            widthWeights = baseline?.widthWeights ?? WidthWeights();
            if (baseline != null) widthHandleSection = baseline.widthHandleSection;
            rightShoulderWeights = rightWeights ?? ShoulderWeights(CordLandmark.RightShoulder);
            leftShoulderWeights = leftWeights ?? ShoulderWeights(CordLandmark.LeftShoulder);
            Vertices = System.Array.AsReadOnly(sections.Bend(fitted, out var turns,
                fitter.EndsAtPendant ? layout.EndTurn ?? Quaternion.identity : OpenCord ? Clasp?.Displacement.rotation : null,
                layout.Facing));
            VertexTurns = turns;
        }

        internal ClearanceReading? ShoulderClearance(CordLandmark shoulder)
        {
            ref var cached = ref (shoulder == CordLandmark.RightShoulder ? ref rightShoulderClearance : ref leftShoulderClearance);
            if (cached.HasValue) return cached;
            var weights = shoulder == CordLandmark.RightShoulder ? rightShoulderWeights : leftShoulderWeights;
            foreach (var reading in FaceClearances)
            {
                if (cached.HasValue && reading.MeasuredMm >= cached.Value.MeasuredMm) continue;
                if (InLiftSpan(reading.OutsidePoint, weights)) cached = reading;
            }
            return cached;
        }

        bool InLiftSpan(Vector3 point, float[] weights)
        {
            var (a, b, t) = Polyline.Locate(Path, point, OpenCord, out _);
            return Mathf.Lerp(weights[a], weights[b], t) > 0;
        }

        internal int LandmarkSection(CordLandmark landmark) => landmarkSections[(int)landmark];

        internal CordFitPreview WithCorrections(NecklaceFitter fitter, DrapeCorrections edits)
        {
            if (edits.WidthMm == 0 && edits.RightMm == 0 && edits.LeftMm == 0) return this;
            var right = ShoulderWeights(CordLandmark.RightShoulder, edits.RightSpan);
            var left = ShoulderWeights(CordLandmark.LeftShoulder, edits.LeftSpan);
            var fitted = Path.ToArray();
            for (int i = 0; i < fitted.Length; i++)
            {
                fitted[i] += Right * (edits.WidthMm * widthWeights[i] * .001f);
                fitted[i].y += (edits.RightMm * right[i] + edits.LeftMm * left[i]) * .001f;
            }
            return new CordFitPreview(fitter, fitted, sections, landmarkSections, fittingSurface, SourceIndices, Triangles,
                pendant, layout, this, right, left);
        }

        float[] ShoulderWeights(CordLandmark shoulder, LiftSpan span = LiftSpan.Local)
        {
            var weights = new float[Path.Count];
            int center = LandmarkSection(shoulder);
            int front = LandmarkSection(CordLandmark.Front);
            int back = LandmarkSection(CordLandmark.Back);
            int opposite = LandmarkSection(shoulder == CordLandmark.RightShoulder
                ? CordLandmark.LeftShoulder : CordLandmark.RightShoulder);
            bool Anchor(int index) => index == front || index == back || index == opposite ||
                OpenCord && (index == 0 || index == Path.Count - 1);
            if (Anchor(center)) return weights;
            weights[center] = 1;
            if (span == LiftSpan.Narrow) return weights;
            for (int step = -1; step <= 1; step += 2)
            {
                int Next(int index) => (index + step + Path.Count) % Path.Count;
                // Reserve rings beside each anchor to preserve its section
                // orientation and any rigid junction.
                int end = center;
                float available = 0;
                while (!Anchor(Next(end)))
                {
                    int next = Next(end);
                    available += Vector3.Distance(Path[end], Path[next]);
                    end = next;
                }
                float radius = Mathf.Min(span == LiftSpan.Spread ? .08f : .04f, available);
                float plateau = Mathf.Min(Vector3.Distance(Path[center], Path[Next(center)]), radius * .5f);
                int current = center;
                float distance = 0;
                while (current != end)
                {
                    int next = Next(current);
                    distance += Vector3.Distance(Path[current], Path[next]);
                    if (distance >= radius) break;
                    weights[next] = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(plateau, radius, distance));
                    current = next;
                }
            }
            return weights;
        }
    }

    public sealed partial class NecklaceFitter
    {
        Hash128 automaticSignature;
        CordFitPreview automaticFit;

        internal const float DefaultClearanceMm = 1;
        [SerializeField] float requestedClearanceMm = DefaultClearanceMm;
        public float RequestedClearanceMm => requestedClearanceMm;

        public void SetCordClearance(float millimeters)
        {
            if (!float.IsFinite(millimeters) || millimeters == requestedClearanceMm) return;
            Record("Set cord clearance");
            requestedClearanceMm = millimeters;
        }

        /// <summary>Show this fit roughly with another distance, without choosing it.</summary>
        internal CordFitPreview DragClearance(CordFitPreview baseline, float millimeters)
        {
            float chosen = requestedClearanceMm;
            requestedClearanceMm = millimeters;
            try { return baseline.DragFront(frontDropMm, horizontalShiftMm).WithCorrections(this, Corrections); }
            finally { requestedClearanceMm = chosen; }
        }

        public string AutomaticFitProblem => PathProblem ?? (confirmed ? null : "Confirm the cord path before fitting.");

        public CordFitPreview PreviewAutomaticFit() => PreviewAutomaticFit(CaptureFittingSurface());

        internal CordFitPreview PreviewAutomaticFit(FittingSurfacePreview surface)
        {
            if (AutomaticFitProblem != null || !surface.HasUsableSurface) return null;
            // Scene repaints reuse a fit until the actual pose or input changes.
            var signature = surface.Signature;
            NeckFor(surface)?.Append(ref signature);
            var transform = cord.transform.localToWorldMatrix;
            signature.Append(ref transform);
            signature.Append(requestedClearanceMm);
            signature.Append(horizontalShiftMm);
            AppendFur(ref signature, surface);
            AppendClaspSignature(ref signature);
            AppendCharmSignature(ref signature);
            var (pivot, angle, axis) = FindSwing();
            AppendPendantSignature(ref signature, pivot, angle, axis);
            signature.Append(path);
            signature.Append(landmarks);
            signature.Append(geometry.Surface);
            var tube = pieces[tracedPiece];
            var indices = tube.SourceIndices.ToArray();
            var triangles = tube.Triangles.ToArray();
            signature.Append(indices);
            signature.Append(triangles);
            if (automaticFit != null && automaticSignature == signature) return automaticFit;
            Vector3[] World(Vector3[] local) => local.Select(transform.MultiplyPoint3x4).ToArray();
            var sourcePath = World(path);
            var centers = geometry.SectionCentersByVertex.Length > 0
                ? geometry.SectionCentersByVertex : CordTrace.ManualSectionCenters(tube, path);
            var sections = new CordSections(sourcePath, World(geometry.Surface), World(centers), geometry);
            var marks = World(landmarks);
            if (OpenCord) PrepareOpenMarks(sourcePath, marks);
            var body = BodyFor(surface);
            var support = body?.Support ?? surface;
            var pendant = PendantAt(marks[(int)CordLandmark.Front], body?.PendantSupport ?? surface, pivot);
            var sourceIndices = System.Array.AsReadOnly(indices);
            var faces = System.Array.AsReadOnly(triangles);
            automaticFit = body != null
                ? Hang(body.Volume, body.PendantVolume, sections, support, sourceIndices, faces, marks, pendant, FrontDropMm, HorizontalShiftMm)
                : CordFitPreview.Project(this, sections, surface, sourceIndices, faces, marks, pendant, FrontDropMm, HorizontalShiftMm);
            automaticSignature = signature;
            return automaticFit;
        }
    }
}
