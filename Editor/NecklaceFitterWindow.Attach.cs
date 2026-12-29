using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Make the applied necklace a part of the avatar.
    public sealed partial class NecklaceFitterWindow
    {
        // Read after a change, because finding these takes a moment.
        GameObject wearer;
        string linkProblem;
        (string how, Transform bone)? attachment;
        HumanBodyBones? chestBone, neckBone;
        bool insideAvatar, sitsHigh, byHand;

        HumanBodyBones? attachTo;
        Transform otherBone;
        [SerializeField] bool showOtherWays, moveIntoBone;

        /// <summary>The attachment shown in the header of the Attach step.</summary>
        public string AttachmentSummary { get; private set; }

        bool NeedsAttaching => wearer && attachment == null && !byHand;

        void ReadAttachment()
        {
            wearer = fitter.Necklace && fitter.CurrentFit != null ? fitter.AttachmentAvatar : null;
            attachment = null;
            AttachmentSummary = null;
            if (!wearer) return;
            attachment = fitter.FindAttachment(out linkProblem);
            byHand = fitter.AttachesByHand;
            insideAvatar = fitter.Necklace.transform.IsChildOf(wearer.transform);
            var bones = fitter.AttachmentBones.Cast<HumanBodyBones?>().ToArray();
            chestBone = bones.FirstOrDefault(bone => bone != HumanBodyBones.Neck);
            neckBone = bones.FirstOrDefault(bone => bone == HumanBodyBones.Neck);
            sitsHigh = fitter.SitsHigh;
            AttachmentSummary = AttachSummary();
        }

        string AttachSummary() => attachment != null ? FirstUpper(FollowedName()) : byHand && wearer ? "By yourself" : null;

        string FollowedName()
        {
            var bone = attachment?.bone;
            if (!bone) return "avatar";
            var rig = wearer.GetComponent<Animator>();
            if (!rig || !rig.avatar || !rig.avatar.isValid || !rig.isHuman) return bone.name;
            bool Is(HumanBodyBones? wanted) => wanted is HumanBodyBones part && rig.GetBoneTransform(part) == bone;
            return Is(HumanBodyBones.UpperChest) || Is(HumanBodyBones.Chest) || Is(chestBone) ? "chest" : Is(neckBone) ? "neck" : bone.name;
        }

        static string FirstUpper(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];

        void DrawAttach()
        {
            using var inset = new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(4, 4, 0, 10) });
            if (!wearer) return;
            if (attachment is { } link)
            {
                Say($"The necklace follows the {FollowedName()}. It is attached {link.how}.");
                Whisper("To attach it another way, undo that first.");
                if (GoButton("Done")) Open(FitStep.Done);
                return;
            }
            using (new Box(Mood.Warning))
            {
                Tell("One step left", Mood.Warning, true);
                Tell(insideAvatar ? "The necklace is inside your avatar, but it doesn’t follow a bone. Attach it, or it stays in place when your avatar moves."
                    : $"The necklace isn’t part of {wearer.name} yet. Attach it, or it won’t be uploaded.", Mood.Warning);
            }
            Question("What should it follow?");
            Gap(4);
            var likely = sitsHigh && neckBone.HasValue ? neckBone : chestBone ?? neckBone;
            var chosen = attachTo is HumanBodyBones wanted && (wanted == chestBone || wanted == neckBone) ? attachTo : likely;
            if (likely.HasValue)
                using (new EditorGUILayout.HorizontalScope(GUILayout.Height(44)))
                {
                    if (chestBone.HasValue && Tile("Chest", "For hanging necklaces", !otherBone && chosen == chestBone, likely == chestBone)) Choose(chestBone);
                    if (neckBone.HasValue && Tile("Neck", "For collars and chokers", !otherBone && chosen == neckBone, likely == neckBone)) Choose(neckBone);
                }
            else
            {
                Whisper("Your avatar has no humanoid rig, so choose the bone yourself. Drag it here from the Hierarchy.");
                DrawOtherBone("Bone");
            }

            bool fury = NecklaceFitter.HasVRCFury && !moveIntoBone;
            string blocked = linkProblem ?? (fury && insideAvatar ? null : fitter.ParentProblem);
            string name = otherBone ? otherBone.name : chosen == chestBone ? "Chest" : "Neck";
            if (GoButton(otherBone || likely.HasValue ? "Attach to the " + name : "Attach", blocked == null && (otherBone || likely.HasValue)))
                Later(() =>
                {
                    bool done = otherBone ? fury ? fitter.LinkWithVRCFury(otherBone) : fitter.MoveUnderBone(otherBone)
                        : fury ? fitter.LinkWithVRCFury(chosen.Value) : fitter.MoveUnderBone(chosen.Value);
                    if (done)
                    {
                        fitter.SetAttachesByHand(false);
                        Open(FitStep.Done);
                    }
                });
            if (blocked != null) Notice(blocked, Mood.Warning);
            Whisper(fury ? "Uses VRCFury, which is in your project." : "Moves the necklace into that bone of your avatar.");
            Gap();
            showOtherWays = Bar(showOtherWays, "Other ways");
            if (showOtherWays)
                using (Inset())
                {
                    if (likely.HasValue) DrawOtherBone("Another bone");
                    if (NecklaceFitter.HasVRCFury)
                        moveIntoBone = EditorGUILayout.ToggleLeft("Move it into the bone instead of using VRCFury", moveIntoBone);
                    if (byHand) Whisper("You chose to attach it yourself. Do that before you upload.");
                    else if (GUILayout.Button("I’ll Attach It Myself")) Later(AttachByHand);
                }

            void Choose(HumanBodyBones? bone)
            {
                attachTo = bone;
                otherBone = null;
            }
        }

        void DrawOtherBone(string label)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(label, GUILayout.Width(100));
                EditorGUI.BeginChangeCheck();
                var picked = (Transform)EditorGUILayout.ObjectField(otherBone, typeof(Transform), true);
                if (EditorGUI.EndChangeCheck()) otherBone = fitter.CanFollow(picked) ? picked : null;
            }
        }

        /// <summary>Stop reminding the user to attach this necklace. This is saved with its fits.</summary>
        public void AttachByHand()
        {
            fitter.SetAttachesByHand(true);
            Open(FitStep.Done);
        }
    }
}
