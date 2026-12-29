using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Which shapes of the body the necklace follows.</summary>
    internal enum FollowMode
    {
        /// <summary>Only what one animation changes. Fits from before there was a choice for each shape are like this.</summary>
        OneAnimation,
        /// <summary>Everything but the shapes that hide something, and with the exceptions the other way around.</summary>
        All,
        /// <summary>Nothing but the exceptions.</summary>
        None,
        /// <summary>The user has not decided.</summary>
        Unset
    }

    /// <summary>How a baked fit follows the body.</summary>
    [Serializable]
    internal sealed class SavedFollow
    {
        /// <summary>A pendant that moves with the body is drawn by a skinned copy. Unity only bends skinned meshes.</summary>
        [Serializable]
        internal struct Carrier
        {
            public string rendererId;
            public Mesh mesh;
        }

        [Serializable]
        internal struct Link
        {
            public string body, shape, necklaceShape;
            /// <summary>The value the body had during the fit. With it, the necklace looks like the fit.</summary>
            public float value;
        }

        /// <summary>The breathing of fits that only follow one animation.</summary>
        [SerializeField] internal AnimationClip clip;
        [SerializeField] internal Carrier[] carriers = Array.Empty<Carrier>();
        [SerializeField] internal Link[] links = Array.Empty<Link>();
        [SerializeField] internal float travelMm;
        /// <summary>How many shapes the fitted cord has that its original does not.</summary>
        [SerializeField] internal int cordShapes;

        /// <summary>Give a mesh of the necklace the values that the body has. In game, VRCFury does that.</summary>
        internal void Pose(SkinnedMeshRenderer skin)
        {
            foreach (var link in links)
                if (skin.sharedMesh.GetBlendShapeIndex(link.necklaceShape) is var index and >= 0 && skin.GetBlendShapeWeight(index) != link.value)
                    skin.SetBlendShapeWeight(index, link.value);
        }
    }

    public sealed partial class NecklaceFitter
    {
        const string CopySuffix = " (moving)", OldCopySuffix = " (breathing)", FittedSuffix = " (fitted)";
        // Vertices that go with the pendant, or stay with the necklace.
        const int Hanging = -1, Still = -2;

        [SerializeField] FollowMode follow = FollowMode.Unset;
        [SerializeField] List<string> followExceptions = new();
        // Only for fits from before there was a choice for each shape.
        [SerializeField] AnimationClip breathing;

        [NonSerialized] ShapeValues shapeValues;
        [NonSerialized] string shapeValuesFor;
        [NonSerialized] List<BodyShape> bodyShapes;
        [NonSerialized] CordFitPreview bodyShapesFor;
        [NonSerialized] BodyFollow bodyFollow;
        [NonSerialized] string bodyFollowFor;

        FollowMode Following => follow != FollowMode.Unset ? follow : HasVRCFuryLink ? FollowMode.All : FollowMode.None;

        /// <summary>The blend shapes that change in game and move the body under this fit. The ones that move it most come first, and the ones that hide something last.</summary>
        public IReadOnlyList<BodyShape> BodyShapesUnder(CordFitPreview fit)
        {
            var avatar = Avatar;
            if (!avatar || fit == null) return Array.Empty<BodyShape>();
            var surfaces = surfaceChoices.Select(choice => choice.Source).Where(source => source).ToArray();
            string key = avatar.GetInstanceID() + " " + string.Join(" ", surfaces.Select(source => source.GetInstanceID()));
            if (shapeValues == null || shapeValuesFor != key)
            {
                (shapeValues, shapeValuesFor) = (ShapeValues.Of(avatar, surfaces), key);
                bodyShapes = null;
            }
            if (bodyShapes != null && bodyShapesFor == fit) return bodyShapes;
            bodyShapesFor = fit;
            return bodyShapes = MovingSkin(shapeValues.Changing(), fit).OrderBy(shape => shape.Hides).ThenByDescending(shape => shape.SkinMm).ToList();
        }

        /// <summary>Look at what changes on the avatar again.</summary>
        internal void ForgetBodyShapes() => shapeValues = null;

        /// <summary>Whether the necklace moves along when this shape changes in game.</summary>
        public bool Follows(BodyShape shape) => Following switch
        {
            FollowMode.OneAnimation => BreathingShapes().Contains(shape.Name),
            FollowMode.All => !shape.Hides != followExceptions.Contains(shape.Name),
            _ => followExceptions.Contains(shape.Name)
        };

        [NonSerialized] HashSet<string> breathingShapes;
        [NonSerialized] AnimationClip breathingShapesFrom;

        HashSet<string> BreathingShapes()
        {
            if (breathingShapes != null && breathingShapesFrom == breathing) return breathingShapes;
            breathingShapesFrom = breathing;
            return breathingShapes = ShapeValues.Of(breathing, Avatar, surfaceChoices.Select(choice => choice.Source)).Changing().Select(shape => shape.Name).ToHashSet();
        }

        /// <summary>Choose whether the necklace moves along with one shape.</summary>
        public void SetFollows(BodyShape shape, bool follows)
        {
            if (Follows(shape) == follows) return;
            Record("Choose body changes");
            if (Following == FollowMode.OneAnimation)
            {
                followExceptions = BreathingShapes().ToList();
                follow = FollowMode.None;
            }
            else follow = Following;
            if (!followExceptions.Remove(shape.Name)) followExceptions.Add(shape.Name);
            // The order in which the user clicked makes no other fit.
            followExceptions.Sort(StringComparer.Ordinal);
            breathing = null;
        }

        /// <summary>Follow everything that does not hide a part of the avatar, or nothing.</summary>
        public void SetFollowsAll(bool follows)
        {
            Record("Choose body changes");
            follow = follows ? FollowMode.All : FollowMode.None;
            followExceptions.Clear();
            breathing = null;
        }

        // Skin farther away than this does not hold the necklace.
        const float SkinReach = .03f;

        /// <summary>The shapes that move skin close to the necklace.</summary>
        IEnumerable<BodyShape> MovingSkin(IEnumerable<BodyShape> shapes, CordFitPreview fit)
        {
            var points = fit.Path.Concat(Some(fit.RigidParts.SelectMany(part => part.Vertices).ToArray(), 200)).ToArray();
            var around = new Bounds(points[0], Vector3.zero);
            foreach (var point in points) around.Encapsulate(point);
            around.Expand(2 * SkinReach);
            var known = new Dictionary<SkinnedMeshRenderer, (List<(int a, int b, int c, Vector3 share)> near, float scale)>();
            var moves = new Dictionary<Mesh, Vector3[]>();
            foreach (var shape in shapes.ToArray())
            {
                foreach (var skin in shape.Skins)
                {
                    var mesh = skin.sharedMesh;
                    if (!known.TryGetValue(skin, out var here)) known.Add(skin, here = Near(skin, mesh));
                    if (here.near.Count == 0) continue;
                    if (!moves.TryGetValue(mesh, out var move)) moves.Add(mesh, move = new Vector3[mesh.vertexCount]);
                    int index = mesh.GetBlendShapeIndex(shape.Name);
                    mesh.GetBlendShapeFrameVertices(index, mesh.GetBlendShapeFrameCount(index) - 1, move, null, null);
                    float most = 0;
                    foreach (var (a, b, c, share) in here.near) most = Mathf.Max(most, (move[a] * share.x + move[b] * share.y + move[c] * share.z).sqrMagnitude);
                    shape.SkinMm = Mathf.Max(shape.SkinMm, Mathf.Sqrt(most) * here.scale * 1000);
                }
                if (shape.SkinMm >= .25f) yield return shape;
            }

            (List<(int, int, int, Vector3)>, float) Near(SkinnedMeshRenderer skin, Mesh mesh)
            {
                var posed = PosedVertices(skin);
                var world = skin.transform.localToWorldMatrix;
                System.Threading.Tasks.Parallel.For(0, posed.Length, i => posed[i] = world.MultiplyPoint3x4(posed[i]));
                bool Reaches(Vector3 at) => around.Contains(at) && points.Any(point => (point - at).sqrMagnitude < SkinReach * SkinReach);
                var near = Enumerable.Range(0, posed.Length).AsParallel().Where(i => Reaches(posed[i])).Select(i => (i, i, i, Vector3.right)).ToList();
                // A simple body and a mane can have large faces with no corner near the necklace.
                var corners = mesh.triangles;
                near.AddRange(Enumerable.Range(0, corners.Length / 3).AsParallel().SelectMany(face =>
                {
                    var (a, b, c) = (corners[3 * face], corners[3 * face + 1], corners[3 * face + 2]);
                    var inside = new List<(int, int, int, Vector3)>();
                    var bounds = CordFitPreview.MovedSurface.Around(posed[a], posed[b], posed[c]);
                    int parts = Mathf.Min(Mathf.CeilToInt(bounds.size.magnitude / SkinReach), 40);
                    if (parts < 2 || !around.Intersects(bounds)) return inside;
                    for (int i = 0; i <= parts; i++)
                        for (int k = 0; k <= parts - i; k++)
                        {
                            var share = new Vector3(i, k, parts - i - k) / parts;
                            if (Reaches(posed[a] * share.x + posed[b] * share.y + posed[c] * share.z)) inside.Add((a, b, c, share));
                        }
                    return inside;
                }));
                // The bones of the body can be scaled, but near the neck all of them alike.
                var binds = mesh.bindposes;
                var bones = skin.bones;
                int bone = Array.FindIndex(bones, item => item);
                var scale = bone >= 0 && bone < binds.Length ? bones[bone].localToWorldMatrix * binds[bone] : world;
                return (near, Mathf.Pow(Mathf.Abs(scale.determinant), 1 / 3f));
            }
        }

        /// <summary>Where this fit goes when the body changes. This can take a few seconds the first time. Null when it stays still.</summary>
        public BodyFollow PreviewFollow(CordFitPreview fit) => PreviewFollow(fit, BodyShapesUnder(fit).Where(Follows).ToArray());

        internal BodyFollow PreviewFollow(CordFitPreview fit, IReadOnlyList<BodyShape> shapes)
        {
            if (fit == null || shapes.Count == 0) return null;
            string key = string.Join("\n", shapes.Select(shape => shape.Name));
            // Remember a body that stays still too, so that it is not measured again.
            if (bodyFollow?.Rest != fit || bodyFollowFor != key) (bodyFollow, bodyFollowFor) = (Follow(fit, shapes) ?? new BodyFollow { Rest = fit }, key);
            return bodyFollow.Channels.Count == 0 ? null : bodyFollow;
        }

        /// <summary>The necklace in the scene follows what is chosen now.</summary>
        internal bool WearsFollow => BakedVersion is FitVersion worn && worn.follow == Following && worn.followExceptions.SequenceEqual(followExceptions) &&
            (worn.follow != FollowMode.OneAnimation || (worn.breath?.clip ? worn.breath.clip : null) == (breathing ? breathing : null));

        /// <summary>The necklace moves along with the body in game once it is uploaded.</summary>
        public bool FollowsInGame(CordFitPreview fit) => BakedVersion != null ? BakedVersion.breath?.links.Length > 0
            : Planned != null && HasVRCFuryLink && BodyShapesUnder(fit).Any(Follows);

        /// <summary>A skinned copy that this tool added so that a part can follow the body or swing.</summary>
        internal static bool IsMovingCopy(Renderer renderer)
        {
            if (renderer is not SkinnedMeshRenderer skin || !skin.transform.parent) return false;
            var mesh = skin.sharedMesh;
            // The generated meshes may have been deleted.
            if (!mesh) return (skin.name.EndsWith(CopySuffix) || skin.name.EndsWith(OldCopySuffix) || skin.name.EndsWith(SwingSuffix) || skin.name.EndsWith(FittedSuffix)) && skin.transform.parent.TryGetComponent(out Renderer source) && !source.enabled;
            return AssetDatabase.IsSubAsset(mesh) && AssetDatabase.GetMainAssetTypeAtPath(AssetDatabase.GetAssetPath(mesh)) == typeof(Mesh);
        }

        /// <summary>The necklace's own renderers.</summary>
        internal static IEnumerable<Renderer> RenderersOf(GameObject root) =>
            root.GetComponentsInChildren<Renderer>(true).Where(renderer => !IsMovingCopy(renderer));

        static SkinnedMeshRenderer MovingCopyOf(Renderer renderer) => renderer.transform.Cast<Transform>()
            .Select(child => child.GetComponent<SkinnedMeshRenderer>()).FirstOrDefault(copy => copy && IsMovingCopy(copy));

        /// <summary>This renderer draws something, or a moving copy does so in its place.</summary>
        static bool Draws(Renderer renderer) => SharedMesh(renderer) && (renderer.enabled || MovingCopyOf(renderer) is { enabled: true });

        // Everything that hangs from the swing pivot moves together.
        Renderer[] FollowingParts(CordFitPreview fit)
        {
            var root = PendantRoot(fit);
            var parts = root ? RenderersOf(root.gameObject) : Enumerable.Empty<Renderer>();
            // A bone may place the clasp or pendant, but the mesh still has to follow the body.
            if (fit.Clasp != null && fit.Clasp.Renderer != cord) parts = parts.Append(fit.Clasp.Renderer);
            parts = parts.Concat(pieces.Where(piece => piece.Role is PieceRole.Pendant or PieceRole.Charm).Select(piece => piece.Renderer));
            if (cord is not SkinnedMeshRenderer) parts = parts.Append(cord);
            return parts.Where(part => part is SkinnedMeshRenderer or MeshRenderer && Draws(part) && !(part == cord && part is SkinnedMeshRenderer))
                .Distinct().ToArray();
        }

        // The necklace can have a slider of its own with the same name.
        static string NameFor(Mesh mesh, BodyShape shape)
        {
            string name = shape.Name;
            while (mesh.GetBlendShapeIndex(name) >= 0) name += " (body)";
            return name;
        }

        // Unity adds up all shapes, so the mesh itself is the necklace with every one of them at 0. With the values that the body
        // had during the fit, it is exactly the fit again.
        void AddCordShapes(Mesh mesh, BodyFollow follow, PlacedCord placed)
        {
            Vector3[] vertices = mesh.vertices, normals = mesh.normals;
            var tangents = mesh.tangents;
            (Vector3[] points, Vector3[] turned, Vector3[] along) At(CordFitPreview fit)
            {
                if (fit == follow.Rest) return (vertices, normals, tangents.Select(tangent => (Vector3)tangent).ToArray());
                var moved = Instantiate(follow.Original);
                try
                {
                    ShapeCord(moved, fit, placed);
                    return (moved.vertices, moved.normals, moved.tangents.Select(tangent => (Vector3)tangent).ToArray());
                }
                finally { DestroyImmediate(moved); }
            }
            static Vector3[] Less(Vector3[] a, Vector3[] b) => a.Length == 0 || a.Length != b.Length ? null : a.Select((value, i) => value - b[i]).ToArray();

            Vector3[] none = (Vector3[])vertices.Clone(), upright = (Vector3[])normals.Clone();
            var level = (Vector4[])tangents.Clone();
            var frames = new List<(string name, float value, Vector3[] points, Vector3[] turned, Vector3[] along)>();
            foreach (var channel in follow.Channels)
            {
                var low = At(channel.Low);
                if (channel.Low != follow.Rest)
                {
                    for (int i = 0; i < none.Length; i++) none[i] += low.points[i] - vertices[i];
                    if (low.turned.Length == upright.Length) for (int i = 0; i < upright.Length; i++) upright[i] += low.turned[i] - normals[i];
                    if (low.along.Length == level.Length) for (int i = 0; i < level.Length; i++) level[i] += (Vector4)(low.along[i] - (Vector3)tangents[i]);
                }
                foreach (var (value, fit) in channel.Steps(follow.Rest))
                {
                    var at = At(fit);
                    frames.Add((channel.Shape.Name, value, Less(at.points, low.points), Less(at.turned, low.turned), Less(at.along, low.along)));
                }
            }
            mesh.vertices = none;
            if (upright.Length > 0) mesh.normals = upright;
            if (level.Length > 0) mesh.tangents = level;
            AddFrames(mesh, follow, frames);
        }

        static void AddFrames(Mesh mesh, BodyFollow follow, List<(string name, float value, Vector3[] points, Vector3[] turned, Vector3[] along)> frames)
        {
            var names = new Dictionary<string, string>();
            foreach (var channel in follow.Channels) names[channel.Shape.Name] = NameFor(mesh, channel.Shape);
            foreach (var (name, value, points, turned, along) in frames) mesh.AddBlendShapeFrame(names[name], value, points, turned, along);
        }

        // Let rigid parts move as a whole. They keep their shape, and any swing is added on top.
        static void AddRigidShapes(Mesh mesh, Renderer part, Renderer posed, BodyFollow follow)
        {
            var rest = follow.Rest;
            // Everything goes with the pendant, except in a mesh that holds charms.
            var charms = rest.Charms.SelectMany((charm, i) => charm.Parts.Where(item => item.Renderer == part).Select(item => (item, i))).ToArray();
            var charmAt = new int[mesh.vertexCount];
            Array.Fill(charmAt, charms.Length == 0 ? Hanging : Still);
            foreach (var (item, i) in charms) foreach (int vertex in item.SourceIndices) charmAt[vertex] = i;
            if (charms.Length > 0 && rest.Pendant?.Renderer == part) foreach (int vertex in rest.Pendant.SourceIndices) charmAt[vertex] = Hanging;
            bool clasp = rest.Clasp?.Renderer == part && charms.Length == 0 && rest.Pendant?.Renderer != part;
            var skin = posed is SkinnedMeshRenderer skinned && mesh.bindposeCount > 0 ? CordSkin.Matrices(skinned, mesh, mesh.bindposes) : null;
            var vertices = mesh.vertices;

            Vector3[] At(CordFitPreview now)
            {
                var points = new Vector3[vertices.Length];
                if (now == rest) return points;
                if (clasp)
                {
                    // A clasp also turns with the cord.
                    var toWorld = posed.transform.localToWorldMatrix;
                    var turn = toWorld.inverse * now.Clasp.Displacement * rest.Clasp.Displacement.inverse * toWorld;
                    for (int i = 0; i < points.Length; i++)
                    {
                        var at = skin == null ? vertices[i] : skin[i].MultiplyPoint3x4(vertices[i]);
                        var move = turn.MultiplyPoint3x4(at) - at;
                        points[i] = skin == null ? move : skin[i].inverse.MultiplyVector(move);
                    }
                    return points;
                }
                var pendant = posed.transform.InverseTransformVector(rest.PendantTravel(now));
                var travels = rest.Charms.Select((charm, i) => posed.transform.InverseTransformVector(now.Charms[i].Anchor - charm.Anchor)).ToArray();
                for (int i = 0; i < points.Length; i++)
                {
                    if (charmAt[i] == Still) continue;
                    var move = charmAt[i] == Hanging ? pendant : travels[charmAt[i]];
                    points[i] = skin == null ? move : skin[i].inverse.MultiplyVector(move);
                }
                return points;
            }

            var none = (Vector3[])vertices.Clone();
            var frames = new List<(string, float, Vector3[], Vector3[], Vector3[])>();
            foreach (var channel in follow.Channels)
            {
                var low = At(channel.Low);
                for (int i = 0; i < none.Length; i++) none[i] += low[i];
                foreach (var (value, fit) in channel.Steps(rest))
                {
                    var points = At(fit);
                    for (int i = 0; i < points.Length; i++) points[i] -= low[i];
                    frames.Add((channel.Shape.Name, value, points, null, null));
                }
            }
            mesh.vertices = none;
            AddFrames(mesh, follow, frames);
        }

        Mesh FollowMesh(Renderer part, Renderer posed, Mesh fitted, BodyFollow follow, PlacedCord placed)
        {
            var mesh = Instantiate(fitted);
            mesh.name = part.name + CopySuffix;
            if (part == cord) AddCordShapes(mesh, follow, placed);
            else AddRigidShapes(mesh, part, posed, follow);
            return mesh;
        }

        /// <param name="follow">Null when the necklace only needs copies of the meshes that the fit reshaped.</param>
        SavedFollow BakeFollow(BodyFollow follow, Mesh cordMesh, string assetPath, PlacedCord placed, ShapedMesh[] others)
        {
            var carriers = new List<SavedFollow.Carrier>();
            // A hidden part does not need to move, but it has to be in its place when something shows it.
            foreach (var part in (follow == null ? Enumerable.Empty<Renderer>() : FollowingParts(follow.Rest)).Union(others.Select(shaped => shaped.Renderer)))
            {
                var shape = part == cord ? cordMesh : ShapeOf(part, others);
                var mesh = follow == null ? shape : FollowMesh(part, part, shape, follow, placed);
                AssetDatabase.AddObjectToAsset(mesh, assetPath);
                carriers.Add(new SavedFollow.Carrier { rendererId = NecklaceHistory.Id(part), mesh = mesh });
            }
            if (carriers.Count > 0) AssetDatabase.SaveAssetIfDirty(cordMesh);
            if (follow == null) return new SavedFollow { carriers = carriers.ToArray() };
            var meshes = carriers.Select(carrier => carrier.mesh).ToList();
            if (cord is SkinnedMeshRenderer) meshes.Insert(0, cordMesh);
            return new SavedFollow
            {
                carriers = carriers.ToArray(),
                travelMm = follow.TravelMm,
                cordShapes = cord is SkinnedMeshRenderer ? follow.Channels.Count : 0,
                // Each mesh can need its own name for a shape.
                links = follow.Channels.SelectMany((channel, i) => meshes.Select(mesh => new SavedFollow.Link
                {
                    body = channel.Shape.Body.name,
                    shape = channel.Shape.Name,
                    necklaceShape = mesh.GetBlendShapeName(mesh.blendShapeCount - follow.Channels.Count + i),
                    value = channel.Value
                })).Distinct().ToArray()
            };
        }

        /// <summary>Show the copies that this fit needs, and link the moving ones to the body.</summary>
        void WearFollow(SavedFollow saved)
        {
            if (saved == null || saved.links.Length == 0 && saved.carriers.Length == 0) return;
            bool moves = saved.links.Length > 0;
            var skins = new List<SkinnedMeshRenderer>();
            if (saved.cordShapes > 0 && cord is SkinnedMeshRenderer own)
            {
                saved.Pose(own);
                KeepOverride(own);
                skins.Add(own);
            }
            foreach (var carrier in saved.carriers)
            {
                var part = NecklaceHistory.Resolve<Renderer>(carrier.rendererId);
                if (!part || !carrier.mesh || !part.transform.IsChildOf(necklace.transform)) continue;
                var copy = AddMovingCopy(part, carrier.mesh, saved.travelMm, moves ? CopySuffix : FittedSuffix);
                saved.Pose(copy);
                skins.Add(copy);
            }
            if (moves && skins.Count > 0) LinkFollow(saved, skins);
        }

        static SkinnedMeshRenderer AddMovingCopy(Renderer part, Mesh mesh, float travelMm, string suffix = CopySuffix)
        {
            var node = new GameObject(part.name + suffix) { layer = part.gameObject.layer };
            node.transform.SetParent(part.transform, false);
            var copy = node.AddComponent<SkinnedMeshRenderer>();
            if (part is SkinnedMeshRenderer skin) EditorUtility.CopySerialized(skin, copy);
            else
            {
                copy.sharedMaterials = part.sharedMaterials;
                copy.shadowCastingMode = part.shadowCastingMode;
                copy.receiveShadows = part.receiveShadows;
                copy.lightProbeUsage = part.lightProbeUsage;
                copy.reflectionProbeUsage = part.reflectionProbeUsage;
                copy.probeAnchor = part.probeAnchor;
                copy.allowOcclusionWhenDynamic = part.allowOcclusionWhenDynamic;
                copy.localBounds = mesh.bounds;
            }
            copy.sharedMesh = mesh;
            // What was hidden stays hidden.
            copy.enabled = part.enabled;
            copy.localBounds = Grown(copy.localBounds, copy.rootBone ? copy.rootBone : copy.transform, travelMm);
            SceneEdit.Created(node, "Apply necklace fit");
            if (!part.enabled) return copy;
            SceneEdit.RecordWhole(part, "Apply necklace fit");
            part.enabled = false;
            KeepOverride(part);
            return copy;
        }

        // Unity stops drawing a mesh once its bounds are out of view.
        static Bounds Grown(Bounds bounds, Transform space, float travelMm)
        {
            var scale = space.lossyScale;
            float smallest = Mathf.Min(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            if (smallest > 0) bounds.Expand(travelMm * .002f / smallest);
            return bounds;
        }

        /// <summary>Remove everything that following the body and a swing added to the scene.</summary>
        void TakeOffFollow(string action, bool restore = false)
        {
            TakeOffSwing(restore);
            RemoveFollowLinks();
            foreach (var copy in necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(IsMovingCopy).ToArray())
            {
                var part = copy.transform.parent.GetComponent<Renderer>();
                bool shown = copy.enabled;
                SceneEdit.Destroy(copy.gameObject);
                if (!shown || !part || part.enabled) continue;
                SceneEdit.Record(part, action);
                part.enabled = true;
                KeepOverride(part);
                using var data = new SerializedObject(part);
                var enabled = data.FindProperty("m_Enabled");
                // Do not leave an override behind that says what the prefab already says.
                if (enabled.prefabOverride && PrefabUtility.GetCorrespondingObjectFromSource(part) is Renderer source && source && source.enabled)
                    PrefabUtility.RevertPropertyOverride(enabled, InteractionMode.UserAction);
            }
        }

        // VRCFury -------------------------------------------------------------

        // The Blendshape Link is not part of VRCFury's public API, so look for exactly what is needed.
        static readonly Type FuryComponent = FindType("VF.Model.VRCFury"), FuryLink = FindType("VF.Model.Feature.BlendShapeLink");

        static Type FindType(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name.StartsWith("VRCFury")).Select(assembly => assembly.GetType(name)).FirstOrDefault(type => type != null);

        /// <summary>This tool can make the necklace follow the body's blend shapes.</summary>
        public static bool HasVRCFuryLink => FuryComponent != null && FuryLink != null;

        void LinkFollow(SavedFollow saved, List<SkinnedMeshRenderer> skins)
        {
            if (!HasVRCFuryLink) return;
            foreach (var body in saved.links.GroupBy(link => link.body))
            {
                var component = necklace.AddComponent(FuryComponent);
                try
                {
                    var link = Activator.CreateInstance(FuryLink);
                    void Set(string field, object value) => FuryLink.GetField(field).SetValue(link, value);
                    System.Collections.IList List(string field) => (System.Collections.IList)FuryLink.GetField(field).GetValue(link);
                    object Item(string field, params (string name, object value)[] values)
                    {
                        var type = FuryLink.GetField(field).FieldType.GetGenericArguments()[0];
                        var item = Activator.CreateInstance(type);
                        foreach (var (name, value) in values) type.GetField(name).SetValue(item, value);
                        return item;
                    }
                    Set("baseObj", body.Key);
                    // The necklace can have sliders of its own. Link nothing but the shapes of the body.
                    Set("includeAll", false);
                    Set("exactMatch", true);
                    foreach (var skin in skins) List("linkSkins").Add(Item("linkSkins", ("renderer", skin)));
                    foreach (var shape in body)
                        List("includes").Add(Item("includes", ("nameOnBase", shape.shape), ("nameOnLinked", shape.necklaceShape)));
                    FuryComponent.GetField("content").SetValue(component, link);
                }
                catch (Exception)
                {
                    // Another version of VRCFury. The window then explains how to add the link by hand.
                    DestroyImmediate(component);
                    return;
                }
                SceneEdit.Created(component, "Apply necklace fit");
                EditorUtility.SetDirty(component);
            }
        }

        // A link and what it connects, read without depending on VRCFury's own types.
        IEnumerable<(Component component, bool all, Renderer[] skins, string[] shapes)> BlendShapeLinks(GameObject root)
        {
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (!component || component.GetType().Name != "VRCFury") continue;
                using var data = new SerializedObject(component);
                if (data.FindProperty("content") is not { propertyType: SerializedPropertyType.ManagedReference } content ||
                    !content.managedReferenceFullTypename.EndsWith(".BlendShapeLink")) continue;
                IEnumerable<SerializedProperty> Items(string field)
                {
                    var list = content.FindPropertyRelative(field);
                    for (int i = 0; i < (list?.arraySize ?? 0); i++) yield return list.GetArrayElementAtIndex(i);
                }
                yield return (component, content.FindPropertyRelative("includeAll")?.boolValue ?? true,
                    Items("linkSkins").Select(item => item.FindPropertyRelative("renderer")?.objectReferenceValue as Renderer).ToArray(),
                    Items("includes").Select(item => item.FindPropertyRelative("nameOnLinked")?.stringValue).ToArray());
            }
        }

        void RemoveFollowLinks()
        {
            var names = FitVersions.Where(version => version.breath != null).SelectMany(version => version.breath.links)
                .Select(link => link.necklaceShape).ToHashSet();
            // Leave links alone that connect anything else, because the user made those.
            foreach (var (component, all, skins, shapes) in BlendShapeLinks(necklace).ToArray())
                if (!all && shapes.Length > 0 && shapes.All(names.Contains) && skins.All(skin => !skin || skin == cord || IsMovingCopy(skin)))
                    SceneEdit.Destroy(component);
        }

        /// <summary>What is left to do before the baked necklace follows the body, or null when nothing is.</summary>
        public string FollowLinkProblem
        {
            get
            {
                if (BakedVersion?.breath is not { links: { Length: > 0 } } saved) return null;
                var moving = necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(skin => IsMovingCopy(skin) || saved.cordShapes > 0 && skin == cord && !MovingCopyOf(cord)).ToArray();
                var scope = AttachmentAvatar ? AttachmentAvatar : necklace;
                var linked = BlendShapeLinks(scope).Concat(scope == necklace ? Array.Empty<(Component, bool, Renderer[], string[])>() : BlendShapeLinks(necklace))
                    .SelectMany(link => link.Item3).ToHashSet();
                if (moving.All(linked.Contains)) return null;
                return $"To let the necklace follow the body, add a VRCFury Blendshape Link to it. Link {string.Join(" and ", moving.Select(skin => skin.name))} to " +
                    $"{string.Join(" and ", saved.links.Select(link => link.body).Distinct())}.";
            }
        }
    }
}
