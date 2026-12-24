using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>How the user wants the necklace to move.</summary>
    [Serializable]
    public sealed class SwingSettings
    {
        public bool on;
        /// <summary>From heavy at 0, which moves little and settles quickly, to light at 1.</summary>
        public float lightness = .5f;
        public bool ownDegrees, ownBounce, ownGravity;
        public float degrees, bounce, gravity;
        public bool touch = true, grab = true;
        /// <summary>What to do with PhysBones that the necklace came with.</summary>
        public OwnSwing own;

        public float Degrees => ownDegrees ? degrees : own == OwnSwing.FixLimits ? 45 : Mathf.Lerp(12, 50, lightness);
        public float Bounce => ownBounce ? bounce : Mathf.Lerp(.15f, .8f, lightness);
        public float Gravity => ownGravity ? gravity : .8f;
        internal float Pull => Mathf.Lerp(.45f, .12f, lightness);
        internal float Immobile => Mathf.Lerp(.5f, 0, lightness);

        internal SwingSettings Copy() => (SwingSettings)MemberwiseClone();
    }

    /// <summary>The movement that was worked out for one fit. Everything is measured inside the necklace.</summary>
    [Serializable]
    internal sealed class SavedSwing
    {
        [SerializeField] internal SwingSettings settings = new();
        /// <summary>The pendant's own object when that already turns around the right point, or null for an added bone.</summary>
        [SerializeField] internal string node;
        [SerializeField] internal SavedBreath.Carrier[] carriers = Array.Empty<SavedBreath.Carrier>();
        [SerializeField] internal Vector3 pivot, end, axis;
        [SerializeField] internal float degrees, radius;
        // What the necklace came with, to bring it back.
        [SerializeField] internal SwingAdvice advice;
        [SerializeField] internal NecklaceFitter.RemovedBone[] removed = Array.Empty<NecklaceFitter.RemovedBone>();
        [SerializeField] internal NecklaceFitter.SavedLimits before, after;
        /// <summary>What the added PhysBone looked like, to notice later edits.</summary>
        [SerializeField] internal string written;

        /// <summary>Only the limits of the necklace's own PhysBone were changed.</summary>
        internal bool OnlyLimits => !string.IsNullOrEmpty(before.nodeId);
    }

    public sealed partial class NecklaceFitter
    {
        internal const string SwingBone = "Pendant Swing";
        const string SwingSuffix = " (swinging)";
        static readonly Type PhysBone = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone")).FirstOrDefault(type => type != null);

        /// <summary>The VRChat SDK is in this project.</summary>
        public static bool HasPhysBones => PhysBone != null;

        [SerializeField] SwingSettings swing = new();

        /// <summary>What the next fit moves like. Change it with <see cref="ApplySwing"/>.</summary>
        public SwingSettings Swing => swing.Copy();

        /// <summary>The added movement that the necklace in the scene has, or null.</summary>
        internal SavedSwing WornSwing => BakedVersion?.swing is { settings: { on: true } } worn && SwingDriver(worn) ? worn : null;

        /// <summary>The necklace in the scene has movement that this tool added.</summary>
        public bool Swings => WornSwing != null;

        [field: NonSerialized] public string SwingError { get; private set; }

        /// <summary>Why the pendant cannot get movement, or null when it can.</summary>
        public string SwingProblem
        {
            get
            {
                if (!HasPhysBones) return "Movement needs the VRChat Avatars SDK.";
                if (BakedVersion == null) return "Apply the fit first.";
                if (!pieces.Any(piece => piece.Role == PieceRole.Pendant)) return "This necklace has no pendant that could swing.";
                if (FollowsOtherBones) return "The cord follows bones of the avatar, so it already moves with them.";
                return null;
            }
        }

        // Something else can have the same name.
        bool IsSwingBone(Transform node) => node.name == SwingBone && node.parent == necklace.transform &&
            (BakedVersion?.swing is { carriers: { Length: > 0 } } || necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(copy => IsBreathCopy(copy) && copy.bones.Contains(node)));

        bool AddedByUs(Transform node)
        {
            if (IsSwingBone(node)) return true;
            // Without its mesh, nothing says which fit the necklace has.
            var worn = SharedMesh(cord) ? BakedVersion is FitVersion version ? new[] { version } : Array.Empty<FitVersion>() : FitVersions;
            return worn.Any(fit => !string.IsNullOrEmpty(fit.swing?.node) && NecklaceHistory.Same(fit.swing.node, NecklaceHistory.Id(node)));
        }

        Component SwingDriver(SavedSwing saved)
        {
            if (saved.OnlyLimits)
                return HasPhysBones && NecklaceHistory.Resolve<Transform>(saved.before.nodeId) is Transform own && own && own.IsChildOf(necklace.transform)
                    ? own.GetComponents(PhysBone).ElementAtOrDefault(saved.before.index) : null;
            var node = string.IsNullOrEmpty(saved.node) ? necklace.transform.Find(SwingBone) : NecklaceHistory.Resolve<Transform>(saved.node);
            return node && HasPhysBones && node.IsChildOf(necklace.transform) ? node.GetComponent(PhysBone) : null;
        }

        /// <summary>Give the necklace in the scene the chosen movement, or take it away again. This is one step to undo.</summary>
        public bool ApplySwing(SwingSettings settings)
        {
            SwingError = settings.on ? SwingProblem : null;
            if (SwingError != null || BakedVersion is not FitVersion version) return false;
            CordFitPreview fit = null;
            SwingAdvice advice = null;
            if (settings.on)
            {
                fit = PathConfirmed ? PreviewEditedFit() : null;
                if (fit?.Pendant == null || !Wears(fit)) SwingError = "Apply the fit again first. The necklace or the avatar changed.";
                if (SwingError != null) return false;
                // Look at the necklace's own PhysBones before they change.
                advice = AdviseSwing(fit);
            }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            var previous = swing;
            Undo.RegisterCompleteObjectUndo(this, "Set up swing");
            try
            {
                swing = settings.Copy();
                TakeOffBreath("Set up swing");
                var next = swing.on ? WorkOutSwing(fit, version.swing, advice) : null;
                WearBreath(version.breath);
                WearSwing(next);
                // The saved swing knows how to bring the necklace's own PhysBones back, so Undo has to change it together with
                // the scene. Any other Undo call would close this record, so nothing may come between.
                Undo.RecordObject(SelectedHistory, "Set up swing");
                version.swing = next;
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                SaveSwing();
                return true;
            }
            catch (Exception error)
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                swing = previous;
                SwingError = "Cannot set up the swing. " + error.Message;
                return false;
            }
            finally { Undo.IncrementCurrentGroup(); }
        }

        void SaveSwing()
        {
            if (SelectedHistory is not NecklaceHistory saved || !saved) return;
            EditorUtility.SetDirty(saved);
            AssetDatabase.SaveAssetIfDirty(saved);
        }

        // Working it out ------------------------------------------------------

        /// <summary>How far the pendant of this fit can swing, before anything in the scene changes.</summary>
        internal readonly struct SwingRoom
        {
            /// <summary>World space. The axis is the middle of all directions the pendant can hang in.</summary>
            internal readonly Vector3 Pivot, Hang, Axis;
            internal readonly float Degrees;

            internal SwingRoom(Vector3 pivot, Vector3 hang, Vector3 axis, float degrees)
            {
                Pivot = pivot;
                Hang = hang;
                Axis = axis;
                Degrees = degrees;
            }
        }

        /// <summary>The necklace keeps its own PhysBone and only gets other limits.</summary>
        static bool KeepsOwn(SwingSettings settings, SwingAdvice advice) => settings.own == OwnSwing.FixLimits && advice is { canFixLimits: true };

        internal SwingRoom RoomToSwing(CordFitPreview fit, SwingSettings settings, SwingAdvice advice)
        {
            var bone = KeepsOwn(settings, advice) ? LimitedBone(fit) : null;
            var space = bone ? new SwingSpace(this, fit, RootOf(bone).position, DirectionOf(bone)) : new SwingSpace(this, fit, fit.Front);
            return space.Widest(settings.Degrees);
        }

        SavedSwing WorkOutSwing(CordFitPreview fit, SavedSwing before, SwingAdvice advice)
        {
            // Never replace PhysBones that the user wanted to keep.
            if (swing.own == OwnSwing.FixLimits && advice is { canFixLimits: false })
                throw new InvalidOperationException("The tool cannot fix how far the necklace's own PhysBones swing anymore. Look at them in the Swing step.");
            var room = RoomToSwing(fit, swing, advice);
            if (KeepsOwn(swing, advice) && LimitedBone(fit) is Component own && own)
            {
                var pendant = RootOf(own);
                return new SavedSwing
                {
                    settings = swing.Copy(), advice = advice, degrees = room.Degrees, before = ReadLimits(own),
                    after = ConeOf(pendant, pendant.InverseTransformDirection(room.Hang), room.Axis, room.Degrees)
                };
            }
            var points = fit.Pendant.Vertices;
            float length = points.Max(point => Vector3.Dot(point - room.Pivot, room.Hang));
            var middle = room.Pivot + room.Hang * (length / 2);
            float width = points.Max(point => Vector3.ProjectOnPlane(point - middle, room.Hang).magnitude);
            var root = necklace.transform;
            var saved = new SavedSwing
            {
                settings = swing.Copy(),
                advice = advice,
                pivot = root.InverseTransformPoint(room.Pivot),
                end = root.InverseTransformPoint(room.Pivot + room.Hang * length),
                axis = root.InverseTransformDirection(room.Axis),
                degrees = room.Degrees,
                radius = Mathf.Min(width, length / 2)
            };
            if (TurnsInPlace(fit, room.Pivot, length) is Transform node) saved.node = NecklaceHistory.Id(node);
            // The meshes only depend on the pivot, so another feel can use them again.
            else if (before != null && before.carriers.Length > 0 && before.carriers.All(carrier => carrier.mesh) && (before.pivot - saved.pivot).sqrMagnitude < 1e-12f)
                (saved.carriers, saved.pivot) = (before.carriers, before.pivot);
            else saved.carriers = SwingMeshes(saved);
            return saved;
        }

        /// <summary>The pendant's own object, if nothing else hangs from it and it turns around the place where the cord passes through.</summary>
        Transform TurnsInPlace(CordFitPreview fit, Vector3 pivot, float length)
        {
            if (fit.Pendant.Renderer == cord) return null;
            var node = fit.SwingPivot ? fit.SwingPivot : fit.Pendant.Renderer.transform;
            // A mesh with bones does not follow its own object.
            bool follows = pieces.Where(piece => piece.Role == PieceRole.Pendant).All(piece =>
                piece.Renderer.transform.IsChildOf(node) && (piece.Renderer is not SkinnedMeshRenderer skin || skin.sharedMesh.bindposeCount == 0));
            bool alone = pieces.All(piece => piece.Role == PieceRole.Pendant || !piece.Renderer.transform.IsChildOf(node));
            // Only one PhysBone can move an object, and the necklace's own has to come back later.
            return node != necklace.transform && follows && alone && !node.GetComponent(PhysBone) && Vector3.Distance(node.position, pivot) < length * .05f ? node : null;
        }

        SavedBreath.Carrier[] SwingMeshes(SavedSwing saved)
        {
            // The breathing copies are taken off now, but their meshes already hold the breath.
            var version = BakedVersion;
            string path = AssetDatabase.GetAssetPath(version.Mesh);
            var result = new List<SavedBreath.Carrier>();
            foreach (var group in pieces.Where(piece => piece.Role == PieceRole.Pendant).GroupBy(piece => piece.Renderer))
            {
                string id = NecklaceHistory.Id(group.Key);
                var worn = version.breath?.carriers.FirstOrDefault(carrier => carrier.rendererId == id).mesh;
                var mesh = HangFromBone(group.Key, worn ? worn : SharedMesh(group.Key), group.SelectMany(piece => piece.SourceIndices), SwingFrame(saved));
                mesh.name = group.Key.name + SwingSuffix;
                AssetDatabase.AddObjectToAsset(mesh, path);
                result.Add(new SavedBreath.Carrier { rendererId = id, mesh = mesh });
            }
            AssetDatabase.SaveAssetIfDirty(version.Mesh);
            return result.ToArray();
        }

        /// <summary>Where the added bone goes, in world space.</summary>
        Matrix4x4 SwingFrame(SavedSwing saved) => necklace.transform.localToWorldMatrix * Matrix4x4.Translate(saved.pivot);

        /// <summary>A copy of the mesh in which the given vertices follow one more bone and nothing else.</summary>
        static Mesh HangFromBone(Renderer renderer, Mesh source, IEnumerable<int> vertices, Matrix4x4 bone)
        {
            var mesh = Instantiate(source);
            var skin = renderer is SkinnedMeshRenderer skinned && source.bindposeCount > 0 ? CordSkin.Matrices(skinned, source) : null;
            var hanging = vertices.ToHashSet();
            var poses = skin == null ? new List<Matrix4x4> { Matrix4x4.identity } : source.bindposes.ToList();
            int added = poses.Count;
            poses.Add(bone.inverse * renderer.transform.localToWorldMatrix);

            var counts = new byte[source.vertexCount];
            var weights = new List<BoneWeight1>();
            using (var before = source.GetBonesPerVertex())
            using (var old = source.GetAllBoneWeights())
                for (int i = 0, first = 0; i < counts.Length; i++)
                {
                    int count = skin == null ? 0 : before[i];
                    if (hanging.Contains(i) || count == 0)
                    {
                        counts[i] = 1;
                        weights.Add(new BoneWeight1 { boneIndex = hanging.Contains(i) ? added : 0, weight = 1 });
                    }
                    else
                    {
                        counts[i] = (byte)count;
                        for (int k = 0; k < count; k++) weights.Add(old[first + k]);
                    }
                    first += count;
                }
            if (skin != null)
            {
                // These vertices no longer follow their old bones, so keep the shape those gave them.
                Vector3[] points = mesh.vertices, normals = mesh.normals;
                var tangents = mesh.tangents;
                foreach (int i in hanging)
                {
                    points[i] = skin[i].MultiplyPoint3x4(points[i]);
                    if (normals.Length > 0) normals[i] = skin[i].inverse.transpose.MultiplyVector(normals[i]).normalized;
                    if (tangents.Length == 0) continue;
                    var along = skin[i].MultiplyVector(tangents[i]).normalized;
                    tangents[i] = new Vector4(along.x, along.y, along.z, tangents[i].w);
                }
                mesh.vertices = points;
                mesh.normals = normals;
                mesh.tangents = tangents;
                TurnShapes(mesh, source, skin, hanging);
            }
            using var perVertex = new NativeArray<byte>(counts, Allocator.Temp);
            using var all = new NativeArray<BoneWeight1>(weights.ToArray(), Allocator.Temp);
            mesh.bindposes = poses.ToArray();
            mesh.SetBoneWeights(perVertex, all);
            mesh.RecalculateBounds();
            return mesh;
        }

        static bool HasBones(Renderer renderer) => renderer is SkinnedMeshRenderer { sharedMesh: { bindposeCount: > 0 } };

        static void TurnShapes(Mesh mesh, Mesh source, Matrix4x4[] skin, HashSet<int> vertices)
        {
            mesh.ClearBlendShapes();
            Vector3[] points = new Vector3[source.vertexCount], normals = new Vector3[source.vertexCount], tangents = new Vector3[source.vertexCount];
            for (int shape = 0; shape < source.blendShapeCount; shape++)
                for (int frame = 0; frame < source.GetBlendShapeFrameCount(shape); frame++)
                {
                    source.GetBlendShapeFrameVertices(shape, frame, points, normals, tangents);
                    foreach (int i in vertices)
                    {
                        points[i] = skin[i].MultiplyVector(points[i]);
                        normals[i] = skin[i].MultiplyVector(normals[i]);
                        tangents[i] = skin[i].MultiplyVector(tangents[i]);
                    }
                    mesh.AddBlendShapeFrame(source.GetBlendShapeName(shape), source.GetBlendShapeFrameWeight(shape, frame), points, normals, tangents);
                }
        }

        /// <summary>The pendant swinging in the Scene view, drawn by hidden copies. Nothing in the scene changes.</summary>
        internal sealed class SwingPreview : IDisposable
        {
            readonly CandidatePose pose = new();
            readonly List<Renderer> hidden = new();
            readonly List<Mesh> meshes = new();
            Transform bone;
            internal readonly SwingRoom Room;

            internal SwingPreview(NecklaceFitter fitter, SwingRoom room)
            {
                Room = room;
                try { Build(fitter, room); }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            void Build(NecklaceFitter fitter, SwingRoom room)
            {
                bone = EditorUtility.CreateGameObjectWithHideFlags("Swing preview", HideFlags.HideAndDontSave).transform;
                bone.position = room.Pivot;
                foreach (var group in fitter.pieces.Where(piece => piece.Role == PieceRole.Pendant).GroupBy(piece => piece.Renderer))
                {
                    var part = group.Key;
                    if (!Draws(part) || part.forceRenderingOff) continue;
                    var mesh = HangFromBone(part, SharedMesh(part), group.SelectMany(piece => piece.SourceIndices), bone.localToWorldMatrix);
                    mesh.hideFlags = HideFlags.HideAndDontSave;
                    meshes.Add(mesh);
                    var copy = (SkinnedMeshRenderer)pose.Show(part, SharedMesh(part), true);
                    copy.bones = (HasBones(part) ? copy.bones : new[] { copy.transform }).Append(bone).ToArray();
                    copy.sharedMesh = mesh;
                    Hide(part);
                    if (BreathCopyOf(part) is SkinnedMeshRenderer worn && worn) Hide(worn);
                }
                foreach (var root in pose.Roots) SceneVisibilityManager.instance.DisablePicking(root, true);

                void Hide(Renderer renderer)
                {
                    renderer.forceRenderingOff = true;
                    hidden.Add(renderer);
                }
            }

            internal bool Alive => bone && pose.Alive;

            /// <summary>From rest to the limit, once around it and back.</summary>
            internal void Show(float part)
            {
                if (!bone) return;
                var aside = Vector3.Cross(Room.Axis, Room.Hang);
                if (aside.sqrMagnitude < 1e-6f) aside = Vector3.Cross(Room.Axis, Mathf.Abs(Room.Axis.y) < .9f ? Vector3.up : Vector3.forward);
                // Start on the side where the pendant hangs, next to the body.
                var edge = Quaternion.AngleAxis(Room.Degrees, aside.normalized) * Room.Axis;
                var around = Quaternion.AngleAxis(360 * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.1f, .9f, part)), Room.Axis) * edge;
                float reach = Mathf.Min(1, Mathf.Min(part, 1 - part) * 10);
                bone.rotation = Quaternion.FromToRotation(Room.Hang, Vector3.Slerp(Room.Hang, around, reach));
            }

            public void Dispose()
            {
                foreach (var renderer in hidden) if (renderer) renderer.forceRenderingOff = false;
                hidden.Clear();
                pose.Dispose();
                if (bone) DestroyImmediate(bone.gameObject);
                foreach (var mesh in meshes) if (mesh) DestroyImmediate(mesh);
                meshes.Clear();
            }
        }

        // Putting it on --------------------------------------------------------

        void WearSwing(SavedSwing saved)
        {
            if (saved is not { settings: { on: true } } || !HasPhysBones) return;
            const string action = "Set up swing";
            if (saved.OnlyLimits)
            {
                if (SwingDriver(saved) is not Component own || !own) return;
                saved.before = ReadLimits(own);
                WriteLimits(own, saved.after);
                return;
            }
            var node = string.IsNullOrEmpty(saved.node) ? null : NecklaceHistory.Resolve<Transform>(saved.node);
            if (!node)
            {
                if (saved.carriers.Length == 0 || saved.carriers.Any(carrier => !carrier.mesh)) return;
                node = new GameObject(SwingBone) { layer = necklace.layer }.transform;
                node.SetParent(necklace.transform, false);
                node.localPosition = saved.pivot;
                Undo.RegisterCreatedObjectUndo(node.gameObject, action);
                foreach (var carrier in saved.carriers)
                {
                    var part = NecklaceHistory.Resolve<Renderer>(carrier.rendererId);
                    if (!part || !part.transform.IsChildOf(necklace.transform)) continue;
                    // One copy can both breathe and swing.
                    var copy = BreathCopyOf(part);
                    bool linked = copy;
                    if (!copy) copy = AddBreathCopy(part, SharedMesh(part), 0, SwingSuffix);
                    // Unity complains about a mesh that has more bones than its renderer.
                    copy.bones = (HasBones(part) ? copy.bones.Take(carrier.mesh.bindposeCount - 1) : new[] { copy.transform }).Append(node).ToArray();
                    copy.sharedMesh = carrier.mesh;
                    copy.localBounds = Grown(copy.localBounds, copy.rootBone ? copy.rootBone : copy.transform, Vector3.Distance(saved.pivot, saved.end) * 2000 * Mathf.Abs(necklace.transform.lossyScale.x));
                    if (part == cord && !linked) RelinkBreath(copy);
                }
            }
            RemoveOwn(saved);
            var bone = Undo.AddComponent(node.gameObject, PhysBone);
            SetPhysBone(bone, saved);
            saved.written = Describe(bone);
        }

        /// <summary>The settings of a PhysBone in short, without what only matters in the Inspector.</summary>
        static string Describe(Component bone)
        {
            var text = new System.Text.StringBuilder();
            using var values = new SerializedObject(bone);
            bool inside = true;
            for (var property = values.GetIterator(); property.Next(inside);)
            {
                inside = property.propertyType is SerializedPropertyType.Generic or SerializedPropertyType.Vector3;
                string path = property.propertyPath, value = property.propertyType switch
                {
                    SerializedPropertyType.Float => property.floatValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    SerializedPropertyType.Integer or SerializedPropertyType.Enum or SerializedPropertyType.ArraySize => property.intValue.ToString(),
                    SerializedPropertyType.Boolean => property.boolValue.ToString(),
                    SerializedPropertyType.String => property.stringValue,
                    SerializedPropertyType.ObjectReference => ((bool)property.objectReferenceValue).ToString(),
                    SerializedPropertyType.AnimationCurve => string.Join(" ", property.animationCurveValue.keys.Select(key => FormattableString.Invariant($"{key.time:R} {key.value:R} {key.inTangent:R} {key.outTangent:R}"))),
                    _ => null
                };
                if (value != null && (path == "m_Enabled" || !path.StartsWith("m_") && !path.StartsWith("foldout") && !path.EndsWith("Opacity") && path is not ("version" or "showGizmos")))
                    text.Append(path).Append('=').Append(value).Append('\n');
            }
            return Hash128.Compute(text.ToString()).ToString();
        }

        /// <summary>The user changed the PhysBone after the tool set it up.</summary>
        bool SwingWasEdited => WornSwing is SavedSwing worn && SwingDriver(worn) is Component bone && bone &&
            (worn.OnlyLimits ? !ReadLimits(bone).Same(worn.after) : !string.IsNullOrEmpty(worn.written) && Describe(bone) != worn.written);

        // The breath moves the cord that is drawn.
        void RelinkBreath(SkinnedMeshRenderer copy)
        {
            if (BakedVersion?.breath is not { cordShapes: > 0 } breath) return;
            RemoveBreathLinks();
            LinkBreath(breath, necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(IsBreathCopy).Append(copy).Distinct().ToList());
        }

        void SetPhysBone(Component bone, SavedSwing saved)
        {
            var root = necklace.transform;
            var node = bone.transform;
            var end = node.InverseTransformPoint(root.TransformPoint(saved.end));
            var limits = ConeOf(node, end, root.TransformDirection(saved.axis), saved.degrees);
            var settings = saved.settings;
            using var values = new SerializedObject(bone);
            void Set(string name, float value) => values.FindProperty(name).floatValue = value;
            void Choose(string name, int value) => values.FindProperty(name).intValue = value;
            values.FindProperty("endpointPosition").vector3Value = end;
            values.FindProperty("limitRotation").vector3Value = limits.turn;
            Choose("limitType", limits.type);
            Set("maxAngleX", limits.x);
            Set("maxAngleZ", limits.z);
            Set("pull", settings.Pull);
            Set("spring", settings.Bounce);
            Set("gravity", settings.Gravity);
            // Standing upright, the pendant hangs exactly as it was fitted.
            Set("gravityFalloff", 1);
            Set("immobile", settings.Immobile);
            float scale = Mathf.Max(1e-6f, Mathf.Abs(node.lossyScale.x));
            Set("radius", saved.radius / scale);
            Choose("allowCollision", settings.touch ? 1 : 0);
            Choose("allowGrabbing", settings.grab ? 1 : 0);
            Choose("allowPosing", 0);
            // Only this object turns. Whatever is inside it comes along.
            var ignored = values.FindProperty("ignoreTransforms");
            ignored.arraySize = node.childCount;
            for (int i = 0; i < node.childCount; i++) ignored.GetArrayElementAtIndex(i).objectReferenceValue = node.GetChild(i);
            values.ApplyModifiedPropertiesWithoutUndo();
        }

        void TakeOffSwing(bool restore)
        {
            var worn = HasPhysBones ? WornSwing : null;
            if (worn is { OnlyLimits: true })
            {
                WriteLimits(SwingDriver(worn), worn.before);
                return;
            }
            var added = HasPhysBones ? necklace.GetComponentsInChildren(PhysBone, true).Where(bone => AddedByUs(bone.transform)).ToArray() : Array.Empty<Component>();
            foreach (var node in necklace.transform.Cast<Transform>().Where(IsSwingBone).ToArray()) Undo.DestroyObjectImmediate(node.gameObject);
            foreach (var bone in added) if (bone) Undo.DestroyObjectImmediate(bone);
            if (!HasPhysBones) return;
            if (worn != null) BringBackOwn(worn.removed);
            // The added objects or the fitted mesh can be gone, and what they replaced still has to come back.
            if (restore) BringBackOwn(FitVersions.Reverse().Where(version => version.swing != null).SelectMany(version => version.swing.removed));
        }
    }
}
