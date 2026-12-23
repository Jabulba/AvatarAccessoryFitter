using System.Collections.Generic;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Where a necklace belongs on a humanoid avatar in its current pose, in world space.</summary>
    internal readonly struct AvatarNeck
    {
        internal readonly Animator Avatar;
        internal readonly Vector3 Neck, Head, Hips, Right, Forward;
        /// <summary>Distance between the upper arm joints. Everything else is sized from it.</summary>
        internal readonly float Shoulders;

        AvatarNeck(Animator avatar, Vector3 neck, Vector3 head, Vector3 hips, Vector3 left, Vector3 right)
        {
            Avatar = avatar;
            Neck = neck;
            Head = head;
            Hips = hips;
            Shoulders = Vector3.Distance(left, right);
            Right = Vector3.ProjectOnPlane(right - left, Vector3.up).normalized;
            Forward = Vector3.Cross(Right, Vector3.up);
        }

        internal static AvatarNeck? Find(IEnumerable<GameObject> candidates)
        {
            foreach (var candidate in candidates)
            {
                if (!candidate) continue;
                foreach (var animator in candidate.GetComponentsInParent<Animator>(true))
                    if (Read(animator) is AvatarNeck neck) return neck;
            }
            return null;
        }

        static AvatarNeck? Read(Animator animator)
        {
            if (!animator.avatar || !animator.avatar.isValid || !animator.isHuman) return null;
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var left = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var right = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (!head || !hips || !left || !right) return null;
            // The neck bone is optional in a humanoid rig.
            var bone = animator.GetBoneTransform(HumanBodyBones.Neck);
            var neck = bone ? bone.position : Vector3.Lerp((left.position + right.position) * .5f, head.position, .4f);
            var result = new AvatarNeck(animator, neck, head.position, hips.position, left.position, right.position);
            return result.Shoulders > 0 && result.Right != Vector3.zero && head.position.y > hips.position.y ? result : null;
        }

        internal bool SamePlace(AvatarNeck other)
        {
            static bool Same(Vector3 a, Vector3 b) => (a - b).sqrMagnitude <= NecklaceFitter.SamePlace * NecklaceFitter.SamePlace;
            return Avatar == other.Avatar && Same(Neck, other.Neck) && Same(Head, other.Head) && Same(Hips, other.Hips) &&
                Same(Right, other.Right) && Same(Forward, other.Forward) && Mathf.Abs(Shoulders - other.Shoulders) <= NecklaceFitter.SamePlace;
        }

        internal void Append(ref Hash128 signature)
        {
            signature.Append(Avatar.GetInstanceID());
            var values = new[] { Neck, Head, Hips, Right, Forward };
            signature.Append(values);
            signature.Append(Shoulders);
        }
    }
}
