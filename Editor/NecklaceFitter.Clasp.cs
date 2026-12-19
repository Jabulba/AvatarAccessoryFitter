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
        internal void FitClasp(CordFitPreview preview, Vector3[] source, Vector3[] fitted, FittingSurfacePreview surface)
        {
            var barrel = InspectionBarrel();
            if (barrel == null) return;
            var pivot = barrel.Renderer.transform.TransformPoint(barrel.Bounds.center);
            int ring = Enumerable.Range(0, source.Length).OrderBy(i => (source[i] - pivot).sqrMagnitude).First();
            var move = Matrix4x4.Translate(fitted[ring] - source[ring]);
            preview.Clasp = new RigidFitPreview(new[] { barrel }, move, surface, RequestedClearanceMm);
        }
    }
}
