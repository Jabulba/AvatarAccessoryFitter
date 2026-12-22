using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class CordFitPreview
    {
        public RigidFitPreview Clasp { get; internal set; }
    }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] bool overrideClaspClearance;
        [SerializeField] float claspClearanceMm;

        public bool OverrideClaspClearance => overrideClaspClearance;
        public float? ClaspClearanceOverrideMm => overrideClaspClearance ? claspClearanceMm : null;
        public float RequestedClaspClearanceMm => ClaspClearanceOverrideMm ?? RequestedClearanceMm;

        public void SetClaspClearance(float? millimeters)
        {
            if (millimeters == ClaspClearanceOverrideMm ||
                millimeters.HasValue && !float.IsFinite(millimeters.Value)) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Set clasp clearance");
            overrideClaspClearance = millimeters.HasValue;
            claspClearanceMm = millimeters.GetValueOrDefault();
        }

        NecklacePiece ClaspPiece() => pieces.Where((piece, i) => piece.Role == PieceRole.Clasp && i != tracedPiece).FirstOrDefault();

        bool ConnectsCordEnds(NecklacePiece piece)
        {
            if (!geometry.OpenTube || piece == null) return false;
            var source = piece.Role == PieceRole.Clasp ? ClaspSource(piece) :
                UndoBakedPendant() * piece.Renderer.transform.localToWorldMatrix;
            var matrix = source.inverse * cord.transform.localToWorldMatrix;
            return piece.Connects(matrix.MultiplyPoint3x4(geometry.Start), matrix.MultiplyPoint3x4(geometry.End));
        }

        // Where a barrel sits along the tube. An open cord has no span between its ends.
        static (int a, int b, float t) BarrelLocation(Vector3 center, Vector3[] points, bool closed)
        {
            float distance = float.PositiveInfinity;
            (int, int, float) nearest = default;
            for (int i = 0; i < points.Length - (closed ? 0 : 1); i++)
            {
                int j = (i + 1) % points.Length;
                var span = points[j] - points[i];
                if (span.sqrMagnitude == 0) continue;
                float t = Mathf.Clamp01(Vector3.Dot(center - points[i], span) / span.sqrMagnitude);
                float squared = (center - Vector3.Lerp(points[i], points[j], t)).sqrMagnitude;
                if (squared >= distance) continue;
                nearest = (i, j, t);
                distance = squared;
            }
            return nearest;
        }

        Matrix4x4 ClaspSource(NecklacePiece barrel)
        {
            var node = barrel.Renderer.transform;
            if (barrel.Renderer == cord || !histories.TryGetValue(cord, out var saved) || !saved ||
                !node.parent || SharedMesh(cord) == saved.original.Mesh)
                return node.localToWorldMatrix;
            var setup = saved.original.PlacementFor(NecklaceHistory.Id(node));
            if (setup == null) return node.localToWorldMatrix;
            return node.parent.localToWorldMatrix * Matrix4x4.TRS(setup.LocalPosition, setup.LocalRotation, node.localScale);
        }

        // The barrel can be wider than the tube, and can sit off its
        // centerline. Use its posed, scaled exterior toward the neck.
        internal float RearClaspOffset(Vector3 back, Vector3 forward)
        {
            var barrel = ClaspPiece();
            if (barrel == null) return float.NegativeInfinity;
            var placement = ClaspSource(barrel);
            if (!barrel.Bounds.Contains(placement.inverse.MultiplyPoint3x4(back))) return float.NegativeInfinity;
            float extent = barrel.Vertices.Max(point => Vector3.Dot(placement.MultiplyPoint3x4(point) - back, forward));
            return extent + (RequestedClaspClearanceMm + .001f) * .001f;
        }

        void AppendClaspSignature(ref Hash128 signature)
        {
            var barrel = ClaspPiece();
            if (barrel == null) return;
            var transform = ClaspSource(barrel);
            signature.Append(RequestedClaspClearanceMm);
            signature.Append(ref transform);
            signature.Append(barrel.Renderer.GetInstanceID());
            signature.Append(barrel.SourceIndices.ToArray());
            signature.Append(barrel.Vertices.ToArray());
            signature.Append(barrel.Triangles.ToArray());
        }

        internal bool EndsAtPendant => OpenCord && !ConnectsCordEnds(ClaspPiece());

        internal void PrepareOpenMarks(Vector3[] path, Vector3[] marks)
        {
            var midpoint = (path[0] + path[^1]) * .5f;
            int front = (int)CordLandmark.Front, back = (int)CordLandmark.Back;
            if (EndsAtPendant)
            {
                // A pendant joins both ends at the front. When the source
                // faces backwards the suggested front is opposite the gap.
                if (marks[back] == path[0] || marks[back] == path[^1]) marks[back] = marks[front];
                marks[front] = midpoint;
            }
            else if (marks[back] == path[0] || marks[back] == path[^1])
                marks[back] = midpoint;
        }

        internal void FitClasp(CordFitPreview preview, Vector3[] source, Vector3[] fitted, FittingSurfacePreview surface,
            Quaternion facing, bool endsPlaced)
        {
            if (EndsAtPendant && !endsPlaced)
            {
                var shift = ((fitted[0] - source[0]) + (fitted[^1] - source[^1])) * .5f;
                fitted[0] = source[0] + shift;
                fitted[^1] = source[^1] + shift;
            }
            var barrel = ClaspPiece();
            if (barrel == null) return;
            var placement = ClaspSource(barrel);
            var move = MoveClasp(barrel, placement, source, fitted, preview.LandmarkSection(CordLandmark.Front), facing);
            preview.Clasp = new RigidFitPreview(new[] { barrel }, move, surface, RequestedClaspClearanceMm, placement);
        }

        Matrix4x4 MoveClasp(NecklacePiece barrel, Matrix4x4 placement, Vector3[] source, Vector3[] fitted, int front, Quaternion facing) =>
            OpenCord && ConnectsCordEnds(barrel) ? CarryEnds(source, fitted, front, facing)
                : AlongCord(placement.MultiplyPoint3x4(barrel.Bounds.center), source, fitted, facing);

        static Matrix4x4 CarryEnds(Vector3[] source, Vector3[] fitted, int front, Quaternion facing)
        {
            // The two rims are constrained to the fastener. Read the
            // change in axis from the first free section on either side.
            var turn = Quaternion.FromToRotation(facing * (source[^2] - source[1]), fitted[^2] - fitted[1]) * facing;
            // A front mark on a rim is itself the placement anchor.
            // Turn the rigid clasp about that rim instead of its midpoint.
            bool markedRim = front == 0 || front == source.Length - 1;
            var start = markedRim ? source[front] : (source[0] + source[^1]) * .5f;
            var target = markedRim ? fitted[front] : (fitted[0] + fitted[^1]) * .5f;
            var move = Matrix4x4.TRS(target - turn * start, turn, Vector3.one);
            fitted[0] = move.MultiplyPoint3x4(source[0]);
            fitted[^1] = move.MultiplyPoint3x4(source[^1]);
            return move;
        }

        // Locate the barrel on the original centerline, including between
        // rings, then carry the same point and local axis onto the fitted tube.
        Matrix4x4 AlongCord(Vector3 center, Vector3[] source, Vector3[] fitted, Quaternion facing)
        {
            var (a, b, t) = BarrelLocation(center, source, !OpenCord);
            Vector3 Axis(Vector3[] path) => Vector3.Lerp(CordSections.Tangent(path, a, OpenCord),
                CordSections.Tangent(path, b, OpenCord), t).normalized;
            var turn = Quaternion.FromToRotation(facing * Axis(source), Axis(fitted)) * facing;
            var start = Vector3.Lerp(source[a], source[b], t);
            var target = Vector3.Lerp(fitted[a], fitted[b], t);
            return Matrix4x4.TRS(target - turn * start, turn, Vector3.one);
        }
    }
}
