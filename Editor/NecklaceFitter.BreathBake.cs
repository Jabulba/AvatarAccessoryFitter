using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>The breathing that was baked with a fit.</summary>
    [Serializable]
    internal sealed class SavedBreath
    {
        /// <summary>A pendant that moves with a breath is drawn by a skinned copy. Unity only bends skinned meshes.</summary>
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
        }

        [SerializeField] internal AnimationClip clip;
        [SerializeField] internal Carrier[] carriers = Array.Empty<Carrier>();
        [SerializeField] internal Link[] links = Array.Empty<Link>();
        [SerializeField] internal float travelMm;
        /// <summary>How many shapes the fitted cord has that its original does not.</summary>
        [SerializeField] internal int cordShapes;
    }

    public sealed partial class NecklaceFitter
    {
        const string CopySuffix = " (breathing)", FittedSuffix = " (fitted)";
        // Vertices that go with the pendant, or stay with the necklace.
        const int Hanging = -1, Still = -2;

        [SerializeField] AnimationClip breathing;
        // Until the user decides, follow the breathing that the avatar already has.
        [SerializeField] bool breathingChosen;

        [NonSerialized] List<BreathClip> breaths;
        [NonSerialized] string breathsFor;
        [NonSerialized] BreathClip readBreath;
        [NonSerialized] AnimationClip readFrom;
        [NonSerialized] BreathFit breathFit;

        IEnumerable<GameObject> BreathingSurfaces => surfaceChoices.Select(choice => choice.Source).Where(source => source);

        /// <summary>The avatar's animations that look like breathing and move the body under the necklace.</summary>
        public IReadOnlyList<BreathClip> BreathClips
        {
            get
            {
                var avatar = Avatar;
                if (!avatar) return Array.Empty<BreathClip>();
                string key = avatar.GetInstanceID() + " " + string.Join(" ", BreathingSurfaces.Select(source => source.GetInstanceID()));
                if (breaths != null && breathsFor == key) return breaths;
                breathsFor = key;
                readFrom = null;
                return breaths = BreathClip.Suggest(avatar, BreathingSurfaces.ToArray());
            }
        }

        /// <summary>Look at the avatar's animations again.</summary>
        internal void ForgetBreathClips() => breaths = null;

        /// <summary>The animation the necklace moves with, or null when it stays still.</summary>
        public AnimationClip Breathing => breathingChosen ? breathing : HasVRCFuryLink ? BreathClips.FirstOrDefault()?.Clip : null;

        /// <summary>Choose the animation the necklace moves with. Null keeps the necklace still.</summary>
        public void SetBreathing(AnimationClip clip)
        {
            Record("Choose breathing");
            breathing = clip;
            breathingChosen = true;
        }

        BreathClip ReadBreathing()
        {
            var clip = Breathing;
            if (!clip) return null;
            _ = BreathClips;
            if (readFrom == clip) return readBreath;
            readFrom = clip;
            return readBreath = BreathClip.Read(clip, Avatar, BreathingSurfaces);
        }

        /// <summary>Why the necklace cannot move with the chosen animation, or null when it can.</summary>
        public string BreathingProblem
        {
            get
            {
                if (!Breathing) return null;
                if (ReadBreathing() is not BreathClip clip) return "This animation does not change the shape of the body under the necklace.";
                foreach (var shape in clip.Shapes)
                    foreach (var skin in shape.Skins)
                        if (skin && Mathf.Abs(skin.GetBlendShapeWeight(skin.sharedMesh.GetBlendShapeIndex(shape.Name))) > .01f)
                            return $"Set the blend shape {shape.Name} on {skin.name} to 0 first. The necklace is fitted to the body before it breathes in.";
                return null;
            }
        }

        /// <summary>How this fit moves with the chosen animation. This takes a few seconds the first time. Null when it stays still.</summary>
        public BreathFit PreviewBreath(CordFitPreview fit)
        {
            if (fit == null || BreathingProblem != null || ReadBreathing() is not BreathClip clip) return null;
            if (breathFit?.Rest == fit && breathFit.Clip == clip) return breathFit.Channels.Count == 0 ? null : breathFit;
            // Remember a body that stays still too, so that it is not measured again.
            breathFit = Breathe(fit, clip) ?? new BreathFit { Clip = clip, Rest = fit };
            return breathFit.Channels.Count == 0 ? null : breathFit;
        }

        /// <summary>The necklace in the scene moves with the chosen animation, or stays still if there is none.</summary>
        internal bool WearsBreathing => BakedVersion is FitVersion worn && (worn.breath?.clip ? worn.breath.clip : null) == Breathing;

        /// <summary>The animation the necklace in the scene was baked with, or null when it stays still.</summary>
        public AnimationClip BreathesWith => BakedVersion == null && Planned?.choices.Breathing is AnimationClip planned && planned && BreathingProblem == null && HasVRCFuryLink
            ? planned : BakedVersion?.breath is { links: { Length: > 0 } } worn ? worn.clip : null;

        /// <summary>A skinned copy that this tool added so that a part can breathe or swing.</summary>
        internal static bool IsBreathCopy(Renderer renderer)
        {
            if (renderer is not SkinnedMeshRenderer skin || !skin.transform.parent) return false;
            var mesh = skin.sharedMesh;
            // The generated meshes may have been deleted.
            if (!mesh) return (skin.name.EndsWith(CopySuffix) || skin.name.EndsWith(SwingSuffix) || skin.name.EndsWith(FittedSuffix)) && skin.transform.parent.TryGetComponent(out Renderer source) && !source.enabled;
            return AssetDatabase.IsSubAsset(mesh) && AssetDatabase.GetMainAssetTypeAtPath(AssetDatabase.GetAssetPath(mesh)) == typeof(Mesh);
        }

        /// <summary>The necklace's own renderers.</summary>
        internal static IEnumerable<Renderer> RenderersOf(GameObject root) =>
            root.GetComponentsInChildren<Renderer>(true).Where(renderer => !IsBreathCopy(renderer));

        static SkinnedMeshRenderer BreathCopyOf(Renderer renderer) => renderer.transform.Cast<Transform>()
            .Select(child => child.GetComponent<SkinnedMeshRenderer>()).FirstOrDefault(copy => copy && IsBreathCopy(copy));

        /// <summary>This renderer draws something, or a breathing copy does so in its place.</summary>
        static bool Draws(Renderer renderer) => SharedMesh(renderer) && (renderer.enabled || BreathCopyOf(renderer) is { enabled: true });

        // Everything that hangs from the swing pivot moves together.
        Renderer[] BreathingParts(CordFitPreview fit)
        {
            var root = PendantRoot(fit);
            var parts = root ? RenderersOf(root.gameObject) : Enumerable.Empty<Renderer>();
            // Bones can move the pendant instead of its own object.
            parts = parts.Concat(pieces.Where(piece => piece.Role is PieceRole.Pendant or PieceRole.Charm).Select(piece => piece.Renderer));
            if (cord is not SkinnedMeshRenderer) parts = parts.Append(cord);
            return parts.Where(part => part is SkinnedMeshRenderer or MeshRenderer && Draws(part) && !(part == cord && part is SkinnedMeshRenderer))
                .Distinct().ToArray();
        }

        static string NameFor(Mesh mesh, BreathShape shape)
        {
            string name = shape.Name;
            while (mesh.GetBlendShapeIndex(name) >= 0) name += " (body)";
            return name;
        }

        // Let the cord mesh take the shape of every step. The fitted vertices are its resting shape.
        void AddCordShapes(Mesh mesh, BreathFit breath, PlacedCord placed)
        {
            Vector3[] vertices = mesh.vertices, normals = mesh.normals;
            var tangents = mesh.tangents;
            foreach (var channel in breath.Channels)
            {
                string name = NameFor(mesh, channel.Shape);
                for (int step = 0; step < channel.Steps.Length; step++)
                {
                    var moved = Instantiate(breath.Original);
                    try
                    {
                        ShapeCord(moved, channel.Steps[step], placed);
                        var points = moved.vertices;
                        for (int i = 0; i < points.Length; i++) points[i] -= vertices[i];
                        var turned = normals.Length == 0 ? null : moved.normals;
                        for (int i = 0; i < turned?.Length; i++) turned[i] -= normals[i];
                        var along = tangents.Length == 0 ? null : moved.tangents.Select((tangent, i) => (Vector3)(tangent - tangents[i])).ToArray();
                        mesh.AddBlendShapeFrame(name, channel.Shape.Weights[step], points, turned, along);
                    }
                    finally { DestroyImmediate(moved); }
                }
            }
        }

        // Let rigid parts move as a whole. They keep their shape, and any swing is added on top.
        static void AddRigidShapes(Mesh mesh, Renderer part, Renderer posed, BreathFit breath)
        {
            // Everything goes with the pendant, except in a mesh that holds charms.
            var charms = breath.Rest.Charms.SelectMany((charm, i) => charm.Parts.Where(item => item.Renderer == part).Select(item => (item, i))).ToArray();
            var charmAt = new int[mesh.vertexCount];
            Array.Fill(charmAt, charms.Length == 0 ? Hanging : Still);
            foreach (var (item, i) in charms) foreach (int vertex in item.SourceIndices) charmAt[vertex] = i;
            if (charms.Length > 0 && breath.Rest.Pendant?.Renderer == part) foreach (int vertex in breath.Rest.Pendant.SourceIndices) charmAt[vertex] = Hanging;
            var skin = posed is SkinnedMeshRenderer skinned && mesh.bindposeCount > 0 ? CordSkin.Matrices(skinned, mesh, mesh.bindposes) : null;
            foreach (var channel in breath.Channels)
            {
                string name = NameFor(mesh, channel.Shape);
                for (int step = 0; step < channel.Steps.Length; step++)
                {
                    var now = channel.Steps[step];
                    var pendant = posed.transform.InverseTransformVector(breath.Rest.PendantTravel(now));
                    var travels = breath.Rest.Charms.Select((charm, i) => posed.transform.InverseTransformVector(now.Charms[i].Anchor - charm.Anchor)).ToArray();
                    var points = new Vector3[mesh.vertexCount];
                    for (int i = 0; i < points.Length; i++)
                    {
                        if (charmAt[i] == Still) continue;
                        var move = charmAt[i] == Hanging ? pendant : travels[charmAt[i]];
                        points[i] = skin == null ? move : skin[i].inverse.MultiplyVector(move);
                    }
                    mesh.AddBlendShapeFrame(name, channel.Shape.Weights[step], points, null, null);
                }
            }
        }

        Mesh BreathMesh(Renderer part, Renderer posed, Mesh fitted, BreathFit breath, PlacedCord placed)
        {
            var mesh = Instantiate(fitted);
            mesh.name = part.name + " breathing";
            if (part == cord) AddCordShapes(mesh, breath, placed);
            else AddRigidShapes(mesh, part, posed, breath);
            return mesh;
        }

        /// <param name="breath">Null when the necklace only needs copies of the meshes that the fit reshaped.</param>
        SavedBreath BakeBreath(BreathFit breath, Mesh cordMesh, string assetPath, PlacedCord placed, ShapedMesh[] others)
        {
            var carriers = new List<SavedBreath.Carrier>();
            // A hidden part does not need to breathe, but it has to be in its place when something shows it.
            foreach (var part in (breath == null ? Enumerable.Empty<Renderer>() : BreathingParts(breath.Rest)).Union(others.Select(shaped => shaped.Renderer)))
            {
                var shape = part == cord ? cordMesh : ShapeOf(part, others);
                var mesh = breath == null ? shape : BreathMesh(part, part, shape, breath, placed);
                AssetDatabase.AddObjectToAsset(mesh, assetPath);
                carriers.Add(new SavedBreath.Carrier { rendererId = NecklaceHistory.Id(part), mesh = mesh });
            }
            if (carriers.Count > 0) AssetDatabase.SaveAssetIfDirty(cordMesh);
            if (breath == null) return new SavedBreath { carriers = carriers.ToArray() };
            var meshes = carriers.Select(carrier => carrier.mesh).ToList();
            if (cord is SkinnedMeshRenderer) meshes.Insert(0, cordMesh);
            return new SavedBreath
            {
                clip = breath.Clip.Clip,
                carriers = carriers.ToArray(),
                travelMm = breath.TravelMm,
                cordShapes = cord is SkinnedMeshRenderer ? breath.Channels.Count : 0,
                // Each mesh can need its own name for a shape.
                links = breath.Channels.SelectMany((channel, i) => meshes.Select(mesh => new SavedBreath.Link
                {
                    body = channel.Shape.Body.name,
                    shape = channel.Shape.Name,
                    necklaceShape = mesh.GetBlendShapeName(mesh.blendShapeCount - breath.Channels.Count + i)
                })).Distinct().ToArray()
            };
        }

        /// <summary>Show the copies that this fit needs, and link the breathing ones to the body.</summary>
        void WearBreath(SavedBreath saved)
        {
            if (saved == null || saved.links.Length == 0 && saved.carriers.Length == 0) return;
            bool breathes = saved.links.Length > 0;
            var skins = new List<SkinnedMeshRenderer>();
            if (saved.cordShapes > 0 && cord is SkinnedMeshRenderer own) skins.Add(own);
            foreach (var carrier in saved.carriers)
            {
                var part = NecklaceHistory.Resolve<Renderer>(carrier.rendererId);
                if (!part || !carrier.mesh || !part.transform.IsChildOf(necklace.transform)) continue;
                skins.Add(AddBreathCopy(part, carrier.mesh, saved.travelMm, breathes ? CopySuffix : FittedSuffix));
            }
            if (breathes && skins.Count > 0) LinkBreath(saved, skins);
        }

        static SkinnedMeshRenderer AddBreathCopy(Renderer part, Mesh mesh, float travelMm, string suffix = CopySuffix)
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

        /// <summary>Remove everything that a breath and a swing added to the scene.</summary>
        void TakeOffBreath(string action, bool restore = false)
        {
            TakeOffSwing(restore);
            RemoveBreathLinks();
            foreach (var copy in necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(IsBreathCopy).ToArray())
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

        void LinkBreath(SavedBreath saved, List<SkinnedMeshRenderer> skins)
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
                    // The necklace can have sliders of its own. Link nothing but the breath.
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

        void RemoveBreathLinks()
        {
            var names = FitVersions.Where(version => version.breath != null).SelectMany(version => version.breath.links)
                .Select(link => link.necklaceShape).ToHashSet();
            // Leave links alone that connect anything else, because the user made those.
            foreach (var (component, all, skins, shapes) in BlendShapeLinks(necklace).ToArray())
                if (!all && shapes.Length > 0 && shapes.All(names.Contains) && skins.All(skin => !skin || skin == cord || IsBreathCopy(skin)))
                    SceneEdit.Destroy(component);
        }

        /// <summary>What is left to do before the baked necklace breathes with the avatar, or null when nothing is.</summary>
        public string BreathLinkProblem
        {
            get
            {
                if (BakedVersion?.breath is not { links: { Length: > 0 } } saved) return null;
                var moving = necklace.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(skin => IsBreathCopy(skin) || saved.cordShapes > 0 && skin == cord && !BreathCopyOf(cord)).ToArray();
                var scope = AttachmentAvatar ? AttachmentAvatar : necklace;
                var linked = BlendShapeLinks(scope).Concat(scope == necklace ? Array.Empty<(Component, bool, Renderer[], string[])>() : BlendShapeLinks(necklace))
                    .SelectMany(link => link.Item3).ToHashSet();
                if (moving.All(linked.Contains)) return null;
                return $"To make the necklace breathe, add a VRCFury Blendshape Link to it. Link {string.Join(" and ", moving.Select(skin => skin.name))} to " +
                    $"{string.Join(" and ", saved.links.Select(link => link.body).Distinct())}.";
            }
        }
    }
}
