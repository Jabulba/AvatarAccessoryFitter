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

        // A finished necklace may be reopened without choosing the avatar again.
        AvatarNeck? Wearer => AvatarNeck.Find(new[] { necklace, Avatar }
            .Concat((BakedVersion?.surfaces ?? Array.Empty<SavedSurface>()).Select(saved => NecklaceHistory.Resolve<GameObject>(saved.id)))
            .Where(item => item));

        /// <summary>The avatar that would wear the necklace.</summary>
        public GameObject AttachmentAvatar => necklace && Wearer is AvatarNeck wearer ? wearer.Avatar.gameObject : null;

        /// <summary>Bones on the avatar that a necklace can follow, the best one first.</summary>
        public IReadOnlyList<HumanBodyBones> AttachmentBones => necklace && Wearer is AvatarNeck wearer
            ? NecklaceBones.Where(bone => wearer.Avatar.GetBoneTransform(bone)).ToArray() : Array.Empty<HumanBodyBones>();

        /// <summary>What makes the necklace follow the avatar, or null when nothing does.</summary>
        public string Attachment
        {
            get
            {
                if (!necklace || Wearer is not AvatarNeck wearer) return null;
                for (var node = necklace.transform; node && node != wearer.Avatar.transform; node = node.parent)
                    foreach (var component in node.GetComponents<Component>())
                        if (LinkName(component) is string name) return name;
                if (!necklace.transform.IsChildOf(wearer.Avatar.transform)) return null;
                var bones = Enumerable.Range(0, (int)HumanBodyBones.LastBone)
                    .Select(bone => wearer.Avatar.GetBoneTransform((HumanBodyBones)bone)).Where(bone => bone).ToHashSet();
                for (var node = necklace.transform.parent; node && node != wearer.Avatar.transform; node = node.parent)
                    if (bones.Contains(node)) return "under the " + node.name + " bone";
                return null;
            }
        }

        static string LinkName(Component component)
        {
            if (!component) return null;
            switch (component.GetType().Name)
            {
                case "ParentConstraint" or "VRCParentConstraint": return "with a Parent Constraint";
                case "ModularAvatarBoneProxy" or "ModularAvatarMergeArmature": return "with Modular Avatar";
                case "VRCFury":
                    using (var data = new SerializedObject(component))
                        return data.FindProperty("content") is { propertyType: SerializedPropertyType.ManagedReference } content &&
                            content.managedReferenceFullTypename.EndsWith("ArmatureLink") ? "with a VRCFury Armature Link" : null;
                default: return null;
            }
        }

        /// <summary>Why the necklace cannot get another parent, or null when it can.</summary>
        public string AttachmentProblem => necklace && PrefabUtility.IsPartOfPrefabInstance(necklace) &&
            !PrefabUtility.IsOutermostPrefabInstanceRoot(necklace)
            ? "This necklace is part of the avatar's prefab, so it cannot be moved. Unpack the prefab or attach it by hand." : null;

        /// <summary>Put the necklace under a bone without moving it in the scene.</summary>
        public bool MoveUnderBone(HumanBodyBones bone)
        {
            if (AttachmentProblem != null || Wearer is not AvatarNeck wearer || wearer.Avatar.GetBoneTransform(bone) is not Transform target || !target)
                return false;
            Reparent(target, "Attach necklace");
            return true;
        }

        public static bool HasVRCFury => FuryApi != null;

        static readonly Type FuryApi = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly => assembly.GetName().Name == "com.vrcfury.api")?.GetType("com.vrcfury.api.FuryComponents");

        /// <summary>Add a VRCFury Armature Link. The necklace stays in the avatar's root and joins the bone on upload.</summary>
        public bool LinkWithVRCFury(HumanBodyBones bone)
        {
            // VRCFury is optional and its assembly is not there without the VRChat SDK, so look it up instead of referencing it.
            var create = FuryApi?.GetMethod("CreateArmatureLink", new[] { typeof(GameObject) });
            if (create == null || Wearer is not AvatarNeck wearer) return false;
            bool inside = necklace.transform.IsChildOf(wearer.Avatar.transform);
            if (!inside && AttachmentProblem != null) return false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            if (!inside) Reparent(wearer.Avatar.transform, "Attach necklace");
            var before = necklace.GetComponents<Component>();
            var link = create.Invoke(null, new object[] { necklace });
            // The fit is already in the right place. Do not snap it to the bone or merge its own bones.
            link.GetType().GetMethod("SetRecursive").Invoke(link, new object[] { false });
            link.GetType().GetMethod("SetAlign").Invoke(link, new object[] { false });
            link.GetType().GetMethod("LinkTo", new[] { typeof(HumanBodyBones), typeof(string) }).Invoke(link, new object[] { bone, "" });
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

    public sealed partial class NecklaceFitterWindow
    {
        HumanBodyBones? attachTo;

        void DrawAttachment()
        {
            var avatar = fitter.AttachmentAvatar;
            if (!avatar) return;
            if (fitter.Attachment is string attached)
            {
                EditorGUILayout.LabelField("Attached to the avatar " + attached + ".", EditorStyles.wordWrappedMiniLabel);
                return;
            }
            EditorGUILayout.HelpBox($"Not attached to {avatar.name} yet. As soon as the avatar moves, the necklace stays behind and can end up inside the body. " +
                "Attach it here, or do it your own way.", MessageType.Warning);
            var bones = fitter.AttachmentBones;
            if (bones.Count == 0) return;
            int index = attachTo is HumanBodyBones chosen ? Mathf.Max(0, bones.ToList().IndexOf(chosen)) : 0;
            index = EditorGUILayout.Popup("Follow bone", index, bones.Select(bone => ObjectNames.NicifyVariableName(bone.ToString())).ToArray());
            attachTo = bones[index];
            using (new EditorGUILayout.HorizontalScope())
            {
                if (NecklaceFitter.HasVRCFury && GUILayout.Button(new GUIContent("VRCFury Armature Link",
                    "Keep the necklace in the avatar's root. VRCFury joins it to the bone when you upload.")))
                    Attached(fitter.LinkWithVRCFury(bones[index]));
                using (new EditorGUI.DisabledScope(fitter.AttachmentProblem != null))
                    if (GUILayout.Button(new GUIContent("Move Under Bone", "Move the necklace into the avatar's bones now.")))
                        Attached(fitter.MoveUnderBone(bones[index]));
            }
            if (fitter.AttachmentProblem != null) EditorGUILayout.HelpBox(fitter.AttachmentProblem, MessageType.Info);
        }

        void Attached(bool done)
        {
            if (!done) return;
            Refresh();
            GUIUtility.ExitGUI();
        }
    }
}
