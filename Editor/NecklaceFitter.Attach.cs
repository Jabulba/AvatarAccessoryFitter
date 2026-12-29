using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        static readonly HumanBodyBones[] NecklaceBones = { HumanBodyBones.UpperChest, HumanBodyBones.Chest, HumanBodyBones.Spine, HumanBodyBones.Neck };

        IEnumerable<GameObject> FittedOn => (CurrentFit?.surfaces ?? Array.Empty<SavedSurface>())
            .Select(saved => string.IsNullOrEmpty(saved.id) ? saved.source : NecklaceHistory.Resolve<GameObject>(saved.id));

        AvatarNeck? Wearer => AvatarNeck.Find(new[] { AttachmentAvatar });

        /// <summary>The avatar that would wear the necklace.</summary>
        public GameObject AttachmentAvatar
        {
            get
            {
                if (!necklace) return null;
                // The necklace may still be under a previous wearer.
                if (Avatar is GameObject chosen && chosen) return chosen;
                // A finished necklace may be reopened without choosing the avatar again.
                return FittedOn.Where(source => source).Select(source => source.transform).Append(necklace.transform.parent)
                    .Select(AvatarAround).FirstOrDefault(root => root);
            }
        }

        static GameObject AvatarAround(Transform node)
        {
            if (!node) return null;
            var parts = node.GetComponentsInParent<Component>(true).Where(part => part).ToArray();
            var root = parts.FirstOrDefault(part => part.GetType().Name == "VRCAvatarDescriptor") ?? parts.LastOrDefault(part => part is Animator);
            return root ? root.gameObject : null;
        }

        /// <summary>Bones on the avatar that a necklace can follow, the best one for a hanging necklace first.</summary>
        public IReadOnlyList<HumanBodyBones> AttachmentBones => necklace && Wearer is AvatarNeck wearer
            ? NecklaceBones.Where(bone => wearer.Avatar.GetBoneTransform(bone)).ToArray() : Array.Empty<HumanBodyBones>();

        /// <summary>The cord lies around the neck like a collar instead of hanging down on the chest.</summary>
        public bool SitsHigh => cord && Wearer is AvatarNeck wearer &&
            (BakedVersion == null && PathConfirmed && PreviewEditedFit() is { } fit ? fit.Vertices : WorldVertices(cord)).Min(vertex => vertex.y) > wearer.Neck.y - wearer.Shoulders * .2f;

        /// <summary>What makes the necklace follow the avatar, or null when nothing does.</summary>
        public string Attachment => FindAttachment(out _)?.how;

        /// <summary>The bone that the necklace follows, when that is known.</summary>
        public Transform AttachedBone => FindAttachment(out _)?.bone;

        internal (string how, Transform bone)? FindAttachment(out string problem)
        {
            problem = null;
            if (AttachmentAvatar is not GameObject root || !root) return null;
            if (OnAvatarBone)
            {
                problem = BoneProblem;
                return null;
            }
            // A link on the necklace goes with it when it moves to another avatar.
            (string how, Transform bone)? current = null;
            foreach (var component in necklace.GetComponentsInChildren<Component>(true))
            {
                if (LinkOf(component, root) is not { } link) continue;
                if (link.bone && !link.bone.IsChildOf(root.transform))
                {
                    problem = $"The necklace is attached {link.how} to a bone outside {root.name}. Remove that link or change its target first.";
                    return null;
                }
                current ??= link;
            }
            // Nothing outside the avatar is uploaded with it.
            if (!necklace.transform.IsChildOf(root.transform)) return null;
            if (current != null) return current;
            for (var node = necklace.transform.parent; node && node != root.transform; node = node.parent)
                foreach (var component in node.GetComponents<Component>())
                    if (LinkOf(component, root) is { } link && (!link.bone || link.bone.IsChildOf(root.transform))) return link;
            var bones = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(skin => !skin.transform.IsChildOf(necklace.transform)).SelectMany(skin => skin.bones).Where(bone => bone).ToHashSet();
            if (Wearer is AvatarNeck wearer)
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                    if (wearer.Avatar.GetBoneTransform((HumanBodyBones)i) is Transform bone && bone) bones.Add(bone);
            for (var node = necklace.transform.parent; node && node != root.transform; node = node.parent)
                if (bones.Contains(node)) return ("under the " + node.name + " bone", node);
            return null;
        }

        // Moving this object moves the cord.
        bool CarriesCord(Transform node) => node && (necklace.transform.IsChildOf(node) || cord && (cord.transform.IsChildOf(node) ||
            cord is SkinnedMeshRenderer skin && skin.bones.Any(bone => bone && bone.IsChildOf(node))));

        static Transform ParentSource(Component component)
        {
            if (!component) return null;
            if (component is UnityEngine.Animations.ParentConstraint constraint)
                return Enumerable.Range(0, constraint.sourceCount).Select(i => constraint.GetSource(i).sourceTransform).FirstOrDefault(item => item);
            if (component.GetType().Name != "VRCParentConstraint") return null;
            using var data = new SerializedObject(component);
            return data.FindProperty("Sources.source0.SourceTransform")?.objectReferenceValue as Transform;
        }

        (string how, Transform bone)? LinkOf(Component component, GameObject root)
        {
            if (!component) return null;
            string type = component.GetType().Name;
            if (type is "ParentConstraint" or "VRCParentConstraint" or "ModularAvatarBoneProxy" or "ModularAvatarMergeArmature")
            {
                if (!CarriesCord(component.transform)) return null;
                if (type.StartsWith("Modular")) return ("with Modular Avatar", null);
                var source = ParentSource(component);
                return source ? ("with a Parent Constraint", source) : null;
            }
            if (type != "VRCFury") return null;
            using var fury = new SerializedObject(component);
            if (fury.FindProperty("content") is not { propertyType: SerializedPropertyType.ManagedReference } content ||
                !content.managedReferenceFullTypename.EndsWith("ArmatureLink")) return null;
            // A link that was added but not filled in does nothing.
            if (content.FindPropertyRelative("propBone")?.objectReferenceValue is not GameObject part || !part || !CarriesCord(part.transform)) return null;
            var targets = content.FindPropertyRelative("linkTo");
            for (int i = 0; targets != null && i < targets.arraySize; i++)
            {
                var target = targets.GetArrayElementAtIndex(i);
                string offset = target.FindPropertyRelative("offset").stringValue;
                Transform bone = null;
                if (target.FindPropertyRelative("useBone").boolValue)
                {
                    if (Wearer is AvatarNeck wearer) bone = wearer.Avatar.GetBoneTransform((HumanBodyBones)target.FindPropertyRelative("bone").intValue);
                }
                else if (target.FindPropertyRelative("useObj").boolValue)
                    bone = target.FindPropertyRelative("obj").objectReferenceValue is GameObject item && item ? item.transform : null;
                else if (offset != "") bone = root.transform.Find(offset);
                if (bone) return ("with a VRCFury Armature Link", bone);
            }
            return null;
        }

        /// <summary>The user attaches this necklace some other way and needs no reminder. Saved with its fits.</summary>
        public bool AttachesByHand => Planned is PlannedFit plan ? plan.attachesByHand : SelectedHistory is NecklaceHistory saved && saved && saved.attachesByHand;

        public void SetAttachesByHand(bool byHand)
        {
            if (AttachesByHand == byHand) return;
            if (Planned is PlannedFit plan)
            {
                Remember(plan.With(next => next.attachesByHand = byHand));
                return;
            }
            if (SelectedHistory is not NecklaceHistory saved || !saved) return;
            saved.attachesByHand = byHand;
            EditorUtility.SetDirty(saved);
            AssetDatabase.SaveAssetIfDirty(saved);
        }

        /// <summary>Why the necklace cannot get another parent, or null when it can.</summary>
        public string AttachmentProblem => CannotAttach(false);

        string CannotAttach(bool alreadyInside)
        {
            FindAttachment(out string problem);
            return problem ?? (alreadyInside ? null : ParentProblem);
        }

        internal string ParentProblem => necklace && PrefabUtility.IsPartOfPrefabInstance(necklace) &&
            !PrefabUtility.IsOutermostPrefabInstanceRoot(necklace)
            ? "This necklace is part of the avatar's prefab, so it cannot be moved. Unpack the prefab or attach it by hand." : null;

        /// <summary>Put the necklace under a bone without moving it in the scene.</summary>
        public bool MoveUnderBone(HumanBodyBones bone) => Wearer is AvatarNeck wearer && MoveUnderBone(wearer.Avatar.GetBoneTransform(bone));

        public bool MoveUnderBone(Transform bone)
        {
            if (AttachmentProblem != null || !CanFollow(bone)) return false;
            Reparent(bone, "Attach necklace");
            return true;
        }

        /// <summary>This object is a part of the avatar that the necklace can follow.</summary>
        public bool CanFollow(Transform bone) => bone && AttachmentAvatar is GameObject root && root &&
            bone.IsChildOf(root.transform) && !bone.IsChildOf(necklace.transform);

        public static bool HasVRCFury => FuryApi != null;

        static readonly Type FuryApi = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly => assembly.GetName().Name == "com.vrcfury.api")?.GetType("com.vrcfury.api.FuryComponents");

        /// <summary>Add a VRCFury Armature Link. The necklace stays in the avatar's root and joins the bone on upload.</summary>
        public bool LinkWithVRCFury(HumanBodyBones bone) =>
            Wearer is AvatarNeck wearer && wearer.Avatar.GetBoneTransform(bone) && LinkWithVRCFury<HumanBodyBones>(bone);

        public bool LinkWithVRCFury(Transform bone) => CanFollow(bone) && LinkWithVRCFury<GameObject>(bone.gameObject);

        bool LinkWithVRCFury<T>(T target)
        {
            // VRCFury is optional and its assembly is not there without the VRChat SDK, so look it up instead of referencing it.
            var create = FuryApi?.GetMethod("CreateArmatureLink", new[] { typeof(GameObject) });
            if (create == null || AttachmentAvatar is not GameObject root || !root) return false;
            bool inside = necklace.transform.IsChildOf(root.transform);
            if (CannotAttach(inside) != null) return false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            if (!inside) Reparent(root.transform, "Attach necklace");
            var before = necklace.GetComponents<Component>();
            var link = create.Invoke(null, new object[] { necklace });
            // The fit is already in the right place. Do not snap it to the bone or merge its own bones.
            link.GetType().GetMethod("SetRecursive").Invoke(link, new object[] { false });
            link.GetType().GetMethod("SetAlign").Invoke(link, new object[] { false });
            link.GetType().GetMethod("LinkTo", new[] { typeof(T), typeof(string) }).Invoke(link, new object[] { target, "" });
            foreach (var added in necklace.GetComponents<Component>().Except(before))
            {
                Undo.RegisterCreatedObjectUndo(added, "Attach necklace");
                EditorUtility.SetDirty(added);
            }
            Undo.SetCurrentGroupName("Attach necklace");
            Undo.CollapseUndoOperations(group);
            return true;
        }

        void Reparent(Transform parent, string action)
        {
            if (necklace.transform.parent != parent) Undo.SetTransformParent(necklace.transform, parent, true, action);
        }
    }
}
