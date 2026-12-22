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
        [SerializeField] bool horizontalUnlocked;

        public bool LockHorizontalPosition => !horizontalUnlocked;
        public float HorizontalShiftMm => horizontalShiftMm;

        public void SetLockHorizontalPosition(bool locked)
        {
            if (locked == LockHorizontalPosition) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Lock horizontal position");
            horizontalUnlocked = !locked;
        }

        public void SetHorizontalShift(float millimeters)
        {
            if (LockHorizontalPosition || !float.IsFinite(millimeters) || millimeters == horizontalShiftMm) return;
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Move front sideways");
            horizontalShiftMm = millimeters;
        }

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
            SetFrontPlacement(millimeters, horizontalShiftMm, LockHorizontalPosition);
        }

        internal void SetFrontPlacement(float dropMm, float shiftMm, bool locked)
        {
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, "Set front placement");
            frontDropMm = dropMm;
            horizontalShiftMm = shiftMm;
            horizontalUnlocked = !locked;
        }

        // The cord is traced on its original mesh even when a version is
        // assigned. Map that version's pendant back to its original pose.
        Matrix4x4 UndoBakedPendant()
        {
            var undo = Matrix4x4.identity;
            if (!histories.TryGetValue(cord, out var saved) || !saved) return undo;
            var assigned = SharedMesh(cord);
            var setup = saved.versions.FirstOrDefault(v => v.Mesh == assigned)?.Setup;
            var renderer = pieces.FirstOrDefault(p => p.Role == PieceRole.Pendant)?.Renderer;
            if (setup == null || !renderer || renderer == cord) return undo;
            foreach (var (_, fitted) in saved.RigidParts(setup))
            {
                var root = fitted.Transform;
                var original = saved.original.PlacementFor(fitted.TransformId);
                if (original == null || !root || !root.parent || !renderer.transform.IsChildOf(root)) continue;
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

        // A threaded section can be off center. Keep the existing shoulder
        // and back marks, and let an explicit Front mark supersede this hint.
        Vector3 SuggestAttachment(Vector3[] sections)
        {
            var assembly = pieces.Where(p => p.Role == PieceRole.Pendant).ToArray();
            var toWorld = UndoBakedPendant().inverse * cord.transform.localToWorldMatrix;
            foreach (var piece in assembly)
            {
                var local = piece.Renderer.transform.worldToLocalMatrix * toWorld;
                var bounds = piece.Bounds;
                for (int distance = 0; distance < sections.Length / 4; distance++)
                for (int side = 1; side >= -1; side -= 2)
                {
                    int i = (sections.Length + side * distance) % sections.Length;
                    var center = local.MultiplyPoint3x4(sections[i]);
                    if (!bounds.Contains(center)) continue;
                    var tangent = local.MultiplyVector(CordSections.Tangent(sections, i, false)).normalized;
                    if (piece.ThreadsLoop(center, tangent, assembly)) return sections[i];
                }
            }
            return sections[0];
        }

        Transform FindSwingPivot() => FindSwing().pivot;

        (Transform pivot, float angle, Vector3 axis) FindSwing()
        {
            var renderer = pieces.FirstOrDefault(p => p.Role == PieceRole.Pendant)?.Renderer;
            if (!renderer || renderer == cord) return default;
            // Resolve the existing driver without requiring the SDK. A
            // static child mesh can be offset from its driven pivot.
            foreach (var component in necklace.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (!component || component.GetType().Name != "VRCPhysBone") continue;
                using var driver = new SerializedObject(component);
                var root = driver.FindProperty("rootTransform")?.objectReferenceValue as Transform;
                if (!root) root = component.transform;
                if (!renderer.transform.IsChildOf(root) || cord.transform.IsChildOf(root)) continue;
                float angle = driver.FindProperty("maxAngleX")?.floatValue ?? 0;
                var turn = driver.FindProperty("limitRotation")?.vector3Value ?? Vector3.zero;
                return (root, angle, Quaternion.Euler(turn) * Vector3.forward);
            }
            // Bare Gankyil FBXs with the authored Swing hierarchy use
            // the stock 12° inspection range. Never add a driver.
            for (var node = renderer.transform; node && node != necklace.transform; node = node.parent)
                if (NecklacePiece.AuthoredSwing(node)) return (node, 12, Vector3.forward);
            return default;
        }

        void AppendPendantSignature(ref Hash128 signature, Transform pivot, float angle, Vector3 axis)
        {
            if (pivot)
            {
                signature.Append(pivot.GetInstanceID());
                signature.Append(angle);
                signature.Append(ref axis);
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

        /// <summary>World points of the pendant in its original pose.</summary>
        internal Vector3[] OriginalPoints(System.Func<NecklacePiece, Matrix4x4, Vector3[]> sample) =>
            assembly.SelectMany(piece => sample(piece, undo * piece.Renderer.transform.localToWorldMatrix)).ToArray();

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
