using System;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Let the necklace move with the avatar's breathing.
    public sealed partial class NecklaceFitterWindow
    {
        BreathFit playing;
        double playingSince, drawnAt;
        // Unity turns an unset message into an empty one when it recompiles, unless the field is left out.
        [NonSerialized] string breathNote;

        /// <summary>The Scene view shows the avatar and the necklace breathing.</summary>
        public bool PlaysBreath => playing != null;

        bool pickBreath;

        void DrawBreathing()
        {
            var clip = fitter.Breathing;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent("Breathing", "The animation that makes your avatar breathe. The necklace moves with it."), GUILayout.Width(118));
                if (EditorGUILayout.DropdownButton(new GUIContent(clip ? clip.name : "Doesn’t breathe"), FocusType.Keyboard, GUILayout.MinWidth(60)))
                {
                    var menu = new GenericMenu();
                    // A slash would make a submenu.
                    foreach (var item in fitter.BreathClips)
                        menu.AddItem(new GUIContent(item.Clip.name.Replace('/', '\u2215')), item.Clip == clip, () => ChooseBreathing(item.Clip));
                    menu.AddItem(new GUIContent("Use another animation…"), false, () => pickBreath = true);
                    menu.AddSeparator("");
                    menu.AddItem(new GUIContent("Don’t breathe"), !clip, () => ChooseBreathing(null));
                    menu.ShowAsContext();
                }
                using (new EditorGUI.DisabledScope(!clip || Dragging || fitter.BreathingProblem != null))
                    if (GUILayout.Toggle(PlaysBreath, new GUIContent(PlaysBreath ? "Stop" : "Play", "Watch the necklace move in the Scene view."),
                        EditorStyles.miniButton, GUILayout.Width(44)) != PlaysBreath)
                    {
                        if (PlaysBreath) StopBreath();
                        else Later(PlayBreath);
                    }
            }
            if (pickBreath)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("Drag it here", GUILayout.Width(118));
                    EditorGUI.BeginChangeCheck();
                    var chosen = (AnimationClip)EditorGUILayout.ObjectField(clip, typeof(AnimationClip), false, GUILayout.MinWidth(60));
                    if (EditorGUI.EndChangeCheck()) ChooseBreathing(chosen);
                }
            if (fitter.BreathingProblem is string problem) Notice(problem, Mood.Warning);
            else if (breathNote != null) Notice(breathNote, Mood.Plain);
            else if (clip && !NecklaceFitter.HasVRCFuryLink)
                Notice("The necklace needs VRCFury to breathe with the avatar. It is not in this project.", Mood.Warning);
        }

        /// <summary>Choose the animation the necklace moves with. Null keeps it still.</summary>
        public void ChooseBreathing(AnimationClip clip)
        {
            StopBreath();
            breathNote = null;
            if (!clip) pickBreath = false;
            fitter.SetBreathing(clip);
            Refresh();
        }

        /// <summary>Show the avatar and the necklace breathing in the Scene view. Nothing in the scene changes.</summary>
        public void PlayBreath()
        {
            Sync();
            breathNote = null;
            if (displayedFit == null) return;
            BreathFit breath;
            try { breath = MeasureBreath(displayedFit); }
            catch (OperationCanceledException) { return; }
            if (breath == null)
            {
                breathNote = "The body under the necklace stays still in this animation, so the necklace does too.";
                return;
            }
            if (breath.ShortfallMm > .1f)
                breathNote = $"While breathing, the necklace gets {breath.ShortfallMm:0.0#} mm closer to the body than at rest.";
            showOriginal = false;
            playing = breath;
            playingSince = EditorApplication.timeSinceStartup;
            EditorApplication.update += Breathe;
            UpdateSolidPreview();
            Refresh();
        }

        public void StopBreath()
        {
            if (playing == null) return;
            playing = null;
            EditorApplication.update -= Breathe;
            // Show the avatar itself again right away, not at the next repaint.
            RemoveSolidPreview();
            Refresh();
        }

        void Breathe()
        {
            // A new adjustment needs a new measurement. Show the fit at rest until the user asks for it.
            if (playing == null || playing.Rest != displayedFit || Dragging || showOriginal || clipping || Playing) StopBreath();
            else if (solid != null && solidBreath == playing && EditorApplication.timeSinceStartup - drawnAt >= 1 / 60d)
            {
                drawnAt = EditorApplication.timeSinceStartup;
                solid.Breathe((float)((drawnAt - playingSince) % Math.Max(playing.Clip.Length, .1)));
                // Outside Play mode, Unity bends skinned meshes only when its player loop runs. Repainting is not enough.
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
            }
        }

        /// <summary>This can take a few seconds. When the user cancels it, nothing has changed.</summary>
        BreathFit MeasureBreath(CordFitPreview fit)
        {
            using (Progress.Begin("Following the breath…", true, .8f))
            {
                var breath = fitter.PreviewBreath(fit);
                Progress.StopIfCanceled();
                return breath;
            }
        }
    }
}
