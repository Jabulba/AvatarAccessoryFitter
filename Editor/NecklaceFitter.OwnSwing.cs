using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>What happens to PhysBones that the necklace came with.</summary>
    public enum OwnSwing { Keep, FixLimits, Replace }

    /// <summary>What the tool thinks of the PhysBones that the necklace came with.</summary>
    [Serializable]
    public sealed class SwingAdvice
    {
        [SerializeField] internal OwnSwing suggested;
        [SerializeField] internal string reason;
        [SerializeField] internal bool canFixLimits;

        public OwnSwing Suggested => suggested;
        public string Reason => reason;
        public bool CanFixLimits => canFixLimits;
    }

    // Work with the PhysBones that the necklace came with.
    public sealed partial class NecklaceFitter
    {
        /// <summary>A PhysBone as it was before the swing replaced it, to bring it back later.</summary>
        [Serializable]
        internal sealed class RemovedBone
        {
            [Serializable]
            internal struct Link { [SerializeField] internal string path, id; }

            [SerializeField] internal string nodeId, values;
            [SerializeField] internal Link[] links;
        }

        /// <summary>The limits a PhysBone had before the swing changed them.</summary>
        [Serializable]
        internal struct SavedLimits
        {
            [SerializeField] internal string nodeId;
            /// <summary>Which PhysBone of this object, because it can have several.</summary>
            [SerializeField] internal int index;
            [SerializeField] internal int type;
            [SerializeField] internal float x, z;
            [SerializeField] internal Vector3 turn;
            // They change the values along the chain. The added limits need none.
            [SerializeField] internal AnimationCurve[] curves;

            internal static readonly string[] CurveNames = { "maxAngleXCurve", "maxAngleZCurve", "limitRotationXCurve", "limitRotationYCurve", "limitRotationZCurve" };

            internal bool Same(SavedLimits other)
            {
                var (mine, theirs) = (curves, other.curves);
                return type == other.type && x == other.x && z == other.z && turn == other.turn &&
                    Enumerable.Range(0, CurveNames.Length).All(i => Keys(mine, i).SequenceEqual(Keys(theirs, i)));
            }

            static Keyframe[] Keys(AnimationCurve[] curves, int i) => curves != null && i < curves.Length && curves[i] != null ? curves[i].keys : Array.Empty<Keyframe>();

            /// <summary>What the first bone of the chain gets.</summary>
            internal SavedLimits AtStart()
            {
                var now = this;
                float First(int i) => Keys(now.curves, i).Length > 0 ? now.curves[i].Evaluate(0) : 1;
                now.x *= First(0);
                now.z *= First(1);
                now.turn = Vector3.Scale(turn, new Vector3(First(2), First(3), First(4)));
                return now;
            }
        }

        static Transform RootOf(Component bone)
        {
            using var values = new SerializedObject(bone);
            return values.FindProperty("rootTransform").objectReferenceValue is Transform root && root ? root : bone.transform;
        }

        // Charms and other details keep whatever moves them.
        IEnumerable<Component> OwnPhysBones()
        {
            if (!HasPhysBones || !necklace || !cord) return Enumerable.Empty<Component>();
            var moved = pieces.Where(piece => piece.Role is PieceRole.Cord or PieceRole.Pendant).Select(piece => (piece.Renderer, piece.Role)).Distinct()
                .SelectMany(part => BonesOf(part.Renderer, part.Role) is { Length: > 0 } bones ? bones : new[] { part.Renderer.transform }).Distinct().ToArray();
            return necklace.GetComponentsInChildren(PhysBone, true).Where(bone => !AddedByUs(bone.transform) && RootOf(bone) is var root && moved.Any(node => node.IsChildOf(root)));
        }

        /// <summary>The necklace came with PhysBones.</summary>
        internal bool HasOwnSwing => OwnPhysBones().Any();

        /// <summary>What to do with the necklace's own PhysBones, or null when it has none.</summary>
        internal SwingAdvice AdviseSwing(CordFitPreview fit)
        {
            if (BakedVersion?.swing is { advice: { reason: { Length: > 0 } } known } worn && WornSwing == worn) return known;
            var own = OwnPhysBones().ToArray();
            if (own.Length == 0 || fit?.Pendant == null) return null;
            static SwingAdvice Say(OwnSwing suggested, string reason, bool limits = false) => new() { suggested = suggested, reason = reason, canFixLimits = limits };

            var renderer = fit.Pendant.Renderer;
            var drivers = own.Where(bone => Carries(RootOf(bone), renderer, PieceRole.Pendant)).ToArray();
            if (drivers.Length == 0)
                return BonesOf(renderer, PieceRole.Pendant).Any(bone => own.Any(item => bone.IsChildOf(RootOf(item))))
                    ? Say(OwnSwing.Replace, "Part of the pendant follows another bone, so the pendant would bend.")
                    : Say(OwnSwing.Replace, "Its PhysBones do not move the pendant.");
            if (own.Any(MovesCord) && CordFollowsWrongBones()) return Say(OwnSwing.Replace, "Some spots of the cord follow the wrong bone, so the cord would tear.");
            var driver = drivers.OrderByDescending(bone => Depth(RootOf(bone))).First();
            var node = RootOf(driver);
            var space = new SwingSpace(this, fit, node.position, DirectionOf(driver));
            float away = Vector3.Distance(node.position, fit.Front);
            var limits = ReadLimits(driver).AtStart();
            if (LimitedBone(fit) != driver)
                return limits.type == NoLimit ? Say(OwnSwing.Replace, "Nothing stops the pendant before it goes into the body.")
                    : Say(OwnSwing.Keep, "Several bones move together, so the tool cannot check them. Watch them in Play mode to see if you like it.");
            if (away > Mathf.Max(.002f, space.Length * .1f))
                return Say(OwnSwing.Replace, $"The pendant would turn around a point {away * 1000:0} mm away from the cord.");
            if (limits.type == NoLimit) return Say(OwnSwing.FixLimits, "Nothing stops the pendant before it goes into the body.", true);
            var frame = node.rotation * Quaternion.FromToRotation(Vector3.up, node.InverseTransformDirection(space.Hang)) * LimitTurn(limits.turn);
            float gap = limits.type == Hinge ? space.HingeGap(frame * Vector3.forward, limits.x) : space.ConeGap(frame * Vector3.up, limits.x);
            float deep = space.Floor - gap;
            return deep > .5f ? Say(OwnSwing.FixLimits, $"The pendant can swing {deep:0} mm too far towards the body.", true)
                : Say(OwnSwing.Keep, "It turns around the right place and stops before the body.", true);
        }

        bool MovesCord(Component bone) => RootOf(bone) is var root && (cord.transform.IsChildOf(root) || BonesOf(cord, PieceRole.Cord).Any(node => node.IsChildOf(root)));

        // All vertices around one place of the cord should follow the same bones.
        bool CordFollowsWrongBones()
        {
            if (!HasBones(cord)) return false;
            var centers = geometry.SectionCentersByVertex;
            if (centers.Length == 0) return false;
            var piece = pieces[tracedPiece];
            var source = SourceMesh(cord);
            var weights = new float[centers.Length, source.bindposeCount];
            var at = piece.SourceIndices.Select((index, i) => (index, i)).ToDictionary(pair => pair.index, pair => pair.i);
            EachWeight((SkinnedMeshRenderer)cord, source, piece.SourceIndices, (vertex, bone, weight) => weights[at[vertex], bone] += weight);
            return Enumerable.Range(0, centers.Length).GroupBy(i => centers[i]).Any(ring => Enumerable.Range(0, source.bindposeCount)
                .Any(bone => ring.Max(i => weights[i, bone]) - ring.Min(i => weights[i, bone]) > .5f));
        }

        /// <summary>The world direction of the one joint that swings, or zero when there are none or several.</summary>
        static Vector3 DirectionOf(Component bone)
        {
            using var values = new SerializedObject(bone);
            var ignored = values.FindProperty("ignoreTransforms");
            var skipped = Enumerable.Range(0, ignored.arraySize).Select(i => ignored.GetArrayElementAtIndex(i).objectReferenceValue).ToHashSet();
            var end = values.FindProperty("endpointPosition").vector3Value;
            var node = RootOf(bone);
            Transform[] Next(Transform from) => from.Cast<Transform>().Where(child => !skipped.Contains(child) && !(child.TryGetComponent(out Renderer shown) && IsBreathCopy(shown))).ToArray();
            var next = Next(node);
            if (next.Length > 1) return Vector3.zero;
            if (next.Length == 0) return end == Vector3.zero ? Vector3.zero : node.TransformVector(end).normalized;
            // With an endpoint the last bone of a chain swings too.
            return end != Vector3.zero || Next(next[0]).Length > 0 ? Vector3.zero : (next[0].position - node.position).normalized;
        }

        /// <summary>The pendant's own PhysBone, when it is the only thing between the pendant and the cord.</summary>
        Component LimitedBone(CordFitPreview fit) => OwnPhysBones()
            .Where(bone => Carries(RootOf(bone), fit.Pendant.Renderer, PieceRole.Pendant) && !MovesCord(bone) && DirectionOf(bone) != Vector3.zero)
            .OrderByDescending(bone => Depth(RootOf(bone))).FirstOrDefault();

        void RemoveOwn(SavedSwing saved)
        {
            saved.removed = OwnPhysBones().ToArray().Select(bone =>
            {
                var removed = new RemovedBone { nodeId = NecklaceHistory.Id(bone.transform), values = EditorJsonUtility.ToJson(bone) };
                // References do not survive closing Unity, so keep the ids of what they point to.
                var links = new List<RemovedBone.Link>();
                using (var values = new SerializedObject(bone))
                    for (var property = values.GetIterator(); property.Next(true);)
                        if (property.propertyType == SerializedPropertyType.ObjectReference && !property.propertyPath.StartsWith("m_"))
                            links.Add(new RemovedBone.Link { path = property.propertyPath, id = property.objectReferenceValue ? NecklaceHistory.Id(property.objectReferenceValue) : null });
                removed.links = links.ToArray();
                Undo.DestroyObjectImmediate(bone);
                return removed;
            }).ToArray();
        }

        void BringBackOwn(IEnumerable<RemovedBone> bones)
        {
            foreach (var removed in bones)
            {
                var node = NecklaceHistory.Resolve<Transform>(removed.nodeId);
                if (!node || !node.IsChildOf(necklace.transform)) continue;
                // Undo or the user can have brought it back already.
                string moves = removed.links.FirstOrDefault(link => link.path == "rootTransform").id;
                if (string.IsNullOrEmpty(moves)) moves = removed.nodeId;
                if (node.GetComponents(PhysBone).Any(there => NecklaceHistory.Same(NecklaceHistory.Id(RootOf(there)), moves))) continue;
                Component bone = null;
                // A prefab remembers what was removed from it.
                var instance = PrefabUtility.GetOutermostPrefabInstanceRoot(node);
                var gone = instance ? PrefabUtility.GetRemovedComponents(instance)
                    .FirstOrDefault(item => item.containingInstanceGameObject == node.gameObject && item.assetComponent && item.assetComponent.GetType() == PhysBone) : null;
                if (gone != null)
                {
                    var before = node.GetComponents(PhysBone);
                    gone.Revert(InteractionMode.UserAction);
                    bone = node.GetComponents(PhysBone).Except(before).FirstOrDefault();
                }
                if (!bone) bone = Undo.AddComponent(node.gameObject, PhysBone);
                Undo.RecordObject(bone, "Bring back PhysBone");
                EditorJsonUtility.FromJsonOverwrite(removed.values, bone);
                using (var values = new SerializedObject(bone))
                {
                    foreach (var link in removed.links)
                        if (values.FindProperty(link.path) is SerializedProperty property)
                            property.objectReferenceValue = string.IsNullOrEmpty(link.id) ? null : NecklaceHistory.Resolve<UnityEngine.Object>(link.id);
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                KeepOverride(bone);
            }
        }

        static SavedLimits ReadLimits(Component bone)
        {
            using var values = new SerializedObject(bone);
            return new SavedLimits
            {
                nodeId = NecklaceHistory.Id(bone.transform),
                index = Array.IndexOf(bone.GetComponents(PhysBone), bone),
                type = values.FindProperty("limitType").intValue,
                x = values.FindProperty("maxAngleX").floatValue,
                z = values.FindProperty("maxAngleZ").floatValue,
                turn = values.FindProperty("limitRotation").vector3Value,
                curves = SavedLimits.CurveNames.Select(name => values.FindProperty(name).animationCurveValue).ToArray()
            };
        }

        static void WriteLimits(Component bone, SavedLimits limits)
        {
            Undo.RecordObject(bone, "Set up swing");
            using var values = new SerializedObject(bone);
            values.FindProperty("limitType").intValue = limits.type;
            values.FindProperty("maxAngleX").floatValue = limits.x;
            values.FindProperty("maxAngleZ").floatValue = limits.z;
            values.FindProperty("limitRotation").vector3Value = limits.turn;
            for (int i = 0; i < SavedLimits.CurveNames.Length; i++)
                values.FindProperty(SavedLimits.CurveNames[i]).animationCurveValue = limits.curves != null && i < limits.curves.Length ? limits.curves[i] : new AnimationCurve();
            values.ApplyModifiedPropertiesWithoutUndo();
            KeepOverride(bone);
        }

        // What a PhysBone calls its limit types.
        const int NoLimit = 0, Cone = 1, Hinge = 2;

        /// <summary>A cone around the given direction, as a PhysBone understands it.</summary>
        static SavedLimits ConeOf(Transform node, Vector3 end, Vector3 worldAxis, float degrees)
        {
            // The limit is measured from the direction of the bone.
            var axis = Quaternion.Inverse(Quaternion.FromToRotation(Vector3.up, end)) * node.InverseTransformDirection(worldAxis);
            axis.Normalize();
            return new SavedLimits { type = Cone, x = degrees, z = degrees, turn = new Vector3(Mathf.Asin(Mathf.Clamp(axis.z, -1, 1)), 0, Mathf.Atan2(-axis.x, axis.y)) * Mathf.Rad2Deg };
        }

        /// <summary>The rotation of a limit. A PhysBone turns around x first, then y, then z, which is not Unity's order.</summary>
        static Quaternion LimitTurn(Vector3 degrees) =>
            Quaternion.AngleAxis(degrees.z, Vector3.forward) * Quaternion.AngleAxis(degrees.y, Vector3.up) * Quaternion.AngleAxis(degrees.x, Vector3.right);

        /// <summary>The pendant around a point it turns on, next to the body.</summary>
        sealed class SwingSpace
        {
            internal readonly Vector3 Pivot, Hang;
            internal readonly float Length, Floor;
            readonly Vector3 outward;
            Vector3 aside;
            readonly Vector3[] points;
            readonly BodyVolume body;

            /// <summary>Without a direction, the pendant hangs along its middle.</summary>
            internal SwingSpace(NecklaceFitter fitter, CordFitPreview fit, Vector3 pivot, Vector3? direction = null)
            {
                const float slack = .5f;
                Pivot = pivot;
                var all = fit.Pendant.Vertices;
                points = Enumerable.Range(0, all.Count).Where(i => i % Mathf.Max(1, all.Count / 600) == 0).Select(i => all[i] - pivot).ToArray();
                Hang = direction ?? points.Aggregate(Vector3.zero, (sum, point) => sum + point).normalized;
                if (Hang == Vector3.zero && direction == null) Hang = Vector3.down;
                Length = points.Max(point => point.magnitude);
                outward = Vector3.ProjectOnPlane(fit.Forward, Hang).normalized;
                if (outward == Vector3.zero) outward = Vector3.ProjectOnPlane(Vector3.up, Hang).normalized;
                aside = Vector3.Cross(Hang, outward);
                if (Vector3.Dot(Lean(10), outward) < 0) aside = -aside;
                body = fitter.BodyFor(fitter.CaptureFittingSurface())?.PendantVolume;
                Floor = body == null ? float.NegativeInfinity : Mathf.Min(Gap(Quaternion.identity, float.NegativeInfinity), fitter.RequestedPendantClearanceMm) - slack;
            }

            Vector3 Lean(float degrees) => Quaternion.AngleAxis(degrees, aside) * Hang;

            // Stops looking once the gap is too small.
            float Gap(Quaternion turn, float enough)
            {
                float gap = float.PositiveInfinity;
                foreach (var point in points)
                {
                    gap = Mathf.Min(gap, body.Distance(Pivot + turn * point) * 1000);
                    if (gap < enough) break;
                }
                return gap;
            }

            /// <summary>The smallest distance from the body, in millimeters, anywhere along the edge of this limit.</summary>
            internal float ConeGap(Vector3 axis, float degrees, float enough = float.NegativeInfinity)
            {
                if (body == null) return float.PositiveInfinity;
                var side = Vector3.Cross(axis, Mathf.Abs(Vector3.Dot(axis, aside)) < .9f ? aside : outward).normalized;
                var edge = Quaternion.AngleAxis(degrees, side) * axis;
                float gap = float.PositiveInfinity;
                for (int i = 0; i < 24 && gap >= enough; i++)
                    gap = Mathf.Min(gap, Gap(Quaternion.FromToRotation(Hang, Quaternion.AngleAxis(i * 15, axis) * edge), enough));
                return gap;
            }

            internal float HingeGap(Vector3 axis, float degrees) => body == null ? float.PositiveInfinity
                : Mathf.Min(Gap(Quaternion.AngleAxis(degrees, axis), float.NegativeInfinity), Gap(Quaternion.AngleAxis(-degrees, axis), float.NegativeInfinity));

            /// <summary>The widest limit up to the wanted angle that keeps the pendant off the body. It leans away from the body.</summary>
            internal SwingRoom Widest(float wanted)
            {
                const float least = 3;
                bool Clear(float degrees, float lean) => ConeGap(Lean(lean), degrees, Floor) >= Floor;
                // Without a body to measure, lean the whole limit away from it.
                if (body == null) return new SwingRoom(Pivot, Hang, Lean(wanted), wanted);
                for (float degrees = wanted; degrees > least; degrees *= .85f)
                {
                    if (!Clear(degrees, degrees)) continue;
                    // Lean no more than needed, so that the pendant can also swing back a little.
                    float low = 0, high = degrees;
                    for (int i = 0; i < 5; i++)
                        if (Clear(degrees, (low + high) / 2)) high = (low + high) / 2;
                        else low = (low + high) / 2;
                    return new SwingRoom(Pivot, Hang, Lean(high), degrees);
                }
                return new SwingRoom(Pivot, Hang, Lean(least), least);
            }
        }
    }
}
