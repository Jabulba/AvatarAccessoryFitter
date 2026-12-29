using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>A blend shape of the body that something on the avatar changes in game, such as a breath or a slider for the chest.</summary>
    public sealed class BodyShape
    {
        public string Name { get; }
        /// <summary>The mesh whose value the necklace copies.</summary>
        public SkinnedMeshRenderer Body { get; }
        /// <summary>Every mesh under the necklace with this shape. Clothes often repeat the shapes of the body.</summary>
        internal IReadOnlyList<SkinnedMeshRenderer> Skins { get; }
        /// <summary>The farthest it moves the skin close to the necklace.</summary>
        public float SkinMm { get; internal set; }
        /// <summary>It makes a part of the avatar disappear, such as a mane or the chest under a jacket. A necklace that follows would go into the body.</summary>
        public bool Hides => SkinMm > FarthestMm || Hiding.IsMatch(Name);
        /// <summary>Its value in the scene. The necklace is fitted to the body with this value.</summary>
        internal float Rest => ValueOn(Body);

        // Nothing that only changes how big the body is moves the skin by this much.
        const float FarthestMm = 80;
        static readonly Regex Hiding = new("hid(e|den|ing)|shr[iau]nk|remove|delete|disappear|kisekae|非表示|シュリンク|縮|消", RegexOptions.IgnoreCase);

        internal BodyShape(string name, SkinnedMeshRenderer body, IReadOnlyList<SkinnedMeshRenderer> skins)
        {
            Name = name;
            Body = body;
            Skins = skins;
        }

        internal float ValueOn(SkinnedMeshRenderer skin) => skin ? skin.GetBlendShapeWeight(skin.sharedMesh.GetBlendShapeIndex(Name)) : 0;
    }

    /// <summary>The values that an avatar gives to the blend shapes of some meshes.</summary>
    internal sealed class ShapeValues
    {
        const string Prefix = "blendShape.";

        readonly SkinnedMeshRenderer[] skins;
        // In the order in which they were found.
        readonly List<(SkinnedMeshRenderer skin, string name)> order = new();
        readonly Dictionary<(SkinnedMeshRenderer, string), (float least, float most)> values = new();

        ShapeValues(IEnumerable<GameObject> surfaces) => skins = surfaces.Where(surface => surface)
            .Select(surface => surface.GetComponent<SkinnedMeshRenderer>()).Where(skin => skin && skin.sharedMesh).ToArray();

        /// <summary>What everything on this avatar does to these meshes.</summary>
        internal static ShapeValues Of(GameObject avatar, IEnumerable<GameObject> surfaces)
        {
            var found = new ShapeValues(surfaces);
            if (found.skins.Length == 0) return found;
            foreach (var clip in found.ReadComponents(avatar)) found.Read(clip, avatar);
            return found;
        }

        /// <summary>What one animation does to these meshes.</summary>
        internal static ShapeValues Of(AnimationClip clip, GameObject avatar, IEnumerable<GameObject> surfaces)
        {
            var found = new ShapeValues(surfaces);
            if (clip && avatar) found.Read(clip, avatar);
            return found;
        }

        /// <summary>The shapes that do not keep the value they have in the scene.</summary>
        internal IEnumerable<BodyShape> Changing()
        {
            foreach (var group in order.Where(Changes).GroupBy(item => item.name))
                yield return new BodyShape(group.Key, group.First().skin, skins.Where(skin => skin && skin.sharedMesh && skin.sharedMesh.GetBlendShapeIndex(group.Key) >= 0).ToArray());

            bool Changes((SkinnedMeshRenderer skin, string name) item)
            {
                if (!item.skin || !item.skin.sharedMesh || item.skin.sharedMesh.GetBlendShapeIndex(item.name) is var index && index < 0) return false;
                float rest = item.skin.GetBlendShapeWeight(index);
                // The necklace is known at 0, at 100 and at the value in the scene.
                return rest is >= 0 and <= 100 && (values[item].least < rest - .01f || values[item].most > rest + .01f);
            }
        }

        void Add(SkinnedMeshRenderer skin, string name, float least, float most)
        {
            if (values.TryGetValue((skin, name), out var known)) values[(skin, name)] = (Mathf.Min(known.least, least), Mathf.Max(known.most, most));
            else if (skin.sharedMesh.GetBlendShapeIndex(name) >= 0)
            {
                values.Add((skin, name), (least, most));
                order.Add((skin, name));
            }
        }

        void Read(AnimationClip clip, GameObject avatar)
        {
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (binding.type != typeof(SkinnedMeshRenderer) || !binding.propertyName.StartsWith(Prefix)) continue;
                string name = binding.propertyName[Prefix.Length..];
                var target = avatar.transform.Find(binding.path);
                // A clip merged by another tool can start its paths somewhere below the avatar.
                string last = binding.path[(binding.path.LastIndexOf('/') + 1)..];
                var skin = skins.FirstOrDefault(item => item.transform == target) ?? (target ? null : skins.FirstOrDefault(item => item.name == last));
                if (!skin || AnimationUtility.GetEditorCurve(clip, binding) is not { length: > 0 } curve) continue;
                Add(skin, name, curve.keys.Min(key => key.value), curve.keys.Max(key => key.value));
            }
        }

        // Read every reference on the avatar's components. This finds the avatar's own controllers and those
        // added by tools such as VRCFury, without needing the VRChat SDK.
        IEnumerable<AnimationClip> ReadComponents(GameObject avatar)
        {
            var clips = new HashSet<AnimationClip>();
            void Take(UnityEngine.Object item)
            {
                if (item is AnimationClip clip) clips.Add(clip);
                else if (item is RuntimeAnimatorController controller) clips.UnionWith(controller.animationClips.Where(used => used));
            }
            foreach (var component in avatar.GetComponentsInChildren<Component>(true))
            {
                if (component is Animator animator) Take(animator.runtimeAnimatorController);
                if (component is not MonoBehaviour) continue;
                using var data = new SerializedObject(component);
                var property = data.GetIterator();
                for (bool enter = true; property.Next(enter);)
                {
                    enter = property.propertyType is SerializedPropertyType.Generic or SerializedPropertyType.ManagedReference;
                    if (property.propertyType == SerializedPropertyType.ObjectReference) Take(property.objectReferenceValue);
                    // A toggle or slider of VRCFury can set a shape without any animation.
                    else if (property.propertyType == SerializedPropertyType.ManagedReference && property.managedReferenceFullTypename.EndsWith(".BlendShapeAction")) ReadAction(property);
                }
            }
            return clips;
        }

        void ReadAction(SerializedProperty action)
        {
            if (action.FindPropertyRelative("blendShape")?.stringValue is not { Length: > 0 } name) return;
            float value = action.FindPropertyRelative("blendShapeValue")?.floatValue ?? 100;
            var only = action.FindPropertyRelative("allRenderers")?.boolValue == false ? action.FindPropertyRelative("renderer")?.objectReferenceValue : null;
            foreach (var skin in skins) if (!only || only == skin) Add(skin, name, value, value);
        }
    }
}
