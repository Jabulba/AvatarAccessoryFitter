using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Let the applied necklace move.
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
        NecklaceFitter.SwingMeasure swingMeasure;
        double swingStarted;
        /// <summary>Why the cord cannot move whatever its sides do, or null, and the fit that this is about.</summary>
        string cordStuck;
        CordFitPreview cordReadIn;

        /// <summary>The Scene view shows how far the necklace can swing.</summary>
        public bool PlaysSwing => swinging != null;

        void ReadSwing()
        {
            swingProblem = fitter.CurrentFit != null ? fitter.SwingProblem : null;
            canSwing = fitter.CurrentFit != null && swingProblem == null;
            swings = canSwing && fitter.Swings;
            ownSwing = canSwing && !swings && fitter.HasOwnSwing;
            swingAdvice = canSwing && step == FitStep.Swing && wearsFit ? fitter.AdviseSwing(displayedFit) : null;
            if (swingAdvice == null) swingDraft.own = OwnSwing.Keep;
            swingDraft.Update();
            if (canSwing && step == FitStep.Swing && wearsFit && cordReadIn != displayedFit)
            {
                // Know it before the user picks how the sides move.
                var settings = swingDraft.Copy();
                settings.own = OwnSwing.Replace;
                if (settings.CordDegrees <= 0) settings.ownCordDegrees = false;
                ReadCord(new NecklaceFitter.SwingMeasure(fitter, displayedFit, settings, swingAdvice).Plan(settings));
            }
        }

        void ReadCord(NecklaceFitter.SwingPlan plan) => (cordStuck, cordReadIn) = (plan.CordBones != null ? null : plan.CordProblem, displayedFit);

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

        /// <summary>Go on without changing how the necklace moves.</summary>
        public void SkipSwing() => Open(FitStep.Done);

        static bool ReplaceEditedSwing() => !Application.isBatchMode &&
            Progress.Ask("Replace later edits?", "This would replace later edits to the PhysBone of the swing.", "Proceed", "Cancel");

        /// <summary>Give the necklace this movement. Ask first if it would replace hand edits.</summary>
        public bool SetUpSwing(SwingSettings settings) => SetUpSwing(settings, ReplaceEditedSwing);

        public bool SetUpSwing(SwingSettings settings, System.Func<bool> confirmReplacement)
        {
            StopSwing();
            bool done = fitter.ApplySwing(settings, confirmReplacement);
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
            Question("How should the necklace swing?");
            var draft = swingDraft;
            bool changed = false, limits = false, hasPendant = displayedFit?.Pendant != null, hasCharms = displayedFit != null && displayedFit.Charms.Any(charm => charm.Hangs);
            string hangs = !hasCharms ? hasPendant ? "the pendant" : null : hasPendant ? "the pendant and charms" : "the charms";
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
                    if (GoButton("Keep Them")) Later(() => { if (swings) SetUpSwing(Wanted(false)); else SkipSwing(); }, "Setting up the swing…");
                    return;
                }
                limits = draft.own == OwnSwing.FixLimits;
            }
            else Say($"This step is optional. {(!hasCharms ? "The pendant" : hasPendant ? "The pendant, the charms" : "The charms")} and the front of the cord get a PhysBone that stops before the body.");
            // A PhysBone of the necklace only has limits for what it moves.
            bool limitsPendant = limits && hasPendant && !swingAdvice.leavesPendant, limitsCharms = limits && hasCharms && !swingAdvice.leavesCharms;
            if (!limits)
            {
                Gap(4);
                // Greyed out and not gone, because everything below would jump while the user moves a slider there.
                string still = cordStuck != null && cordReadIn == displayedFit ? cordStuck : draft.CordDegrees <= 0 ? "Cord is 0 under More" : null;
                if (still != null) still = $"The cord stays still, because {still}.";
                changed |= PickSides(ref draft.looseSides, hasPendant, still, still != null && hangs != null ? char.ToUpper(hangs[0]) + hangs[1..] + " can still swing." : null);
            }
            Gap(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (limitsPendant) changed |= HowFar();
                else if (limits) changed |= HowFarCharms();
                else
                {
                    GUILayout.Label(new GUIContent("Heavy", "Moves little while you walk or dance, and settles quickly"), GUILayout.Width(42));
                    EditorGUI.BeginChangeCheck();
                    draft.lightness = GUILayout.HorizontalSlider(draft.lightness, 0, 1);
                    changed |= EditorGUI.EndChangeCheck();
                    GUILayout.Label(new GUIContent("Light", "Swings easily and for longer"), GUILayout.Width(34));
                }
                if (GUILayout.Toggle(PlaysSwing, new GUIContent(PlaysSwing ? "Stop" : "Show", "Watch in the Scene view how far it can swing."), EditorStyles.miniButton, GUILayout.Width(44)) != PlaysSwing)
                {
                    if (PlaysSwing) Later(StopSwing);
                    else Later(PlaySwing, "Working out the swing…");
                }
            }
            if (PlaysSwing)
            {
                var plan = swinging.Plan;
                // Whoever did not ask for an angle only needs to know when hardly anything moves.
                float Asked(bool own, float degrees, float enough) => own || limits ? degrees : Mathf.Min(degrees, enough);
                if (plan.Pendant is { } pendant && pendant.Degrees < Asked(draft.ownDegrees, draft.Degrees, 25) - 1)
                    Whisper(pendant.Degrees <= NecklaceFitter.LeastPendantDegrees ? "The pendant has almost no room on this avatar." : $"The pendant only has room for {pendant.Degrees:0}° on this avatar.");
                if (plan.Charms.Count > 0 && plan.Charms.Min(charm => charm.room.Degrees) is var least && least < Asked(draft.ownCharmDegrees, draft.CharmDegrees, 25) - 1) Whisper(limits && plan.Charms.Count > 1 ? $"The tightest charm only has room for {least:0}° on this avatar." : $"The charms only have room for {least:0}° on this avatar.");
                if (plan.StillCharms > 0 && draft.CharmDegrees > 0) Whisper(plan.Charms.Count == 0 ? "The charms have no room to swing." : plan.StillCharms == 1 ? "One charm has too little room, so it stays still." : $"{plan.StillCharms} charms have too little room, so they stay still.");
                // The pictures already say why it cannot move at all.
                if (plan.CordBones != null && plan.CordDegrees < Asked(draft.ownCordDegrees, draft.CordDegrees, 25) - 1)
                    Whisper(plan.CordKinks ? $"The cord only swings up to {plan.CordDegrees:0}°, because it would bend too sharply." : $"The cord only has room for {plan.CordDegrees:0}° on this avatar.");
                if (plan.SidesStill) Whisper("The sides have no room to move on their own, so they move with the front.");
            }
            if (limitsPendant && limitsCharms) changed |= HowFarCharms();
            if (!limits) showSwingMore = Bar(showSwingMore, "More");
            if (showSwingMore && !limits)
                using (Inset())
                {
                    if (hasPendant) changed |= HowFar();
                    if (hasCharms) changed |= HowFarCharms();
                    changed |= Own("Cord", "How high the front of the cord can swing, for example when you bend down. With more than 45° the pendant can come up to your face. 0 keeps the cord still.", ref draft.ownCordDegrees, ref draft.cordDegrees, draft.CordDegrees, 0, SwingSettings.MostLift, "°", 1);
                    using (new EditorGUI.DisabledScope(draft.CordDegrees <= 0))
                    {
                        float ends = draft.EndsAt * 100;
                        if (Row("Swing ends at", "Where the cord becomes still on its way to the back. 100 % is the shoulder. It always ends before a charm that hangs and before the clasp.", ref ends,
                            SwingSettings.NearestEnd * 100, SwingSettings.FarthestEnd * 100, 100, "%") != Edit.None)
                        {
                            draft.endsAt = Mathf.Clamp(ends / 100, SwingSettings.NearestEnd, SwingSettings.FarthestEnd);
                            changed = true;
                        }
                    }
                    // These two do not change how far it swings, which is all that the Scene view shows.
                    Own("Bounce", "How long it keeps swinging", ref draft.ownBounce, ref draft.bounce, draft.Bounce, 0, 100, "%", 100);
                    Own("Gravity", "How much it hangs down when the avatar leans or lies down", ref draft.ownGravity, ref draft.gravity, draft.Gravity, 0, 100, "%", 100);
                    if (hangs != null)
                    {
                        draft.touch = EditorGUILayout.ToggleLeft($"Hands can push {hangs}", draft.touch);
                        draft.grab = EditorGUILayout.ToggleLeft($"Hands can grab {hangs}", draft.grab);
                    }
                }
            if (changed)
            {
                // Several mouse moves can come before the next frame.
                EditorApplication.delayCall -= PlaySwing;
                EditorApplication.delayCall += PlaySwing;
            }
            if (!string.IsNullOrEmpty(fitter.SwingError)) Notice(fitter.SwingError, Mood.Problem);
            if (GoButton(swings ? "Update the Swing" : limits ? "Fix the Limits" : swingAdvice != null ? "Replace the PhysBones" : "Add the Swing")) Later(() => SetUpSwing(Wanted(true)), "Setting up the swing…");
            if (swings && Link("Don’t change anything")) Later(SkipSwing);
            else if (!swings && swingAdvice == null && Link("Skip this, the necklace stays still")) Later(SkipSwing);
            if (swings && swingAdvice == null && Link("Remove the swing")) Later(() => SetUpSwing(Wanted(false)), "Setting up the swing…");

            SwingSettings Wanted(bool on)
            {
                var wanted = swingDraft.Copy();
                wanted.on = on;
                return wanted;
            }

            bool Pick(OwnSwing choice, string text)
            {
                bool suggested = swingAdvice.Suggested == choice;
                bool picked = GUILayout.Toggle(draft.own == choice, suggested ? text + "  (recommended)" : text, EditorStyles.radioButton) && draft.own != choice;
                if (picked) draft.own = choice;
                if (suggested) using (Inset()) Whisper(swingAdvice.Reason);
                return picked;
            }

            bool HowFarCharms() => Own("Charms", "How far each charm can swing to each side. Charms that hang close together swing less.", ref draft.ownCharmDegrees, ref draft.charmDegrees, draft.CharmDegrees, 0, 80, "°", 1);

            bool HowFar() => Own("Pendant", "How far the pendant can swing to each side", ref draft.ownDegrees, ref draft.degrees, draft.Degrees, 5, 80, "°", 1);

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

        /// <summary>Show once how far the necklace can swing.</summary>
        public void PlaySwing()
        {
            if (!this || Playing) return;
            // While a slider moves, go on from the same moment.
            bool goesOn = PlaysSwing;
            if (!goesOn) Sync();
            if (shown != FitStep.Swing || displayedFit == null) return;
            float moment = goesOn ? SwingMoment : 0;
            if (swingMeasure == null || !swingMeasure.Fits(displayedFit, swingDraft, swingAdvice))
                swingMeasure = new NecklaceFitter.SwingMeasure(fitter, displayedFit, swingDraft, swingAdvice);
            Progress.Report(.6f);
            var plan = swingMeasure.Plan(swingDraft);
            if (swingDraft.CordDegrees > 0 && swingDraft.own != OwnSwing.FixLimits) ReadCord(plan);
            if (!goesOn || !swinging.Take(plan))
            {
                RemoveSwingPreview();
                // Both draw the necklace.
                RemoveSolidPreview();
                swinging = new NecklaceFitter.SwingPreview(fitter, displayedFit, plan, furFit == displayedFit ? PressedNow : null);
            }
            swingStarted = EditorApplication.timeSinceStartup - Mathf.Clamp(moment, 0, .5f) * SwingSeconds;
            if (!goesOn) EditorApplication.update += MoveSwing;
            MoveSwing();
            Repaint();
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

        /// <summary>Show the necklace at rest again.</summary>
        public void StopSwing()
        {
            EditorApplication.update -= MoveSwing;
            swingMeasure = null;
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
