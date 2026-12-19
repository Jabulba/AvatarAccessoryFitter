using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class CordFitPreview
    {
        public RigidFitPreview Clasp { get; internal set; }
    }

    public sealed partial class NecklaceFitter
    {
        void AppendClaspSignature(ref Hash128 signature)
        {
            var barrel = InspectionBarrel();
            if (barrel == null) return;
            var transform = barrel.Renderer.transform.localToWorldMatrix;
            signature.Append(ref transform);
            signature.Append(barrel.Renderer.GetInstanceID());
            signature.Append(barrel.SourceIndices.ToArray());
            signature.Append(barrel.Vertices.ToArray());
            signature.Append(barrel.Triangles.ToArray());
        }

        internal void FitClasp(CordFitPreview preview, Vector3[] source, Vector3[] fitted, FittingSurfacePreview surface)
        {
            var barrel = InspectionBarrel();
            if (barrel == null) return;
            var pivot = barrel.Renderer.transform.TransformPoint(barrel.Bounds.center);
            var move = AlongCord(pivot, source, fitted);
            preview.Clasp = new RigidFitPreview(new[] { barrel }, move, surface, RequestedClearanceMm);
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

            Vector3 Axis(Vector3[] path) => Vector3.Lerp(CordSections.Tangent(path, a),
                CordSections.Tangent(path, b), t).normalized;
            var turn = Quaternion.FromToRotation(Axis(source), Axis(fitted));
            var start = Vector3.Lerp(source[a], source[b], t);
            var target = Vector3.Lerp(fitted[a], fitted[b], t);
            return Matrix4x4.TRS(target - turn * start, turn, Vector3.one);
        }
    }
}
