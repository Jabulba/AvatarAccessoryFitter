using System;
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
        GameObject shownSuggestion;
        GameObject manualCounterpart;
        bool counterpartRejected;

        [Serializable]
        sealed class CounterpartPair
        {
            public GameObject First;
            public GameObject Second;

            public GameObject Other(GameObject root) => root == First ? Second : root == Second ? First : null;
        }

        [SerializeField] List<CounterpartPair> pairs = new();

        public GameObject CounterpartSuggestion
        {
            get
            {
                if (!fitter || Counterpart || !fitter.HasAssignedTube) return null;
                var (candidate, matchingRenderer) = NecklaceCounterparts.Find(fitter.Necklace, fitter.CordRenderer);
                candidate = ResolveNecklace(candidate);
                if (!NecklaceCounterparts.CanPair(fitter.Necklace, candidate) ||
                    pairs.Any(pair => pair.Other(candidate))) return null;
                var draft = DraftFor(candidate);
                return draft.HasAssignedTube && draft.CordRenderer == matchingRenderer ? candidate : null;
            }
        }

        public GameObject Counterpart => fitter && fitter.Necklace
            ? pairs.Select(pair => pair.Other(fitter.Necklace)).FirstOrDefault(other => other) : null;

        public bool ConfirmSuggestedCounterpart() => ConfirmCounterpart(CounterpartSuggestion);

        public bool ConfirmCounterpart(GameObject candidate)
        {
            var root = fitter.Necklace;
            candidate = ResolveNecklace(candidate);
            if (!NecklaceCounterparts.CanPair(root, candidate) || !fitter.HasAssignedTube ||
                Counterpart || pairs.Any(pair => pair.Other(candidate))) return false;
            if (!DraftFor(candidate).HasAssignedTube) return false;
            pairs.Add(new CounterpartPair { First = root, Second = candidate });
            Refresh();
            return true;
        }

        public void RemoveCounterpart()
        {
            var root = fitter.Necklace;
            pairs.RemoveAll(pair => pair.First == root || pair.Second == root);
            ClearCounterpartPicker();
            Refresh();
        }

        void DrawCounterpartControls()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Counterpart", EditorStyles.boldLabel);
            var counterpart = Counterpart;
            if (counterpart)
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("Confirmed necklace", counterpart, typeof(GameObject), true);
                if (GUILayout.Button("Switch to counterpart")) Select(counterpart);
                if (GUILayout.Button("Remove link")) RemoveCounterpart();
                return;
            }

            if (Event.current.type == EventType.Layout) shownSuggestion = CounterpartSuggestion;
            if (shownSuggestion)
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("Suggested necklace", shownSuggestion, typeof(GameObject), true);
                if (GUILayout.Button("Locate suggestion")) EditorGUIUtility.PingObject(shownSuggestion);
                if (GUILayout.Button("Confirm suggestion"))
                    counterpartRejected = shownSuggestion != CounterpartSuggestion ||
                        !ConfirmCounterpart(shownSuggestion);
            }

            EditorGUI.BeginChangeCheck();
            manualCounterpart = (GameObject)EditorGUILayout.ObjectField("Choose manually",
                manualCounterpart, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck()) counterpartRejected = false;
            using (new EditorGUI.DisabledScope(!manualCounterpart))
                if (GUILayout.Button("Confirm chosen necklace"))
                    counterpartRejected = !ConfirmCounterpart(manualCounterpart);
            if (counterpartRejected)
                EditorGUILayout.HelpBox("Both necklaces need one supported piece assigned as Cord and must be available to link.",
                    MessageType.Warning);
        }

        void ClearCounterpartPicker()
        {
            manualCounterpart = null;
            shownSuggestion = null;
            counterpartRejected = false;
        }

        GameObject ResolveNecklace(GameObject selection)
        {
            if (!selection || !selection.scene.isLoaded) return selection;
            var renderer = selection.GetComponent<Renderer>();
            if (renderer && NecklaceHistory.For(renderer) is { } saved)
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
