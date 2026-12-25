using System;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>
    /// A progress window for work that has to stop the editor. It stays away when that is over in a moment.
    /// Calculations report to it without knowing whether anyone asked. Do not begin during a redraw: Unity loses track of the layout.
    /// </summary>
    internal static class Progress
    {
        // A shorter wait is over before anyone could read what it is for.
        internal const double Patience = .5;
        // Unity ignores whatever comes sooner after the last time.
        const double Redraw = .1;

        static double started, drawn;
        static bool visible, cancelable;
        static float from, to, farthest;
        static string text;

        /// <summary>Something is being worked out right now. Opening the progress window lets other windows redraw in the middle of it.</summary>
        internal static bool Active { get; private set; }

        internal readonly struct Scope : IDisposable
        {
            readonly bool opened, outer, cancels;
            readonly float start, end;
            readonly string said;

            internal Scope(bool outer) => (opened, this.outer, start, end, said, cancels) = (true, outer, from, to, text, cancelable);

            public void Dispose()
            {
                if (!opened) return;
                (from, to, text, cancelable) = (start, end, said, cancels);
                if (!outer) return;
                Active = false;
                Hide();
            }
        }

        /// <param name="doing">What takes so long, in plain words.</param>
        /// <param name="cancel">The user can stop it. Then <see cref="Report"/> throws an <see cref="OperationCanceledException"/>.</param>
        /// <param name="part">How much of what is left this takes, when it is only a part of other work.</param>
        internal static Scope Begin(string doing, bool cancel = false, float part = .3f)
        {
            var scope = new Scope(!Active);
            if (Active) (from, to) = (farthest, farthest + (to - farthest) * part);
            else
            {
                Active = true;
                started = EditorApplication.timeSinceStartup;
                (from, to, farthest, cancelable) = (0, 1, 0, false);
            }
            text = doing;
            cancelable |= cancel;
            return scope;
        }

        /// <param name="share">How much is done, from 0 to 1.</param>
        internal static void Report(float share)
        {
            if (!Active) return;
            double now = EditorApplication.timeSinceStartup, passed = now - started;
            float done = farthest = Mathf.Max(farthest, from + (to - from) * share);
            // At this pace, more than another second is left. Then come early.
            bool slow = passed * (1 - done) > done;
            if (visible ? now - drawn < Redraw : passed < (slow ? .1 : Patience)) return;
            bool canceled = Show(done);
            visible = true;
            drawn = EditorApplication.timeSinceStartup;
            if (canceled) throw new OperationCanceledException();
        }

        /// <summary>Whether the user cancelled since the last report. Ask before anything is kept that comes out of this.</summary>
        internal static void StopIfCanceled()
        {
            if (visible && cancelable && Show(farthest)) throw new OperationCanceledException();
        }

        static bool Show(float done)
        {
            if (cancelable) return EditorUtility.DisplayCancelableProgressBar("Necklace Fitter", text, done);
            EditorUtility.DisplayProgressBar("Necklace Fitter", text, done);
            return false;
        }

        /// <summary>Ask the user something in between. The time to answer does not count.</summary>
        internal static bool Ask(string title, string message, string yes, string no)
        {
            Hide();
            bool answer = EditorUtility.DisplayDialog(title, message, yes, no);
            started = EditorApplication.timeSinceStartup;
            return answer;
        }

        static void Hide()
        {
            if (visible) EditorUtility.ClearProgressBar();
            visible = false;
        }
    }
}
