using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>What the window asks for. Done is what remains when nothing is left to do.</summary>
    public enum FitStep { Choose, Adjust, Swing, Attach, Done }

    // One step is open at a time. The ones before it fold to a line that says what was chosen.
    public sealed partial class NecklaceFitterWindow
    {
        [SerializeField] FitStep step;
        // Changes only between two redraws, so that every pass of one redraw shows the same controls.
        FitStep shown;
        GameObject suggested;

        /// <summary>The step that is open.</summary>
        public FitStep Step
        {
            get
            {
                Sync();
                return shown;
            }
        }

        bool Applied => AlreadyFitted || ShowsBakedResult;
        bool CanFit => fitter.Necklace && fitter.HasFittingSurface && PathProblem == null;

        FitStep FindStep()
        {
            if (!fitter.Necklace || pathProblem != null || step == FitStep.Choose) return FitStep.Choose;
            var finish = NeedsAttaching ? FitStep.Attach : FitStep.Done;
            if (step == FitStep.Swing && !canSwing) step = FitStep.Done;
            if (AlreadyFitted) return step == FitStep.Attach ? step : finish;
            if (!fitter.HasFittingSurface) return FitStep.Choose;
            // The fit, the avatar or the necklace can have changed after it was applied.
            if (step == FitStep.Adjust || !ShowsBakedResult) return FitStep.Adjust;
            return step is FitStep.Swing or FitStep.Attach ? step : finish;
        }

        void Open(FitStep next)
        {
            StopClipping();
            if (next != FitStep.Adjust) StopFollow();
            StopSwing();
            step = next;
            Refresh();
        }

        /// <summary>Fit the chosen necklace on the chosen avatar.</summary>
        public void StartFitting()
        {
            if (!CanFit) return;
            Open(FitStep.Adjust);
            Sync();
        }

        // Reopen the saved choices without replaying the permanent fit in the scene.
        void ReadPermanentFit()
        {
            if (!AlreadyFitted) return;
            fitter.ReadBakedChoices();
            expectBaked = true;
        }

        /// <summary>Go back to adjusting a necklace that is already fitted.</summary>
        public void ChangeFit()
        {
            ReadPermanentFit();
            if (!AlreadyFitted) Open(FitStep.Adjust);
        }

        void DrawSteps()
        {
            if (Header(FitStep.Choose, "Choose", ChoiceSummary(), true)) DrawChoose();
            if (Header(FitStep.Adjust, "Adjust", shown > FitStep.Adjust ? "Applied" : null, CanFit || AlreadyFitted)) DrawAdjust();
            if (NecklaceFitter.HasPhysBones && Header(FitStep.Swing, "Swing", SwingSummary(), Applied && canSwing)) DrawSwing();
            if (Header(FitStep.Attach, "Attach", AttachmentSummary, Applied && wearer)) DrawAttach();
            if (shown == FitStep.Done) DrawDone();
            DrawAdvanced();
            DrawReport();
        }

        string ChoiceSummary() => (shown == FitStep.Choose ? null : wearer ? wearer : fitter.Avatar) is GameObject avatar && avatar ? avatar.name : null;

        /// <summary>Draw the bar of a step. Returns whether the step is open.</summary>
        bool Header(FitStep item, string title, string summary, bool reachable)
        {
            bool open = shown == item, done = summary != null && !open;
            var rect = GUILayoutUtility.GetRect(0, 28, GUILayout.ExpandWidth(true));
            bool clickable = reachable && !open && !Dragging && !AwaitingDecision;
            if (clickable) EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (Event.current.type == EventType.Repaint)
            {
                var text = open ? Color.white : EditorStyles.label.normal.textColor;
                if (!open && !done && !reachable) text.a = .55f;
                bool hover = clickable && rect.Contains(Event.current.mousePosition);
                Fill(rect, open ? OpenBarColor : hover ? BarColor * 1.12f + new Color(0, 0, 0, 1) : BarColor);
                if (open) Edge(rect, ChosenEdge);
                var name = Letters(EditorStyles.label, text, 13, true, TextAnchor.MiddleLeft);
                name.wordWrap = false;
                name.Draw(new Rect(rect.x + 10, rect.y, rect.width - 20, rect.height), $"{(int)item + (item > FitStep.Swing && !NecklaceFitter.HasPhysBones ? 0 : 1)}   {title}", false, false, false, false);
                if (done)
                {
                    var right = Letters(EditorStyles.label, MutedColor, 11, false, TextAnchor.MiddleRight);
                    right.wordWrap = false;
                    right.clipping = TextClipping.Clip;
                    float left = rect.x + 96;
                    string tick = $"<b><color=#{ColorUtility.ToHtmlStringRGB(Tone(0x8fd46a, 0x2f7a16))}>✓</color></b>";
                    right.Draw(new Rect(left, rect.y, rect.xMax - left - 10, rect.height), $"{Plain(summary)}  {tick}", false, false, false, false);
                }
            }
            if (clickable && GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                if (item == FitStep.Adjust) Later(ChangeFit);
                else if (item == FitStep.Swing) Later(OpenSwing);
                else Open(item);
            }
            Gap(open ? 8 : 4);
            return open;
        }

        // 1 Choose -----------------------------------------------------------

        void DrawChoose()
        {
            using var inset = new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(4, 4, 0, 10) });
            Question("Which necklace do you want to fit?");
            Gap(4);
            EditorGUI.BeginChangeCheck();
            var necklace = (GameObject)EditorGUILayout.ObjectField(fitter.Necklace, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck()) ChooseNecklace(necklace);
            if (!string.IsNullOrEmpty(pickNote)) Notice(pickNote, Mood.Warning);
            // Without an avatar a fitted necklace looks finished, but clearing the field means that another one is coming.
            if (AlreadyFitted && !avatarCleared)
            {
                Say("This necklace is already fitted. Change its fit, or choose another necklace.");
                if (GoButton("Change the Fit")) Later(ChangeFit);
                return;
            }
            if (NeedsHelp) DrawHelp();
            else if (!fitter.Necklace) Whisper("Drag your necklace from the Hierarchy to this field.");

            Gap(12);
            Question("Who wears it?");
            Gap(4);
            var avatar = ChosenAvatar;
            foreach (var choice in avatar && !avatarChoices.Contains(avatar) ? avatarChoices.Append(avatar) : avatarChoices)
                if (choice && Tile(choice.name, null, choice == avatar, choice == suggested)) Pick(choice);
            Gap(2);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent("Avatar", "Drag your avatar here if you don’t see it above."), GUILayout.Width(60));
                EditorGUI.BeginChangeCheck();
                var picked = (GameObject)EditorGUILayout.ObjectField(avatar, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck()) Pick(picked);
            }
            if (!string.IsNullOrEmpty(avatarNote)) Notice(avatarNote, Mood.Warning);
            if (!avatar) Whisper(avatarChoices.Count == 0 ? "Drag your avatar from the Hierarchy to this field." : "Choose your avatar above, or drag it to this field.");
            Gap();
            if (GoButton(avatar && fitter.Necklace ? $"Fit It on {avatar.name}" : "Fit It", CanFit))
                WhenReady(() =>
                {
                    StartFitting();
                    // The view may already be right, or the user turned it on purpose.
                    if (displayedFit != null && (shownAvatar != fitter.Avatar || !InView(displayedFit.Front))) ShowNecklace();
                }, "Fitting the necklace…");

            void Pick(GameObject choice)
            {
                ChooseAvatar(choice);
                if (choice && avatarNote == null) ShowAvatar(ChosenAvatar);
            }
        }

        GameObject ChosenAvatar => fitter.Necklace ? fitter.Avatar : preferredAvatar;

        GameObject shownAvatar;

        // Look at the avatar's head and chest from the front, where the necklace will be.
        void ShowAvatar(GameObject avatar)
        {
            var view = SceneView.lastActiveSceneView;
            if (!view || !avatar) return;
            shownAvatar = avatar;
            if (AvatarNeck.Find(new[] { avatar }) is AvatarNeck neck)
            {
                view.LookAt(neck.Neck - Vector3.up * (neck.Shoulders * .25f), Facing(neck.Forward), neck.Shoulders * 1.1f);
                return;
            }
            var meshes = NecklaceFitter.RenderersOf(avatar).Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
            if (meshes.Length == 0) return;
            var bounds = meshes[0].bounds;
            foreach (var mesh in meshes) bounds.Encapsulate(mesh.bounds);
            view.LookAt(bounds.center, Facing(avatar.transform.forward), bounds.extents.magnitude);
        }

        static Quaternion Facing(Vector3 forward) => Quaternion.LookRotation(-forward - Vector3.up * .15f);

        static bool InView(Vector3 point)
        {
            var view = SceneView.lastActiveSceneView;
            if (!view) return false;
            var spot = view.camera.WorldToViewportPoint(point);
            return spot.z > 0 && spot.x is > 0 and < 1 && spot.y is > 0 and < 1;
        }

        void DrawHelp()
        {
            Gap();
            using (new Box(Mood.Warning))
            {
                Tell("This necklace needs a hand", Mood.Warning, true);
                Tell(PathProblem, Mood.Warning);
            }
            Whisper("Is this only a part of your necklace? Choose the object that holds both the cord and the pendant.");
            DrawPieceControls();
            // The path can only be judged once every piece has a role.
            if (fitter.CordRenderer && fitter.Pieces.All(piece => piece.Problem == null)) DrawPathControls();
        }

        // Look at the necklace from the front, close enough to judge it.
        void ShowNecklace()
        {
            var view = SceneView.lastActiveSceneView;
            if (!view) return;
            var bounds = new Bounds(displayedFit.Front, Vector3.zero);
            foreach (var point in displayedFit.Path) bounds.Encapsulate(point);
            view.LookAt(bounds.center, Facing(displayedFit.Forward), bounds.size.magnitude * .75f);
        }

        // 3 Apply ------------------------------------------------------------

        // The end of the Adjust step.
        void DrawApply()
        {
            bool permanent = fitter.BakedVersion != null;
            if (ShowsBakedResult)
            {
                if (GoButton("Done", !Dragging))
                {
                    showOriginal = false;
                    Open(FitStep.Done);
                }
                if (!permanent || !NecklaceFitter.CanFitOnUpload) return;
            }
            if (!NecklaceFitter.CanFitOnUpload)
            {
                Notice("Install the VRChat Avatars SDK to fit on upload. To change the necklace in this scene, choose Advanced options → Change the necklace for good.", Mood.Warning);
                return;
            }
            bool canApply = status?.HardStop == null && !Dragging;
            if (permanent)
            {
                Whisper("This necklace has a permanent fit. Switching to upload restores its original meshes, placement and PhysBones in the scene. The permanent fit stays in Saved fits.");
                if (GoButton("Restore Original and Fit on Upload", canApply))
                    Later(() => RestoreAndFitOnUpload(ConfirmProblems), "Restoring the necklace…");
            }
            else
            {
                if (fitter.FitsOnUpload) Whisper("Apply the fit to save your changes for upload.");
                if (GoButton(status?.FailedChecks.Count > 0 ? "Apply Anyway" : "Apply the Fit", canApply))
                    Later(() => Apply(ConfirmProblems), "Applying the fit…");
                Whisper("This saves your choices on the necklace. It moves and takes this shape on the copy used for upload or Play mode.");
            }
            if (!string.IsNullOrEmpty(fitter.LastBakeError) && fitter.LastBakeError != status?.Problem) Notice(fitter.LastBakeError, Mood.Problem);

            static bool ConfirmProblems(BakeReview current) =>
                Progress.Ask("Apply with these problems?", current.Problem, "Apply Anyway", "Go Back");
        }

        static string Names(IEnumerable<string> names)
        {
            var all = names.ToArray();
            return all.Length < 2 ? string.Concat(all) : string.Join(", ", all.Take(all.Length - 1)) + " and " + all[^1];
        }

        // Done ---------------------------------------------------------------

        void DrawDone()
        {
            Gap(4);
            using (new Box(Mood.Done))
            {
                var style = Letters(EditorStyles.label, Colors(Mood.Done).text, 17, true);
                GUILayout.Label("✓  Your necklace is ready", style);
                if (attachment != null)
                    Tell($"It follows the {FollowedName()} and moves with your avatar. Save the scene and upload as usual.", Mood.Done);
                else if (wearer) Tell("You chose to attach it yourself. Do that before you upload.", Mood.Done);
                else Tell("Save the scene to keep it.", Mood.Done);
                if (fitter.FitsOnUpload) Tell("Its fitted shape shows while this window is open, in Play mode and in VRChat.", Mood.Done);
                if (fitter.FollowsInGame(displayedFit) && fitter.FollowLinkProblem == null)
                    Tell("It moves along when the body changes in game.", Mood.Done);
            }
            if (fitter.FollowLinkProblem is string problem) Notice(problem, Mood.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Change the Fit", GUILayout.Height(26))) Later(ChangeFit);
                if (GUILayout.Button("Restore Original", GUILayout.Height(26))) Later(() => ChooseSetup(null));
            }
            if (fitter.HistoryProblem != null) Notice(fitter.HistoryProblem, Mood.Warning);
            Gap();
        }

        // Advanced -----------------------------------------------------------

        void DrawAdvanced()
        {
            Gap(10);
            bool open = Bar(showAdvanced, "Advanced options");
            if (open != showAdvanced) Refresh();
            // This is the last bar, so what it opens can be out of view. Unity limits this to the end of the window.
            if (open && !showAdvanced) scroll.y = float.MaxValue;
            showAdvanced = open;
            if (!showAdvanced) return;
            using var inset = Inset();
            if (displayedFit != null && !(fitter.BakedVersion != null && ShowsBakedResult) && Section(ref showForGood, "Change the necklace for good")) Framed(DrawForGood);
            if (fitter.FitVersions.Count > 0 && Section(ref showSaved, $"Saved fits ({fitter.FitVersions.Count})")) Framed(DrawHistoryControls);
            if (fitter.Necklace && !NeedsHelp)
            {
                if (Section(ref showPieces, "Necklace pieces")) Framed(DrawPieceControls);
                if (fitter.CordRenderer && Section(ref showPath, "Cord path")) Framed(DrawPathControls);
            }
            // Never open to nothing.
            if (NeedsHelp) Whisper("The pieces and the cord path are shown above, because this necklace needs a hand.");
            if (displayedFit != null && Section(ref showChecks, "Measurements")) Framed(DrawChecks);
            if (!fitter.Necklace) Whisper("Choose a necklace first.");

            static void Framed(System.Action draw)
            {
                using (new Box()) draw();
            }
        }

        /// <summary>The last line of the window, and of the component on a fitted necklace.</summary>
        internal static void DrawReport()
        {
            Gap();
            if (Link("Something not working? Report a problem", "Opens the issue tracker in your browser."))
                Application.OpenURL("https://github.com/Jabulba/AvatarAccessoryFitter/issues");
        }

        [SerializeField] bool showForGood;

        void DrawForGood()
        {
            Whisper("Puts the fit on the necklace in your scene and saves its meshes in your project. Use this to change the PhysBone by hand, or to share the avatar with someone who doesn’t have this tool. Your scene is saved first if it needs to be.");
            using var disabled = new EditorGUI.DisabledScope(Dragging || AwaitingDecision);
            if (GUILayout.Button("Change the Necklace for Good"))
                Later(() =>
                {
                    if (fitter.NeedsSceneSave && !EditorSceneManager.SaveScene(fitter.Necklace.scene)) return;
                    if (fitter.ReviewBake(displayedFit).FailedChecks.Count == 0) Bake();
                    else BakeAnyway(current => Progress.Ask("Apply with these problems?", current.Problem, "Apply Anyway", "Go Back"));
                }, "Changing the necklace…");
        }

        bool Section(ref bool open, string title)
        {
            bool now = Bar(open, title);
            if (now != open) Refresh();
            return open = now;
        }
    }
}
