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
        GameObject ResolveNecklace(GameObject selection)
        {
            if (!selection || !selection.scene.isLoaded) return selection;
            var renderer = selection.GetComponent<Renderer>();
            if (renderer && NecklaceHistory.ForNecklaceOrCopy(renderer) is { } saved && saved)
            {
                var root = NecklaceHistory.Resolve<GameObject>(saved.rootId);
                if (root && renderer.transform.IsChildOf(root.transform)) return root;
            }
            var known = drafts.FirstOrDefault(draft => draft && draft.Necklace &&
                (draft.Necklace == selection || (draft.CordRenderer &&
                    draft.CordRenderer.gameObject == selection &&
                    selection.transform.IsChildOf(draft.Necklace.transform))));
            if (known) return known.Necklace;

            // A renderer selected directly can represent the same assembly as
            // its parent when the other meshes have known companion roles.
            var scope = renderer ? selection.transform.parent : selection.transform;
            if (!scope) return selection;
            var possibleCords = scope.GetComponentsInChildren<Renderer>(true).Where(other =>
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
