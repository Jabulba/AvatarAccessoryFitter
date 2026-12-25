using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class CordFitPreview
    {
        public RigidFitPreview Pendant { get; }
        public Transform SwingPivot { get; }
        public Matrix4x4? SwingPivotToWorld { get; }
    }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] bool overridePendantClearance;
        [SerializeField] float pendantClearanceMm;
        [SerializeField] float frontDropMm, horizontalShiftMm;

        public float HorizontalShiftMm => horizontalShiftMm;

        public void SetHorizontalShift(float millimeters)
        {
            if (!float.IsFinite(millimeters) || millimeters == horizontalShiftMm) return;
            Record("Move front sideways");
            horizontalShiftMm = millimeters;
        }

        public bool OverridePendantClearance => overridePendantClearance;
        public float? PendantClearanceOverrideMm => overridePendantClearance ? pendantClearanceMm : null;
        public float RequestedPendantClearanceMm => PendantClearanceOverrideMm ?? RequestedClearanceMm;

        public void SetPendantClearance(float? millimeters)
        {
            if (millimeters == PendantClearanceOverrideMm ||
                millimeters.HasValue && !float.IsFinite(millimeters.Value)) return;
            Record("Set pendant clearance");
            overridePendantClearance = millimeters.HasValue;
            pendantClearanceMm = millimeters.GetValueOrDefault();
        }

        /// <summary>Positive down from the automatic height.</summary>
        public float FrontDropMm => frontDropMm;

        public void SetFrontDrop(float millimeters)
        {
            if (!float.IsFinite(millimeters) || millimeters == frontDropMm) return;
            Record("Move front up or down");
            frontDropMm = millimeters;
        }

        // The cord is traced on its original mesh even when a version is
        // assigned. Map that version's pendant back to its original pose.
        Matrix4x4 UndoBakedPendant() => pieces.FirstOrDefault(p => p.Role == PieceRole.Pendant)?.Renderer is Renderer renderer && renderer
            ? UndoBaked(renderer, PieceRole.Pendant) : Matrix4x4.identity;

        Matrix4x4 UndoBaked(Renderer renderer, PieceRole role) => UndoBaked(renderer, CarrierOf(renderer, role));

        Matrix4x4 UndoBaked(Renderer renderer, Transform carrier)
        {
            var undo = Matrix4x4.identity;
            if (!Histories.TryGetValue(cord, out var saved) || !saved) return undo;
            var assigned = SharedMesh(cord);
            var setup = saved.versions.FirstOrDefault(v => v.Mesh == assigned)?.Setup;
            if (setup == null || renderer == cord || FittedBinds(renderer) != null) return undo;
            // From the inside out: the part itself first, then the bones it hangs from.
            foreach (var (_, fitted) in saved.RigidParts(setup).OrderByDescending(item => item.part.Transform ? Depth(item.part.Transform) : 0))
            {
                var root = fitted.Transform;
                var original = saved.original.PlacementFor(fitted.TransformId);
                if (original == null || !root || !root.parent || !carrier.IsChildOf(root)) continue;
                if (original.LocalRotation == fitted.LocalRotation)
                {
                    // Matrix products would round a pure move and leave stray overrides behind.
                    undo = Matrix4x4.Translate(root.parent.TransformVector(original.LocalPosition - fitted.LocalPosition)) * undo;
                    continue;
                }
                var parent = root.parent.localToWorldMatrix;
                undo = parent * Matrix4x4.TRS(original.LocalPosition, original.LocalRotation, Vector3.one) *
                    Matrix4x4.TRS(fitted.LocalPosition, fitted.LocalRotation, Vector3.one).inverse * parent.inverse * undo;
            }
            return undo;
        }

        // The section that threads the pendant can be off center. Look for the one nearest to the front.
        int FindAttachment(Vector3[] sections, int front)
        {
            var assembly = pieces.Where(p => p.Role == PieceRole.Pendant).ToArray();
            var toWorld = UndoBakedPendant().inverse * cord.transform.localToWorldMatrix;
            foreach (var piece in assembly)
            {
                var local = piece.Renderer.transform.worldToLocalMatrix * toWorld;
                var bounds = piece.Bounds;
                for (int distance = 0; distance <= sections.Length / 2; distance++)
                for (int side = 1; side >= -1; side -= 2)
                {
                    int i = (front + sections.Length + side * distance) % sections.Length;
                    var center = local.MultiplyPoint3x4(sections[i]);
                    if (!bounds.Contains(center)) continue;
                    var tangent = local.MultiplyVector(CordSections.Tangent(sections, i, false)).normalized;
                    if (piece.ThreadsLoop(center, tangent, assembly)) return i;
                }
            }
            return -1;
        }

        Transform FindSwingPivot() => FindSwing().pivot;

        /// <summary>What already swings the pendant, how far, and around which axes. Only a hinge has a single one.</summary>
        (Transform pivot, float angle, Vector3[] axes) FindSwing()
        {
            var all = new[] { Vector3.forward, Vector3.right, Vector3.up };
            var renderer = pieces.FirstOrDefault(p => p.Role == PieceRole.Pendant)?.Renderer;
            if (!renderer || renderer == cord) return (null, 0, all);
            // Resolve the existing driver without requiring the SDK. A
            // static child mesh can be offset from its driven pivot.
            foreach (var component in necklace.GetComponentsInChildren<MonoBehaviour>(true))
            {
                // A swing that this tool added is worked out from the fit, so it must not change the fit.
                if (!component || component.GetType().Name != "VRCPhysBone" || AddedByUs(component.transform)) continue;
                using var driver = new SerializedObject(component);
                var root = driver.FindProperty("rootTransform")?.objectReferenceValue as Transform;
                if (!root) root = component.transform;
                if (!Carries(root, renderer, PieceRole.Pendant) || cord.transform.IsChildOf(root) ||
                    BonesOf(cord, PieceRole.Cord).Any(bone => bone.IsChildOf(root))) continue;
                int limit = driver.FindProperty("limitType")?.intValue ?? Cone;
                // Without a limit, the angle is still there but means nothing.
                float angle = limit == NoLimit ? 90 : driver.FindProperty("maxAngleX")?.floatValue ?? 0;
                var turn = driver.FindProperty("limitRotation")?.vector3Value ?? Vector3.zero;
                return (root, angle, limit == Hinge ? new[] { Quaternion.Euler(turn) * Vector3.forward } : all);
            }
            // Bare Gankyil FBXs with the authored Swing hierarchy use
            // the stock 12° inspection range. Never add a driver.
            for (var node = renderer.transform; node && node != necklace.transform; node = node.parent)
                if (NecklacePiece.AuthoredSwing(node)) return (node, 12, all);
            return (null, 0, all);
        }

        void AppendPendantSignature(ref Hash128 signature, Transform pivot, float angle, Vector3[] axes)
        {
            if (pivot)
            {
                signature.Append(pivot.GetInstanceID());
                signature.Append(angle);
                signature.Append(axes);
                var pose = pivot.localToWorldMatrix;
                signature.Append(ref pose);
            }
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

        PendantPlacement PendantAt(Vector3 source, FittingSurfacePreview surface, Transform pivot)
        {
            var assembly = pieces.Where(p => p.Role == PieceRole.Pendant).ToArray();
            return assembly.Length == 0 ? null : new PendantPlacement(assembly,
                source, UndoBakedPendant(), surface, RequestedPendantClearanceMm, pivot);
        }
    }

    internal sealed class PendantPlacement
    {
        internal readonly Transform SwingPivot;
        readonly NecklacePiece[] assembly;
        readonly Vector3 source;
        readonly Matrix4x4 undo;
        Quaternion turn = Quaternion.identity;
        readonly FittingSurfacePreview surface;
        readonly float requestMm;
        Vector3 attachment;
        RigidFitPreview preview;

        internal PendantPlacement(NecklacePiece[] assembly, Vector3 source, Matrix4x4 undo, FittingSurfacePreview surface, float requestMm, Transform pivot)
        {
            SwingPivot = pivot;
            this.assembly = assembly;
            this.source = source;
            this.undo = undo;
            this.surface = surface;
            this.requestMm = requestMm;
        }

        internal float RequestMm => requestMm;
        internal Vector3 Source => source;
        internal FittingSurfacePreview Surface => surface;

        /// <summary>World points of the pendant in its original pose.</summary>
        internal Vector3[] OriginalPoints(System.Func<NecklacePiece, Matrix4x4, Vector3[]> sample) =>
            assembly.SelectMany(piece => sample(piece, undo * piece.Renderer.transform.localToWorldMatrix)).ToArray();

        /// <summary>The same pendant in front of another surface.</summary>
        internal PendantPlacement On(FittingSurfacePreview other) =>
            new(assembly, source, undo, other, requestMm, SwingPivot) { turn = turn };

        internal void Face(Quaternion rotation)
        {
            turn = rotation;
            preview = null;
        }

        // Always move from the original world pose. The swing pivot
        // and every island keep their offsets from the cord attachment.
        internal RigidFitPreview At(Vector3 point)
        {
            if (preview != null && attachment.Equals(point)) return preview;
            attachment = point;
            return preview = new RigidFitPreview(assembly,
                Matrix4x4.TRS(point - turn * source, turn, Vector3.one) * undo, surface, requestMm);
        }

        internal Vector3 Clear(Vector3 point, Vector3 forward, float reach)
        {
            var initial = At(point);
            var gap = initial.Clearance;
            if (gap.Passes) return point;

            // Predict travel on a slope. For a parallel shelf, search
            // progressively farther for the edge, up to a shoulder span.
            // A different face can win after any move, so check the whole
            // assembly at every candidate, including the final position.
            float low = 0;
            float step = .001f;
            for (int i = 0; i < 16 && low < reach; i++)
            {
                float incidence = Vector3.Dot(forward, gap.SurfaceNormal);
                float travel = incidence > 0 ? (float)gap.ShortfallMm * .001f / incidence : step;
                float high = Mathf.Min(reach, low + Mathf.Max(.0000005f, travel));
                var next = At(point + forward * high).Clearance;
                if (next.Passes)
                {
                    // Refine an overshoot at a finite rim, retaining the
                    // passing endpoint even when the label rounds up.
                    if (next.MeasuredMm > requestMm + .001)
                    {
                        for (int j = 0; j < 24 && high - low > .000001f; j++)
                        {
                            float mid = (low + high) * .5f;
                            if (At(point + forward * mid).Clearance.Passes) high = mid;
                            else low = mid;
                        }
                    }
                    return point + forward * high;
                }
                step *= 2;
                low = high;
                gap = next;
            }

            // No reachable outward solution. Keep the requested placement
            // and show its actual shortfall.
            attachment = point;
            preview = initial;
            return point;
        }
    }
}
