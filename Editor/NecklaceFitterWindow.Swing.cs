using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Let the pendant of the applied necklace move.
    public sealed partial class NecklaceFitterWindow
    {
        // Read after a change, because finding these takes a moment.
        bool canSwing, swings;
        string swingProblem;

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
        }

        string SwingSummary() => Applied && swingProblem != null ? "Moves with the avatar" : swings ? "Swings" : Applied && shown > FitStep.Swing && canSwing ? "Stays still" : null;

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
            Say("This step is optional. The pendant gets a PhysBone that swings freely but stops before it goes into the body.");
            Gap(4);
            var draft = swingDraft;
            bool changed = false;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent("Heavy", "Moves little and settles quickly"), GUILayout.Width(42));
                EditorGUI.BeginChangeCheck();
                draft.lightness = GUILayout.HorizontalSlider(draft.lightness, 0, 1);
                changed |= EditorGUI.EndChangeCheck();
                GUILayout.Label(new GUIContent("Light", "Swings wide and for longer"), GUILayout.Width(34));
                if (GUILayout.Toggle(PlaysSwing, new GUIContent(PlaysSwing ? "Stop" : "Show", "Watch in the Scene view how far it can swing."), EditorStyles.miniButton, GUILayout.Width(44)) != PlaysSwing)
                {
                    if (PlaysSwing) Later(StopSwing);
                    else Later(PlaySwing);
                }
            }
            if (PlaysSwing && swinging.Room.Degrees < draft.Degrees - 1)
                Whisper($"There is only room for {swinging.Room.Degrees:0}° on this avatar.");
            showSwingMore = Bar(showSwingMore, "More");
            if (showSwingMore)
                using (Inset())
                {
                    changed |= Own("How far", "How far the pendant can swing to each side", ref draft.ownDegrees, ref draft.degrees, draft.Degrees, 5, 80, "°", 1);
                    changed |= Own("Bounce", "How long it keeps swinging", ref draft.ownBounce, ref draft.bounce, draft.Bounce, 0, 100, "%", 100);
                    changed |= Own("Gravity", "How much it hangs down when the avatar leans or lies down", ref draft.ownGravity, ref draft.gravity, draft.Gravity, 0, 100, "%", 100);
                    draft.touch = EditorGUILayout.ToggleLeft("Hands can push it", draft.touch);
                    draft.grab = EditorGUILayout.ToggleLeft("Hands can grab it", draft.grab);
                }
            if (changed) Later(PlaySwing);
            if (!string.IsNullOrEmpty(fitter.SwingError)) Notice(fitter.SwingError, Mood.Problem);
            if (GoButton(swings ? "Update the Swing" : "Add the Swing"))
                Later(() =>
                {
                    var wanted = swingDraft.Copy();
                    wanted.on = true;
                    SetUpSwing(wanted);
                });
            if (Link(swings ? "Keep it as it is" : "Skip this, the pendant stays still")) Later(() => Open(FitStep.Done));
            if (swings && Link("Remove the swing"))
                Later(() =>
                {
                    var none = swingDraft.Copy();
                    none.on = false;
                    SetUpSwing(none);
                });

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
            swinging = new NecklaceFitter.SwingPreview(fitter, fitter.RoomToSwing(displayedFit, swingDraft.Degrees));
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
