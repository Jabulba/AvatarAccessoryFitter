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
        public bool ownDegrees, ownCordDegrees, ownBounce, ownGravity;
        public float degrees, cordDegrees, bounce, gravity;
        public bool touch = true, grab = true;
        /// <summary>What to do with PhysBones that the necklace came with.</summary>
        public OwnSwing own;

        /// <summary>Half as far as the front of the cord can lift off the chest, because its limit leans away from there.</summary>
        public float CordDegrees => ownCordDegrees ? cordDegrees : Mathf.Lerp(2, 8, lightness);
        public float Degrees => ownDegrees ? degrees : own == OwnSwing.FixLimits ? 45 : Mathf.Lerp(12, 50, lightness);
        public float Bounce => ownBounce ? bounce : Mathf.Lerp(.15f, .8f, lightness);
        public float Gravity => ownGravity ? gravity : .8f;
        internal float Pull => Mathf.Lerp(.45f, .12f, lightness);
        internal float Immobile => Mathf.Lerp(.5f, 0, lightness);

        internal SwingSettings Copy() => (SwingSettings)MemberwiseClone();
    }

    /// <summary>One bone that swings: from the pivot to the end, within a cone around the axis.</summary>
    [Serializable]
    internal struct SavedJoint
    {
        [SerializeField] internal Vector3 pivot, end, axis;
        [SerializeField] internal float degrees, radius;

        internal bool Moves => degrees > 0;
        internal bool SamePlace(SavedJoint other) => Moves == other.Moves && (pivot - other.pivot).sqrMagnitude < 1e-12f;
    }

    /// <summary>The movement that was worked out for one fit. Everything is measured inside the necklace.</summary>
    [Serializable]
    internal sealed class SavedSwing
    {
        [SerializeField] internal SwingSettings settings = new();
        /// <summary>The pendant's own object when that already turns around the right point, or null for an added bone.</summary>
        [SerializeField] internal string node;
        [SerializeField] internal SavedBreath.Carrier[] carriers = Array.Empty<SavedBreath.Carrier>();
        [SerializeField] internal SavedJoint cord, pendant;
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
        /// <summary>A pendant that hangs in the air can always move a little.</summary>
        internal const float LeastPendantDegrees = 3;
        internal const string SwingBone = "Pendant Swing", CordBone = "Cord Swing";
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
        public bool Swings => WornSwing != null || BakedVersion == null && Planned?.choices.swing is { settings: { on: true } };

        [field: NonSerialized] public string SwingError { get; private set; }

        /// <summary>Why the necklace cannot get movement, or null when it can.</summary>
        public string SwingProblem
        {
            get
            {
                if (!HasPhysBones) return "Movement needs the VRChat Avatars SDK.";
                if (CurrentFit == null) return "Apply the fit first.";
                if (FollowsOtherBones) return "The cord follows bones of the avatar, so it already moves with them.";
                return null;
            }
        }

        // Something else can have the same name.
        bool IsSwingBone(Transform node) => node.name is CordBone or SwingBone && node.parent && (node.parent == necklace.transform
            ? BakedVersion?.swing is { carriers: { Length: > 0 } } || necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(copy => IsBreathCopy(copy) && copy.bones.Contains(node))
            : node.name == SwingBone && node.parent.name == CordBone && IsSwingBone(node.parent));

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
            var root = necklace.transform;
            var node = string.IsNullOrEmpty(saved.node) ? root.Find(CordBone) is Transform moving && moving ? moving : root.Find(SwingBone) : NecklaceHistory.Resolve<Transform>(saved.node);
            return node && HasPhysBones && node.IsChildOf(necklace.transform) ? node.GetComponent(PhysBone) : null;
        }

        /// <summary>Give the necklace in the scene the chosen movement, or take it away again. This is one step to undo.</summary>
        public bool ApplySwing(SwingSettings settings)
        {
            SwingError = settings.on ? SwingProblem : null;
            if (SwingError != null) return false;
            if (BakedVersion == null && Planned != null) return RememberSwing(settings);
            if (BakedVersion is not FitVersion version) return false;
            CordFitPreview fit = null;
            SwingAdvice advice = null;
            if (settings.on)
            {
                fit = PathConfirmed ? PreviewEditedFit() : null;
                if (fit == null || !Wears(fit)) SwingError = "Apply the fit again first. The necklace or the avatar changed.";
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
            // A copy of the necklace has to find its own bones.
            saved.RememberRoutes(cord.transform);
            if (!AssetDatabase.Contains(saved)) return;
            EditorUtility.SetDirty(saved);
            AssetDatabase.SaveAssetIfDirty(saved);
        }

        // Working it out ------------------------------------------------------

        /// <summary>How far one part of this fit can swing, before anything in the scene changes.</summary>
        internal readonly struct SwingRoom
        {
            /// <summary>World space. The axis is the middle of all directions the part can hang in.</summary>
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

        /// <summary>Everything that swings in one fit.</summary>
        internal sealed class SwingPlan
        {
            internal SwingRoom? Cord, Pendant;
            /// <summary>How much each vertex of the cord's mesh moves with the front of the cord.</summary>
            internal Dictionary<int, float> Shares = new();
            /// <summary>Why the cord stays still, or null when it moves.</summary>
            internal string CordProblem;
        }

        internal SwingPlan PlanSwing(CordFitPreview fit, SwingSettings settings, SwingAdvice advice) => new SwingMeasure(this, fit, settings, advice).Plan(settings);

        /// <summary>What does not depend on how far a part should swing. Keep it while a slider moves, because looking at the avatar takes long.</summary>
        internal sealed class SwingMeasure
        {
            readonly NecklaceFitter fitter;
            readonly CordFitPreview fit;
            readonly BodyCache body;
            readonly bool keepsOwn, onlyLimits;
            readonly SwingSpace pendant;
            // Only measured when the cord may move.
            SwingSpace cord;
            string cordProblem;
            readonly Dictionary<int, float> shares = new();

            internal SwingMeasure(NecklaceFitter fitter, CordFitPreview fit, SwingSettings settings, SwingAdvice advice)
            {
                (this.fitter, this.fit) = (fitter, fit);
                body = fitter.BodyFor(fitter.CaptureFittingSurface());
                keepsOwn = KeepsOwn(settings, advice);
                if (keepsOwn && fitter.LimitedBone(fit) is Component bone && bone)
                {
                    onlyLimits = true;
                    using var pose = fitter.PoseIn(fit);
                    pendant = new SwingSpace(fitter, fit, body, pose.Copy(RootOf(bone)).position, DirectionOf(bone, pose));
                }
                else if (fit.Pendant != null) pendant = new SwingSpace(fitter, fit, body, fit.Front);
            }

            internal bool Fits(CordFitPreview other, SwingSettings settings, SwingAdvice advice) => fit == other && keepsOwn == KeepsOwn(settings, advice);

            internal SwingPlan Plan(SwingSettings settings)
            {
                var plan = new SwingPlan { Pendant = pendant?.Widest(settings.Degrees, LeastPendantDegrees), Shares = shares };
                if (onlyLimits) return plan;
                if (settings.CordDegrees <= 0)
                {
                    plan.CordProblem = "its amount is 0";
                    return plan;
                }
                MeasureCord();
                plan.CordProblem = cordProblem;
                if (cordProblem != null) return plan;
                var room = cord.Widest(settings.CordDegrees, 0);
                if (room.Degrees > 0) plan.Cord = room;
                else plan.CordProblem = "it lies too close to the body";
                return plan;
            }

            void MeasureCord()
            {
                if (cord != null || cordProblem != null) return;
                var sections = FrontShares(fit);
                if (fitter.HangsOnTheCord(fit, sections))
                {
                    cordProblem = "something else hangs on it";
                    return;
                }
                cord = new SwingSpace(fitter, fit, body, sections);
                var path = fit.Path;
                for (int i = 0; i < fit.Vertices.Count; i++)
                {
                    int near = 0;
                    for (int k = 1; k < path.Count; k++)
                        if ((path[k] - fit.Vertices[i]).sqrMagnitude < (path[near] - fit.Vertices[i]).sqrMagnitude) near = k;
                    shares[fit.SourceIndices[i]] = sections[near];
                }
            }
        }

        /// <summary>For each section of the cord, how much it moves: all of it at the front, and nothing where it rests on the shoulders.</summary>
        static float[] FrontShares(CordFitPreview fit)
        {
            int count = fit.Path.Count, front = fit.LandmarkSection(CordLandmark.Front);
            var shares = new float[count];
            foreach (int shoulder in new[] { fit.LandmarkSection(CordLandmark.LeftShoulder), fit.LandmarkSection(CordLandmark.RightShoulder) })
            {
                int step = (shoulder - front + count) % count <= count / 2 ? 1 : -1;
                var run = new List<int> { front };
                while (run[^1] != shoulder) run.Add((run[^1] + step + count) % count);
                var along = new float[run.Count];
                for (int i = 1; i < run.Count; i++) along[i] = along[i - 1] + Vector3.Distance(fit.Path[run[i - 1]], fit.Path[run[i]]);
                for (int i = 0; i < run.Count; i++) shares[run[i]] = Mathf.SmoothStep(0, 1, Mathf.Clamp01((1 - along[i] / Mathf.Max(1e-6f, along[^1])) / .6f));
            }
            return shares;
        }

        // A charm that the tool leaves alone would stay behind in the air.
        bool HangsOnTheCord(CordFitPreview fit, float[] shares)
        {
            float loop = Vector3.Distance(fit.Front, fit.Path[fit.LandmarkSection(CordLandmark.Back)]);
            return pieces.Any(piece =>
            {
                if (piece.Role is not (PieceRole.Ignore or PieceRole.Unknown) || !Draws(piece.Renderer)) return false;
                var center = piece.Renderer.transform.TransformPoint(piece.Bounds.center);
                int near = Enumerable.Range(0, fit.Path.Count).OrderBy(i => (fit.Path[i] - center).sqrMagnitude).First();
                return shares[near] > .05f && Vector3.Distance(fit.Path[near], center) < loop * .3f;
            });
        }

        SwingPlan PlanUsableSwing(CordFitPreview fit, SwingSettings settings, SwingAdvice advice)
        {
            // Never replace PhysBones that the user wanted to keep.
            if (settings.own == OwnSwing.FixLimits && advice is { canFixLimits: false })
                throw new InvalidOperationException("The tool cannot fix how far the necklace's own PhysBones swing anymore. Look at them in the Swing step.");
            var plan = PlanSwing(fit, settings, advice);
            if (plan.Cord == null && plan.Pendant == null) throw new InvalidOperationException($"The cord cannot move, because {plan.CordProblem}.");
            return plan;
        }

        SavedSwing WorkOutSwing(CordFitPreview fit, SavedSwing before, SwingAdvice advice)
        {
            var plan = PlanUsableSwing(fit, swing, advice);
            if (KeepsOwn(swing, advice) && LimitedBone(fit) is Component own && own)
            {
                var room = plan.Pendant.Value;
                var pendant = RootOf(own);
                return new SavedSwing
                {
                    settings = swing.Copy(), advice = advice, pendant = new SavedJoint { degrees = room.Degrees }, before = ReadLimits(own),
                    after = ConeOf(pendant, pendant.InverseTransformDirection(room.Hang), room.Axis, room.Degrees)
                };
            }
            var root = necklace.transform;
            SavedJoint Joint(SwingRoom? found, float length, float radius) => found is not SwingRoom room ? default : new SavedJoint
            {
                pivot = root.InverseTransformPoint(room.Pivot),
                end = root.InverseTransformPoint(room.Pivot + room.Hang * length),
                axis = root.InverseTransformDirection(room.Axis),
                degrees = room.Degrees,
                radius = radius
            };
            var saved = new SavedSwing { settings = swing.Copy(), advice = advice };
            if (plan.Cord is SwingRoom front) saved.cord = Joint(front, Vector3.Distance(front.Pivot, fit.Front), 0);
            float reach = 0;
            if (plan.Pendant is SwingRoom hanging)
            {
                var points = fit.Pendant.Vertices;
                reach = points.Max(point => Vector3.Dot(point - hanging.Pivot, hanging.Hang));
                var middle = hanging.Pivot + hanging.Hang * (reach / 2);
                float width = points.Max(point => Vector3.ProjectOnPlane(point - middle, hanging.Hang).magnitude);
                saved.pendant = Joint(hanging, reach, Mathf.Min(width, reach / 2));
            }
            if (!saved.cord.Moves && TurnsInPlace(fit, fit.Front, reach) is Transform node) saved.node = NecklaceHistory.Id(node);
            // The meshes only depend on the pivots, so another feel can use them again.
            else if (before != null && before.carriers.Length > 0 && before.carriers.All(carrier => carrier.mesh) &&
                before.cord.SamePlace(saved.cord) && before.pendant.SamePlace(saved.pendant)) saved.carriers = before.carriers;
            else saved.carriers = SwingMeshes(saved, plan);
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

        /// <summary>The parts that swing. Each of them needs a mesh with the added bones.</summary>
        IEnumerable<Renderer> SwingingParts(SwingPlan plan) => pieces
            .Where(piece => piece.Role == PieceRole.Pendant && plan.Pendant != null || piece.Renderer == cord && plan.Cord != null)
            .Select(piece => piece.Renderer).Distinct();

        SavedBreath.Carrier[] SwingMeshes(SavedSwing saved, SwingPlan plan)
        {
            // The breathing copies are taken off now, but their meshes already hold the breath.
            var version = BakedVersion;
            string path = AssetDatabase.GetAssetPath(version.Mesh);
            var result = new List<SavedBreath.Carrier>();
            var root = necklace.transform.localToWorldMatrix;
            foreach (var part in SwingingParts(plan).ToArray())
            {
                string id = NecklaceHistory.Id(part);
                var worn = version.breath?.carriers.FirstOrDefault(carrier => carrier.rendererId == id).mesh;
                var mesh = SwingMesh(part, part, worn ? worn : SharedMesh(part), plan, root * Matrix4x4.Translate(saved.cord.pivot), root * Matrix4x4.Translate(saved.pendant.pivot));
                mesh.name = part.name + SwingSuffix;
                AssetDatabase.AddObjectToAsset(mesh, path);
                result.Add(new SavedBreath.Carrier { rendererId = id, mesh = mesh });
            }
            AssetDatabase.SaveAssetIfDirty(version.Mesh);
            return result.ToArray();
        }

        /// <summary>
        /// A copy of the mesh that hangs from the added bones. Its first bone is the renderer itself and stays still.
        /// Then come the old bones if a detail still needs them, and then the ones for the cord and the pendant.
        /// <paramref name="posed"/> is the renderer or a copy of it that has the fit.
        /// </summary>
        Mesh SwingMesh(Renderer renderer, Renderer posed, Mesh source, SwingPlan plan, Matrix4x4 cordFrame, Matrix4x4 pendantFrame)
        {
            var mesh = Instantiate(source);
            var skinned = posed is SkinnedMeshRenderer found && source.bindposeCount > 0 ? found : null;
            var toWorld = posed.transform.localToWorldMatrix;
            var mine = pieces.Where(piece => piece.Renderer == renderer).ToArray();
            HashSet<int> Of(params PieceRole[] roles) => mine.Where(piece => roles.Contains(piece.Role)).SelectMany(piece => piece.SourceIndices).ToHashSet();
            HashSet<int> pendant = Of(PieceRole.Pendant), known = Of(PieceRole.Pendant, PieceRole.Cord, PieceRole.Clasp);
            bool detail = skinned && known.Count < source.vertexCount;

            var poses = new List<Matrix4x4> { Matrix4x4.identity };
            if (detail) poses.AddRange(skinned.bones.Take(source.bindposeCount).Select(bone => bone ? bone.worldToLocalMatrix * toWorld : Matrix4x4.identity));
            int cordBone = poses.Count, pendantBone = cordBone + (plan.Cord != null ? 1 : 0);
            if (plan.Cord != null) poses.Add(cordFrame.inverse * toWorld);
            if (plan.Pendant != null) poses.Add(pendantFrame.inverse * toWorld);

            var counts = new byte[source.vertexCount];
            var weights = new List<BoneWeight1>();
            using (var before = source.GetBonesPerVertex())
            using (var old = source.GetAllBoneWeights())
                for (int i = 0, first = 0; i < counts.Length; i++)
                {
                    int start = weights.Count, count = skinned ? before[i] : 0;
                    void Add(int bone, float weight) => weights.Add(new BoneWeight1 { boneIndex = bone, weight = weight });
                    if (plan.Pendant != null && pendant.Contains(i)) Add(pendantBone, 1);
                    else if (detail && !known.Contains(i) && count > 0)
                        for (int k = 0; k < count; k++) Add(old[first + k].boneIndex + 1, old[first + k].weight);
                    else if (plan.Cord != null && plan.Shares.TryGetValue(i, out float share) && share > 0 && renderer == cord)
                    {
                        // Unity wants the strongest bone first.
                        if (share >= .5f) Add(cordBone, share);
                        if (share < 1) Add(0, 1 - share);
                        if (share < .5f) Add(cordBone, share);
                    }
                    else Add(0, 1);
                    counts[i] = (byte)(weights.Count - start);
                    first += count;
                }
            // These vertices no longer follow their old bones, so keep the shape those gave them.
            if (skinned) KeepPose(mesh, source, CordSkin.Matrices(skinned, source));
            using var perVertex = new NativeArray<byte>(counts, Allocator.Temp);
            using var all = new NativeArray<BoneWeight1>(weights.ToArray(), Allocator.Temp);
            mesh.bindposes = poses.ToArray();
            mesh.SetBoneWeights(perVertex, all);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Transform[] BonesFor(Renderer part, Mesh mesh, Transform copy, params Transform[] added)
        {
            added = added.Where(node => node).ToArray();
            var old = part is SkinnedMeshRenderer skin ? skin.bones.Take(mesh.bindposeCount - 1 - added.Length) : Enumerable.Empty<Transform>();
            return new[] { copy }.Concat(old).Concat(added).ToArray();
        }

        static bool HasBones(Renderer renderer) => renderer is SkinnedMeshRenderer { sharedMesh: { bindposeCount: > 0 } };

        static void KeepPose(Mesh mesh, Mesh source, Matrix4x4[] skin)
        {
            Vector3[] points = mesh.vertices, normals = mesh.normals;
            var tangents = mesh.tangents;
            for (int i = 0; i < points.Length; i++)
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
            mesh.ClearBlendShapes();
            Vector3[] moves = new Vector3[source.vertexCount], turns = new Vector3[source.vertexCount], alongs = new Vector3[source.vertexCount];
            for (int shape = 0; shape < source.blendShapeCount; shape++)
                for (int frame = 0; frame < source.GetBlendShapeFrameCount(shape); frame++)
                {
                    source.GetBlendShapeFrameVertices(shape, frame, moves, turns, alongs);
                    for (int i = 0; i < moves.Length; i++)
                    {
                        moves[i] = skin[i].MultiplyVector(moves[i]);
                        turns[i] = skin[i].MultiplyVector(turns[i]);
                        alongs[i] = skin[i].MultiplyVector(alongs[i]);
                    }
                    mesh.AddBlendShapeFrame(source.GetBlendShapeName(shape), source.GetBlendShapeFrameWeight(shape, frame), moves, turns, alongs);
                }
        }

        /// <summary>The necklace swinging in the Scene view, drawn by hidden copies. Nothing in the scene changes.</summary>
        internal sealed class SwingPreview : IDisposable
        {
            readonly CandidatePose pose = new();
            readonly List<Renderer> hidden = new();
            readonly List<Mesh> meshes = new();
            Transform cordBone, bone;
            internal SwingPlan Plan { get; private set; }

            internal SwingPreview(NecklaceFitter fitter, CordFitPreview fit, SwingPlan plan, PressedFur fur = null)
            {
                Plan = plan;
                try { Build(fitter, fit, plan, fur); }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            void Build(NecklaceFitter fitter, CordFitPreview fit, SwingPlan plan, PressedFur fur)
            {
                cordBone = Node(plan.Cord?.Pivot ?? Vector3.zero);
                bone = Node(plan.Pendant?.Pivot ?? Vector3.zero);
                bone.SetParent(cordBone, true);
                var swinging = fitter.SwingingParts(plan).ToHashSet();
                // The scene does not have a fit that waits for the upload, so show all of it here.
                Mesh cordMesh = null;
                if (fitter.BakedVersion == null)
                {
                    cordMesh = Keep(Instantiate(fitter.SourceMesh(fitter.cord)));
                    var placed = fitter.PlaceCord(fit);
                    fitter.ShapeCord(cordMesh, fit, placed);
                    fitter.PlaceParts(fit, pose.Copy);
                    fitter.Rebind(cordMesh, placed, pose.Copy);
                }
                foreach (var part in cordMesh ? RenderersOf(fitter.necklace).ToArray() : swinging.ToArray())
                {
                    if (!Draws(part) || part.forceRenderingOff) continue;
                    var shape = cordMesh && part == fitter.cord ? cordMesh : SharedMesh(part);
                    var shown = pose.Show(part, shape, swinging.Contains(part));
                    if (swinging.Contains(part))
                    {
                        var mesh = Keep(fitter.SwingMesh(part, shown, shape, plan, cordBone.localToWorldMatrix, bone.localToWorldMatrix));
                        var copy = (SkinnedMeshRenderer)shown;
                        // Details in the same mesh stay still here.
                        copy.bones = BonesFor(copy, mesh, copy.transform, plan.Cord != null ? cordBone : null, plan.Pendant != null ? bone : null);
                        copy.sharedMesh = mesh;
                    }
                    Hide(part);
                    if (BreathCopyOf(part) is SkinnedMeshRenderer worn && worn) Hide(worn);
                }
                foreach (var coat in fur?.Coats ?? new())
                {
                    if (!coat.Skin || coat.Skin.forceRenderingOff) continue;
                    Keep(pose.Show(coat).mesh);
                    Hide(coat.Skin);
                }
                foreach (var root in pose.Roots) SceneVisibilityManager.instance.DisablePicking(root, true);

                Mesh Keep(Mesh made)
                {
                    made.hideFlags = HideFlags.HideAndDontSave;
                    meshes.Add(made);
                    return made;
                }

                static Transform Node(Vector3 place)
                {
                    var node = EditorUtility.CreateGameObjectWithHideFlags("Swing preview", HideFlags.HideAndDontSave).transform;
                    node.position = place;
                    return node;
                }

                void Hide(Renderer renderer)
                {
                    renderer.forceRenderingOff = true;
                    hidden.Add(renderer);
                }
            }

            internal bool Alive => bone && pose.Alive;

            /// <summary>Go on with other limits. False when other parts move now, which needs a new preview.</summary>
            internal bool Take(SwingPlan plan)
            {
                if (!Alive || Plan.Shares != plan.Shares || Plan.Cord == null != (plan.Cord == null) || Plan.Pendant == null != (plan.Pendant == null)) return false;
                Plan = plan;
                return true;
            }

            /// <summary>From rest to the limit, once around it and back.</summary>
            internal void Show(float part)
            {
                if (!bone) return;
                if (Plan.Cord is SwingRoom front) cordBone.rotation = At(front);
                if (Plan.Pendant is SwingRoom pendant) bone.localRotation = At(pendant);

                Quaternion At(SwingRoom room)
                {
                    var aside = Vector3.Cross(room.Axis, room.Hang);
                    if (aside.sqrMagnitude < 1e-6f) aside = Vector3.Cross(room.Axis, Mathf.Abs(room.Axis.y) < .9f ? Vector3.up : Vector3.forward);
                    // Start on the side where it hangs, next to the body.
                    var edge = Quaternion.AngleAxis(room.Degrees, aside.normalized) * room.Axis;
                    var around = Quaternion.AngleAxis(360 * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.1f, .9f, part)), room.Axis) * edge;
                    float reach = Mathf.Min(1, Mathf.Min(part, 1 - part) * 10);
                    return Quaternion.FromToRotation(room.Hang, Vector3.Slerp(room.Hang, around, reach));
                }
            }

            public void Dispose()
            {
                foreach (var renderer in hidden) if (renderer) renderer.forceRenderingOff = false;
                hidden.Clear();
                pose.Dispose();
                if (bone) DestroyImmediate(bone.gameObject);
                if (cordBone) DestroyImmediate(cordBone.gameObject);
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
            Transform front = null;
            if (!node)
            {
                if (saved.carriers.Length == 0 || saved.carriers.Any(carrier => !carrier.mesh)) return;
                var root = necklace.transform;
                Transform Node(string name, Vector3 place, Transform parent)
                {
                    var made = new GameObject(name) { layer = necklace.layer }.transform;
                    made.SetParent(root, false);
                    made.localPosition = place;
                    made.SetParent(parent, true);
                    return made;
                }
                if (saved.cord.Moves) front = Node(CordBone, saved.cord.pivot, root);
                if (saved.pendant.Moves) node = Node(SwingBone, saved.pendant.pivot, front ? front : root);
                SceneEdit.Created((front ? front : node).gameObject, action);
                foreach (var carrier in saved.carriers)
                {
                    var part = NecklaceHistory.Resolve<Renderer>(carrier.rendererId);
                    if (!part || !part.transform.IsChildOf(necklace.transform)) continue;
                    // One copy can both breathe and swing.
                    var copy = BreathCopyOf(part);
                    bool linked = copy;
                    if (!copy) copy = AddBreathCopy(part, SharedMesh(part), 0, SwingSuffix);
                    // Unity complains about a mesh that has more bones than its renderer.
                    copy.bones = BonesFor(part, carrier.mesh, copy.transform, front, node);
                    copy.sharedMesh = carrier.mesh;
                    copy.localBounds = Grown(copy.localBounds, copy.rootBone ? copy.rootBone : copy.transform, (Vector3.Distance(saved.pendant.pivot, saved.pendant.end) * 2 +
                        Vector3.Distance(saved.cord.pivot, saved.cord.end) * Mathf.Sin(saved.cord.degrees * 2 * Mathf.Deg2Rad)) * 1000 * Mathf.Abs(necklace.transform.lossyScale.x));
                    if (part == cord && !linked) RelinkBreath(copy);
                }
            }
            RemoveOwn(saved);
            var added = SceneEdit.Add((front ? front : node).gameObject, PhysBone);
            SetPhysBone(added, saved, front, node);
            saved.written = Describe(added);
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

        /// <summary>One PhysBone moves the cord and the pendant that hangs from it. Either of them can be missing.</summary>
        void SetPhysBone(Component bone, SavedSwing saved, Transform front, Transform pendant)
        {
            var root = necklace.transform;
            var settings = saved.settings;
            Vector3 End(Transform node, SavedJoint joint) => node.InverseTransformPoint(root.TransformPoint(joint.end));
            SavedLimits Limits(Transform node, SavedJoint joint) => ConeOf(node, End(node, joint), root.TransformDirection(joint.axis), joint.degrees);
            var first = front ? Limits(front, saved.cord) : Limits(pendant, saved.pendant);
            var last = pendant ? Limits(pendant, saved.pendant) : first;
            var tip = pendant ? pendant : front;
            using var values = new SerializedObject(bone);
            // The first bone reads the start of a curve and the last bone reads its end.
            void Both(string name, string curve, float one, float other)
            {
                float most = Mathf.Abs(one) > Mathf.Abs(other) ? one : other;
                values.FindProperty(name).floatValue = most;
                values.FindProperty(curve).animationCurveValue = one == other ? new AnimationCurve() : AnimationCurve.Linear(0, one / most, 1, other / most);
            }
            void Set(string name, float value) => values.FindProperty(name).floatValue = value;
            void Choose(string name, int value) => values.FindProperty(name).intValue = value;
            values.FindProperty("endpointPosition").vector3Value = End(tip, pendant ? saved.pendant : saved.cord);
            Choose("limitType", first.type);
            Both("maxAngleX", "maxAngleXCurve", first.x, last.x);
            Both("maxAngleZ", "maxAngleZCurve", first.z, last.z);
            Both("limitRotation.x", "limitRotationXCurve", first.turn.x, last.turn.x);
            Both("limitRotation.y", "limitRotationYCurve", first.turn.y, last.turn.y);
            Both("limitRotation.z", "limitRotationZCurve", first.turn.z, last.turn.z);
            Set("pull", settings.Pull);
            Set("spring", settings.Bounce);
            Set("gravity", settings.Gravity);
            // Standing upright, the pendant hangs exactly as it was fitted.
            Set("gravityFalloff", 1);
            Set("immobile", settings.Immobile);
            Set("radius", saved.pendant.radius / Mathf.Max(1e-6f, Mathf.Abs(tip.lossyScale.x)));
            // The bone of the cord starts inside the neck, where a hand would push it by accident. It gets thicker towards the pendant.
            values.FindProperty("radiusCurve").animationCurveValue = front && pendant
                ? new AnimationCurve(new Keyframe(0, 0, 0, 2), new Keyframe(.5f, 1, 2, 0), new Keyframe(1, 1, 0, 0)) : new AnimationCurve();
            Choose("allowCollision", pendant && settings.touch ? 1 : 0);
            Choose("allowGrabbing", pendant && settings.grab ? 1 : 0);
            Choose("allowPosing", 0);
            // Whatever else is inside the last object comes along.
            var ignored = values.FindProperty("ignoreTransforms");
            ignored.arraySize = tip.childCount;
            for (int i = 0; i < tip.childCount; i++) ignored.GetArrayElementAtIndex(i).objectReferenceValue = tip.GetChild(i);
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
            foreach (var node in necklace.transform.Cast<Transform>().Where(IsSwingBone).ToArray()) SceneEdit.Destroy(node.gameObject);
            foreach (var bone in added) if (bone) SceneEdit.Destroy(bone);
            if (!HasPhysBones) return;
            if (worn != null) BringBackOwn(worn.removed);
            // The added objects or the fitted mesh can be gone, and what they replaced still has to come back.
            if (restore) BringBackOwn(FitVersions.Reverse().Where(version => version.swing != null).SelectMany(version => version.swing.removed));
        }
    }
}
