using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Jabulba.AvatarAccessoryFitter
{
    [Serializable]
    public sealed class SetupOverride
    {
        [SerializeField] internal string targetId;
        [SerializeField] string path, value, referenceId;

        public Object Target => NecklaceHistory.Resolve<Object>(targetId);
        public string Path => path;
        public string Value => value;
        public Object Reference => string.IsNullOrEmpty(referenceId) ? null : NecklaceHistory.Resolve<Object>(referenceId);

        internal SetupOverride(Object target, PropertyModification change)
        {
            targetId = NecklaceHistory.Id(target);
            path = change.propertyPath;
            value = change.value;
            if (change.objectReference) referenceId = NecklaceHistory.Id(change.objectReference);
        }

        internal static IEnumerable<SetupOverride> Capture(Object target)
        {
            var instance = PrefabUtility.GetOutermostPrefabInstanceRoot(target);
            if (!instance) yield break;
            var prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance);
            var source = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(target, prefabPath);
            if (!source) yield break;
            foreach (var change in PrefabUtility.GetPropertyModifications(instance))
                if (change.target == source) yield return new SetupOverride(target, change);
        }
    }

    [Serializable]
    public sealed class Placement
    {
        [SerializeField] string id, parentId;
        [SerializeField] bool capturedParent;
        [SerializeField] Vector3 localPosition, localScale;
        [SerializeField] Quaternion localRotation;

        internal string TransformId => id;
        internal string ParentId => capturedParent ? parentId : null;
        public Transform Transform => NecklaceHistory.Resolve<Transform>(id);
        public Vector3 LocalPosition => localPosition;
        public Quaternion LocalRotation => localRotation;
        public Vector3 LocalScale => localScale;

        internal Placement(Transform transform)
        {
            id = NecklaceHistory.Id(transform);
            parentId = NecklaceHistory.ParentId(transform);
            capturedParent = true;
            localPosition = transform.localPosition;
            localRotation = transform.localRotation;
            localScale = transform.localScale;
        }
    }

    [Serializable]
    public sealed class CordSetup
    {
        [SerializeReference] Placement pendant, pivot, clasp, pendantRenderer;
        [SerializeField] Placement[] candidates;
        // The charms and the bones inside the necklace that the fit moves, the innermost first.
        [SerializeField] Placement[] bones;
        [SerializeField] Mesh mesh;
        [SerializeField] Bounds localBounds;
        [SerializeField] SetupOverride[] overrides;
        [SerializeField] string transformId, meshOwnerId;
        [SerializeField] string rootParentId, cordParentId;
        [SerializeField] bool capturedParents;

        internal string RootParentId => capturedParents ? rootParentId : null;
        internal string CordParentId => capturedParents ? cordParentId : null;
        [SerializeField] float[] blendShapeWeights;
        [SerializeField] Vector3 localPosition, localScale, rootPosition, rootScale;
        [SerializeField] Quaternion localRotation, rootRotation;

        public Placement Pendant => pendant;
        public Placement Pivot => pivot;
        public Placement Clasp => clasp;
        public Mesh Mesh => mesh;
        public Bounds LocalBounds => localBounds;
        public IReadOnlyList<float> BlendShapeWeights => blendShapeWeights;
        public bool MeshOverride => MeshOwnerOverrides.Contains("m_Mesh");
        public IReadOnlyList<SetupOverride> Overrides => overrides;
        public IReadOnlyList<string> TransformOverrides => Paths(transformId);
        public IReadOnlyList<string> MeshOwnerOverrides => Paths(meshOwnerId);
        public Vector3 LocalPosition => localPosition;
        public Quaternion LocalRotation => localRotation;
        public Vector3 LocalScale => localScale;
        public Vector3 RootPosition => rootPosition;
        public Quaternion RootRotation => rootRotation;
        public Vector3 RootScale => rootScale;

        // Unpacking or copying can leave the necklace in another prefab, or in none.
        // The recorded overrides then say nothing about it, only the recorded values do.
        [SerializeField] bool otherPrefab;

        /// <summary>The object is still in the prefab instance whose overrides were recorded.</summary>
        internal bool RecordsOverridesOf(Object target)
        {
            string id = NecklaceHistory.Id(target);
            ulong instance = NecklaceHistory.Instance(id);
            return !otherPrefab && instance != 0 && (overrides.Any(change => change.targetId == id) ||
                ActiveParts().Select(pair => pair.part).Concat(candidates ?? Array.Empty<Placement>())
                    .Select(part => part.TransformId).Append(transformId).Append(meshOwnerId)
                    .Any(known => NecklaceHistory.Instance(known) == instance));
        }

        internal void CompareWith(CordSetup source)
        {
            // Copies of one prefab share the object's own half of the id.
            bool Matches(string mine, string theirs) => GlobalObjectId.TryParse(mine, out var a) &&
                GlobalObjectId.TryParse(theirs, out var b) && a.targetObjectId == b.targetObjectId;
            otherPrefab |= NecklaceHistory.Instance(source.transformId) != 0 && !Matches(transformId, source.transformId);
        }

        string[] Paths(string id) => overrides.Where(o => o.targetId == id).Select(o => o.Path).ToArray();

        internal IEnumerable<(string label, Placement part)> ActiveParts(bool includeCandidates = false)
        {
            if (pendant != null) yield return ("Pendant", pendant);
            if (pivot != null) yield return ("Swing pivot", pivot);
            if (clasp != null) yield return ("Clasp", clasp);
            if (pendantRenderer != null) yield return ("Pendant renderer", pendantRenderer);
            foreach (var bone in bones ?? Array.Empty<Placement>()) yield return (bone.Transform is Transform node && node && node.GetComponent<Renderer>() ? "Charm" : "Bone", bone);
            // A detail ignored in this version can have a role in the next one.
            if (includeCandidates)
                foreach (var detail in candidates ?? Array.Empty<Placement>())
                    if (detail.Transform is Transform item && item) yield return (item.name, detail);
        }

        internal bool IsBone(Placement part) => bones != null && Array.IndexOf(bones, part) >= 0;

        internal PieceRole RoleOf(Placement part) => part == clasp ? PieceRole.Clasp : IsBone(part) ? PieceRole.Cord : PieceRole.Pendant;

        internal Placement PlacementFor(string id) =>
            ActiveParts().Select(pair => pair.part).FirstOrDefault(p => NecklaceHistory.Same(p.TransformId, id)) ??
            candidates?.FirstOrDefault(p => NecklaceHistory.Same(p.TransformId, id));

        // Keep the pre-fit mesh, bounds and placements. Sliders (including
        // any prefab overrides) belong to the chosen version.
        internal CordSetup WithAdjustments(CordSetup version)
        {
            var copy = (CordSetup)MemberwiseClone();
            copy.blendShapeWeights = version.blendShapeWeights;
            bool Slider(SetupOverride change) => change.targetId == meshOwnerId &&
                change.Path.StartsWith("m_BlendShapeWeights.");
            copy.overrides = overrides.Where(change => !Slider(change))
                .Concat(version.overrides.Where(Slider)).ToArray();
            return copy;
        }

        // Histories from plain-cord bakes may predate a renderer, or have
        // no placement records at all. Preserve its pose before its first
        // rigid bake, without replacing any previously captured choices.
        internal CordSetup WithMissingPlacements(CordSetup before, bool original = false)
        {
            var missing = before.ActiveParts().Select(item => item.part)
                .Where(p => PlacementFor(p.TransformId) == null).ToArray();
            if (missing.Length == 0) return this;
            var copy = (CordSetup)MemberwiseClone();
            var extra = new List<Placement>(candidates ?? Array.Empty<Placement>());
            void Include(ref Placement field, Placement part)
            {
                if (part == null || !missing.Contains(part)) return;
                if (original && field == null) field = part;
                else extra.Add(part);
            }
            Include(ref copy.pendant, before.pendant);
            Include(ref copy.pivot, before.pivot);
            Include(ref copy.clasp, before.clasp);
            Include(ref copy.pendantRenderer, before.pendantRenderer);
            extra.AddRange(missing.Where(before.IsBone));
            copy.candidates = extra.ToArray();
            copy.overrides = overrides.Concat(before.overrides.Where(change =>
                missing.Any(p => p.TransformId == change.targetId))).ToArray();
            return copy;
        }

        internal CordSetup(GameObject root, Renderer cord, Component owner, Transform pendantRoot = null,
            Transform swingPivot = null, Transform claspRoot = null, IEnumerable<Transform> external = null,
            Transform ornament = null, int? sliders = null, IEnumerable<Transform> bones = null)
        {
            mesh = NecklaceFitter.SharedMesh(cord);
            localBounds = cord.localBounds;
            blendShapeWeights = cord is SkinnedMeshRenderer skinned ?
                Enumerable.Range(0, sliders ?? mesh.blendShapeCount).Select(skinned.GetBlendShapeWeight).ToArray() : Array.Empty<float>();
            capturedParents = true;
            rootParentId = NecklaceHistory.ParentId(root.transform);
            cordParentId = NecklaceHistory.ParentId(cord.transform);
            transformId = NecklaceHistory.Id(cord.transform);
            meshOwnerId = NecklaceHistory.Id(owner);
            var targets = new HashSet<Object> { cord, owner };
            Placement Capture(Transform part)
            {
                if (!part) return null;
                targets.Add(part);
                return new Placement(part);
            }
            pendant = Capture(pendantRoot);
            pivot = Capture(swingPivot);
            clasp = Capture(claspRoot);
            if (ornament && ornament != pendantRoot && ornament != swingPivot && ornament != cord.transform)
                pendantRenderer = Capture(ornament);
            this.bones = bones?.Where(bone => !targets.Contains(bone)).Select(Capture).ToArray();
            // A creator can assign a role to a previously ignored renderer.
            // Remember the candidate poses now, but restore only used ones.
            candidates = external?.Distinct().Where(t => !targets.Contains(t)).Select(Capture).ToArray();
            for (var t = cord.transform; t; t = t.parent)
            {
                targets.Add(t);
                targets.Add(t.gameObject);
                if (t == root.transform) break;
            }
            overrides = targets.SelectMany(SetupOverride.Capture).ToArray();
            localPosition = cord.transform.localPosition;
            localRotation = cord.transform.localRotation;
            localScale = cord.transform.localScale;
            rootPosition = root.transform.localPosition;
            rootRotation = root.transform.localRotation;
            rootScale = root.transform.localScale;
        }
    }

    [Serializable]
    internal sealed class PieceAssignment
    {
        [SerializeField] internal PieceRole role;
        [SerializeField] internal string rendererId;
        // A fit that is made during the upload is stored in the scene and needs no id.
        [SerializeField] internal Renderer renderer;
        [SerializeField] internal int firstIndex;

        internal PieceAssignment(NecklacePiece piece)
        {
            role = piece.Role;
            rendererId = NecklaceHistory.Id(piece.Renderer);
            firstIndex = piece.SourceIndices[0];
        }

        internal static PieceAssignment InScene(NecklacePiece piece) => new() { role = piece.Role, renderer = piece.Renderer, firstIndex = piece.SourceIndices[0] };

        PieceAssignment() { }

        internal bool Is(NecklacePiece piece) => firstIndex == piece.SourceIndices[0] &&
            (string.IsNullOrEmpty(rendererId) ? renderer == piece.Renderer : NecklaceHistory.Same(rendererId, NecklaceHistory.Id(piece.Renderer)));
    }

    [Serializable]
    public sealed class FitVersion
    {
        [SerializeField] internal FailedFitCheck[] failures;
        [SerializeField] internal string[] advisories;
        public IReadOnlyList<string> Advisories => advisories ?? Array.Empty<string>();
        public IReadOnlyList<FailedFitCheck> FailedChecks => failures ?? Array.Empty<FailedFitCheck>();
        public IReadOnlyList<string> Failures => FailedChecks.Select(check => check.Message).ToArray();
        [SerializeField] internal string meshGuid;
        [SerializeField] internal CordSetup setup;
        [SerializeField] internal float requestedClearanceMm;
        [SerializeField] internal bool overrideClaspClearance, overridePendantClearance;
        [SerializeField] internal float claspClearanceMm, pendantClearanceMm;
        [SerializeField] internal float frontDropMm, horizontalShiftMm, drapeWidthMm;
        [SerializeField] internal float rightShoulderLiftMm, leftShoulderLiftMm;
        [SerializeField] internal LiftSpan rightShoulderSpan, leftShoulderSpan;
        // Fits from before the necklace could lie on fur have none of these, and sink in.
        [SerializeField] internal float fur, pendantFur;
        [SerializeField] internal bool furAtBack, overridePendantFur, pressFur;
        [SerializeField] internal double measuredClearanceMm;
        [SerializeField] internal bool manual;
        [SerializeField] internal Vector3[] landmarks, guides;
        [SerializeField] internal CordTrace.MarkAnchor[] anchors;
        [SerializeField] internal PieceAssignment[] pieces;
        [SerializeField] internal NecklaceFitter.SavedSurface[] surfaces;
        // The name is from when only breathing could be followed. Saved fits need it.
        [SerializeField] internal SavedFollow breath;
        [SerializeField] internal SavedSwing swing;
        // Fits from before there was a choice for each shape follow one animation.
        [SerializeField] internal FollowMode follow;
        [SerializeField] internal string[] followExceptions = Array.Empty<string>();

        internal FitVersion Copy() => (FitVersion)MemberwiseClone();

        public Mesh Mesh => setup?.Mesh;
        public string MeshGuid => meshGuid;
        public CordSetup Setup => setup;
        public float RequestedClearanceMm => requestedClearanceMm;
        public float? PendantClearanceOverrideMm => overridePendantClearance ? pendantClearanceMm : null;
        public float? ClaspClearanceOverrideMm => overrideClaspClearance ? claspClearanceMm : null;
        public float FrontDropMm => frontDropMm;
        public float DrapeWidthMm => drapeWidthMm;
        public float HorizontalShiftMm => horizontalShiftMm;
        public LiftSpan RightShoulderSpan => rightShoulderSpan;
        public LiftSpan LeftShoulderSpan => leftShoulderSpan;
        public float RightShoulderLiftMm => rightShoulderLiftMm;
        public float LeftShoulderLiftMm => leftShoulderLiftMm;
        public double MeasuredClearanceMm => measuredClearanceMm;
        public IReadOnlyList<Vector3> Landmarks => landmarks;
        public IReadOnlyList<Vector3> Guides => guides;
        public IReadOnlyList<PieceRole> Roles => pieces.Select(p => p.role).ToArray();
        public IEnumerable<GameObject> SurfaceObjects => surfaces.Select(s => NecklaceHistory.Resolve<GameObject>(s.id));
    }

    // The scene references only the fitted mesh. The independent Editor asset
    // uses scene IDs so it survives closing a scene and deleting a fitted mesh.
    internal sealed partial class NecklaceHistory : ScriptableObject
    {
        internal const string Output = "Assets/AvatarAccessoryFitter";
        [SerializeField] internal string rendererId, rootId;
        [SerializeField] internal CordSetup original;
        [SerializeField] internal List<FitVersion> versions = new();
        [SerializeField] internal bool attachesByHand;

        internal IEnumerable<(string label, Placement part)> RigidParts(CordSetup setup, FitVersion destination = null)
        {
            // Backfilled poses let old versions reset parts added later.
            // Only roles used by the requested fit require a surviving part.
            var seen = new HashSet<string>();
            if (destination != null)
                foreach (var (label, part) in destination.Setup.ActiveParts())
                {
                    if (destination.Roles.Contains(destination.Setup.RoleOf(part)) && seen.Add(Key(part.TransformId)))
                        yield return (label, part);
                }
            foreach (var (label, part) in versions.SelectMany(v => v.Setup.ActiveParts()))
            {
                if (!seen.Add(Key(part.TransformId))) continue;
                var placement = setup.PlacementFor(part.TransformId);
                if (placement?.Transform) yield return (label, placement);
            }
        }

        // A retained displacement is indexed by the original vertex order.
        // Keep the visible fit selectable if reimport changed that topology.
        internal static bool SameTopology(Mesh source, FitVersion fit)
        {
            var fitted = fit.Mesh;
            if (source.vertexCount != fitted.vertexCount || source.subMeshCount != fitted.subMeshCount ||
                source.bindposeCount != fitted.bindposeCount || source.blendShapeCount + (fit.breath?.cordShapes ?? 0) != fitted.blendShapeCount)
                return false;
            // Every repaint asks this, so read the indices without copying them to managed memory.
            using var data = MeshUtility.AcquireReadOnlyMeshData(new[] { source, fitted });
            for (int i = 0; i < source.subMeshCount; i++)
            {
                SubMeshDescriptor a = data[0].GetSubMesh(i), b = data[1].GetSubMesh(i);
                if (a.topology != b.topology || a.indexCount != b.indexCount) return false;
                using var first = new NativeArray<int>(a.indexCount, Allocator.Temp);
                using var second = new NativeArray<int>(b.indexCount, Allocator.Temp);
                data[0].GetIndices(first, i);
                data[1].GetIndices(second, i);
                if (!first.AsReadOnlySpan().SequenceEqual(second.AsReadOnlySpan())) return false;
            }
            return true;
        }

        internal bool ChangedTopology(Mesh assigned) =>
            original.Mesh && WornAs(assigned) is FitVersion fit && !SameTopology(original.Mesh, fit);

        FitVersion WornAs(Mesh assigned) => assigned ? versions.Find(v => v.Mesh == assigned) : null;

        internal Mesh SourceFor(Mesh assigned) =>
            original.Mesh && WornAs(assigned) is FitVersion fit && SameTopology(original.Mesh, fit)
                ? original.Mesh : assigned;

        internal static string ParentId(Transform node) => node.parent ? Id(node.parent) : string.Empty;

        internal static string Id(Object item) => Building ? Live + item.GetInstanceID() : GlobalObjectId.GetGlobalObjectIdSlow(item).ToString();

        internal static string PathFor(string rendererId) => $"{Output}/Editor/{rendererId}.asset";
    }

    public sealed partial class NecklaceFitter
    {
        [Serializable]
        internal sealed class SavedSurface
        {
            [SerializeField] internal string id, label;
            // Only for a fit that is made during the upload, which has no id here.
            [SerializeField] internal GameObject source;
            [SerializeField] internal bool includeByDefault;
            [SerializeField] internal float sink;
            [SerializeField] internal SurfacePieceChoice[] overrides;
        }

        IEnumerable<Transform> PlacementCandidates()
        {
            foreach (var renderer in pieces.Select(p => p.Renderer).Distinct())
            {
                if (renderer == cord) continue;
                for (var node = renderer.transform; node && node != necklace.transform; node = node.parent)
                    yield return node;
            }
        }

        // The shapes of the body are added after the necklace's own sliders and are none of them.
        CordSetup CaptureSetup(Component owner, CordFitPreview preview, int? sliders = null) => new(necklace, cord, owner,
            PendantRoot(preview), preview.SwingPivot, ClaspRoot(preview), PlacementCandidates(),
            preview.Pendant?.Renderer.transform, sliders ?? SourceMesh(cord).blendShapeCount, CharmRoots(preview).Select(item => item.node).Concat(BonesToFit().Reverse()));

        FitVersion CaptureVersion(Component owner, string meshGuid, CordFitPreview preview, int sliders)
        {
            var result = CaptureChoices();
            result.meshGuid = meshGuid;
            result.setup = CaptureSetup(owner, preview, sliders);
            return result;
        }

        FitVersion CaptureChoices(bool inScene = false) => new()
        {
            requestedClearanceMm = requestedClearanceMm,
            overrideClaspClearance = overrideClaspClearance,
            overridePendantClearance = overridePendantClearance,
            claspClearanceMm = claspClearanceMm,
            pendantClearanceMm = pendantClearanceMm,
            frontDropMm = frontDropMm,
            drapeWidthMm = drapeWidthMm,
            fur = fur,
            furAtBack = furAtBack,
            overridePendantFur = overridePendantFur,
            pendantFur = pendantFur,
            pressFur = pressFur,
            horizontalShiftMm = horizontalShiftMm,
            rightShoulderSpan = rightShoulderSpan,
            leftShoulderSpan = leftShoulderSpan,
            rightShoulderLiftMm = rightShoulderLiftMm,
            leftShoulderLiftMm = leftShoulderLiftMm,
            manual = manual,
            breath = new SavedFollow { clip = Following == FollowMode.OneAnimation ? breathing : null },
            follow = Following,
            followExceptions = followExceptions.ToArray(),
            landmarks = landmarks.ToArray(),
            guides = guides.ToArray(),
            anchors = landmarks.Concat(guides).Select(mark => new CordTrace.MarkAnchor(mark, geometry)).ToArray(),
            pieces = pieces.Select(p => inScene ? PieceAssignment.InScene(p) : new PieceAssignment(p)).ToArray(),
            surfaces = surfaceChoices.Select(choice => new SavedSurface
            {
                id = inScene ? null : NecklaceHistory.Id(choice.Source),
                source = inScene ? choice.Source : null,
                label = choice.Source.name,
                includeByDefault = choice.includeByDefault,
                sink = choice.sink,
                overrides = choice.overrides.ToArray()
            }).ToArray()
        };
    }
}
