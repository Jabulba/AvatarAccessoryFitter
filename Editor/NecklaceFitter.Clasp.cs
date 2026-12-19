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

        void AppendClaspSignature(ref Hash128 signature)
        {
            var barrel = InspectionBarrel();
            if (barrel == null) return;
            var transform = barrel.Renderer.transform.localToWorldMatrix;
            signature.Append(RequestedClaspClearanceMm);
            signature.Append(ref transform);
            signature.Append(barrel.Renderer.GetInstanceID());
            signature.Append(barrel.SourceIndices.ToArray());
            signature.Append(barrel.Vertices.ToArray());
            signature.Append(barrel.Triangles.ToArray());
        }

        internal bool EndsAtPendant => OpenCord && !ConnectsCordEnds(InspectionBarrel());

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

        internal void FitClasp(CordFitPreview preview, Vector3[] source, Vector3[] fitted, FittingSurfacePreview surface)
        {
            if (EndsAtPendant)
            {
                var shift = ((fitted[0] - source[0]) + (fitted[^1] - source[^1])) * .5f;
                fitted[0] = source[0] + shift;
                fitted[^1] = source[^1] + shift;
            }
            var barrel = InspectionBarrel();
            if (barrel == null) return;
            var pivot = barrel.Renderer.transform.TransformPoint(barrel.Bounds.center);
            var move = OpenCord && ConnectsCordEnds(barrel)
                ? CarryEnds(source, fitted) : AlongCord(pivot, source, fitted);
            preview.Clasp = new RigidFitPreview(new[] { barrel }, move, surface, RequestedClaspClearanceMm);
        }

        static Matrix4x4 CarryEnds(Vector3[] source, Vector3[] fitted)
        {
            // The two rims are constrained to the fastener. Read the
            // change in axis from the first free section on either side.
            var turn = Quaternion.FromToRotation(source[^2] - source[1], fitted[^2] - fitted[1]);
            var start = (source[0] + source[^1]) * .5f;
            var target = (fitted[0] + fitted[^1]) * .5f;
            var move = Matrix4x4.TRS(target - turn * start, turn, Vector3.one);
            fitted[0] = move.MultiplyPoint3x4(source[0]);
            fitted[^1] = move.MultiplyPoint3x4(source[^1]);
            return move;
        }

        // Locate the barrel on the original centerline, including between
        // rings, then carry the same point and local axis onto the fitted tube.
        Matrix4x4 AlongCord(Vector3 center, Vector3[] source, Vector3[] fitted)
        {
            float nearest = float.PositiveInfinity;
            int a = 0, b = 0;
            float t = 0;
            for (int i = 0; i < source.Length - (OpenCord ? 1 : 0); i++)
            {
                int j = (i + 1) % source.Length;
                var span = source[j] - source[i];
                if (span.sqrMagnitude == 0) continue;
                float u = Mathf.Clamp01(Vector3.Dot(center - source[i], span) / span.sqrMagnitude);
                float distance = (center - Vector3.Lerp(source[i], source[j], u)).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                (a, b, t) = (i, j, u);
            }

            Vector3 Axis(Vector3[] path) => Vector3.Lerp(CordSections.Tangent(path, a, OpenCord),
                CordSections.Tangent(path, b, OpenCord), t).normalized;
            var turn = Quaternion.FromToRotation(Axis(source), Axis(fitted));
            var start = Vector3.Lerp(source[a], source[b], t);
            var target = Vector3.Lerp(fitted[a], fitted[b], t);
            return Matrix4x4.TRS(target - turn * start, turn, Vector3.one);
        }
    }
}
