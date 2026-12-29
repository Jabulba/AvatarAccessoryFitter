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
        public bool ownDegrees, ownCharmDegrees, ownCordDegrees, ownBounce, ownGravity;
        public float degrees, charmDegrees, cordDegrees, bounce, gravity;
        public bool touch = true, grab = true;
        /// <summary>What to do with PhysBones that the necklace came with.</summary>
        public OwnSwing own;
        /// <summary>The sides of the cord also move on their own, which takes more bones.</summary>
        public bool looseSides;
        /// <summary>How far from the front the cord becomes still. 1 is the shoulder.</summary>
        public float endsAt = 1;
        /// <summary>The cord bends. A swing from an earlier version does not have this, and keeps its stiff front until the user updates it.</summary>
        [SerializeField] internal bool bends;
        /// <summary>The cord falls away from the chest when the avatar bends down. Earlier versions also do not have this, and there
        /// <see cref="cordDegrees"/> is only half as far as the front can lift.</summary>
        [SerializeField] internal bool falls;

        /// <summary>How far the front of the cord can lift off the chest.</summary>
        public float CordDegrees => ownCordDegrees ? cordDegrees : falls ? UsualLift : bends ? Mathf.Lerp(3, 12, lightness) : Mathf.Lerp(2, 8, lightness);
        /// <summary>With more, the pendant comes up to the face in a jump and upside down. Above the most, it also stays beside the chest on the back.</summary>
        public const float UsualLift = 45;
        public const float MostLift = 60;
        public float EndsAt => endsAt > 0 ? Mathf.Clamp(endsAt, NearestEnd, FarthestEnd) : 1;
        public const float NearestEnd = .6f, FarthestEnd = 1.3f;
        // How far something may swing only depends on the room, and how it feels on the slider. A heavy pendant also hangs down when the avatar bends.
        public float Degrees => ownDegrees ? degrees : own == OwnSwing.FixLimits ? 45 : falls ? 65 : Mathf.Lerp(12, 50, lightness);
        /// <summary>For each charm. The charms next to it can leave less room.</summary>
        public float CharmDegrees => ownCharmDegrees ? charmDegrees : own == OwnSwing.FixLimits ? 45 : falls ? 50 : Mathf.Lerp(12, 50, lightness);
        public float Bounce => ownBounce ? bounce : Mathf.Lerp(.15f, .8f, lightness);
        public float Gravity => ownGravity ? gravity : .8f;
        internal float Pull => Mathf.Lerp(.45f, .12f, lightness);
        // Bones in a row pass their movement on, so these need other values than a single bone to settle in about the same time.
        internal float CordPull => lightness < .5f ? Mathf.Lerp(.285f, .12f, lightness * 2) : Mathf.Lerp(.12f, .1f, lightness * 2 - 1);
        // A cord with room to fall swings far, so it needs to calm down a little sooner.
        internal float CordSpring => (falls ? .9f : 1) * BendingSpring;
        float BendingSpring => Bounce < .15f ? Mathf.Lerp(0, .44f, Bounce / .15f)
            : Bounce < .475f ? Mathf.Lerp(.44f, .9f, Mathf.InverseLerp(.15f, .475f, Bounce)) : Mathf.Lerp(.9f, .95f, Mathf.InverseLerp(.475f, .8f, Bounce));
        // Otherwise every jump would throw a cord that can fall up to the chin.
        internal float Immobile => falls ? Mathf.Lerp(.7f, .2f, lightness) : Mathf.Lerp(.5f, 0, lightness);

        internal SwingSettings Copy() => (SwingSettings)MemberwiseClone();

        /// <summary>Move like a new swing, and keep what the user chose in an earlier version.</summary>
        internal void Update()
        {
            if (falls) return;
            // 15 was the most there was. Whoever chose that wanted all the room.
            if (cordDegrees >= 15) ownCordDegrees = false;
            cordDegrees *= 2;
            bends = falls = true;
        }
    }

    /// <summary>One bone that swings: from the pivot to the end, within a limit around the axis.</summary>
    [Serializable]
    internal struct SavedJoint
    {
        [SerializeField] internal Vector3 pivot, end, axis;
        [SerializeField] internal float degrees, radius;
        [SerializeField] internal NecklaceFitter.LimitShape shape;
        /// <summary>How far a box goes to each side.</summary>
        [SerializeField] internal float side;
        /// <summary>Only when several bones end a PhysBone. One endpoint has to fit all of them, so each bone turns and scales to its part.</summary>
        [SerializeField] internal Vector3 outward;

        internal bool Moves => degrees > 0;
        /// <summary>The farthest that it can turn away from where it rests. The limit leans by up to its own angle.</summary>
        internal float Farthest => Mathf.Min(180, degrees * 2 + side);
        internal bool SameBone(SavedJoint other) => Moves == other.Moves && SamePlace(other);
        internal bool SamePlace(SavedJoint other) => (pivot - other.pivot).sqrMagnitude < 1e-12f &&
            outward == other.outward && (outward == Vector3.zero || end == other.end);

        /// <summary>Where the bone is inside the necklace.</summary>
        internal Matrix4x4 Frame => outward == Vector3.zero ? Matrix4x4.Translate(pivot)
            : Matrix4x4.TRS(pivot, Quaternion.LookRotation(outward, pivot - end), Vector3.one * Vector3.Distance(pivot, end));
    }

    /// <summary>The movement that was worked out for one fit. Everything is measured inside the necklace.</summary>
    [Serializable]
    internal sealed class SavedSwing
    {
        [SerializeField] internal SwingSettings settings = new();
        /// <summary>The pendant's own object when that already turns around the right point, or null for an added bone.</summary>
        [SerializeField] internal string node;
        [SerializeField] internal SavedFollow.Carrier[] carriers = Array.Empty<SavedFollow.Carrier>();
        [SerializeField] internal SavedJoint cord, pendant;
        [SerializeField] internal SavedJoint[] charms = Array.Empty<SavedJoint>();
        /// <summary>The bones of a cord that bends: upper and lower, and then left and right if the sides move on their own.
        /// One without room stays there and does not turn. Swings from earlier versions have <see cref="cord"/> instead.</summary>
        [SerializeField] internal SavedJoint[] cordBones = Array.Empty<SavedJoint>();
        // What the necklace came with, to bring it back.
        [SerializeField] internal SwingAdvice advice;
        [SerializeField] internal NecklaceFitter.RemovedBone[] removed = Array.Empty<NecklaceFitter.RemovedBone>();
        [SerializeField] internal NecklaceFitter.SavedLimits before, after;
        // The same for charms.
        [SerializeField] internal NecklaceFitter.SavedLimits[] moreBefore = Array.Empty<NecklaceFitter.SavedLimits>(), moreAfter = Array.Empty<NecklaceFitter.SavedLimits>();
        /// <summary>What the added PhysBone looked like, to notice later edits.</summary>
        [SerializeField] internal string written;

        /// <summary>Only the limits of the necklace's own PhysBone were changed.</summary>
        internal bool OnlyLimits => !string.IsNullOrEmpty(before.nodeId);
        /// <summary>The cord falls away from the chest, so everything has square limits.</summary>
        internal bool Falls => cordBones.Length > 0 && cordBones[0].shape != NecklaceFitter.LimitShape.Cone;
        internal IEnumerable<NecklaceFitter.SavedLimits> Before => moreBefore.Prepend(before);
        internal IEnumerable<NecklaceFitter.SavedLimits> After => moreAfter.Prepend(after);

        /// <summary>The bones that this tool added: the cord, the pendant and then the charms.</summary>
        internal IEnumerable<SavedJoint> Joints => cordBones.Concat(new[] { cord, pendant }.Concat(charms).Where(joint => joint.Moves));
    }

    public sealed partial class NecklaceFitter
    {
        /// <summary>A pendant that hangs in the air can always move a little.</summary>
        internal const float LeastPendantDegrees = 3;
        internal const string SwingBone = "Pendant Swing", CordBone = "Cord Swing", CharmBone = "Charm Swing", AllBone = "Necklace Swing", StillBone = "Still";
        // These are always inside the bones above.
        const string FrontBone = "Front Swing", LeftBone = "Left Swing", RightBone = "Right Swing";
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
        bool IsSwingBone(Transform node) => node.name is CordBone or SwingBone or CharmBone or AllBone or StillBone or FrontBone or LeftBone or RightBone && node.parent && (node.parent == necklace.transform
            ? node.name is not (FrontBone or LeftBone or RightBone) && (BakedVersion?.swing is { carriers: { Length: > 0 } } || necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Any(copy => IsMovingCopy(copy) && copy.bones.Any(bone => bone && bone.IsChildOf(node))))
            : IsSwingBone(node.parent));

        bool AddedByUs(Transform node)
        {
            if (IsSwingBone(node)) return true;
            // Without its mesh, nothing says which fit the necklace has.
            var worn = SharedMesh(cord) ? BakedVersion is FitVersion version ? new[] { version } : Array.Empty<FitVersion>() : FitVersions;
            return worn.Any(fit => !string.IsNullOrEmpty(fit.swing?.node) && NecklaceHistory.Same(fit.swing.node, NecklaceHistory.Id(node)));
        }

        Component SwingDriver(SavedSwing saved)
        {
            if (saved.OnlyLimits) return OwnBone(saved.before);
            var root = necklace.transform;
            var node = string.IsNullOrEmpty(saved.node) ? new[] { AllBone, CordBone, SwingBone }.Select(root.Find).FirstOrDefault(found => found) : NecklaceHistory.Resolve<Transform>(saved.node);
            return node && HasPhysBones && node.IsChildOf(necklace.transform) ? node.GetComponent(PhysBone) : null;
        }

        /// <summary>The necklace's own PhysBone that had these limits.</summary>
        Component OwnBone(SavedLimits limits) => HasPhysBones && NecklaceHistory.Resolve<Transform>(limits.nodeId) is Transform own && own && own.IsChildOf(necklace.transform)
            ? own.GetComponents(PhysBone).ElementAtOrDefault(limits.index) : null;

        /// <summary>Give the necklace in the scene the chosen movement, or take it away again. This is one step to undo.</summary>
        public bool ApplySwing(SwingSettings settings) => ApplySwing(settings, null);

        internal bool ApplySwing(SwingSettings settings, Func<bool> confirmReplacement)
        {
            SwingError = settings.on ? SwingProblem : null;
            if (SwingError != null) return false;
            settings = settings.Copy();
            settings.Update();
            if (BakedVersion == null && Planned != null) return RememberSwing(settings);
            if (BakedVersion is not FitVersion version) return false;
            if (SwingWasEdited && confirmReplacement?.Invoke() != true) return false;
            CordFitPreview fit = null;
            SwingAdvice advice = null;
            if (settings.on)
            {
                fit = PathConfirmed ? PreviewEditedFit() : null;
                Progress.Report(.2f);
                if (fit == null || !Wears(fit)) SwingError = "Apply the fit again first. The necklace or the avatar changed.";
                if (SwingError != null) return false;
                // Look at the necklace's own PhysBones before they change.
                advice = AdviseSwing(fit);
                Progress.Report(.4f);
            }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            var previous = swing;
            Undo.RegisterCompleteObjectUndo(this, "Set up swing");
            try
            {
                swing = settings;
                TakeOffFollow("Set up swing");
                var next = swing.on ? WorkOutSwing(fit, version.swing, advice) : null;
                Progress.Report(.7f);
                WearFollow(version.breath);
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
            internal readonly float Degrees, Side;
            internal readonly LimitShape Shape;
            // Only for square limits: from the limit to world space, and its size.
            readonly Quaternion turn;
            readonly float x, z;

            internal SwingRoom(Vector3 pivot, Vector3 hang, Vector3 axis, float degrees) : this()
            {
                Pivot = pivot;
                Hang = hang;
                Axis = axis;
                Degrees = degrees;
            }

            /// <summary>A square limit. See <see cref="SquareOf"/>.</summary>
            internal SwingRoom(Vector3 pivot, Vector3 hang, Vector3 outward, LimitShape shape, float degrees, float side, float lean) : this()
            {
                (Pivot, Hang, Shape, Degrees, Side) = (pivot, hang, shape, degrees, side);
                var limits = SquareOf(shape, degrees, side, lean);
                turn = Quaternion.LookRotation(Vector3.ProjectOnPlane(outward, hang), -hang) * LimitTurn(limits.turn);
                (x, z) = (limits.x, limits.z);
                Axis = turn * Vector3.down;
            }

            /// <summary>A direction on the edge of a square limit, or in between. It starts next to where the part rests and goes around once.</summary>
            /// <param name="part">How far to go from the middle towards the edge.</param>
            internal Vector3 Edge(float around, float part = 1)
            {
                float angle = around * 2 * Mathf.PI + (Shape == LimitShape.Corner ? Mathf.PI / 4 : 0), up = Mathf.Cos(angle), aside = Mathf.Sin(angle);
                part /= Mathf.Max(Mathf.Abs(up), Mathf.Abs(aside));
                return turn * InSquare(up * part * x, aside * part * z);
            }
        }

        /// <summary>The necklace keeps its own PhysBone and only gets other limits.</summary>
        static bool KeepsOwn(SwingSettings settings, SwingAdvice advice) => settings.own == OwnSwing.FixLimits && advice is { canFixLimits: true };

        /// <summary>The pendant or a charm.</summary>
        internal sealed class HangingPart
        {
            /// <summary>Null for the pendant.</summary>
            internal readonly FittedCharm Charm;
            internal readonly RigidFitPreview[] Parts;
            internal readonly Vector3[] Vertices;
            internal readonly Vector3 Pivot, Outward;
            internal bool IsPendant => Charm == null;
            internal string Name => IsPendant ? "The pendant" : "A charm";

            internal HangingPart(FittedCharm charm, RigidFitPreview[] parts, Vector3 pivot, Vector3 outward)
            {
                (Charm, Parts, Pivot, Outward) = (charm, parts, pivot, outward);
                Vertices = parts.SelectMany(part => part.Vertices).ToArray();
            }
        }

        /// <summary>Everything that hangs from the cord, the pendant first.</summary>
        static IEnumerable<HangingPart> HangingParts(CordFitPreview fit, BodyCache body)
        {
            if (fit.Pendant != null) yield return new HangingPart(null, new[] { fit.Pendant }, fit.Front, fit.Forward);
            var middle = fit.Path.Aggregate(Vector3.zero, (sum, point) => sum + point) / fit.Path.Count;
            foreach (var charm in fit.Charms)
                if (charm.Hangs) yield return new HangingPart(charm, charm.Parts.ToArray(), charm.Anchor,
                    Vector3.ProjectOnPlane(body == null ? charm.Anchor - middle : body.PendantVolume.Outward(charm.Anchor), Vector3.up));
        }

        /// <summary>Everything that swings in one fit.</summary>
        internal sealed class SwingPlan
        {
            /// <summary>The cord only has one bone in swings from earlier versions.</summary>
            internal SwingRoom? Cord, Pendant;
            /// <summary>The bones of a cord that bends, or null.</summary>
            internal (RestingBone bone, SwingRoom room)[] CordBones;
            /// <summary>How far these let the front turn together.</summary>
            internal float CordDegrees;
            /// <summary>There is more room, but the cord would bend too sharply.</summary>
            internal bool CordKinks;
            /// <summary>The sides should also move on their own, but have no room for it.</summary>
            internal bool SidesStill;
            internal List<(FittedCharm charm, SwingRoom room, Vector3 outward)> Charms = new();
            /// <summary>Charms that stay still, because they have less room than the others or none.</summary>
            internal int StillCharms;
            /// <summary>Which place on the cord each vertex of it and of its beads follows, and how much each place moves.</summary>
            internal CordPlaces Places;
            internal CordWeight[] Weights;
            /// <summary>Why the cord stays still, or null when it moves.</summary>
            internal string CordProblem;

            internal int CordBoneCount => CordBones?.Length ?? (Cord != null ? 1 : 0);
        }

        internal SwingPlan PlanSwing(CordFitPreview fit, SwingSettings settings, SwingAdvice advice) => new SwingMeasure(this, fit, settings, advice).Plan(settings);

        /// <summary>What does not depend on how far a part should swing. Keep it while a slider moves, because looking at the avatar takes long.</summary>
        internal sealed class SwingMeasure
        {
            readonly NecklaceFitter fitter;
            readonly CordFitPreview fit;
            readonly BodyCache body;
            readonly bool keepsOwn, onlyLimits;
            /// <summary>What hangs from the cord, and how far it can swing before it reaches what hangs next to it.</summary>
            readonly List<(HangingPart part, SwingSpace space, float most)> hanging = new();
            // Only measured when the cord may move. The first group is for a cord that stays stiff.
            SwingSpace cord;
            string cordProblem;
            float cordPart = 1;
            CordWeight[] cordWeights;
            CordPlaces places;
            BendingCord bending;
            bool hangs;
            // Heavy or light makes no difference for the room, so the slider for that never has to wait.
            SwingPlan fallen;
            (float, float, float, float, bool) fallenFor;

            internal SwingMeasure(NecklaceFitter fitter, CordFitPreview fit, SwingSettings settings, SwingAdvice advice)
            {
                (this.fitter, this.fit) = (fitter, fit);
                body = fitter.BodyFor(fitter.CaptureFittingSurface());
                keepsOwn = KeepsOwn(settings, advice);
                var parts = HangingParts(fit, body).ToArray();
                var most = RoomBetween(parts);
                var bones = keepsOwn ? parts.Select(part => fitter.LimitedBone(part)).ToArray() : null;
                onlyLimits = keepsOwn && bones.Any(bone => bone);
                using var pose = onlyLimits ? fitter.PoseIn(fit) : null;
                for (int i = 0; i < parts.Length; i++)
                {
                    if (!onlyLimits) hanging.Add((parts[i], new SwingSpace(fitter, parts[i], body, parts[i].Pivot), most[i]));
                    else if (bones[i]) hanging.Add((parts[i], new SwingSpace(fitter, parts[i], body, pose.Copy(RootOf(bones[i])).position, DirectionOf(bones[i], pose)), most[i]));
                }
            }

            // Nothing stops two parts from passing through each other, so each of them gets half of the gap.
            static float[] RoomBetween(HangingPart[] parts)
            {
                var points = parts.Select(part => Some(part.Vertices, 100).ToArray()).ToArray();
                var most = Enumerable.Repeat(180f, parts.Length).ToArray();
                for (int i = 0; i < parts.Length; i++)
                    for (int j = 0; j < i; j++)
                    {
                        float gap = float.PositiveInfinity;
                        foreach (var p in points[i])
                            foreach (var q in points[j]) gap = Mathf.Min(gap, (p - q).sqrMagnitude);
                        gap = Mathf.Sqrt(gap);
                        foreach (int k in new[] { i, j })
                        {
                            float length = points[k].Max(point => Vector3.Distance(point, parts[k].Pivot));
                            most[k] = Mathf.Min(most[k], 2 * Mathf.Asin(Mathf.Min(1, gap / (4 * length))) * Mathf.Rad2Deg);
                        }
                    }
                return most;
            }

            internal bool Fits(CordFitPreview other, SwingSettings settings, SwingAdvice advice) => fit == other && keepsOwn == KeepsOwn(settings, advice);

            internal SwingPlan Plan(SwingSettings settings)
            {
                if (!settings.falls || onlyLimits) return PlanNow(settings);
                var asked = (settings.CordDegrees, settings.Degrees, settings.CharmDegrees, settings.EndsAt, settings.looseSides);
                if (fallen == null || fallenFor != asked) (fallen, fallenFor) = (PlanNow(settings), asked);
                return fallen;
            }

            SwingPlan PlanNow(SwingSettings settings)
            {
                var plan = new SwingPlan();
                if (settings.falls && settings.CordDegrees > 0 && !onlyLimits && PlanFalling(plan, settings)) return plan;
                foreach (var (part, space, most) in hanging)
                    if (part.IsPendant) plan.Pendant = space.Widest(Mathf.Min(settings.Degrees, most), LeastPendantDegrees);
                PlanCharms(plan, settings.CharmDegrees);
                if (onlyLimits) return plan;
                if (settings.CordDegrees <= 0)
                {
                    plan.CordProblem = "its amount is 0";
                    return plan;
                }
                // It was looked at above.
                if (settings.falls) return plan;
                places ??= new CordPlaces(fitter, fit);
                if (settings.bends)
                {
                    PlanBending(plan, settings);
                    return plan;
                }
                MeasureCord();
                plan.CordProblem = cordProblem;
                if (cordProblem != null) return plan;
                (plan.Places, plan.Weights) = (places, cordWeights);
                var room = cord.Widest(settings.CordDegrees * cordPart, 0);
                if (room.Degrees > 0) plan.Cord = room;
                else plan.CordProblem = "it lies too close to the body";
                return plan;
            }

            /// <summary>Lay out the bones of the cord. False when something else keeps it still.</summary>
            bool CanBend(SwingPlan plan, SwingSettings settings)
            {
                places ??= new CordPlaces(fitter, fit);
                bending ??= new BendingCord(fitter, fit, body, places, settings.falls);
                plan.CordProblem = bending.Problem;
                if (bending.Problem != null) return false;
                if (bending.Shape(settings.EndsAt, settings.looseSides)) hangs = fitter.HangsOnTheCord(fit, bending.Weights);
                if (hangs) plan.CordProblem = "something else hangs on it";
                if (hangs) return false;
                (plan.Places, plan.Weights) = (places, bending.Weights);
                return true;
            }

            /// <summary>Everything gets a square limit when the cord moves. False when it cannot, and then round limits do for what hangs from it.</summary>
            bool PlanFalling(SwingPlan plan, SwingSettings settings)
            {
                if (!CanBend(plan, settings)) return false;
                SwingRoom? alone = null;
                foreach (var (part, space, most) in hanging)
                    if (part.IsPendant) alone = space.Widest(Mathf.Min(settings.Degrees, most), LeastPendantDegrees, LimitShape.Corner);
                var pendant = alone;
                plan.CordBones = bending.WidestFalling(settings.CordDegrees, ref pendant, out plan.CordDegrees, out plan.CordKinks);
                if (settings.looseSides && (plan.CordBones == null || plan.CordBones.Skip(2).All(side => side.room.Degrees <= 0)))
                {
                    // Bones that cannot move would only cost something.
                    bending.Shape(settings.EndsAt, false);
                    pendant = alone;
                    plan.CordBones = bending.WidestFalling(settings.CordDegrees, ref pendant, out plan.CordDegrees, out plan.CordKinks);
                    plan.Weights = bending.Weights;
                    plan.SidesStill = plan.CordBones != null;
                }
                if (plan.CordBones == null)
                {
                    plan.CordProblem = plan.CordKinks ? "it would bend too sharply" : "it lies too close to the body";
                    return false;
                }
                plan.Pendant = pendant;
                PlanCharms(plan, settings.CharmDegrees, LimitShape.Corner);
                return true;
            }

            void PlanBending(SwingPlan plan, SwingSettings settings)
            {
                if (!CanBend(plan, settings)) return;
                plan.CordBones = bending.Widest(settings.CordDegrees, plan.Pendant, out plan.CordDegrees, out plan.CordKinks);
                if (plan.CordBones == null) plan.CordProblem = plan.CordKinks ? "it would bend too sharply" : "it lies too close to the body";
            }

            void PlanCharms(SwingPlan plan, float wanted, LimitShape shape = LimitShape.Cone)
            {
                var charms = hanging.Where(item => !item.part.IsPendant).ToArray();
                if (charms.Length == 0) return;
                var rooms = new SwingRoom[charms.Length];
                System.Threading.Tasks.Parallel.For(0, rooms.Length, i => rooms[i] = charms[i].space.Widest(Mathf.Min(wanted, charms[i].most), 0, shape));
                void Move(int i, SwingRoom room) => plan.Charms.Add((charms[i].part.Charm, room, charms[i].space.Outward));
                // Their own PhysBones move all of them, so even a charm without any room needs its limit.
                if (onlyLimits)
                {
                    for (int i = 0; i < rooms.Length; i++) Move(i, rooms[i]);
                    return;
                }
                var able = Enumerable.Range(0, rooms.Length).Where(i => rooms[i].Degrees >= Mathf.Min(wanted, LeastPendantDegrees)).ToArray();
                if (able.Length > 0 && wanted > 0)
                {
                    // Added charm bones share one limit. One charm in a tight spot stays still if that lets the others move more.
                    float degrees = able.Select(i => rooms[i].Degrees).OrderByDescending(room => Mathf.Sqrt(room) * able.Count(i => rooms[i].Degrees >= room)).First();
                    able = able.Where(i => rooms[i].Degrees >= degrees).ToArray();
                    float lean = able.Max(i => charms[i].space.LeanFor(degrees, shape));
                    foreach (int i in able) if (charms[i].space.Clear(degrees, lean, shape)) Move(i, charms[i].space.Room(degrees, lean, shape));
                }
                plan.StillCharms = charms.Length - plan.Charms.Count;
            }

            void MeasureCord()
            {
                if (cord != null || cordProblem != null) return;
                var sections = FrontShares(fit, out cordPart);
                cordWeights = sections.Concat(places.Beads.Select(bead => ShareOf(bead, sections))).Select(share => new CordWeight { PartA = share }).ToArray();
                if (fitter.HangsOnTheCord(fit, cordWeights)) cordProblem = "something else hangs on it";
                else if (cordPart < .2f) cordProblem = "a charm hangs close to its front";
                if (cordProblem != null) return;
                cord = new SwingSpace(fitter, fit, body, sections);
            }
        }

        static float ShareOf(FittedCharm charm, float[] shares) => Mathf.Lerp(shares[charm.Source.At.a], shares[charm.Source.At.b], charm.Source.At.t);

        /// <summary>For each section of the cord, how much it moves: all of it at the front, and nothing where it rests on the shoulders.
        /// A hanging charm turns around one point that stays still, so the movement ends before it.</summary>
        /// <param name="part">How much of the way to the shoulder moves on the shorter side.</param>
        static float[] FrontShares(CordFitPreview fit, out float part)
        {
            int count = fit.Path.Count, front = fit.LandmarkSection(CordLandmark.Front);
            var shares = new float[count];
            part = 1;
            var held = fit.Charms.Where(charm => charm.Hangs).SelectMany(charm => new[] { charm.Source.At.a, charm.Source.At.b }).ToHashSet();
            foreach (int shoulder in new[] { fit.LandmarkSection(CordLandmark.LeftShoulder), fit.LandmarkSection(CordLandmark.RightShoulder) })
            {
                int step = (shoulder - front + count) % count <= count / 2 ? 1 : -1;
                var run = new List<int> { front };
                while (run[^1] != shoulder) run.Add((run[^1] + step + count) % count);
                var along = new float[run.Count];
                for (int i = 1; i < run.Count; i++) along[i] = along[i - 1] + Vector3.Distance(fit.Path[run[i - 1]], fit.Path[run[i]]);
                int charm = run.FindIndex(held.Contains);
                float end = Mathf.Max(1e-6f, along[charm < 0 ? run.Count - 1 : charm]);
                part = Mathf.Min(part, end / Mathf.Max(1e-6f, along[^1]));
                for (int i = 0; i < run.Count; i++) shares[run[i]] = Mathf.SmoothStep(0, 1, Mathf.Clamp01((1 - along[i] / end) / .6f));
            }
            return shares;
        }

        // A charm that the tool leaves alone would stay behind in the air.
        bool HangsOnTheCord(CordFitPreview fit, CordWeight[] weights)
        {
            var details = pieces.Where(piece => piece.Role is PieceRole.Ignore or PieceRole.Unknown && Draws(piece.Renderer)).ToArray();
            if (details.Length == 0) return false;
            // The scene may still have the whole necklace off to one side.
            using var pose = PoseIn(fit);
            float loop = Vector3.Distance(fit.Front, fit.Path[fit.LandmarkSection(CordLandmark.Back)]);
            return details.Any(piece =>
            {
                var center = pose.Copy(piece.Renderer.transform).TransformPoint(piece.Bounds.center);
                int near = Enumerable.Range(0, fit.Path.Count).OrderBy(i => (fit.Path[i] - center).sqrMagnitude).First();
                return weights[near].Moving > .05f && Vector3.Distance(fit.Path[near], center) < loop * .3f;
            });
        }

        SwingPlan PlanUsableSwing(CordFitPreview fit, SwingSettings settings, SwingAdvice advice)
        {
            // Never replace PhysBones that the user wanted to keep.
            if (settings.own == OwnSwing.FixLimits && advice is { canFixLimits: false })
                throw new InvalidOperationException("The tool cannot fix how far the necklace's own PhysBones swing anymore. Look at them in the Swing step.");
            var plan = PlanSwing(fit, settings, advice);
            if (plan.CordBoneCount == 0 && plan.Pendant == null && plan.Charms.Count == 0) throw new InvalidOperationException($"The cord cannot move, because {plan.CordProblem}.");
            return plan;
        }

        SavedSwing WorkOutSwing(CordFitPreview fit, SavedSwing before, SwingAdvice advice)
        {
            var plan = PlanUsableSwing(fit, swing, advice);
            if (KeepsOwn(swing, advice) && HangingParts(fit, null).Select(LimitedBone).Any(own => own))
            {
                var rooms = plan.Charms.ToDictionary(item => item.charm, item => item.room);
                var limited = HangingParts(fit, null).Select(part => (bone: LimitedBone(part), room: part.IsPendant ? plan.Pendant : rooms.TryGetValue(part.Charm, out var found) ? found : null))
                    .Where(item => item.bone && item.room != null).Select(item => (before: ReadLimits(item.bone), after: ConeOf(RootOf(item.bone),
                        RootOf(item.bone).InverseTransformDirection(item.room.Value.Hang), item.room.Value.Axis, item.room.Value.Degrees))).ToArray();
                return new SavedSwing
                {
                    settings = swing.Copy(), advice = advice, pendant = new SavedJoint { degrees = plan.Pendant?.Degrees ?? 0 },
                    before = limited[0].before, after = limited[0].after,
                    moreBefore = limited.Skip(1).Select(item => item.before).ToArray(), moreAfter = limited.Skip(1).Select(item => item.after).ToArray()
                };
            }
            var root = necklace.transform;
            // One endpoint for several bones.
            bool shared = plan.Charms.Count > 0 || plan.CordBones != null;
            SavedJoint Joint(SwingRoom room, float length, float radius, Vector3 outward = default) => new()
            {
                pivot = root.InverseTransformPoint(room.Pivot),
                end = root.InverseTransformPoint(room.Pivot + room.Hang * length),
                axis = root.InverseTransformDirection(room.Axis),
                degrees = room.Degrees,
                shape = room.Shape,
                side = room.Side,
                radius = radius,
                outward = root.InverseTransformDirection(Vector3.ProjectOnPlane(outward, room.Hang).normalized)
            };
            // The bone goes through the middle of what hangs, down to its lowest point.
            SavedJoint Hanging(SwingRoom room, IReadOnlyList<Vector3> points, Vector3 outward, out float reach)
            {
                reach = points.Max(point => Vector3.Dot(point - room.Pivot, room.Hang));
                var middle = room.Pivot + room.Hang * (reach / 2);
                float width = points.Max(point => Vector3.ProjectOnPlane(point - middle, room.Hang).magnitude);
                return Joint(room, reach, Mathf.Min(width, reach / 2), outward);
            }
            var saved = new SavedSwing { settings = swing.Copy(), advice = advice };
            if (plan.Cord is SwingRoom front)
                saved.cord = Joint(front, Vector3.Distance(front.Pivot, fit.Front), 0, shared && plan.Pendant == null ? fit.Forward : default);
            if (plan.CordBones != null) saved.cordBones = plan.CordBones.Select(item => Joint(item.room, item.bone.Length, 0, item.bone.Outward)).ToArray();
            float reach = 0;
            if (plan.Pendant is SwingRoom hanging) saved.pendant = Hanging(hanging, fit.Pendant.Vertices, shared ? fit.Forward : default, out reach);
            saved.charms = plan.Charms.Select(item => Hanging(item.room, item.charm.Parts.SelectMany(part => part.Vertices).ToArray(), item.outward, out _)).ToArray();
            if (!saved.cord.Moves && !shared && TurnsInPlace(fit, fit.Front, reach) is Transform node) saved.node = NecklaceHistory.Id(node);
            // The meshes only depend on where the bones are, so another feel can use them again.
            else if (before != null && before.carriers.Length > 0 && before.carriers.All(carrier => carrier.mesh) &&
                before.cord.SameBone(saved.cord) && before.pendant.SameBone(saved.pendant) && before.charms.Length == saved.charms.Length &&
                before.charms.Zip(saved.charms, (one, other) => one.SameBone(other)).All(same => same) &&
                before.settings.EndsAt == swing.EndsAt && before.cordBones.Length == saved.cordBones.Length &&
                before.cordBones.Zip(saved.cordBones, (one, other) => one.SamePlace(other)).All(same => same)) saved.carriers = before.carriers;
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
            .Where(piece => piece.Role == PieceRole.Pendant && plan.Pendant != null || piece.Renderer == cord && plan.CordBoneCount > 0)
            .Select(piece => piece.Renderer).Concat(plan.Charms.SelectMany(item => item.charm.Parts).Select(part => part.Renderer))
            .Concat(plan.CordBoneCount > 0 ? plan.Places.Beads.Where((_, i) => plan.Weights[plan.Places.Sections + i].Moving > 0).SelectMany(bead => bead.Parts).Select(part => part.Renderer) : Enumerable.Empty<Renderer>())
            .Distinct();

        /// <summary>The mesh of this part with the applied fit, and with the shapes of the body that it follows.</summary>
        Mesh FittedMesh(Renderer part)
        {
            string id = NecklaceHistory.Id(part);
            var worn = BakedVersion?.breath?.carriers.FirstOrDefault(carrier => carrier.rendererId == id).mesh;
            return worn ? worn : SharedMesh(part);
        }

        SavedFollow.Carrier[] SwingMeshes(SavedSwing saved, SwingPlan plan)
        {
            // The moving copies are taken off now, but their meshes already hold the shapes of the body.
            var version = BakedVersion;
            string path = AssetDatabase.GetAssetPath(version.Mesh);
            var result = new List<SavedFollow.Carrier>();
            var root = necklace.transform.localToWorldMatrix;
            var frames = saved.Joints.Select(joint => root * joint.Frame).ToArray();
            foreach (var part in SwingingParts(plan).ToArray())
            {
                string id = NecklaceHistory.Id(part);
                var mesh = SwingMesh(part, part, FittedMesh(part), plan, frames);
                mesh.name = part.name + SwingSuffix;
                AssetDatabase.AddObjectToAsset(mesh, path);
                result.Add(new SavedFollow.Carrier { rendererId = id, mesh = mesh });
            }
            AssetDatabase.SaveAssetIfDirty(version.Mesh);
            return result.ToArray();
        }

        /// <summary>
        /// A copy of the mesh that hangs from the added bones. Its first bone is the renderer itself and stays still.
        /// Then come the old bones if a detail still needs them, and then the ones for the cord, the pendant and each charm.
        /// <paramref name="posed"/> is the renderer or a copy of it that has the fit.
        /// </summary>
        Mesh SwingMesh(Renderer renderer, Renderer posed, Mesh source, SwingPlan plan, IReadOnlyList<Matrix4x4> frames)
        {
            var mesh = Instantiate(source);
            var skinned = posed is SkinnedMeshRenderer found && source.bindposeCount > 0 ? found : null;
            var toWorld = posed.transform.localToWorldMatrix;
            var mine = pieces.Where(piece => piece.Renderer == renderer).ToArray();
            HashSet<int> Of(params PieceRole[] roles) => mine.Where(piece => roles.Contains(piece.Role)).SelectMany(piece => piece.SourceIndices).ToHashSet();
            HashSet<int> pendant = Of(PieceRole.Pendant), known = Of(PieceRole.Pendant, PieceRole.Cord, PieceRole.Clasp, PieceRole.Charm);
            bool detail = skinned && known.Count < source.vertexCount;

            var poses = new List<Matrix4x4> { Matrix4x4.identity };
            if (detail) poses.AddRange(skinned.bones.Take(source.bindposeCount).Select(bone => bone ? bone.worldToLocalMatrix * toWorld : Matrix4x4.identity));
            int cordBone = poses.Count, pendantBone = cordBone + plan.CordBoneCount;
            int charmBone = pendantBone + (plan.Pendant != null ? 1 : 0);
            poses.AddRange(frames.Select(frame => frame.inverse * toWorld));
            var charms = plan.Charms.SelectMany((item, i) => item.charm.Parts.Where(part => part.Renderer == renderer).SelectMany(part => part.SourceIndices)
                .Select(vertex => (vertex, bone: charmBone + i))).ToDictionary(item => item.vertex, item => item.bone);

            var counts = new byte[source.vertexCount];
            var weights = new List<BoneWeight1>();
            using (var before = source.GetBonesPerVertex())
            using (var old = source.GetAllBoneWeights())
                for (int i = 0, first = 0; i < counts.Length; i++)
                {
                    int start = weights.Count, count = skinned ? before[i] : 0;
                    void Add(int bone, float weight) => weights.Add(new BoneWeight1 { boneIndex = bone, weight = weight });
                    if (plan.Pendant != null && pendant.Contains(i)) Add(pendantBone, 1);
                    else if (charms.TryGetValue(i, out int own)) Add(own, 1);
                    else if (detail && !known.Contains(i) && count > 0)
                        for (int k = 0; k < count; k++) Add(old[first + k].boneIndex + 1, old[first + k].weight);
                    else if (plan.CordBoneCount > 0 && plan.Places.TryGetWeight(renderer, i, plan.Weights, out var moves) && moves.Moving > 0)
                    {
                        // Unity wants the strongest bone first.
                        var (other, rest) = moves.PartB > 0 ? (cordBone + moves.B, moves.PartB) : (0, 1 - moves.PartA);
                        if (moves.PartA >= .5f) Add(cordBone + moves.A, moves.PartA);
                        if (rest > 0) Add(other, rest);
                        if (moves.PartA is > 0 and < .5f) Add(cordBone + moves.A, moves.PartA);
                    }
                    else Add(0, 1);
                    counts[i] = (byte)(weights.Count - start);
                    first += count;
                }
            // These vertices no longer follow their old bones, so keep the shape those gave them.
            if (skinned) KeepPose(mesh, source, CordSkin.Matrices(skinned, source, source.bindposes));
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
                if (normals.Length > 0)
                {
                    // With the shapes of the body at 0 a normal can be shorter or longer, and is whole again with their values added.
                    float length = normals[i].magnitude;
                    normals[i] = skin[i].inverse.transpose.MultiplyVector(normals[i]).normalized * (Mathf.Abs(length - 1) < .001f ? 1 : length);
                }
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
            // What swings, with the mesh and the bones that its copy had before.
            readonly List<(Renderer part, SkinnedMeshRenderer copy, Mesh shape, Transform[] bones)> swinging = new();
            readonly NecklaceFitter fitter;
            Transform[] cordBones = Array.Empty<Transform>(), charmBones = Array.Empty<Transform>();
            Transform bone;
            internal SwingPlan Plan { get; private set; }

            internal SwingPreview(NecklaceFitter fitter, CordFitPreview fit, SwingPlan plan, PressedFur fur = null)
            {
                (this.fitter, Plan) = (fitter, plan);
                try { Build(fit, plan, fur); }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            void Build(CordFitPreview fit, SwingPlan plan, PressedFur fur)
            {
                var moving = fitter.SwingingParts(plan).ToHashSet();
                // The scene does not have a fit that waits for the upload, so show all of it here.
                Mesh cordMesh = null;
                ShapedMesh[] others = null;
                if (fitter.BakedVersion == null)
                {
                    cordMesh = Keep(Instantiate(fitter.SourceMesh(fitter.cord)));
                    var placed = fitter.PlaceCord(fit);
                    fitter.ShapeCord(cordMesh, fit, placed);
                    others = fitter.ShapeOthers(fit);
                    fitter.PlaceParts(fit, pose.Copy);
                    fitter.Rebind(fitter.cord, cordMesh, placed, pose.Copy);
                    foreach (var shaped in others) fitter.Rebind(shaped.Renderer, Keep(shaped.Mesh), shaped.Placed, pose.Copy);
                }
                foreach (var part in cordMesh ? RenderersOf(fitter.necklace).ToArray() : moving.ToArray())
                {
                    if (!Draws(part) || part.forceRenderingOff) continue;
                    var shape = !cordMesh ? fitter.FittedMesh(part) : part == fitter.cord ? cordMesh : ShapeOf(part, others);
                    var shown = pose.Show(part, shape, moving.Contains(part));
                    if (moving.Contains(part)) swinging.Add((part, (SkinnedMeshRenderer)shown, shape, ((SkinnedMeshRenderer)shown).bones));
                    Hide(part);
                    if (MovingCopyOf(part) is SkinnedMeshRenderer worn && worn) Hide(worn);
                }
                AddBones();
                foreach (var coat in fur?.Coats ?? new())
                {
                    if (!coat.Skin || coat.Skin.forceRenderingOff) continue;
                    Keep(pose.Show(coat).mesh);
                    Hide(coat.Skin);
                }
                foreach (var root in pose.Roots) SceneVisibilityManager.instance.DisablePicking(root, true);

                void Hide(Renderer renderer)
                {
                    renderer.forceRenderingOff = true;
                    hidden.Add(renderer);
                }
            }

            Mesh Keep(Mesh made)
            {
                made.hideFlags = HideFlags.HideAndDontSave;
                meshes.Add(made);
                return made;
            }

            /// <summary>Hang the copies from the bones of the plan.</summary>
            void AddBones()
            {
                RemoveBones();
                cordBones = Plan.CordBones != null ? Plan.CordBones.Select(item => Node(item.bone.Pivot)).ToArray() : Plan.Cord is SwingRoom stiff ? new[] { Node(stiff.Pivot) } : cordBones;
                bone = Node(Plan.Pendant?.Pivot ?? Vector3.zero);
                charmBones = Plan.Charms.Select(item => Node(item.room.Pivot)).ToArray();
                for (int i = 1; i < cordBones.Length; i++) cordBones[i].SetParent(cordBones[UpperBone], true);
                if (cordBones.Length > 0) bone.SetParent(cordBones[Mathf.Min(LowerBone, cordBones.Length - 1)], true);
                var added = cordBones.Append(Plan.Pendant != null ? bone : null).Concat(charmBones).Where(node => node).ToArray();
                foreach (var (part, copy, shape, bones) in swinging)
                {
                    // At first the copy shows the shape itself, which is still needed.
                    if (copy.sharedMesh != shape && meshes.Remove(copy.sharedMesh)) DestroyImmediate(copy.sharedMesh);
                    copy.bones = bones;
                    var mesh = Keep(fitter.SwingMesh(part, copy, shape, Plan, added.Select(node => node.localToWorldMatrix).ToArray()));
                    // Details in the same mesh stay still here.
                    copy.bones = BonesFor(copy, mesh, copy.transform, added);
                    copy.sharedMesh = mesh;
                    fitter.BakedVersion?.breath?.Pose(copy);
                }

                static Transform Node(Vector3 place)
                {
                    var node = EditorUtility.CreateGameObjectWithHideFlags("Swing preview", HideFlags.HideAndDontSave).transform;
                    node.position = place;
                    return node;
                }
            }

            void RemoveBones()
            {
                foreach (var node in cordBones.Append(bone).Concat(charmBones)) if (node) DestroyImmediate(node.gameObject);
            }

            internal bool Alive => bone && pose.Alive;

            /// <summary>Go on with other limits. False when other parts move now, which needs a new preview.</summary>
            internal bool Take(SwingPlan plan)
            {
                if (!Alive || Plan.Pendant == null != (plan.Pendant == null) || Plan.CordBoneCount > 0 != plan.CordBoneCount > 0 ||
                    !Plan.Charms.Select(item => item.charm).SequenceEqual(plan.Charms.Select(item => item.charm)) ||
                    !fitter.SwingingParts(plan).ToHashSet().SetEquals(fitter.SwingingParts(Plan))) return false;
                bool sameBones = Plan.Weights == plan.Weights;
                Plan = plan;
                if (!sameBones) AddBones();
                return true;
            }

            /// <summary>From rest to the limit, once around it and back.</summary>
            internal void Show(float part)
            {
                if (!bone) return;
                if (Plan.Cord is SwingRoom front) cordBones[0].rotation = At(front);
                // The sides go their own ways.
                for (int i = 0; i < Plan.CordBones?.Length; i++) cordBones[i].localRotation = At(Plan.CordBones[i].room, i == LeftSide ? 120 : i == RightSide ? -120 : 0);
                if (Plan.Pendant is SwingRoom pendant) bone.localRotation = At(pendant);
                for (int i = 0; i < charmBones.Length; i++) charmBones[i].rotation = At(Plan.Charms[i].room);

                Quaternion At(SwingRoom room, float ahead = 0)
                {
                    float gone = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.1f, .9f, part)), reach = Mathf.Min(1, Mathf.Min(part, 1 - part) * 10);
                    if (room.Shape != LimitShape.Cone) return Quaternion.FromToRotation(room.Hang, Vector3.Slerp(room.Hang, room.Edge(gone + ahead / 360), reach));
                    var aside = Vector3.Cross(room.Axis, room.Hang);
                    if (aside.sqrMagnitude < 1e-6f) aside = Vector3.Cross(room.Axis, Mathf.Abs(room.Axis.y) < .9f ? Vector3.up : Vector3.forward);
                    // Start on the side where it hangs, next to the body.
                    var edge = Quaternion.AngleAxis(room.Degrees, aside.normalized) * room.Axis;
                    var around = Quaternion.AngleAxis(360 * gone + ahead, room.Axis) * edge;
                    return Quaternion.FromToRotation(room.Hang, Vector3.Slerp(room.Hang, around, reach));
                }
            }

            public void Dispose()
            {
                foreach (var renderer in hidden) if (renderer) renderer.forceRenderingOff = false;
                hidden.Clear();
                pose.Dispose();
                RemoveBones();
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
                if (saved.Before.Select(OwnBone).ToArray() is var own && own.Any(bone => !bone)) return;
                saved.before = ReadLimits(own[0]);
                saved.moreBefore = own.Skip(1).Select(ReadLimits).ToArray();
                foreach (var (bone, limits) in own.Zip(saved.After, (bone, limits) => (bone, limits))) WriteLimits(bone, limits);
                return;
            }
            var node = string.IsNullOrEmpty(saved.node) ? null : NecklaceHistory.Resolve<Transform>(saved.node);
            Transform still = null;
            var front = Array.Empty<Transform>();
            var charms = Array.Empty<Transform>();
            if (!node)
            {
                if (saved.carriers.Length == 0 || saved.carriers.Any(carrier => !carrier.mesh)) return;
                var root = necklace.transform;
                Transform Node(string name, Matrix4x4 place, Transform parent)
                {
                    var made = new GameObject(name) { layer = necklace.layer }.transform;
                    made.SetParent(root, false);
                    made.localPosition = place.GetPosition();
                    made.localRotation = place.rotation;
                    made.localScale = place.lossyScale;
                    made.SetParent(parent, true);
                    return made;
                }
                // A PhysBone leaves a bone with several children where it is. The empty ones only make up the number.
                var place = (saved.cordBones.Length > 0 ? saved.cordBones : saved.charms).FirstOrDefault().pivot;
                Transform Still(Transform parent, string name = StillBone) => Node(name, Matrix4x4.Translate(place), parent);
                void Empty(Transform parent) => Node(StillBone, Matrix4x4.TRS(place, Quaternion.identity, Vector3.one * .01f), parent);
                if (saved.charms.Length > 0) still = Still(root, AllBone);
                if (saved.cord.Moves) front = new[] { Node(CordBone, saved.cord.Frame, still ? still : root) };
                if (saved.cordBones.Length > 0)
                {
                    var holder = root;
                    if (still)
                    {
                        // One PhysBone can only have other limits on another level, so the charms have a level above the cord.
                        charms = saved.charms.Select(joint => Node(CharmBone, joint.Frame, still)).ToArray();
                        holder = Still(still);
                        Empty(holder);
                    }
                    front = new Transform[saved.cordBones.Length];
                    front[UpperBone] = holder = Node(CordBone, saved.cordBones[UpperBone].Frame, holder);
                    if (front.Length > 2)
                    {
                        // The upper bone needs one bone to point at, and three hang from its end.
                        place = saved.cordBones[LowerBone].pivot;
                        holder = Still(holder);
                    }
                    var sides = holder;
                    if (front.Length > 2 && saved.Falls)
                    {
                        // The sides have less room than the front, so they need a level of their own, below the pendant.
                        for (int i = saved.pendant.Moves ? 2 : 1; i > 0; i--)
                        {
                            var level = Still(sides);
                            if (i > 1) Empty(level);
                            sides = level;
                        }
                    }
                    for (int i = 1; i < front.Length; i++) front[i] = Node(i == LowerBone ? FrontBone : i == LeftSide ? LeftBone : RightBone, saved.cordBones[i].Frame, i == LowerBone ? holder : sides);
                }
                if (saved.pendant.Moves)
                {
                    var holder = front.Length > 0 ? front[Mathf.Min(LowerBone, front.Length - 1)] : still ? Still(still) : root;
                    node = Node(SwingBone, saved.pendant.Frame, holder);
                    if (still && front.Length == 0) Empty(holder);
                }
                if (still && charms.Length == 0)
                {
                    // One PhysBone can only have other limits on another level, so the charms go one level below the pendant.
                    if (still.childCount == 0) Empty(still);
                    var level = Still(still);
                    Empty(level);
                    level = Still(level);
                    charms = saved.charms.Select(joint => Node(CharmBone, joint.Frame, level)).ToArray();
                    if (charms.Length == 1) Empty(level);
                }
                SceneEdit.Created((still ? still : front.Length > 0 ? front[0] : node).gameObject, action);
                var bones = front.Append(node).Concat(charms).ToArray();
                float travel = CordTravel(saved);
                foreach (var carrier in saved.carriers)
                {
                    var part = NecklaceHistory.Resolve<Renderer>(carrier.rendererId);
                    if (!part || !part.transform.IsChildOf(necklace.transform)) continue;
                    // One copy can both follow the body and swing.
                    var copy = MovingCopyOf(part);
                    bool linked = copy;
                    if (!copy) copy = AddMovingCopy(part, SharedMesh(part), 0, SwingSuffix);
                    // Redo would bring the copy back as it was when it was made.
                    SceneEdit.Record(copy, action);
                    // Unity complains about a mesh that has more bones than its renderer.
                    copy.bones = BonesFor(part, carrier.mesh, copy.transform, bones);
                    copy.sharedMesh = carrier.mesh;
                    BakedVersion?.breath?.Pose(copy);
                    copy.localBounds = Grown(copy.localBounds, copy.rootBone ? copy.rootBone : copy.transform, (saved.charms.Append(saved.pendant).Max(joint => Vector3.Distance(joint.pivot, joint.end)) * 2 +
                        travel) * 1000 * Mathf.Abs(necklace.transform.lossyScale.x));
                    if (part == cord && !linked) RelinkFollow(copy);
                }
            }
            RemoveOwn(saved);
            var added = SceneEdit.Add((still ? still : front.Length > 0 ? front[0] : node).gameObject, PhysBone);
            SetPhysBone(added, saved, front, node, charms);
            saved.written = Describe(added);
        }

        /// <summary>The farthest that the front of the cord gets from where it rests, inside the necklace.</summary>
        static float CordTravel(SavedSwing saved)
        {
            if (saved.cordBones.Length == 0) return Vector3.Distance(saved.cord.pivot, saved.cord.end) * Mathf.Sin(saved.cord.degrees * 2 * Mathf.Deg2Rad);
            // Each bone carries everything after it.
            float Reach(SavedJoint joint) => saved.cordBones.Max(other => Vector3.Distance(joint.pivot, other.end)) * 2 * Mathf.Sin(joint.Farthest / 2 * Mathf.Deg2Rad);
            return Reach(saved.cordBones[UpperBone]) + saved.cordBones.Skip(1).Max(Reach);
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
            (worn.OnlyLimits ? worn.Before.Zip(worn.After, (before, after) => OwnBone(before) is Component own && own && !ReadLimits(own).Same(after)).Any(edited => edited) : !string.IsNullOrEmpty(worn.written) && Describe(bone) != worn.written);

        // The body moves the cord that is drawn.
        void RelinkFollow(SkinnedMeshRenderer copy)
        {
            if (BakedVersion?.breath is not { cordShapes: > 0 } body) return;
            RemoveFollowLinks();
            LinkFollow(body, necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(IsMovingCopy).Append(copy).Distinct().ToList());
        }

        /// <summary>One PhysBone moves the cord, the pendant that hangs from it and all charms. Any of them can be missing.</summary>
        void SetPhysBone(Component bone, SavedSwing saved, Transform[] cordBones, Transform pendant, Transform[] charms)
        {
            var root = necklace.transform;
            var settings = saved.settings;
            var front = cordBones.FirstOrDefault();
            bool bends = saved.cordBones.Length > 0, oneEnd = charms.Length == 0 && !bends;
            Vector3 End(Transform node, SavedJoint joint) => node.InverseTransformPoint(root.TransformPoint(joint.end));
            SavedLimits Limits(Transform node, SavedJoint joint) => joint.shape == LimitShape.Cone ? ConeOf(node, End(node, joint), root.TransformDirection(joint.axis), joint.degrees)
                : SquareOf(joint.shape, joint.degrees, joint.side, Vector3.Angle(joint.end - joint.pivot, joint.axis));
            var tip = pendant ? pendant : front ? cordBones[^1] : charms[0];
            // What each level of bones gets. A bone that stays still gets the same as the next level.
            SavedLimits[] levels;
            // The levels with bones of a cord that bends.
            int cordStart = 0, cordEnd = 0, pendantEnd = 0;
            if (bends)
            {
                var all = new List<SavedLimits>();
                if (charms.Length > 0) all.AddRange(Enumerable.Repeat(Limits(charms[0], saved.charms[0]), 2));
                cordStart = all.Count;
                all.Add(Limits(front, saved.cordBones[UpperBone]));
                all.AddRange(Enumerable.Repeat(Limits(cordBones[LowerBone], saved.cordBones[LowerBone]), cordBones.Length > 2 ? 2 : 1));
                cordEnd = all.Count;
                if (pendant) all.Add(Limits(pendant, saved.pendant));
                pendantEnd = all.Count;
                if (saved.Falls && cordBones.Length > 2) all.Add(Limits(cordBones[LeftSide], saved.cordBones[LeftSide]));
                levels = all.ToArray();
            }
            else
            {
                var first = front ? Limits(front, saved.cord) : pendant ? Limits(pendant, saved.pendant) : Limits(charms[0], saved.charms[0]);
                var last = pendant ? Limits(pendant, saved.pendant) : first;
                // The charms come last.
                levels = oneEnd ? new[] { first, last } : new[] { first, first, last, Limits(charms[0], saved.charms[0]) };
            }
            using var values = new SerializedObject(bone);
            // The first bone reads the start of a curve and the last bone reads its end.
            void Each(string name, string curve, IEnumerable<float> at)
            {
                var all = at.ToArray();
                float most = all.OrderByDescending(Mathf.Abs).First();
                values.FindProperty(name).floatValue = most;
                values.FindProperty(curve).animationCurveValue = all.All(value => value == most) ? new AnimationCurve() : Line(all.Select(value => value / most).ToArray());
            }
            static AnimationCurve Line(float[] at)
            {
                float Slope(int i) => i < 0 || i >= at.Length - 1 ? 0 : (at[i + 1] - at[i]) * (at.Length - 1);
                return new AnimationCurve(at.Select((value, i) => new Keyframe((float)i / (at.Length - 1), value, Slope(i - 1), Slope(i))).ToArray());
            }
            void Set(string name, float value) => values.FindProperty(name).floatValue = value;
            void Choose(string name, int value) => values.FindProperty(name).intValue = value;
            IEnumerable<float> OfCord(float cord, float others) => levels.Select((_, i) => i >= cordStart && i < cordEnd || bends && i >= pendantEnd ? cord : others);
            // In Play mode, Unity adds PhysBones as version 1.0, which moves differently from the 1.1 that an upload gets.
            Choose("version", 1);
            values.FindProperty("endpointPosition").vector3Value = oneEnd ? End(tip, pendant ? saved.pendant : saved.cord) : Vector3.down;
            Choose("limitType", levels[0].type);
            Each("maxAngleX", "maxAngleXCurve", levels.Select(level => level.x));
            Each("maxAngleZ", "maxAngleZCurve", levels.Select(level => level.z));
            Each("limitRotation.x", "limitRotationXCurve", levels.Select(level => level.turn.x));
            Each("limitRotation.y", "limitRotationYCurve", levels.Select(level => level.turn.y));
            Each("limitRotation.z", "limitRotationZCurve", levels.Select(level => level.turn.z));
            Each("pull", "pullCurve", OfCord(settings.CordPull, settings.Pull));
            Each("spring", "springCurve", OfCord(settings.CordSpring, settings.Bounce));
            Set("gravity", settings.Gravity);
            // At 1, everything hangs exactly as it was fitted while the avatar stands. A cord that falls rests in the corner of its limit,
            // so it stays there anyway, and comes off the chest sooner with less.
            Set("gravityFalloff", saved.Falls ? .3f : 1);
            Set("immobile", settings.Immobile);
            // The bone of the cord starts inside the neck, where a hand would push it by accident. It gets thicker towards the pendant.
            if (oneEnd)
            {
                Set("radius", saved.pendant.radius / Mathf.Max(1e-6f, Mathf.Abs(tip.lossyScale.x)));
                values.FindProperty("radiusCurve").animationCurveValue = front && pendant
                    ? new AnimationCurve(new Keyframe(0, 0, 0, 2), new Keyframe(.5f, 1, 2, 0), new Keyframe(1, 1, 0, 0)) : new AnimationCurve();
            }
            else
            {
                // These bones have the size of their part, and a radius grows with its bone.
                float size = Mathf.Max(1e-6f, Mathf.Abs(root.lossyScale.x));
                float Thick(SavedJoint joint) => joint.Moves ? joint.radius / (Vector3.Distance(joint.pivot, joint.end) * size) : 0;
                float charm = saved.charms.Select(Thick).DefaultIfEmpty().Average();
                // A hand can touch a bone if the radius at its end is above 0. That is where the next level reads its start, so there is one value more than levels.
                Each("radius", "radiusCurve", bends ? Enumerable.Range(0, levels.Length + 1).Select(i => i == pendantEnd ? Thick(saved.pendant) : i is 1 or 2 ? charm : 0)
                    : new[] { 0, 0, Thick(saved.pendant), charm });
            }
            bool hangs = pendant || charms.Length > 0;
            Choose("allowCollision", hangs && settings.touch ? 1 : 0);
            Choose("allowGrabbing", hangs && settings.grab ? 1 : 0);
            Choose("allowPosing", 0);
            // Whatever else is inside the last object comes along.
            var ignored = values.FindProperty("ignoreTransforms");
            ignored.arraySize = tip.childCount;
            for (int i = 0; i < tip.childCount; i++) ignored.GetArrayElementAtIndex(i).objectReferenceValue = tip.GetChild(i);
            Choose("multiChildType", 0);
            values.ApplyModifiedPropertiesWithoutUndo();
        }

        void TakeOffSwing(bool restore)
        {
            var worn = HasPhysBones ? WornSwing : null;
            if (worn is { OnlyLimits: true })
            {
                foreach (var limits in worn.Before) if (OwnBone(limits) is Component own && own) WriteLimits(own, limits);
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
