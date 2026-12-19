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
                if (!fitter || Counterpart) return null;
                var candidate = NecklaceCounterparts.Find(fitter.Necklace, fitter.CordRenderer);
                return candidate && !pairs.Any(pair => pair.Other(candidate)) ? candidate : null;
            }
        }

        public GameObject Counterpart => fitter && fitter.Necklace
            ? pairs.Select(pair => pair.Other(fitter.Necklace)).FirstOrDefault(other => other) : null;

        public bool ConfirmSuggestedCounterpart() => ConfirmCounterpart(CounterpartSuggestion);

        public bool ConfirmCounterpart(GameObject candidate)
        {
            var root = fitter.Necklace;
            if (!NecklaceCounterparts.CanPair(root, candidate) || !fitter.HasCord ||
                Counterpart || pairs.Any(pair => pair.Other(candidate))) return false;
            if (!DraftFor(candidate, requireCord: true)) return false;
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
                EditorGUILayout.HelpBox("Choose a separate local necklace with a supported cord and no active link.",
                    MessageType.Warning);
        }

        void ClearCounterpartPicker()
        {
            manualCounterpart = null;
            shownSuggestion = null;
            counterpartRejected = false;
        }

        NecklaceFitter DraftFor(GameObject root, bool requireCord = false)
        {
            var draft = root ? drafts.FirstOrDefault(entry => entry && entry.Necklace == root) : emptyDraft;
            if (draft) return !requireCord || draft.HasCord ? draft : null;

            draft = CreateInstance<NecklaceFitter>();
            draft.hideFlags = HideFlags.HideAndDontSave;
            draft.SelectNecklace(root);
            if (requireCord && !draft.HasCord)
            {
                DestroyImmediate(draft);
                return null;
            }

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
