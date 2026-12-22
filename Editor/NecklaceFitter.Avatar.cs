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

        internal AvatarMesh(GameObject source, float coverage)
        {
            Source = source;
            Coverage = coverage;
            Supports = coverage >= .75f && !Fur.IsMatch(source.name);
        }

        // Fur and hair move aside for a cord. They can still be chosen by hand.
        static readonly Regex Fur = new("hair|fur|fluff|mane|tuft|whisker", RegexOptions.IgnoreCase);
    }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] GameObject avatar;

        internal bool HasFittingSurface => surfaceChoices.Count > 0;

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
            RecordSurfaceEdit("Choose avatar");
            avatar = root;
            surfaceChoices.Clear();
            var resting = meshes.Where(mesh => mesh.Supports).ToList();
            // An unusual body still needs something to rest on. Offer the best match.
            if (resting.Count == 0) resting.AddRange(meshes.Take(1));
            foreach (var mesh in resting) surfaceChoices.Add(new SurfaceChoice(mesh.Source));
        }

        public bool RestsOn(GameObject source) => surfaceChoices.Exists(choice => choice.Source == source);

        public void SetRestsOn(GameObject source, bool rests)
        {
            if (rests) AddFittingSurface(source);
            else if (surfaceChoices.FindIndex(choice => choice.Source == source) is var index and >= 0) RemoveFittingSurface(index);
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
            var baked = new Mesh();
            try
            {
                Vector3[] vertices;
                int[] triangles;
                if (renderer is SkinnedMeshRenderer skin)
                {
                    skin.BakeMesh(baked, true);
                    vertices = baked.vertices;
                    triangles = baked.triangles;
                }
                else
                {
                    var mesh = SharedMesh(renderer);
                    vertices = mesh.vertices;
                    triangles = mesh.triangles;
                }
                var world = renderer.transform.localToWorldMatrix;
                for (int i = 0; i < vertices.Length; i++) vertices[i] = world.MultiplyPoint3x4(vertices[i]) - neck.Neck;
                float best = 0;
                for (int slice = 0; slice < slices; slice++)
                {
                    // From partway up the neck down to the collarbones.
                    float height = Mathf.Lerp((neck.Head.y - neck.Neck.y) * .5f, -neck.Shoulders * .35f, slice / (slices - 1f));
                    var hit = new bool[angles];
                    for (int i = 0; i < triangles.Length; i += 3)
                    {
                        Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                        if (a.y > height == b.y > height && b.y > height == c.y > height) continue;
                        Vector3? first = null;
                        foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                        {
                            if (p.y > height == q.y > height) continue;
                            var point = Vector3.Lerp(p, q, (height - p.y) / (q.y - p.y));
                            if (first is not Vector3 start) { first = point; continue; }
                            // Short steps along the cut mark every direction it passes.
                            int steps = 1 + Mathf.CeilToInt(Vector3.Distance(start, point) / (neck.Shoulders * .02f));
                            for (int step = 0; step <= steps; step++) Mark(Vector3.Lerp(start, point, (float)step / steps));
                        }
                    }
                    best = Mathf.Max(best, hit.Count(covered => covered) / (float)angles);

                    void Mark(Vector3 point)
                    {
                        float x = Vector3.Dot(point, neck.Right), z = Vector3.Dot(point, neck.Forward);
                        if (x * x + z * z > neck.Shoulders * neck.Shoulders * .6f) return;
                        hit[(int)(Mathf.Repeat(Mathf.Atan2(x, z) / (2 * Mathf.PI), 1) * angles) % angles] = true;
                    }
                }
                return best;
            }
            finally { DestroyImmediate(baked); }
        }

        internal static List<GameObject> AvatarsInScene() => FindObjectsByType<Animator>(FindObjectsSortMode.None)
            .Where(animator => AvatarNeck.Find(new[] { animator.gameObject })?.Avatar == animator)
            .Select(animator => animator.gameObject).OrderBy(root => root.name).ToList();

        /// <summary>The avatar this necklace most likely belongs to, or null when it is not clear.</summary>
        internal GameObject SuggestAvatar()
        {
            if (!necklace) return null;
            if (AvatarNeck.Find(new[] { necklace }) is AvatarNeck parent) return parent.Avatar.gameObject;
            var avatars = AvatarsInScene();
            return avatars.Count == 1 ? avatars[0] : null;
        }

        /// <summary>The scene holds objects that cannot be saved with a fit until the scene itself is saved.</summary>
        internal bool NeedsSceneSave => necklace && (!HasSceneId(necklace) || cord && !HasSceneId(cord) ||
            surfaceChoices.Any(choice => choice.Source && !HasSceneId(choice.Source)));
    }
}
