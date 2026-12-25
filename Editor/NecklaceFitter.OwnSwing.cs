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

        const string Several = "Several bones move together, so the tool cannot check them. Watch them in Play mode to see if you like it.";

        /// <summary>The necklace came with PhysBones.</summary>
        internal bool HasOwnSwing => OwnPhysBones().Any();

        /// <summary>What to do with the necklace's own PhysBones, or null when it has none.</summary>
        internal SwingAdvice AdviseSwing(CordFitPreview fit)
        {
            if (BakedVersion?.swing is { advice: { reason: { Length: > 0 } } known } worn && WornSwing == worn) return known;
            var own = OwnPhysBones().ToArray();
            if (own.Length == 0 || fit == null) return null;
            static SwingAdvice Say(OwnSwing suggested, string reason, bool limits = false) => new() { suggested = suggested, reason = reason, canFixLimits = limits };

            if (own.Any(MovesCord) && CordFollowsWrongBones()) return Say(OwnSwing.Replace, "Some spots of the cord follow the wrong bone, so the cord would tear.");
            if (fit.Pendant == null)
                return own.Any(bone => ReadLimits(bone).type == NoLimit) ? Say(OwnSwing.Replace, "Nothing stops the cord before it goes into the body.") : Say(OwnSwing.Keep, Several);
            var renderer = fit.Pendant.Renderer;
            var drivers = own.Where(bone => Carries(RootOf(bone), renderer, PieceRole.Pendant)).ToArray();
            if (drivers.Length == 0)
                return BonesOf(renderer, PieceRole.Pendant).Any(bone => own.Any(item => bone.IsChildOf(RootOf(item))))
                    ? Say(OwnSwing.Replace, "Part of the pendant follows another bone, so the pendant would bend.")
                    : Say(OwnSwing.Replace, "Its PhysBones do not move the pendant.");
            var driver = drivers.OrderByDescending(bone => Depth(RootOf(bone))).First();
            using var pose = PoseIn(fit);
            var node = pose.Copy(RootOf(driver));
            var space = new SwingSpace(this, fit, BodyFor(CaptureFittingSurface()), node.position, DirectionOf(driver, pose));
            float away = Vector3.Distance(node.position, fit.Front);
            var limits = ReadLimits(driver).AtStart();
            if (LimitedBone(fit) != driver)
                return limits.type == NoLimit ? Say(OwnSwing.Replace, "Nothing stops the pendant before it goes into the body.")
                    : Say(OwnSwing.Keep, Several);
            if (away > Mathf.Max(.002f, space.Length * .1f))
                return Say(OwnSwing.Replace, $"The pendant would turn around a point {away * 1000:0} mm away from the cord.");
            if (limits.type == NoLimit) return Say(OwnSwing.FixLimits, "Nothing stops the pendant before it goes into the body.", true);
            var frame = node.rotation * Quaternion.FromToRotation(Vector3.up, node.InverseTransformDirection(space.Hang)) * LimitTurn(limits.turn);
            float deep = -(limits.type == Hinge ? space.HingeSpare(frame * Vector3.forward, limits.x) : space.ConeSpare(frame * Vector3.up, limits.x));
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
        static Vector3 DirectionOf(Component bone, CandidatePose pose = null)
        {
            using var values = new SerializedObject(bone);
            var ignored = values.FindProperty("ignoreTransforms");
            var skipped = Enumerable.Range(0, ignored.arraySize).Select(i => ignored.GetArrayElementAtIndex(i).objectReferenceValue).ToHashSet();
            var end = values.FindProperty("endpointPosition").vector3Value;
            Transform At(Transform item) => pose == null ? item : pose.Copy(item);
            var node = RootOf(bone);
            Transform[] Next(Transform from) => from.Cast<Transform>().Where(child => !skipped.Contains(child) && !(child.TryGetComponent(out Renderer shown) && IsBreathCopy(shown))).ToArray();
            var next = Next(node);
            if (next.Length > 1) return Vector3.zero;
            if (next.Length == 0) return end == Vector3.zero ? Vector3.zero : At(node).TransformVector(end).normalized;
            // With an endpoint the last bone of a chain swings too.
            return end != Vector3.zero || Next(next[0]).Length > 0 ? Vector3.zero : (At(next[0]).position - At(node).position).normalized;
        }

        /// <summary>The pendant's own PhysBone, when it is the only thing between the pendant and the cord.</summary>
        Component LimitedBone(CordFitPreview fit) => fit.Pendant == null ? null : OwnPhysBones()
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
                SceneEdit.Destroy(bone);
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
                if (!bone) bone = SceneEdit.Add(node.gameObject, PhysBone);
                SceneEdit.Record(bone, "Bring back PhysBone");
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
            SceneEdit.Record(bone, "Set up swing");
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
    }
}
