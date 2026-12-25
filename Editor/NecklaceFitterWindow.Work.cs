using System;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // While the window redraws, all of Unity stands still. So what takes longer waits until the window has shown
    // what was clicked, and another thread works out as much of it as it can.
    public sealed partial class NecklaceFitterWindow
    {
        bool waiting, seen, ready;
        double waitingSince, animatedAt, syncTook;
        int preparations;
        Action afterwards;
        // What a slider showed last. It stays in view until the new fit is ready.
        CordFitPreview letGo;

        /// <summary>The window still works on the last change. It goes on by itself.</summary>
        public bool IsWorking => waiting;

        /// <summary>Bring the fit up to date. Returns false if that takes a moment and happens later.</summary>
        bool CatchUp()
        {
            if (!stale && displayedSurface != null) return true;
            // A progress window can redraw this one while a calculation is still going on.
            if (waiting || Progress.Active) return false;
            if (step == FitStep.Choose && displayedSurface == null)
            {
                // Everything on the first page but the necklace on the avatar is known right away.
                ReadChoices();
                shown = FitStep.Choose;
            }
            preparations = fitter.Preparations;
            if (Dragging || syncTook < .3 && Measured)
            {
                Sync();
                return true;
            }
            (waiting, seen, waitingSince) = (true, false, EditorApplication.timeSinceStartup);
            EditorApplication.update += Work;
            Repaint();
            return false;
        }

        // Another thread has nothing to do before the next fit.
        bool Measured => !fitter.HasFittingSurface || fitter.KnowsMeshes && !fitter.IsPreparing();

        void Work()
        {
            double passed = EditorApplication.timeSinceStartup - waitingSince;
            if (Playing) afterwards = null;
            else if (!Dragging && stale)
            {
                // The window comes first, unless it is behind another tab.
                if (!seen && passed < .25) return;
                bool preparing;
                try { preparing = fitter.IsPreparing(); }
                catch
                {
                    // Otherwise the same error comes back many times a second.
                    StopWaiting();
                    throw;
                }
                // While the avatar keeps moving, every result is outdated right away. Then do not wait for the next one either.
                if (preparing && fitter.Preparations < preparations + 3)
                {
                    if (passed < Progress.Patience || EditorApplication.timeSinceStartup - animatedAt < .1) return;
                    animatedAt = EditorApplication.timeSinceStartup;
                    Repaint();
                    return;
                }
                StopWaiting();
                Sync();
            }
            StopWaiting();
            var next = afterwards;
            afterwards = null;
            next?.Invoke();
            Repaint();
            SceneView.RepaintAll();
        }

        void StopWaiting()
        {
            waiting = false;
            EditorApplication.update -= Work;
        }

        // Progress bars and dialogs redraw the window. Unity loses track of the layout if that happens inside a click.
        void Later(Action action, string doing = "One moment…") => EditorApplication.delayCall += () =>
        {
            if (this && !Playing) Do(action, doing);
        };

        void Do(Action action, string doing)
        {
            using var progress = Progress.Begin(doing);
            action();
            // Go straight on, so that the window never shows the time in between.
            if (this && stale && !waiting && !Playing && Measured) Sync();
        }

        /// <summary>Do this as soon as the fit is up to date.</summary>
        void WhenReady(Action action, string doing) => EditorApplication.delayCall += () =>
        {
            if (!this || Playing) return;
            if (Progress.Active) WhenReady(action, doing);
            else if (CatchUp()) Do(action, doing);
            // The window works on something now, and this comes right after it.
            else afterwards = () => Do(action, doing);
        };

        // Which step comes next is only known once everything was worked out.
        bool GettingReady => !ready && step != FitStep.Choose;

        void DrawGettingReady()
        {
            GUILayout.FlexibleSpace();
            GUILayout.Label("Getting your necklace ready…", Letters(EditorStyles.label, MutedColor, 13, false, TextAnchor.MiddleCenter));
            GUILayout.FlexibleSpace();
        }

        // At the bottom and over everything else, so that nothing moves when it comes and goes.
        void DrawWaiting()
        {
            if (Event.current.type != EventType.Repaint) return;
            seen = true;
            if (!waiting || EditorApplication.timeSinceStartup - waitingSince < Progress.Patience) return;
            var strip = new Rect(0, position.height - 24, position.width, 24);
            Fill(strip, BarColor, 0);
            Fill(new Rect(0, strip.y, strip.width, 3), EdgeColor, 0);
            Fill(new Rect(0, strip.y, strip.width * fitter.Prepared, 3), ChosenEdge, 0);
            Letters(EditorStyles.label, EditorStyles.label.normal.textColor, 11, false, TextAnchor.MiddleCenter)
                .Draw(new Rect(strip.x, strip.y + 3, strip.width, strip.height - 3), "Measuring your avatar…", false, false, false, false);
        }
    }
}
