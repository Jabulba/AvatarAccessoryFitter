using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>A mesh on the avatar that comes near the neck.</summary>
    public readonly struct AvatarMesh
    {
        public GameObject Source { get; }
        /// <summary>Share of the way around the neck or upper chest that this mesh covers.</summary>
        public float Coverage { get; }
        /// <summary>The mesh goes around the body, so a necklace would rest on it.</summary>
        public bool Supports { get; }
        /// <summary>The mesh is named like fur, hair or feathers.</summary>
        public bool IsFur { get; }

        internal AvatarMesh(GameObject source, float coverage)
        {
            Source = source;
            Coverage = coverage;
            IsFur = IsNamedLikeFur(source.name);
            Supports = coverage >= .75f && !IsFur;
        }

        internal static bool IsNamedLikeFur(string name) => Fur.IsMatch(name);

        // Fur and hair move aside for a cord. They can still be chosen by hand.
        static readonly Regex Fur = new("hair|fur|fluff|mane|tuft|whisker|feather|fthr", RegexOptions.IgnoreCase);
    }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] GameObject avatar;

        internal bool HasFittingSurface => surfaceChoices.Count > 0;
        bool UsesSurfaceOutside(GameObject root) => surfaceChoices.Exists(choice => choice.Source && !choice.Source.transform.IsChildOf(root.transform));
        internal bool KnowsMeshes => surfaceChoices.TrueForAll(choice => choice.Known);

        const string BoneProblem = "The fit is on the avatar or one of its bones. Remove Fitted Necklace there and apply the fit to the necklace itself.";

        // An older fit may already be on a bone, even if a different avatar is now selected.
        bool OnAvatarBone => necklace && IsAvatarBone(necklace.transform, AvatarAround(necklace.transform.parent) ?? Avatar);

        // A joint outside the humanoid map can still move the body. A necklace may have
        // a skeleton of its own, so only consider meshes outside the candidate root.
        internal static bool IsAvatarBone(Transform root, GameObject avatar)
        {
            if (!avatar || !root.IsChildOf(avatar.transform)) return false;
            if (root == avatar.transform) return true;
            var rig = avatar.GetComponent<Animator>();
            if (rig && rig.avatar && rig.isHuman)
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                    if (rig.GetBoneTransform((HumanBodyBones)i) == root) return true;
            return avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(skin =>
                !skin.transform.IsChildOf(root) && skin.bones.Any(bone => bone && bone.IsChildOf(root)));
        }

        /// <summary>The avatar this necklace is fitted on, chosen directly or implied by its fitting surface.</summary>
        public GameObject Avatar
        {
            get
            {
                var sources = surfaceChoices.Select(choice => choice.Source);
                return AvatarNeck.Find(sources)?.Avatar.gameObject ?? (avatar ? avatar : null);
            }
        }

        /// <summary>Choose an avatar and rest the necklace on the meshes around its neck.</summary>
        public void SelectAvatar(GameObject chosen)
        {
            if (chosen && (EditorUtility.IsPersistent(chosen) || !chosen.scene.IsValid())) return;
            var root = chosen ? AvatarNeck.Find(new[] { chosen })?.Avatar.gameObject ?? chosen : null;
            if (root && root == Avatar && surfaceChoices.Count > 0) return;
            var meshes = root ? MeshesNearNeck(root) : new List<AvatarMesh>();
            Record("Choose avatar");
            avatar = root;
            surfaceChoices.Clear();
            leftAlone.Clear();
            var resting = meshes.Where(mesh => mesh.Supports).ToList();
            // An unusual body still needs something to rest on. Offer the best match.
            if (resting.Count == 0) resting.AddRange(meshes.Take(1));
            foreach (var mesh in resting) surfaceChoices.Add(new SurfaceChoice(mesh.Source));
        }

        public bool RestsOn(GameObject source) => surfaceChoices.Exists(choice => choice.Source == source);

        public void SetRestsOn(GameObject source, bool rests)
        {
            if (rests)
            {
                AddFittingSurface(source);
                leftAlone.Remove(source);
            }
            else if (surfaceChoices.FindIndex(choice => choice.Source == source) is var index and >= 0)
            {
                RemoveFittingSurface(index);
                leftAlone.Add(source);
            }
        }

        /// <summary>Visible meshes near the neck, the ones that go furthest around it first.</summary>
        public List<AvatarMesh> MeshesNearNeck(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>()
                .Where(renderer => renderer.enabled && SharedMesh(renderer) &&
                    (!necklace || !renderer.transform.IsChildOf(necklace.transform))).ToArray();
            if (AvatarNeck.Find(new[] { root }) is not AvatarNeck neck)
                // Without a skeleton there is no neck to look for. Offer the largest meshes.
                return renderers.OrderByDescending(renderer => renderer.bounds.size.sqrMagnitude)
                    .Select((renderer, i) => new AvatarMesh(renderer.gameObject, i == 0 ? 1 : 0)).ToList();
            return renderers.Select(renderer => new AvatarMesh(renderer.gameObject, CoverageAround(neck, renderer)))
                .Where(mesh => mesh.Coverage > 0).OrderByDescending(mesh => mesh.Coverage).ToList();
        }

        // Cut the mesh at a few heights and see how much of the way around the body each cut goes.
        static float CoverageAround(AvatarNeck neck, Renderer renderer)
        {
            const int angles = 36, slices = 6;
            var reach = new Bounds(neck.Neck - Vector3.up * neck.Shoulders * .15f, Vector3.one * neck.Shoulders * 1.4f);
            if (!renderer.bounds.Intersects(reach)) return 0;
            var vertices = PosedVertices(renderer);
            var triangles = SharedMesh(renderer).triangles;
            var world = renderer.transform.localToWorldMatrix;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = world.MultiplyPoint3x4(vertices[i]) - neck.Neck;
            var covers = new float[slices];
            System.Threading.Tasks.Parallel.For(0, slices, slice =>
            {
                // From partway up the neck down to the collarbones.
                float height = Mathf.Lerp((neck.Head.y - neck.Neck.y) * .5f, -neck.Shoulders * .35f, slice / (slices - 1f));
                var hit = new bool[angles];
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                    if (a.y > height == b.y > height && b.y > height == c.y > height) continue;
                    Vector3? first = null;
                    Cut(a, b);
                    Cut(b, c);
                    Cut(c, a);

                    void Cut(Vector3 p, Vector3 q)
                    {
                        if (p.y > height == q.y > height) return;
                        var point = Vector3.Lerp(p, q, (height - p.y) / (q.y - p.y));
                        if (first is not Vector3 start) { first = point; return; }
                        // Short steps along the cut mark every direction it passes.
                        int steps = 1 + Mathf.CeilToInt(Vector3.Distance(start, point) / (neck.Shoulders * .02f));
                        for (int step = 0; step <= steps; step++) Mark(Vector3.Lerp(start, point, (float)step / steps));
                    }
                }
                covers[slice] = hit.Count(covered => covered) / (float)angles;

                void Mark(Vector3 point)
                {
                    float x = Vector3.Dot(point, neck.Right), z = Vector3.Dot(point, neck.Forward);
                    if (x * x + z * z > neck.Shoulders * neck.Shoulders * .6f) return;
                    hit[(int)(Mathf.Repeat(Mathf.Atan2(x, z) / (2 * Mathf.PI), 1) * angles) % angles] = true;
                }
            });
            return covers.Max();
        }

        /// <summary>Avatars with a humanoid rig, and any other object that VRChat uploads as an avatar.</summary>
        internal static List<GameObject> AvatarsInScene(FindObjectsInactive inactive = FindObjectsInactive.Exclude) =>
            FindObjectsByType<Animator>(inactive, FindObjectsSortMode.None)
            .Where(animator => AvatarNeck.Find(new[] { animator.gameObject })?.Avatar == animator)
            .Select(animator => animator.gameObject)
            .Concat(Descriptor == null ? Array.Empty<GameObject>() : FindObjectsByType(Descriptor, inactive, FindObjectsSortMode.None).Select(item => ((Component)item).gameObject))
            .Distinct().OrderBy(root => root.name).ToList();

        internal static GameObject AvatarOf(GameObject part)
        {
            var avatars = AvatarsInScene(FindObjectsInactive.Include);
            for (var node = part.transform; node; node = node.parent)
                if (avatars.Contains(node.gameObject)) return node.gameObject;
            return null;
        }

        // The VRChat SDK is optional.
        static readonly Type Descriptor = TypeCache.GetTypesDerivedFrom<MonoBehaviour>().FirstOrDefault(type => type.Name == "VRCAvatarDescriptor");

        /// <summary>The avatar this necklace most likely belongs to, or null when it is not clear.</summary>
        internal GameObject SuggestAvatar(GameObject preferred)
        {
            if (!necklace) return null;
            if (AvatarNeck.Find(new[] { necklace }) is AvatarNeck parent) return parent.Avatar.gameObject;
            if (preferred && preferred.activeInHierarchy) return preferred;
            var avatars = AvatarsInScene();
            return avatars.Count == 1 ? avatars[0] : preferred ? preferred : null;
        }

        /// <summary>The scene holds objects that cannot be saved with a fit until the scene itself is saved.</summary>
        internal bool NeedsSceneSave => necklace && (!HasSceneId(necklace) || cord && !HasSceneId(cord) ||
            surfaceChoices.Any(choice => choice.Source && !HasSceneId(choice.Source)));
    }
}
