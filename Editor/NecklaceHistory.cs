using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Jabulba.AvatarAccessoryFitter
{
    [Serializable]
    public sealed class CordSetup
    {
        [SerializeField] Mesh mesh;
        [SerializeField] string[] transformOverrides, meshOwnerOverrides;
        [SerializeField] float[] blendShapeWeights;
        public IReadOnlyList<float> BlendShapeWeights => blendShapeWeights;
        [SerializeField] Vector3 localPosition, localScale;
        [SerializeField] Quaternion localRotation;

        public Mesh Mesh => mesh;
        public bool MeshOverride => meshOwnerOverrides.Contains("m_Mesh");
        public IReadOnlyList<string> TransformOverrides => transformOverrides;
        public IReadOnlyList<string> MeshOwnerOverrides => meshOwnerOverrides;
        public Vector3 LocalPosition => localPosition;
        public Quaternion LocalRotation => localRotation;
        public Vector3 LocalScale => localScale;

        internal CordSetup(Renderer cord, Component owner)
        {
            mesh = NecklaceFitter.SharedMesh(cord);
            blendShapeWeights = cord is SkinnedMeshRenderer skinned ?
                Enumerable.Range(0, mesh.blendShapeCount).Select(skinned.GetBlendShapeWeight).ToArray() : Array.Empty<float>();
            transformOverrides = Overrides(cord.transform).ToArray();
            meshOwnerOverrides = Overrides(owner).ToArray();
            localPosition = cord.transform.localPosition;
            localRotation = cord.transform.localRotation;
            localScale = cord.transform.localScale;
        }

        static IEnumerable<string> Overrides(Component component)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(component)) yield break;
            using var serialized = new SerializedObject(component);
            using var property = serialized.GetIterator();
            while (property.Next(true))
                if (property.prefabOverride) yield return property.propertyPath;
        }
    }

    [Serializable]
    public sealed class FitVersion
    {
        [SerializeField] internal string meshGuid;
        [SerializeField] internal CordSetup setup;
        [SerializeField] internal float requestedClearanceMm;
        [SerializeField] internal double measuredClearanceMm;
        [SerializeField] internal bool manual;
        [SerializeField] internal Vector3[] landmarks, guides;
        [SerializeField] internal PieceRole[] roles;
        [SerializeField] internal string[] renderers;
        [SerializeField] internal int[] firstIndices;
        [SerializeField] internal ClaspPathChoice claspPath;
        [SerializeField] internal NecklaceFitter.SavedSurface[] surfaces;

        public Mesh Mesh => setup.Mesh;
        public string MeshGuid => meshGuid;
        public CordSetup Setup => setup;
        public float RequestedClearanceMm => requestedClearanceMm;
        public double MeasuredClearanceMm => measuredClearanceMm;
        public IReadOnlyList<Vector3> Landmarks => landmarks;
        public IReadOnlyList<Vector3> Guides => guides;
        public IReadOnlyList<PieceRole> Roles => roles;
        public IEnumerable<GameObject> SurfaceObjects => surfaces.Select(s => NecklaceHistory.Resolve<GameObject>(s.id));
    }

    // The scene references only the fitted mesh. The independent Editor asset
    // uses scene IDs so it survives closing a scene and deleting a fitted mesh.
    internal sealed class NecklaceHistory : ScriptableObject
    {
        internal const string Output = "Assets/AvatarAccessoryFitter";
        [SerializeField] internal string rendererId, rootId;
        [SerializeField] internal CordSetup original;
        [SerializeField] internal List<FitVersion> versions = new();

        internal static string Id(Object item) => GlobalObjectId.GetGlobalObjectIdSlow(item).ToString();

        internal static T Resolve<T>(string id) where T : Object =>
            GlobalObjectId.TryParse(id, out var key) ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(key) as T : null;

        internal static string PathFor(string rendererId) => $"{Output}/Editor/{rendererId}.asset";

        internal static NecklaceHistory For(Renderer renderer)
        {
            if (!renderer || string.IsNullOrEmpty(renderer.gameObject.scene.path)) return null;
            return AssetDatabase.LoadAssetAtPath<NecklaceHistory>(PathFor(Id(renderer)));
        }
    }

    public sealed partial class NecklaceFitter
    {
        [Serializable]
        internal sealed class SavedSurface
        {
            [SerializeField] internal string id, label;
            [SerializeField] internal bool includeByDefault;
            [SerializeField] internal SurfacePieceChoice[] overrides;
        }

        FitVersion CaptureVersion(Component owner, string meshGuid) => new()
        {
            meshGuid = meshGuid,
            setup = new CordSetup(cord, owner),
            requestedClearanceMm = requestedClearanceMm,
            manual = manual,
            landmarks = landmarks.ToArray(),
            guides = guides.ToArray(),
            roles = pieces.Select(p => p.Role).ToArray(),
            renderers = pieces.Select(p => NecklaceHistory.Id(p.Renderer)).ToArray(),
            firstIndices = pieces.Select(p => p.SourceIndices[0]).ToArray(),
            claspPath = claspPath,
            surfaces = surfaceChoices.Select(choice => new SavedSurface
            {
                id = NecklaceHistory.Id(choice.Source),
                label = choice.Source.name,
                includeByDefault = choice.includeByDefault,
                overrides = choice.overrides.ToArray()
            }).ToArray()
        };
    }
}
