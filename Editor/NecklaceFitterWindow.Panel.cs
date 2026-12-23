using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // The everyday path: choose a necklace and an avatar, adjust, bake.
    // Anything the tool normally works out by itself is under Advanced.
    public sealed partial class NecklaceFitterWindow
    {
        [SerializeField] GameObject preferredAvatar;
        [SerializeField] bool showAdvanced, showRestingOn;
        [SerializeField] bool showPieces, showPath, showSurfaces, showChecks, showSaved;
        GameObject suggestedFor;
        [System.NonSerialized] string pickNote;
        IReadOnlyList<GameObject> avatarChoices = System.Array.Empty<GameObject>();
        List<AvatarMesh> nearNeck;
        GameObject nearNeckOf;

        BakeReview status;
        bool needsSceneSave;
        CordFitPreview bakedFit;
        bool expectBaked;
        bool stale = true;
        double syncedAt;
        float reachMm;
        NecklaceFitter reachOf;

        bool Dragging => draggingFront != null || draggingShoulder != null || gapDraft != null;
        // Working this out takes several milliseconds after a bake, so repaints use the answer from the last change.
        string PathProblem => stale ? fitter.PathProblem : pathProblem;
        string pathProblem;
        bool NeedsHelp => fitter.Necklace && PathProblem != null;
        bool AlreadyFitted => fitter.BakedVersion != null && !fitter.HasFittingSurface;
        // The body or the necklace can have changed since the bake, so compare with what the necklace wears too.
        bool ShowsBakedResult => wearsFit && displayedFit != null && bakedFit != null && fitter.BakedVersion != null &&
            fitter.WearsBreathing && SameShape(displayedFit, bakedFit);
        bool wearsFit;

        /// <summary>The necklace in the scene is the fit this window shows.</summary>
        public bool ShowsWornFit
        {
            get
            {
                Sync();
                return ShowsBakedResult;
            }
        }

        CordFitPreview comparedFit, comparedWith;
        bool sameShape;

        // Baking moves the pendant, and tracing it back can round the fit by a hundredth of a millimeter.
        bool SameShape(CordFitPreview a, CordFitPreview b)
        {
            if (a == comparedFit && b == comparedWith) return sameShape;
            comparedFit = a;
            comparedWith = b;
            return sameShape = a == b || a.Vertices.Count == b.Vertices.Count &&
                !a.Vertices.Where((vertex, i) => (vertex - b.Vertices[i]).sqrMagnitude > 1e-8f).Any();
        }

        /// <summary>Choose the necklace to fit. An avatar given by mistake becomes the avatar.</summary>
        public void ChooseNecklace(GameObject chosen)
        {
            pickNote = null;
            if (chosen && (EditorUtility.IsPersistent(chosen) || !chosen.scene.IsValid()))
            {
                pickNote = "That is the prefab in your Project window. Drag it into the scene, then choose the copy in the Hierarchy.";
                return;
            }
            if (chosen && AvatarNeck.Find(new[] { chosen })?.Avatar.gameObject == chosen)
            {
                pickNote = "That is the avatar. Choose the necklace here.";
                ChooseAvatar(chosen);
                return;
            }
            Select(chosen);
        }

        /// <summary>Choose the avatar. Any object on it works.</summary>
        public void ChooseAvatar(GameObject chosen)
        {
            if (chosen && (EditorUtility.IsPersistent(chosen) || !chosen.scene.IsValid()))
            {
                pickNote = "Choose the avatar in the Hierarchy, not in the Project window.";
                return;
            }
            preferredAvatar = chosen;
            suggestedFor = fitter.Necklace;
            if (fitter.Necklace) fitter.SelectAvatar(chosen);
            nearNeck = null;
            Refresh();
        }

        /// <summary>Do every step that needs no decision: find the avatar, accept the detected cord and fit it.</summary>
        public void ContinueSetup()
        {
            if (!fitter.Necklace || AwaitingDecision || AlreadyFitted) return;
            if (suggestedFor != fitter.Necklace)
            {
                suggestedFor = fitter.Necklace;
                if (!fitter.HasFittingSurface)
                    fitter.SelectAvatar(fitter.SuggestAvatar(preferredAvatar));
            }
            if (!fitter.HasFittingSurface) return;
            if (fitter.PathProblem == null && !fitter.PathConfirmed) fitter.ConfirmPath();
            if (showAutomaticFit || fitter.AutomaticFitProblem != null) return;
            displayedFit = fitter.PreviewEditedFit();
            showAutomaticFit = displayedFit != null;
        }

        // Checking the fit takes up to a tenth of a second and fitting to a new pose far longer. Both stutter the Scene view.
        // Do it only after a change. OnInspectorUpdate looks for a new pose.
        void Sync()
        {
            if (Playing) return;
            stale = false;
            syncedAt = EditorApplication.timeSinceStartup;
            if (draggingFront != null) return;
            ContinueSetup();
            pathProblem = fitter.PathProblem;
            displayedSurface = fitter.CaptureFittingSurface();
            if (!displayedSurface.HasUsableSurface || fitter.AutomaticFitProblem != null || placement != Placement.None)
                showAutomaticFit = false;
            displayedFit = showAutomaticFit ? fitter.PreviewEditedFit(fitter.PreviewAutomaticFit(displayedSurface)) : null;
            if (expectBaked && displayedFit != null)
            {
                bakedFit = displayedFit;
                expectBaked = false;
            }
            wearsFit = displayedFit != null && fitter.BakedVersion != null && fitter.Wears(displayedFit);
            if (displayedFit == null)
            {
                status = null;
                if (fitter.Necklace && !fitter.HasFittingSurface) avatarChoices = NecklaceFitter.AvatarsInScene();
            }
            else if (!Dragging)
            {
                status = fitter.ReviewBake();
                needsSceneSave = status.HardStop != null && fitter.NeedsSceneSave;
            }
            if (displayedFit != null && reachOf != fitter)
            {
                // Scale the sliders to the necklace, once, so that they do not shift while in use.
                reachOf = fitter;
                float span = Vector3.Distance(displayedFit.Path[displayedFit.LandmarkSection(CordLandmark.LeftShoulder)],
                    displayedFit.Path[displayedFit.LandmarkSection(CordLandmark.RightShoulder)]) * 1000;
                reachMm = Mathf.Clamp(Mathf.Ceil(span * .045f) * 10, 20, 500);
            }
            if (displayedFit != null) fitter.RememberScene();
        }

        void OnInspectorUpdate()
        {
            if (Playing || !fitter || !fitter.Necklace || Dragging || EditorApplication.timeSinceStartup - syncedAt < .5) return;
            if (!stale && displayedFit != null && !fitter.SceneChanged())
            {
                syncedAt = EditorApplication.timeSinceStartup;
                return;
            }
            var fit = displayedFit;
            var review = status;
            bool save = needsSceneSave;
            Sync();
            if (fit == displayedFit && review?.Problem == status?.Problem && save == needsSceneSave) return;
            Repaint();
            SceneView.RepaintAll();
        }

        // An animation can have been added or changed.
        void OnProjectChange()
        {
            fitter.ForgetBreathClips();
            stale = true;
            Repaint();
        }

        void OnHierarchyChange()
        {
            nearNeck = null;
            fitter.ForgetBreathClips();
            stale = true;
            Repaint();
        }

        // An animated avatar would be fitted again all the time, and Unity undoes changes made while playing.
        // While Play mode is stopping, only the first of these is still true.
        static bool Playing => EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode;

        void OnGUI()
        {
            if (Playing)
            {
                EditorGUILayout.HelpBox("Leave Play mode to continue fitting.", MessageType.Info);
                return;
            }
            if (Event.current.type == EventType.Layout)
            {
                if (stale || displayedSurface == null) Sync();
                UpdateSolidPreview();
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            using (new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(8, 8, 8, 8) }))
                DrawSteps();
            EditorGUILayout.EndScrollView();
            DrawFooter();

            // A slider lets go of the mouse only after its own event.
            if (panelDrag && GUIUtility.hotControl == 0) EndPanelDrag();
        }

        void DrawSteps()
        {
            DrawSetup();
            if (!fitter.Necklace) return;
            if (NeedsHelp) DrawHelp();
            else if (AlreadyFitted) DrawAlreadyFitted();
            else if (displayedFit != null) DrawAdjustments();
            else if (fitter.HasFittingSurface && placement == Placement.None)
            {
                EditorGUILayout.HelpBox("The necklace cannot rest on the chosen meshes. " +
                    string.Join(" ", SurfaceChoices.Where(choice => choice.Problem != null)
                        .Select(choice => choice.Label + ": " + choice.Problem)), MessageType.Warning);
            }
            DrawAdvanced();
        }

        void DrawSetup()
        {
            EditorGUI.BeginChangeCheck();
            var necklace = (GameObject)EditorGUILayout.ObjectField("Necklace", fitter.Necklace, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck()) ChooseNecklace(necklace);

            if (!AlreadyFitted)
            {
                var avatar = fitter.Necklace ? fitter.Avatar : preferredAvatar;
                EditorGUI.BeginChangeCheck();
                avatar = (GameObject)EditorGUILayout.ObjectField("Avatar", avatar, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck()) ChooseAvatar(avatar);
            }

            if (pickNote != null) EditorGUILayout.HelpBox(pickNote, MessageType.Info);
            else if (!fitter.Necklace)
                EditorGUILayout.HelpBox("Drag your necklace and your avatar here from the Hierarchy.", MessageType.Info);
            if (!fitter.Necklace || NeedsHelp || AlreadyFitted) return;

            if (!fitter.HasFittingSurface)
            {
                EditorGUILayout.HelpBox(avatarChoices.Count == 0 ? "Drag your avatar here from the Hierarchy."
                    : "Which avatar is this necklace for?", MessageType.Info);
                foreach (var choice in avatarChoices)
                    if (choice && GUILayout.Button(choice.name)) ChooseAvatar(choice);
                return;
            }
            DrawRestingOn();
        }

        List<AvatarMesh> NearNeck
        {
            get
            {
                var avatar = fitter.Avatar;
                if (nearNeck != null && nearNeckOf == avatar) return nearNeck;
                nearNeckOf = avatar;
                return nearNeck = avatar ? fitter.MeshesNearNeck(avatar) : new List<AvatarMesh>();
            }
        }

        // Meshes around the neck that the necklace does not rest on can hide it from view.
        IEnumerable<GameObject> Covering() => NearNeck.Select(mesh => mesh.Source).Where(source => source && !fitter.RestsOn(source));

        void DrawRestingOn()
        {
            if (!fitter.Avatar) return;
            string names = string.Join(", ", SurfaceChoices.Select(choice => choice.Label));
            showRestingOn = EditorGUILayout.Foldout(showRestingOn, "Rests on: " + names, true);
            if (!showRestingOn) return;
            using var indent = new EditorGUI.IndentLevelScope();
            foreach (var mesh in NearNeck)
            {
                if (!mesh.Source) continue;
                bool rests = fitter.RestsOn(mesh.Source);
                if (EditorGUILayout.ToggleLeft(mesh.Source.name, rests) == rests) continue;
                fitter.SetRestsOn(mesh.Source, !rests);
                Refresh();
            }
            EditorGUILayout.LabelField("Tick clothing the necklace should lie over. The cord may pass through anything left out, such as fur.",
                EditorStyles.wordWrappedMiniLabel);
        }

        void DrawHelp()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("This necklace needs a hand", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(PathProblem, MessageType.Warning);
            DrawPieceControls();
            // The path can only be judged once every piece has a role.
            if (fitter.CordRenderer && fitter.Pieces.All(piece => piece.Problem == null)) DrawPathControls();
        }

        void DrawAlreadyFitted()
        {
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("This necklace is already fitted.", MessageType.Info);
            if (GUILayout.Button("Adjust This Fit", GUILayout.Height(26))) ChooseSetup(fitter.BakedVersion);
            if (GUILayout.Button("Restore Original")) ChooseSetup(null);
            if (fitter.HistoryProblem != null) EditorGUILayout.HelpBox(fitter.HistoryProblem, MessageType.Warning);
            DrawBreathLink();
            DrawAttachment();
        }

        void DrawAdvanced()
        {
            EditorGUILayout.Space();
            showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Advanced", true, EditorStyles.foldoutHeader);
            if (!showAdvanced) return;
            using var inset = new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(12, 0, 0, 0) });
            if (!NeedsHelp)
            {
                if (Section(ref showPieces, "Necklace pieces")) DrawPieceControls();
                if (fitter.CordRenderer && Section(ref showPath, "Cord path")) DrawPathControls();
            }
            if (Section(ref showSurfaces, "Fitting surfaces")) DrawFittingSurfaceControls();
            if (displayedFit != null && Section(ref showChecks, "Measurements")) DrawChecks();
            if (fitter.FitVersions.Count > 0 && Section(ref showSaved, $"Saved fits ({fitter.FitVersions.Count})")) DrawHistoryControls();
        }

        bool Section(ref bool open, string title)
        {
            bool shown = EditorGUILayout.Foldout(open, title, true);
            if (shown != open) SceneView.RepaintAll();
            return open = shown;
        }

        // Adjustments ------------------------------------------------------

        enum Edit { None, Drag, Commit }
        bool panelDrag;
        float? gapDraft;

        void DrawAdjustments()
        {
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Adjust", EditorStyles.boldLabel, GUILayout.MinWidth(40));
                using (new EditorGUI.DisabledScope(!fitter.HasAdjustments))
                    if (GUILayout.Button("Reset All", GUILayout.Width(70)))
                    {
                        fitter.ResetAdjustments();
                        Refresh();
                    }
            }
            int shown = GUILayout.Toolbar(showOriginal ? 1 : 0, new[] { "Fitted", fitter.BakedVersion != null ? "Last Baked" : "Original" });
            if (shown == 1 != showOriginal)
            {
                showOriginal = shown == 1;
                Refresh();
            }
            if (ClippedParts > 0 || Covering().Any())
            {
                bool hide = EditorGUILayout.ToggleLeft(new GUIContent("Hide fur and hair near the neck",
                    "Only while this window is open. Your avatar does not change."), hideCovering);
                if (hide != hideCovering)
                {
                    hideCovering = hide;
                    Refresh();
                }
            }
            DrawClipping();
            if (!clipping) EditorGUILayout.LabelField("Use the sliders, or drag the dots in the Scene view.", EditorStyles.wordWrappedMiniLabel);

            // Raising reads better than a negative drop.
            FrontRow(FrontHandle.Drop, "Height", "Higher or lower on the chest.", -1);
            FrontRow(FrontHandle.Width, "Width", "How far the front of the cord spreads to the sides.", 1);
            FrontRow(FrontHandle.Horizontal, "Sideways", "Move the front to the avatar's left or right.", 1);
            ShoulderRow(CordLandmark.LeftShoulder);
            ShoulderRow(CordLandmark.RightShoulder);

            float gap = gapDraft ?? fitter.RequestedClearanceMm;
            switch (Row("Gap to body", "Space kept between the necklace and the body.", ref gap, 0, 10, .5f, NecklaceFitter.DefaultClearanceMm))
            {
                case Edit.Drag:
                    gapDraft = gap;
                    panelDrag = true;
                    break;
                case Edit.Commit:
                    CommitCordClearance(gap);
                    break;
            }
            DrawBreathing();
        }

        void FrontRow(FrontHandle handle, string label, string tip, float sign)
        {
            float value = sign * LiveFrontValue(handle);
            switch (Row(label, tip, ref value, -reachMm, reachMm, 1, 0))
            {
                case Edit.Drag:
                    if (draggingFront != handle) BeginFrontDrag(handle);
                    panelDrag = true;
                    UpdateFrontDrag(sign * value - dragStartMm);
                    break;
                case Edit.Commit:
                    CommitFront(handle, sign * value);
                    break;
            }
        }

        void ShoulderRow(CordLandmark shoulder)
        {
            float lift = fitter.ShoulderLiftMm(shoulder);
            float reach = Mathf.Max(10, Mathf.Round(reachMm * .3f));
            switch (Row(ObjectNames.NicifyVariableName(shoulder.ToString()), "Lift or lower the cord on this shoulder.", ref lift, -reach, reach, .5f, 0))
            {
                case Edit.Drag:
                    if (draggingShoulder != shoulder) BeginShoulderDrag(shoulder);
                    panelDrag = true;
                    UpdateShoulderDrag(lift - shoulderDragStartMm);
                    break;
                case Edit.Commit:
                    CommitShoulderLift(shoulder, lift);
                    break;
            }
        }

        void EndPanelDrag()
        {
            panelDrag = false;
            if (draggingFront != null) EndFrontDrag();
            EndShoulderDrag();
            if (gapDraft is float gap)
            {
                gapDraft = null;
                CommitCordClearance(gap);
            }
            Refresh();
        }

        static Edit Row(string label, string tip, ref float value, float min, float max, float step, float rest)
        {
            var edit = Edit.None;
            using var row = new EditorGUILayout.HorizontalScope();
            EditorGUILayout.LabelField(new GUIContent(label, tip), GUILayout.Width(88));
            if (GUILayout.Button("−", EditorStyles.miniButtonLeft, GUILayout.Width(20))) (value, edit) = (value - step, Edit.Commit);
            if (GUILayout.Button("+", EditorStyles.miniButtonRight, GUILayout.Width(20))) (value, edit) = (value + step, Edit.Commit);
            EditorGUI.BeginChangeCheck();
            float slid = GUILayout.HorizontalSlider(value, min, max, GUILayout.MinWidth(50));
            if (EditorGUI.EndChangeCheck()) (value, edit) = (Mathf.Round(slid * 10) * .1f, Edit.Drag);
            EditorGUI.BeginChangeCheck();
            // Adding zero turns a negative zero into a plain one.
            float typed = EditorGUILayout.DelayedFloatField(Mathf.Round(value * 10) * .1f + 0f, GUILayout.Width(44));
            if (EditorGUI.EndChangeCheck()) (value, edit) = (typed, Edit.Commit);
            GUILayout.Label("mm", EditorStyles.miniLabel, GUILayout.Width(22));
            using (new EditorGUI.DisabledScope(value == rest))
                if (GUILayout.Button(new GUIContent("↺", "Reset " + label.ToLowerInvariant()), EditorStyles.miniButton, GUILayout.Width(22)))
                    (value, edit) = (rest, Edit.Commit);
            return edit;
        }

        // Status and bake ----------------------------------------------------

        void DrawFooter()
        {
            if (displayedFit == null || status == null || AwaitingDecision) return;
            EditorGUI.DrawRect(GUILayoutUtility.GetRect(0, 1, GUILayout.ExpandWidth(true)), new Color(0, 0, 0, .35f));
            using var area = new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(8, 8, 6, 8) });
            using var busy = new EditorGUI.DisabledScope(Dragging);
            if (ShowsBakedResult)
            {
                Status("✓  Baked. The necklace in your scene is the fitted one.", ClearColor);
                DrawBreathLink();
                DrawAttachment();
                if (GUILayout.Button("Restore Original", GUILayout.Height(26))) ChooseSetup(null);
                if (fitter.HistoryProblem != null) EditorGUILayout.HelpBox(fitter.HistoryProblem, MessageType.Warning);
                return;
            }
            if (status.HardStop != null && !needsSceneSave)
            {
                Status("!  " + status.HardStop, IssueColor);
                using (new EditorGUI.DisabledScope(true)) GUILayout.Button("Bake", GUILayout.Height(30));
                return;
            }
            if (status.FailedChecks.Count > 0)
            {
                DrawIssue(status.FailedChecks[0]);
                return;
            }
            Status(showOriginal ? $"✓  Showing the {(fitter.BakedVersion != null ? "last baked" : "original")} necklace. The fit is ready to bake." : needsSceneSave ? "✓  The fit is ready. Baking saves the scene first." : "✓  Ready to bake.", ClearColor);
            if (status.Advisories.Count > 0 && displayedFit.PathFindings.Count > 0)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("The cord bends sharply in " + (status.Advisories.Count == 1 ? "one place." : "a few places."),
                        EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button("Show", EditorStyles.miniButton, GUILayout.Width(50)))
                        Locate(displayedFit.PathFindings[0].Section);
                }
            if (GUILayout.Button(needsSceneSave ? "Save Scene and Bake" : "Bake", GUILayout.Height(30)) &&
                (!needsSceneSave || EditorSceneManager.SaveScene(fitter.Necklace.scene))) Bake();
            if (fitter.LastBakeError != null) EditorGUILayout.HelpBox(fitter.LastBakeError, MessageType.Error);
        }

        void DrawIssue(FailedFitCheck issue)
        {
            int more = status.FailedChecks.Count - 1;
            Status("!  " + Explain(issue) + (more > 0 ? $" ({more} more)" : ""), IssueColor);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Show", GUILayout.Height(24))) Locate(issue);
                if (FixFor(issue) is var (label, fix) && label != null && GUILayout.Button(label, GUILayout.Height(24))) fix();
            }
            if (GUILayout.Button("Bake Anyway"))
                BakeAnyway(current => EditorUtility.DisplayDialog("Bake with these problems?",
                    current.Problem, "Bake Anyway", "Go Back"));
            if (fitter.LastBakeError != null && fitter.LastBakeError != status.Problem)
                EditorGUILayout.HelpBox(fitter.LastBakeError, MessageType.Error);
        }

        static string Explain(FailedFitCheck issue)
        {
            if (issue.Check != "clearance") return issue.Message;
            string part = "The " + issue.Part.ToLowerInvariant();
            return issue.MeasuredMm < 0 ? $"{part} goes {-issue.MeasuredMm:0.0#} mm into the body."
                : $"{part} is {issue.MeasuredMm:0.0#} mm from the body. You asked for {issue.RequestedMm:0.##} mm.";
        }

        (string label, System.Action fix) FixFor(FailedFitCheck issue)
        {
            if (issue.Part == "Cord" && issue.Check == "clearance")
                foreach (var shoulder in new[] { CordLandmark.LeftShoulder, CordLandmark.RightShoulder })
                    if (displayedFit.ShoulderClearance(shoulder) is ClearanceReading reading && reading.MeasuredMm <= issue.MeasuredMm + .001)
                        return (shoulder == CordLandmark.LeftShoulder ? "Lift Left Shoulder" : "Lift Right Shoulder", () => LiftUntilClear(shoulder));
            if (!fitter.HasAdjustments) return default;
            return ("Reset Adjustments", () =>
            {
                fitter.ResetAdjustments();
                Refresh();
            });
        }

        /// <summary>Lift the cord on this shoulder until it keeps its gap. Return to the automatic height if lifting cannot do that.</summary>
        public void LiftUntilClear(CordLandmark shoulder)
        {
            var baseline = fitter.PreviewAutomaticFit();
            if (baseline == null) return;
            var edits = fitter.Corrections;
            ref float lift = ref (shoulder == CordLandmark.LeftShoulder ? ref edits.LeftMm : ref edits.RightMm);
            // Lifting one spot can make another the closest, so measure again after each step.
            for (int i = 0; i < 8; i++)
            {
                var reading = baseline.WithCorrections(fitter, edits).ShoulderClearance(shoulder);
                if (!reading.HasValue || reading.Value.Passes)
                {
                    CommitShoulderLift(shoulder, lift);
                    return;
                }
                lift = Mathf.Ceil((lift + (float)reading.Value.ShortfallMm) * 10) * .1f;
            }
            ResetShoulderLift(shoulder);
        }

        void Locate(FailedFitCheck issue)
        {
            var reading = issue.Check != "clearance" ? (ClearanceReading?)null : issue.Part switch
            {
                "Pendant" => displayedFit.Pendant?.Clearance,
                "Clasp" => displayedFit.Clasp?.Clearance,
                _ => displayedFit.Clearance
            };
            if (reading.HasValue) Frame(reading.Value.OutsidePoint);
            else if (displayedFit.PathFindings.Where(finding => finding.IsFailure).Select(finding => (int?)finding.Section).FirstOrDefault() is int section)
                Locate(section);
        }

        void Locate(int section)
        {
            SelectAutomaticFitSection(section);
            Frame(displayedFit.Path[section]);
        }

        static void Frame(Vector3 point)
        {
            var view = SceneView.lastActiveSceneView;
            if (view) view.LookAt(point, view.rotation, .06f);
        }

        static readonly Color ClearColor = new(.36f, .85f, .6f), IssueColor = new(1f, .42f, .36f);

        static void Status(string text, Color color)
        {
            var style = new GUIStyle(EditorStyles.wordWrappedLabel) { fontStyle = FontStyle.Bold };
            // The bright tones are unreadable on the light editor skin.
            style.normal.textColor = EditorGUIUtility.isProSkin ? color : color * .55f + new Color(0, 0, 0, 1);
            GUILayout.Label(text, style);
        }
    }
}
