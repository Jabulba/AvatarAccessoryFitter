using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Let the pendant of the applied necklace move.
    public sealed partial class NecklaceFitterWindow
    {
        // Read after a change, because finding these takes a moment.
        bool canSwing, swings, ownSwing;
        string swingProblem;
        SwingAdvice swingAdvice;

        /// <summary>What the tool thinks of the PhysBones that the necklace came with, or null when it has none.</summary>
        public SwingAdvice SwingAdvice => swingAdvice;

        [SerializeField] SwingSettings swingDraft = new();
        [SerializeField] bool showSwingMore;
        NecklaceFitter.SwingPreview swinging;
        double swingStarted;

        /// <summary>The Scene view shows how far the pendant can swing.</summary>
        public bool PlaysSwing => swinging != null;

        void ReadSwing()
        {
            swingProblem = fitter.BakedVersion != null ? fitter.SwingProblem : null;
            canSwing = fitter.BakedVersion != null && swingProblem == null;
            swings = canSwing && fitter.Swings;
            ownSwing = canSwing && !swings && fitter.HasOwnSwing;
            swingAdvice = canSwing && step == FitStep.Swing && wearsFit ? fitter.AdviseSwing(displayedFit) : null;
            if (swingAdvice == null) swingDraft.own = OwnSwing.Keep;
        }

        string SwingSummary() => Applied && swingProblem != null ? "Moves with the avatar" : swings ? "Swings" : Applied && shown > FitStep.Swing && canSwing ? ownSwing ? "Its own" : "Stays still" : null;

        /// <summary>Set up the swing of a necklace that is already fitted.</summary>
        public void OpenSwing()
        {
            // A necklace from an earlier session only remembers its fit. The limits need the avatar.
            if (AlreadyFitted) ChooseSetup(fitter.BakedVersion);
            if (AlreadyFitted) return;
            swingDraft = fitter.Swing;
            Open(FitStep.Swing);
        }

        /// <summary>Give the necklace this movement.</summary>
        public bool SetUpSwing(SwingSettings settings)
        {
            StopSwing();
            bool done = fitter.ApplySwing(settings);
            if (done)
            {
                expectBaked = true;
                step = FitStep.Done;
            }
            Refresh();
            return done;
        }

        void DrawSwing()
        {
            using var inset = new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(4, 4, 0, 10) });
            Question("How should the pendant swing?");
            var draft = swingDraft;
            bool changed = false, limits = false;
            if (swingAdvice != null)
            {
                Say("This necklace came with its own PhysBones.");
                Gap(4);
                changed |= Pick(OwnSwing.Keep, "Keep them as they are");
                using (new EditorGUI.DisabledScope(!swingAdvice.CanFixLimits)) changed |= Pick(OwnSwing.FixLimits, "Only fix how far they swing");
                changed |= Pick(OwnSwing.Replace, "Replace them");
                if (changed) StopSwing();
                if (draft.own == OwnSwing.Keep)
                {
                    if (GoButton("Keep Them")) Later(() => { if (swings) SetUpSwing(Wanted(false)); else Open(FitStep.Done); });
                    return;
                }
                limits = draft.own == OwnSwing.FixLimits;
            }
            else Say("This step is optional. The pendant gets a PhysBone that swings freely but stops before it goes into the body.");
            Gap(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (limits) changed |= HowFar();
                else
                {
                    GUILayout.Label(new GUIContent("Heavy", "Moves little and settles quickly"), GUILayout.Width(42));
                    EditorGUI.BeginChangeCheck();
                    draft.lightness = GUILayout.HorizontalSlider(draft.lightness, 0, 1);
                    changed |= EditorGUI.EndChangeCheck();
                    GUILayout.Label(new GUIContent("Light", "Swings wide and for longer"), GUILayout.Width(34));
                }
                if (GUILayout.Toggle(PlaysSwing, new GUIContent(PlaysSwing ? "Stop" : "Show", "Watch in the Scene view how far it can swing."), EditorStyles.miniButton, GUILayout.Width(44)) != PlaysSwing)
                {
                    if (PlaysSwing) Later(StopSwing);
                    else Later(PlaySwing);
                }
            }
            if (PlaysSwing && swinging.Room.Degrees < draft.Degrees - 1)
                Whisper($"There is only room for {swinging.Room.Degrees:0}° on this avatar.");
            if (!limits) showSwingMore = Bar(showSwingMore, "More");
            if (showSwingMore && !limits)
                using (Inset())
                {
                    changed |= HowFar();
                    changed |= Own("Bounce", "How long it keeps swinging", ref draft.ownBounce, ref draft.bounce, draft.Bounce, 0, 100, "%", 100);
                    changed |= Own("Gravity", "How much it hangs down when the avatar leans or lies down", ref draft.ownGravity, ref draft.gravity, draft.Gravity, 0, 100, "%", 100);
                    draft.touch = EditorGUILayout.ToggleLeft("Hands can push it", draft.touch);
                    draft.grab = EditorGUILayout.ToggleLeft("Hands can grab it", draft.grab);
                }
            if (changed) Later(PlaySwing);
            if (!string.IsNullOrEmpty(fitter.SwingError)) Notice(fitter.SwingError, Mood.Problem);
            if (GoButton(swings ? "Update the Swing" : limits ? "Fix the Limits" : swingAdvice != null ? "Replace the PhysBones" : "Add the Swing")) Later(() => SetUpSwing(Wanted(true)));
            if (swings && Link("Don’t change anything")) Later(() => Open(FitStep.Done));
            else if (!swings && swingAdvice == null && Link("Skip this, the pendant stays still")) Later(() => Open(FitStep.Done));
            if (swings && swingAdvice == null && Link("Remove the swing")) Later(() => SetUpSwing(Wanted(false)));

            SwingSettings Wanted(bool on)
            {
                var wanted = swingDraft.Copy();
                wanted.on = on;
                return wanted;
            }

            bool Pick(OwnSwing choice, string text)
            {
                bool suggested = swingAdvice.Suggested == choice;
                bool picked = EditorGUILayout.ToggleLeft(suggested ? text + "  (recommended)" : text, draft.own == choice, EditorStyles.radioButton) && draft.own != choice;
                if (picked) draft.own = choice;
                if (suggested) using (Inset()) Whisper(swingAdvice.Reason);
                return picked;
            }

            bool HowFar() => Own("How far", "How far the pendant can swing to each side", ref draft.ownDegrees, ref draft.degrees, draft.Degrees, 5, 80, "°", 1);

            // Follows the main slider until it is moved.
            static bool Own(string label, string tip, ref bool own, ref float value, float now, float min, float max, string unit, float scale)
            {
                float shownValue = now * scale;
                var edit = Row(label, tip, ref shownValue, min, max, own ? float.NegativeInfinity : shownValue, unit);
                if (edit == Edit.None) return false;
                own = !float.IsInfinity(shownValue);
                if (own) value = Mathf.Clamp(shownValue, min, max) / scale;
                return true;
            }
        }

        /// <summary>Show once how far the pendant can swing.</summary>
        public void PlaySwing()
        {
            Sync();
            if (Playing || shown != FitStep.Swing || displayedFit?.Pendant == null) return;
            // While a slider moves, go on from the same moment.
            bool goesOn = PlaysSwing;
            float moment = goesOn ? SwingMoment : 0;
            RemoveSwingPreview();
            swinging = new NecklaceFitter.SwingPreview(fitter, fitter.RoomToSwing(displayedFit, swingDraft, swingAdvice));
            swingStarted = EditorApplication.timeSinceStartup - Mathf.Clamp(moment, 0, .5f) * SwingSeconds;
            if (!goesOn) EditorApplication.update += MoveSwing;
            MoveSwing();
        }

        const float SwingSeconds = 4;
        float SwingMoment => (float)(EditorApplication.timeSinceStartup - swingStarted) / SwingSeconds;

        void MoveSwing()
        {
            if (swinging == null || !swinging.Alive || SwingMoment >= 1)
            {
                StopSwing();
                return;
            }
            if (EditorApplication.timeSinceStartup - drawnAt < 1 / 60d) return;
            drawnAt = EditorApplication.timeSinceStartup;
            swinging.Show(SwingMoment);
            // Outside Play mode, Unity bends skinned meshes only when its player loop runs. Repainting is not enough.
            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
        }

        /// <summary>Show the pendant at rest again.</summary>
        public void StopSwing()
        {
            EditorApplication.update -= MoveSwing;
            if (swinging == null) return;
            RemoveSwingPreview();
            SceneView.RepaintAll();
            Repaint();
        }

        void RemoveSwingPreview()
        {
            swinging?.Dispose();
            swinging = null;
        }
    }
}
