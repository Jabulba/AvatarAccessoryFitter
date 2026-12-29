using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Let the necklace move with the body when that changes in game.
    public sealed partial class NecklaceFitterWindow
    {
        BodyFollow playing;
        BodyShape playedShape;
        double playingSince, drawnAt;
        [SerializeField] bool showFollow;
        [NonSerialized] IReadOnlyList<BodyShape> listed = Array.Empty<BodyShape>();
        // Unity turns an unset message into an empty one when it recompiles, unless the field is left out.
        [NonSerialized] string followNote;

        /// <summary>The Scene view shows the avatar and the necklace while one shape of the body changes.</summary>
        public bool PlaysFollow => playing != null;

        void DrawFollow()
        {
            // Looking at all the skin again takes too long while the mouse moves.
            if (!Dragging && Moving == null && Event.current.type == EventType.Layout) listed = fitter.BodyShapesUnder(displayedFit);
            var shapes = listed;
            if (shapes.Count == 0) return;
            int followed = shapes.Count(fitter.Follows);
            bool all = followed > 0 && shapes.All(shape => shape.Hides || fitter.Follows(shape));
            showFollow = CheckedBar(showFollow, "Follow body changes", "Breathing, muscle sliders and everything else that changes the shape of the body in game.",
                $"{followed} of {shapes.Count}", all, followed > 0 && !all, out bool clicked);
            if (clicked) FollowAll(!all);
            if (followed > 0 && !NecklaceFitter.HasVRCFuryLink)
                Notice("The necklace needs VRCFury to follow the body. It is not in this project.", Mood.Warning);
            if (showFollow)
                using (Inset())
                {
                    Whisper("The necklace moves along when one of these changes in game.");
                    bool hiding = false;
                    foreach (var shape in shapes)
                    {
                        if (shape.Hides && !hiding)
                        {
                            Gap(4);
                            Whisper("These hide or shrink a part of the avatar. A necklace that follows them can end up inside the body.");
                            hiding = true;
                        }
                        DrawShape(shape);
                    }
                    Gap(2);
                }
            if (followNote != null) Notice(followNote, Mood.Plain);
        }

        void DrawShape(BodyShape shape)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            bool follows = fitter.Follows(shape);
            if (EditorGUILayout.ToggleLeft(new GUIContent(shape.Name, shape.Name), follows, GUILayout.MinWidth(60)) != follows) Follow(shape, !follows);
            GUILayout.Label(new GUIContent(shape.SkinMm.ToString(shape.SkinMm < 10 ? "0.#" : "0") + " mm", "The farthest it moves the skin under the necklace."),
                Letters(EditorStyles.label, MutedColor, 11, false, TextAnchor.MiddleRight), GUILayout.Width(52));
            bool plays = PlaysFollow && playedShape.Name == shape.Name;
            using (new EditorGUI.DisabledScope(Dragging))
                if (GUILayout.Toggle(plays, new GUIContent(plays ? "Stop" : "Play", "Watch the body and the necklace change in the Scene view."),
                    EditorStyles.miniButton, GUILayout.Width(44)) != plays)
                {
                    if (plays) StopFollow();
                    else Later(() => PlayFollow(shape));
                }
        }

        /// <summary>Choose whether the necklace moves along with one shape of the body.</summary>
        public void Follow(BodyShape shape, bool follows)
        {
            StopFollow();
            followNote = null;
            fitter.SetFollows(shape, follows);
            Refresh();
        }

        /// <summary>Follow every shape that does not hide something, or none.</summary>
        public void FollowAll(bool follows)
        {
            StopFollow();
            followNote = null;
            fitter.SetFollowsAll(follows);
            Refresh();
        }

        /// <summary>Show in the Scene view how the necklace moves while this shape changes. Nothing in the scene changes.</summary>
        public void PlayFollow(BodyShape shape)
        {
            Sync();
            StopFollow();
            followNote = null;
            if (displayedFit == null) return;
            // The body can have changed since the list was drawn.
            shape = fitter.BodyShapesUnder(displayedFit).FirstOrDefault(item => item.Name == shape.Name);
            BodyFollow follow;
            try { follow = shape == null ? null : MeasureFollow(displayedFit, new[] { shape }); }
            catch (OperationCanceledException) { return; }
            if (follow == null)
            {
                followNote = "The necklace stays where it is, because the body right under it does not move.";
                return;
            }
            float closer = follow.Channels[0].ShortfallMm;
            if (closer > .3f) followNote = $"With {Plain(shape.Name)}, the necklace gets up to {closer:0.#} mm closer to the body than it is now.";
            showOriginal = false;
            (playing, playedShape) = (follow, shape);
            playingSince = EditorApplication.timeSinceStartup;
            EditorApplication.update += MoveBody;
            UpdateSolidPreview();
            Refresh();
        }

        public void StopFollow()
        {
            if (playing == null) return;
            (playing, playedShape) = (null, null);
            EditorApplication.update -= MoveBody;
            // Show the avatar itself again right away, not at the next repaint.
            RemoveSolidPreview();
            Refresh();
        }

        void MoveBody()
        {
            // A new adjustment needs a new measurement. Show the fit at rest until the user asks for it.
            if (playing == null || playing.Rest != displayedFit || Dragging || showOriginal || clipping || Playing) StopFollow();
            else if (solid != null && solidFollow == playing && EditorApplication.timeSinceStartup - drawnAt >= 1 / 60d)
            {
                drawnAt = EditorApplication.timeSinceStartup;
                // Up and down between 0 and 100, from where the body is now.
                const double seconds = 3;
                double start = Math.Acos(1 - playing.Channels[0].Value / 50);
                solid.MoveBody((float)(50 - 50 * Math.Cos(start + (drawnAt - playingSince) / seconds * 2 * Math.PI)));
                // Outside Play mode, Unity bends skinned meshes only when its player loop runs. Repainting is not enough.
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
            }
        }

        /// <summary>This can take a few seconds. When the user cancels it, nothing has changed.</summary>
        BodyFollow MeasureFollow(CordFitPreview fit, IReadOnlyList<BodyShape> shapes = null)
        {
            using (Progress.Begin("Following the body…", true, .8f))
            {
                var follow = shapes == null ? fitter.PreviewFollow(fit) : fitter.PreviewFollow(fit, shapes);
                Progress.StopIfCanceled();
                return follow;
            }
        }
    }
}
