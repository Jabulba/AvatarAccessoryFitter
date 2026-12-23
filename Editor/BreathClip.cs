using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>A shape of the body that an animation moves, such as the chest filling with air.</summary>
    public sealed class BreathShape
    {
        public string Name { get; }
        /// <summary>The mesh whose animation the necklace copies.</summary>
        public SkinnedMeshRenderer Body { get; }
        /// <summary>Every mesh under the necklace with this shape. Clothes often repeat the shapes of the body.</summary>
        internal IReadOnlyList<SkinnedMeshRenderer> Skins { get; }
        internal AnimationCurve Curve { get; }
        /// <summary>The values the animation passes through, without repeats and in rising order.</summary>
        public IReadOnlyList<float> Weights { get; }

        internal BreathShape(string name, SkinnedMeshRenderer body, IReadOnlyList<SkinnedMeshRenderer> skins, AnimationCurve curve)
        {
            Name = name;
            Body = body;
            Skins = skins;
            Curve = curve;
            // A curve can swing past its keys.
            float highest = curve.keys.Max(key => key.value), length = curve.keys[^1].time;
            for (int i = 0; i <= 64; i++) highest = Mathf.Max(highest, curve.Evaluate(length * i / 64));
            var weights = new List<float>();
            foreach (float value in curve.keys.Select(key => key.value).Append(highest).OrderBy(value => value))
                // Steps closer than a hundredth of the breath cannot be told apart.
                if (value > highest * .01f && (weights.Count == 0 || value - weights[^1] > highest * .01f)) weights.Add(value);
            Weights = weights;
        }
    }

    /// <summary>An animation that moves the body under the necklace.</summary>
    public sealed class BreathClip
    {
        public AnimationClip Clip { get; }
        public IReadOnlyList<BreathShape> Shapes { get; }
        internal float Length => Clip.length;

        BreathClip(AnimationClip clip, IReadOnlyList<BreathShape> shapes)
        {
            Clip = clip;
            Shapes = shapes;
        }

        /// <summary>The moments worth checking: every key of every shape.</summary>
        internal IEnumerable<float> KeyTimes => Shapes.SelectMany(shape => shape.Curve.keys).Select(key => key.time)
            .Select(time => Mathf.Round(time * 1000) * .001f).Distinct().OrderBy(time => time);

        const string Prefix = "blendShape.";

        /// <summary>What this animation does to the given meshes, or null when it leaves their shape alone.</summary>
        internal static BreathClip Read(AnimationClip clip, GameObject avatar, IEnumerable<GameObject> surfaces)
        {
            if (!clip || !avatar) return null;
            var skins = surfaces.Where(surface => surface).Select(surface => surface.GetComponent<SkinnedMeshRenderer>())
                .Where(skin => skin && skin.sharedMesh).ToArray();
            var shapes = new List<BreathShape>();
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (binding.type != typeof(SkinnedMeshRenderer) || !binding.propertyName.StartsWith(Prefix)) continue;
                string name = binding.propertyName[Prefix.Length..];
                if (shapes.Any(shape => shape.Name == name)) continue;
                var target = avatar.transform.Find(binding.path);
                // A clip merged by another tool can start its paths somewhere below the avatar.
                string last = binding.path[(binding.path.LastIndexOf('/') + 1)..];
                var body = skins.FirstOrDefault(skin => skin.transform == target) ?? (target ? null : skins.FirstOrDefault(skin => skin.name == last));
                if (!body || body.sharedMesh.GetBlendShapeIndex(name) < 0) continue;
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                if (curve == null || curve.length < 2 || curve.keys.Max(key => key.value) - curve.keys.Min(key => key.value) < .01f) continue;
                shapes.Add(new BreathShape(name, body, skins.Where(skin => skin.sharedMesh.GetBlendShapeIndex(name) >= 0).ToArray(), curve));
            }
            shapes.RemoveAll(shape => shape.Weights.Count == 0);
            return shapes.Count == 0 ? null : new BreathClip(clip, shapes);
        }

        static readonly Regex Breath = new("breath|inhal|exhal|respir", RegexOptions.IgnoreCase);

        /// <summary>The avatar's own animations that look like breathing, the most likely one first.</summary>
        internal static List<BreathClip> Suggest(GameObject avatar, IReadOnlyList<GameObject> surfaces)
        {
            var found = new List<(BreathClip clip, int score)>();
            foreach (var clip in ClipsOn(avatar))
            {
                if (Read(clip, avatar, surfaces) is not BreathClip read) continue;
                bool named = Breath.IsMatch(clip.name);
                var shapes = read.Shapes.Where(shape => Breath.IsMatch(shape.Name)).ToArray();
                if (!named && shapes.Length == 0) continue;
                // An emote can include a breath. Prefer the clip that does little else.
                int score = (named ? 4 : 0) + (shapes.Length > 0 ? 4 : 0) + (clip.isLooping ? 2 : 0) + (shapes.Length == read.Shapes.Count ? 1 : 0);
                found.Add((read, score));
            }
            return found.OrderByDescending(pair => pair.score).ThenBy(pair => AnimationUtility.GetCurveBindings(pair.clip.Clip).Length)
                .ThenBy(pair => pair.clip.Clip.name).Select(pair => pair.clip).ToList();
        }

        // Read every reference on the avatar's components. This finds the avatar's own controllers and those
        // added by tools such as VRCFury, without needing the VRChat SDK.
        static IEnumerable<AnimationClip> ClipsOn(GameObject avatar)
        {
            var clips = new HashSet<AnimationClip>();
            void Add(UnityEngine.Object item)
            {
                if (item is AnimationClip clip) clips.Add(clip);
                else if (item is RuntimeAnimatorController controller) clips.UnionWith(controller.animationClips.Where(used => used));
            }
            foreach (var component in avatar.GetComponentsInChildren<Component>(true))
            {
                if (component is Animator animator) Add(animator.runtimeAnimatorController);
                if (component is not MonoBehaviour) continue;
                using var data = new SerializedObject(component);
                var property = data.GetIterator();
                for (bool enter = true; property.Next(enter);)
                {
                    enter = property.propertyType is SerializedPropertyType.Generic or SerializedPropertyType.ManagedReference;
                    if (property.propertyType == SerializedPropertyType.ObjectReference) Add(property.objectReferenceValue);
                }
            }
            return clips;
        }
    }
}
