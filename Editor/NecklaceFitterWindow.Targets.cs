using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        [SerializeField] List<NecklaceFitter> drafts = new();
        [SerializeField] NecklaceFitter emptyDraft;
        const string LastNecklace = "Jabulba.AvatarAccessoryFitter.LastNecklace";

        void RememberNecklace()
        {
            if (fitter && fitter.Necklace) SessionState.SetString(LastNecklace, NecklaceHistory.Id(fitter.Necklace));
        }

        /// <summary>Begin with the selected necklace and avatar, or else with the necklace this window had when it was closed.</summary>
        public void ReviewSelection()
        {
            if (Playing || fitter.Necklace) return;
            var selected = Selection.gameObjects.Where(item => !EditorUtility.IsPersistent(item) && item.scene.isLoaded).ToArray();
            // With more than an avatar and a necklace there is no telling which ones are meant.
            if (selected.Length > 2) return;
            var found = selected.Select(item => (necklace: NecklaceIn(item, out var around), avatar: around)).ToArray();
            var necklaces = found.Select(item => item.necklace).Where(item => item).Distinct().ToArray();
            var avatars = found.Where(item => !item.necklace).Select(item => item.avatar).Where(item => item).Distinct().ToArray();
            if (necklaces.Length > 1 || avatars.Length > 1) return;
            var necklace = necklaces.FirstOrDefault();
            var avatar = avatars.FirstOrDefault();
            if (necklace)
            {
                Select(necklace);
                if (!avatar || fitter.AttachmentAvatar == avatar) return;
                ChooseAvatar(avatar);
                step = FitStep.Choose;
                return;
            }
            var last = NecklaceHistory.Resolve<GameObject>(SessionState.GetString(LastNecklace, ""));
            if (last && (!avatar || DraftFor(last).AttachmentAvatar == avatar)) Select(last);
            else if (avatar) ChooseAvatar(avatar);
        }

        // Anything can be selected, so take it only when it is clearly a necklace.
        GameObject NecklaceIn(GameObject selected, out GameObject avatar)
        {
            avatar = AvatarOf(selected);
            if (IsBody(selected, avatar)) return null;
            var whole = WholeNecklace(selected, avatar);
            var draft = DraftFor(whole);
            return draft.PathProblem == null || !avatar && draft.HasDetectedCord ? whole : null;
        }

        static GameObject AvatarOf(GameObject part)
        {
            var avatars = NecklaceFitter.AvatarsInScene(FindObjectsInactive.Include);
            for (var node = part.transform; node; node = node.parent)
                if (avatars.Contains(node.gameObject)) return node.gameObject;
            return null;
        }

        // The avatar itself, a bone that carries it, or a mesh that moves with its legs.
        static bool IsBody(GameObject part, GameObject avatar)
        {
            if (!avatar) return false;
            if (NecklaceFitter.IsAvatarBone(part.transform, avatar)) return true;
            if (!part.TryGetComponent(out SkinnedMeshRenderer skin) || !skin.sharedMesh) return false;
            var rig = avatar.GetComponent<Animator>();
            if (!rig || !rig.avatar || !rig.isHuman) return false;
            var legs = new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg }.Select(rig.GetBoneTransform)
                .Where(bone => bone).Select(bone => System.Array.IndexOf(skin.bones, bone)).ToArray();
            using var weights = skin.sharedMesh.GetAllBoneWeights();
            foreach (var weight in weights)
                if (weight.weight > .1f && System.Array.IndexOf(legs, weight.boneIndex) >= 0) return true;
            return false;
        }

        // It is easy to pick only the pendant or only the cord. Look for the necklace it is a part of.
        GameObject WholeNecklace(GameObject part, GameObject avatar)
        {
            var around = new List<GameObject>();
            for (var node = part.transform; node && !IsBody(node.gameObject, avatar); node = node.parent) around.Add(node.gameObject);
            foreach (var node in around)
                if (node.GetComponent<FittedNecklace>()) return node;
            foreach (var node in around)
                if (NecklaceFitter.RenderersOf(node).Any(renderer => NecklaceHistory.ForNecklaceOrCopy(renderer) is { } saved && saved &&
                        NecklaceHistory.Resolve<GameObject>(saved.rootId) == node)) return node;
            // Looking into a large group of objects would take long.
            return around.TakeWhile(node => node == part || NecklaceFitter.RenderersOf(node).Take(21).Count() < 21)
                .FirstOrDefault(node => DraftFor(ResolveNecklace(node)).PathProblem == null) ?? part;
        }

        GameObject ResolveNecklace(GameObject selection)
        {
            if (!selection || !selection.scene.isLoaded) return selection;
            if (selection.GetComponentInParent<FittedNecklace>(true) is { } planned && planned) return planned.gameObject;
            var renderer = selection.GetComponent<Renderer>();
            // Old versions could put a fit on a body joint. Neither its history nor
            // a draft left after removing the component makes that joint a necklace.
            var avatar = renderer ? AvatarOf(selection) : null;
            bool CanUse(GameObject root) => root == selection ||
                selection.transform.IsChildOf(root.transform) && !IsBody(root, avatar);
            if (renderer && NecklaceHistory.ForNecklaceOrCopy(renderer) is { } saved && saved)
            {
                var root = NecklaceHistory.Resolve<GameObject>(saved.rootId);
                if (root && CanUse(root)) return root;
            }
            var known = drafts.FirstOrDefault(draft => draft && draft.Necklace &&
                (draft.Necklace == selection || renderer && draft.CordRenderer == renderer && CanUse(draft.Necklace)));
            if (known) return known.Necklace;

            // A renderer selected directly can represent the same assembly as
            // its parent when the other meshes have known companion roles.
            var scope = renderer ? selection.transform.parent : selection.transform;
            if (!scope || renderer && IsBody(scope.gameObject, avatar)) return selection;
            var possibleCords = NecklaceFitter.RenderersOf(scope.gameObject).Where(other =>
                NecklaceFitter.SharedMesh(other) && NecklacePiece.AuthoredRole(other) == PieceRole.Unknown)
                .Take(2).ToArray();
            if (possibleCords.Length != 1 || (renderer && possibleCords[0] != renderer)) return selection;

            known = drafts.FirstOrDefault(draft => draft && draft.Necklace &&
                draft.CordRenderer == possibleCords[0] && draft.Necklace.transform.IsChildOf(scope) &&
                possibleCords[0].transform.IsChildOf(draft.Necklace.transform));
            return known ? known.Necklace : scope.gameObject;
        }

        NecklaceFitter DraftFor(GameObject root)
        {
            var draft = root ? drafts.FirstOrDefault(entry => entry && entry.Necklace == root) : emptyDraft;
            if (draft) return draft;

            draft = CreateInstance<NecklaceFitter>();
            draft.hideFlags = HideFlags.HideAndDontSave;
            draft.SelectNecklace(root);
            if (root) drafts.Add(draft);
            else emptyDraft = draft;
            return draft;
        }

        void DisposeDrafts()
        {
            foreach (var draft in drafts.Append(emptyDraft).Where(entry => entry))
            {
                Undo.ClearUndo(draft);
                DestroyImmediate(draft);
            }
        }
    }
}
