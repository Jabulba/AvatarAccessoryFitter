using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class CordFitPreview
    {
        public RigidFitPreview Pendant { get; }
    }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] bool overridePendantClearance;
        [SerializeField] float pendantClearanceMm;
        [SerializeField] float frontDropMm;

        public bool OverridePendantClearance => overridePendantClearance;
        public float? PendantClearanceOverrideMm => overridePendantClearance ? pendantClearanceMm : null;
        public float RequestedPendantClearanceMm => PendantClearanceOverrideMm ?? RequestedClearanceMm;

        public void SetPendantClearance(float? millimeters)
        {
            if (millimeters == PendantClearanceOverrideMm ||
                millimeters.HasValue && !float.IsFinite(millimeters.Value)) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Set pendant clearance");
            overridePendantClearance = millimeters.HasValue;
            pendantClearanceMm = millimeters.GetValueOrDefault();
        }

        /// <summary>Positive down from the original attachment or plain cord front.</summary>
        public float FrontDropMm => frontDropMm;

        public void SetFrontDrop(float millimeters)
        {
            if (!float.IsFinite(millimeters) || millimeters == frontDropMm) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Set front drop");
            frontDropMm = millimeters;
        }

        void AppendPendantSignature(ref Hash128 signature)
        {
            signature.Append(frontDropMm);
            signature.Append(RequestedPendantClearanceMm);
            foreach (var piece in pieces.Where(p => p.Role == PieceRole.Pendant))
            {
                var matrix = piece.Renderer.transform.localToWorldMatrix;
                signature.Append(ref matrix);
                signature.Append(piece.Renderer.GetInstanceID());
                signature.Append(piece.Vertices.ToArray());
                signature.Append(piece.Triangles.ToArray());
                signature.Append(piece.SourceIndices.ToArray());
            }
        }

        internal PendantPlacement PendantAt(Vector3 source, FittingSurfacePreview surface)
        {
            var assembly = pieces.Where(p => p.Role == PieceRole.Pendant).ToArray();
            return assembly.Length == 0 ? null : new PendantPlacement(assembly, source, surface, RequestedPendantClearanceMm);
        }
    }

    internal sealed class PendantPlacement
    {
        readonly NecklacePiece[] assembly;
        readonly Vector3 source;
        readonly FittingSurfacePreview surface;
        readonly float requestMm;
        Vector3 attachment;
        RigidFitPreview preview;

        internal PendantPlacement(NecklacePiece[] assembly, Vector3 source, FittingSurfacePreview surface, float requestMm)
        {
            this.assembly = assembly;
            this.source = source;
            this.surface = surface;
            this.requestMm = requestMm;
        }

        // Always translate from the original world pose. The swing pivot
        // and every island keep their offsets from the cord attachment.
        internal RigidFitPreview At(Vector3 point)
        {
            if (preview != null && attachment.Equals(point)) return preview;
            attachment = point;
            return preview = new RigidFitPreview(assembly, Matrix4x4.Translate(point - source), surface, requestMm);
        }

        internal Vector3 Clear(Vector3 point, Vector3 forward)
        {
            for (int i = 0; i < 6; i++)
            {
                var gap = At(point).Clearance;
                if (gap.Passes) break;
                var incidence = Vector3.Dot(forward, gap.SurfaceNormal);
                if (incidence <= 0) break;
                float distance = (float)gap.ShortfallMm * .001f;
                point += forward * Mathf.Max(.0000005f, distance / Mathf.Max(.25f, incidence));
            }
            return point;
        }
    }
}
