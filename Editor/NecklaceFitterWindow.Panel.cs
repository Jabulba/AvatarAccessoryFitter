using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Keeping the fit up to date, and the controls that adjust it.
    public sealed partial class NecklaceFitterWindow
    {
        [SerializeField] GameObject preferredAvatar;
        [SerializeField] bool showAdvanced, showMore, avatarCleared;
        [SerializeField] bool showPieces, showPath, showChecks, showSaved;
        GameObject suggestedFor;
        [System.NonSerialized] string pickNote, avatarNote;
        IReadOnlyList<GameObject> avatarChoices = System.Array.Empty<GameObject>();
        List<AvatarMesh> nearNeck;
        GameObject nearNeckOf;

        /// <summary>The chosen necklace on the chosen avatar, only to look at until the user asks for a fit.</summary>
        CordFitPreview triedOn;
        GameObject triedAvatar, triedNecklace;
        bool triesSoon;
        BakeReview status;
        bool needsSceneSave;
        CordFitPreview bakedFit;
        Mesh bakedMesh;
        Hash128 bakedChoices;
        (int Count, (int Index, Vector3 Place)[] Near)[] bakedBody;
        Hash128 bakedSurface, comparedSurface;
        Matrix4x4 bakedPlace, bakedNecklace;
        bool sameBody, nothingNew;
        bool expectBaked;
        bool stale = true;
        double syncedAt;
        float reachMm;
        NecklaceFitter reachOf;

        bool Dragging => draggingFront != null || draggingShoulder != null || gapDraft != null || furDraft != null;
        // Working this out takes several milliseconds after a bake, so repaints use the answer from the last change.
        string PathProblem => stale ? fitter.PathProblem : pathProblem;
        string pathProblem;
        bool NeedsHelp => fitter.Necklace && PathProblem != null;
        bool AlreadyFitted => fitter.BakedVersion != null && !fitter.HasFittingSurface;
        // The body or the necklace can have changed since the bake, so compare with what the necklace wears too.
        // Moving the necklace to another parent rounds its place, and fitting again from there can end up to half a millimeter away.
        // As long as the user decided nothing new and the necklace and the body stayed as they were, that is still the baked fit.
        // A fit that waits for the upload is made from the choices alone.
        bool ShowsBakedResult => wearsFit && displayedFit != null && (fitter.FitsOnUpload ||
            bakedFit != null && fitter.BakedVersion is FitVersion worn && worn.Mesh == bakedMesh &&
            !fitter.PressesFur && fitter.WearsFollow && (nothingNew || SameShape(displayedFit, bakedFit)));
        bool wearsFit;

        /// <summary>How often this window has worked out the fit. It stays the same while nothing changes.</summary>
        public int FitChecks { get; private set; }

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

        Matrix4x4 AvatarPlace => fitter.AttachmentAvatar is GameObject root && root ? root.transform.localToWorldMatrix : Matrix4x4.identity;

        IEnumerable<Vector3[]> BodyPoints() => displayedSurface.Selections
            .Select(choice => choice.Source ? choice.Source.GetComponent<Renderer>() : null)
            .Select(renderer => renderer ? NecklaceFitter.WorldVertices(renderer) : System.Array.Empty<Vector3>());

        void RememberBody()
        {
            bakedSurface = comparedSurface = displayedSurface.Signature;
            bakedPlace = AvatarPlace;
            bakedNecklace = fitter.Necklace.transform.localToWorldMatrix;
            sameBody = true;
            var near = new Bounds(displayedFit.Front, Vector3.zero);
            foreach (var vertex in displayedFit.Vertices) near.Encapsulate(vertex);
            near.Expand(near.size.magnitude * .25f);
            bakedBody = BodyPoints().Select(points => (points.Length, Enumerable.Range(0, points.Length)
                .Where(i => near.Contains(points[i])).Select(i => (i, points[i])).ToArray())).ToArray();
        }

        static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude <= 1e-8f;

        // The necklace may move only together with the avatar.
        bool SamePlace()
        {
            var avatar = AvatarPlace * bakedPlace.inverse;
            var necklace = fitter.Necklace.transform.localToWorldMatrix * bakedNecklace.inverse;
            return bakedFit.Path.All(point => Near(avatar.MultiplyPoint3x4(point), necklace.MultiplyPoint3x4(point)));
        }

        // The whole avatar may move. Its body may not change shape near the necklace.
        bool SameBody()
        {
            var surface = displayedSurface.Signature;
            if (surface == bakedSurface) return true;
            if (surface == comparedSurface) return sameBody;
            comparedSurface = surface;
            var move = AvatarPlace * bakedPlace.inverse;
            var body = BodyPoints().ToArray();
            return sameBody = body.Length == bakedBody.Length && body.Zip(bakedBody, (now, was) => now.Length == was.Count &&
                was.Near.All(point => Near(move.MultiplyPoint3x4(point.Place), now[point.Index]))).All(same => same);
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
            var avatar = chosen ? NecklaceFitter.AvatarOf(chosen) : null;
            if (IsBody(chosen, avatar))
            {
                pickNote = chosen == avatar ? "That is the avatar. Choose the necklace here." : "That is a part of the avatar. Choose the necklace here.";
                ChooseAvatar(avatar);
                return;
            }
            if (chosen && !NecklaceFitter.RenderersOf(chosen).Any())
            {
                pickNote = $"There is no necklace in “{chosen.name}”. Choose the object that holds the cord and the pendant.";
                return;
            }
            Select(chosen ? WholeNecklace(chosen, avatar) : null);
        }

        /// <summary>Choose the avatar. Any object on it works.</summary>
        public void ChooseAvatar(GameObject chosen)
        {
            avatarNote = null;
            avatarCleared = !chosen;
            if (chosen && (EditorUtility.IsPersistent(chosen) || !chosen.scene.IsValid()))
            {
                avatarNote = "That is the prefab in your Project window. Choose the avatar in the Hierarchy.";
                return;
            }
            preferredAvatar = chosen;
            // A click that still waits was meant for the avatar before.
            afterwards = null;
            suggestedFor = fitter.Necklace;
            if (fitter.Necklace) fitter.SelectAvatar(chosen);
            nearNeck = null;
            Refresh();
        }

        /// <summary>Do every step that needs no decision: find the avatar, accept the detected cord and fit it.</summary>
        public void ContinueSetup()
        {
            if (!fitter.Necklace || AwaitingDecision || AlreadyFitted) return;
            SuggestWearer();
            if (!fitter.HasFittingSurface) return;
            if (fitter.PathProblem == null && !fitter.PathConfirmed) fitter.ConfirmPath();
            if (showAutomaticFit || fitter.AutomaticFitProblem != null) return;
            displayedFit = fitter.PreviewEditedFit();
            showAutomaticFit = displayedFit != null;
            if (showAutomaticFit && step == FitStep.Choose) step = FitStep.Adjust;
        }

        void SuggestWearer()
        {
            if (!fitter.Necklace || AlreadyFitted || suggestedFor == fitter.Necklace) return;
            suggestedFor = fitter.Necklace;
            if (!fitter.HasFittingSurface) fitter.SelectAvatar(fitter.SuggestAvatar(preferredAvatar));
        }

        // Checking the fit takes up to a tenth of a second and fitting to a new pose far longer. Both stutter the Scene view.
        // Do it only after a change. OnInspectorUpdate looks for a new pose.
        void Sync()
        {
            if (Playing) return;
            stale = false;
            syncedAt = EditorApplication.timeSinceStartup;
            if (draggingFront != null || gapDraft != null || furDraft != null) return;
            letGo = null;
            try
            {
                // While the window redraws, there can be no progress window.
                using (Event.current == null ? Progress.Begin("Fitting the necklace…") : default) BringUpToDate();
            }
            finally { ready = true; }
            syncTook = EditorApplication.timeSinceStartup - syncedAt;
        }

        void ReadChoices()
        {
            SuggestWearer();
            showAutomaticFit = false;
            // The avatar was filled in for the user.
            if (ChosenAvatar != shownAvatar) ShowAvatar(ChosenAvatar);
            avatarChoices = NecklaceFitter.AvatarsInScene();
            suggested = fitter.Necklace ? fitter.SuggestAvatar(null) : avatarChoices.Count == 1 ? avatarChoices[0] : null;
        }

        void BringUpToDate()
        {
            if (step == FitStep.Choose) ReadChoices();
            else ContinueSetup();
            pathProblem = fitter.PathProblem;
            var surface = fitter.CaptureFittingSurface();
            if (!surface.Same(displayedSurface)) displayedSurface = surface;
            if (!displayedSurface.HasUsableSurface || fitter.AutomaticFitProblem != null || placement != Placement.None)
                showAutomaticFit = false;
            automaticFit = showAutomaticFit ? fitter.PreviewAutomaticFit(displayedSurface) : null;
            displayedFit = fitter.PreviewEditedFit(automaticFit);
            TryOn();
            Progress.Report(.5f);
            if (expectBaked && displayedFit != null)
            {
                bakedFit = displayedFit;
                bakedMesh = fitter.BakedVersion?.Mesh;
                bakedChoices = fitter.Choices;
                RememberBody();
                expectBaked = false;
            }
            nothingNew = displayedFit != null && bakedFit != null && fitter.Choices == bakedChoices && SamePlace() && SameBody();
            wearsFit = displayedFit != null && fitter.CurrentFit != null && fitter.Wears(displayedFit);
            if (displayedFit == null)
            {
                status = null;
                inTheWay = System.Array.Empty<(GameObject, Vector3)>();
            }
            else if (!Dragging)
            {
                inTheWay = fitter.ClothingInTheWay(displayedFit, NearNeck);
                Progress.Report(.6f);
                // The review measures with the fur pressed, so find that first.
                FindCoveringFur();
                Progress.Report(.75f);
                status = fitter.ReviewBake(displayedFit, NecklaceFitter.CanFitOnUpload);
                offered.Clear();
                if (status.FailedChecks.Count > 0) offered.AddRange(FixesFor(status.FailedChecks[0]));
                needsSceneSave = status.HardStop != null && fitter.NeedsSceneSave;
                // This also finds fur right under the necklace, so the slider stays once the necklace lies on top.
                onFur = fitter.OnFur(displayedFit, fitter.FurAtBack);
                onFurAtBack = onFur || fitter.OnFur(displayedFit, true);
                Progress.Report(.9f);
            }
            if (displayedFit != null && reachOf != fitter)
            {
                // Scale the sliders to the necklace, once, so that they do not shift while in use.
                reachOf = fitter;
                float span = Vector3.Distance(displayedFit.Path[displayedFit.LandmarkSection(CordLandmark.LeftShoulder)],
                    displayedFit.Path[displayedFit.LandmarkSection(CordLandmark.RightShoulder)]) * 1000;
                reachMm = Mathf.Clamp(Mathf.Ceil(span * .045f) * 10, 20, 500);
            }
            // A necklace that cannot be fitted stays that way until something changes too.
            fitter.RememberScene();
            FitChecks++;
            // Stay in place while the necklace moves off the fur and back.
            nearFur = NecklaceFitter.CanFitOnUpload && displayedFit != null && (fitter.PressesFur || covering != null || onFur || onFurAtBack || NearNeck.Any(mesh => mesh.IsFur)) &&
                AvatarNeck.Find(new[] { fitter.Avatar }) != null;
            ReadAttachment();
            ReadSwing();
            shown = FindStep();
            ReadAppliedFit();
        }

        // Show the necklace on the avatar before the user asks for a fit. Nothing in the scene moves.
        void TryOn()
        {
            bool waited = triesSoon;
            triesSoon = false;
            triedOn = null;
            if (step != FitStep.Choose || !CanFit || DecidesPieces || !fitter.ConfirmPath()) return;
            if (triedAvatar != fitter.Avatar || triedNecklace != fitter.Necklace)
            {
                // Fitting would make the view stutter on its way to the avatar. OnInspectorUpdate comes back for it.
                (triedAvatar, triedNecklace) = (fitter.Avatar, fitter.Necklace);
                triesSoon = true;
                return;
            }
            var fit = fitter.PreviewEditedFit(fitter.PreviewAutomaticFit(displayedSurface));
            if (fit == null || fitter.CurrentFit != null && fitter.Wears(fit)) return;
            triedOn = fit;
            if (waited && !InView(fit.Front)) ShowAvatar(fitter.Avatar);
        }

        void OnInspectorUpdate()
        {
            if (EditorApplication.timeSinceStartup - syncedAt >= .5 && !waiting && !Progress.Active) LookForChanges(false);
        }

        /// <summary>Work out the fit again if something in the scene has changed. This happens twice a second while the window is open.</summary>
        /// <param name="atOnce">Finish before returning. Otherwise what takes a moment happens in the background, see <see cref="IsWorking"/>.</param>
        public void LookForChanges(bool atOnce = true)
        {
            if (Playing || !fitter || !fitter.Necklace || Dragging) return;
            if (!stale && !triesSoon && (displayedFit == null && AlreadyFitted || !fitter.SceneChanged()))
            {
                syncedAt = EditorApplication.timeSinceStartup;
                // Filling in a link by hand does not count as a change of the hierarchy.
                if (shown != FitStep.Attach && shown != FitStep.Done) return;
                var link = attachment;
                var problem = linkProblem;
                ReadAttachment();
                if (Equals(link, attachment) && problem == linkProblem) return;
                shown = FindStep();
                Repaint();
                return;
            }
            var fit = displayedFit ?? triedOn;
            var review = status;
            // A separate tuft can move without changing the surface that holds the cord.
            var previousFur = covering;
            nearNeck = null;
            bool save = needsSceneSave;
            stale = true;
            if (atOnce) Sync();
            else if (!CatchUp()) return;
            if (fit == (displayedFit ?? triedOn) && review?.Problem == status?.Problem && save == needsSceneSave && previousFur == covering) return;
            Repaint();
            SceneView.RepaintAll();
        }

        // An animation can have been added or changed.
        void OnProjectChange()
        {
            fitter.ForgetBodyShapes();
            stale = true;
            Repaint();
        }

        void OnHierarchyChange()
        {
            nearNeck = null;
            fitter.ForgetBodyShapes();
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
                CatchUp();
                if (!Progress.Active) UpdateSolidPreview();
            }
            if (GettingReady) DrawGettingReady();
            else
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                using (new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(8, 8, 8, 8) }))
                    DrawSteps();
                EditorGUILayout.EndScrollView();
                PointAtMesh();
            }
            DrawWaiting();

            // A slider lets go of the mouse only after its own event.
            if (panelDrag && GUIUtility.hotControl == 0) EndPanelDrag();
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

        // Adjustments ------------------------------------------------------

        IReadOnlyList<(GameObject Source, Vector3 Point)> inTheWay = System.Array.Empty<(GameObject, Vector3)>();

        enum Edit { None, Drag, Commit }
        bool panelDrag;

        void DrawAdjust()
        {
            using var inset = new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(4, 4, 0, 10) });
            if (displayedFit == null)
            {
                if (placement != Placement.None) Notice("Finish marking the cord under Advanced options, Cord path.", Mood.Warning);
                else
                {
                    Notice("The necklace cannot rest on what is ticked here. " + (fitter.AutomaticFitProblem ?? ""), Mood.Problem);
                    DrawLiesOver();
                }
                return;
            }
            if (clipping)
            {
                DrawChoosingFur();
                return;
            }
            EditorGUI.BeginChangeCheck();
            Question("Does it look right?");
            Whisper("Drag the dots on the necklace, or use the controls here.");
            Gap();
            if (status?.HardStop != null && !needsSceneSave) Notice(status.HardStop, Mood.Problem);
            else if (status?.FailedChecks.Count > 0) DrawIssue(status.FailedChecks[0]);
            else if (status?.Advisories.Count > 0 && displayedFit.PathFindings.Count > 0)
                using (new EditorGUILayout.HorizontalScope())
                {
                    Whisper("The cord bends sharply in " + (status.Advisories.Count == 1 ? "one place." : "a few places."));
                    if (GUILayout.Button("Show", GUILayout.Width(50))) Locate(displayedFit.PathFindings[0].Section);
                }
            if (inTheWay.Count > 0) DrawInTheWay(inTheWay[0].Source);
            DrawLiesOver();

            // Raising reads better than a negative drop.
            FrontRow(FrontHandle.Drop, "Height", "Higher or lower on the chest.", -1);
            FrontRow(FrontHandle.Width, "Width", "How far the front of the cord spreads to the sides.", 1);
            float gap = gapDraft ?? fitter.RequestedClearanceMm;
            switch (Row("Distance from body", "Space kept between the necklace and the body.", ref gap, 0, 10, NecklaceFitter.DefaultClearanceMm))
            {
                case Edit.Drag:
                    panelDrag = true;
                    DragCordClearance(gap);
                    break;
                case Edit.Commit:
                    CommitCordClearance(gap);
                    break;
            }
            if (onFur) FurRow("Lie on fur", "How much the necklace lies on top of the fur instead of sinking into it.", fitter.Fur, NecklaceFitter.DefaultFur);
            Gap();
            showMore = Bar(showMore, "More: sideways, shoulders, fur");
            if (showMore)
                using (Inset())
                {
                    FrontRow(FrontHandle.Horizontal, "Sideways", "Move the front to the avatar's left or right.", 1);
                    ShoulderRow(CordLandmark.LeftShoulder);
                    ShoulderRow(CordLandmark.RightShoulder);
                    if (onFur && (displayedFit.Pendant != null || displayedFit.Charms.Count > 0))
                        FurRow(displayedFit.Pendant != null ? "Pendant on fur" : "Charms on fur", "The same for the pendant and the charms only. It follows Lie on fur until you change it.",
                            fitter.PendantFur, fitter.OverridePendantFur ? null : fitter.PendantFur, pendant: true);
                    if (nearFur) DrawPressFur();
                    if (onFur || onFurAtBack)
                    {
                        bool back = EditorGUILayout.ToggleLeft(new GUIContent("Also lie on fur at the back",
                            "Otherwise the necklace goes under a mane behind the neck."), fitter.FurAtBack);
                        if (back != fitter.FurAtBack)
                        {
                            fitter.SetFurAtBack(back);
                            Refresh();
                        }
                    }
                    DrawClipping();
                    if (ClippedParts > 0 || Covering().Any())
                    {
                        bool hide = EditorGUILayout.ToggleLeft(new GUIContent("Hide fur and hair near the neck",
                            "Only while you adjust. Your avatar does not change."), hideCovering);
                        if (hide != hideCovering)
                        {
                            hideCovering = hide;
                            Refresh();
                        }
                    }
                }
            DrawFollow();
            Gap();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!fitter.HasAdjustments))
                    if (Link("Start over", "Put every slider back to where it began."))
                    {
                        fitter.ResetAdjustments();
                        Refresh();
                    }
                GUILayout.FlexibleSpace();
                if (Link(showOriginal ? "Show the new fit" : fitter.CurrentFit != null ? "Show the applied fit" : "Show the original"))
                    Later(() => ShowOriginal(!showOriginal));
            }
            // Going back to the applied values does not close the step under the user’s hands.
            if (EditorGUI.EndChangeCheck()) step = FitStep.Adjust;
            DrawApply();
        }

        void FrontRow(FrontHandle handle, string label, string tip, float sign)
        {
            float value = sign * LiveFrontValue(handle);
            switch (Row(label, tip, ref value, -reachMm, reachMm))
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
            switch (Row(ObjectNames.NicifyVariableName(shoulder.ToString()), "Lift or lower the cord on this shoulder.", ref lift, -reach, reach))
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

        // Fur of the body itself near the necklace. Without it these controls would do nothing.
        bool onFur, onFurAtBack;

        /// <summary>The Adjust step offers to lie on fur.</summary>
        public bool CanLieOnFur => onFur;

        void FurRow(string label, string tip, float amount, float? start, GameObject source = null, bool pendant = false)
        {
            if (furDraft is var (dragged, ofPendant, draft) && dragged == source && ofPendant == pendant) amount = draft;
            float percent = amount * 100;
            // Without a start of its own, the round arrow follows the other slider again. Nobody can type this number.
            switch (Row(label, tip, ref percent, 0, 100, start * 100 ?? float.NegativeInfinity, "%"))
            {
                case Edit.Drag:
                    panelDrag = true;
                    DragFur(Mathf.Round(percent) * .01f, source, pendant);
                    break;
                case Edit.Commit when float.IsNegativeInfinity(percent):
                    fitter.SetPendantFur(null);
                    Refresh();
                    break;
                case Edit.Commit:
                    CommitFur(percent * .01f, source, pendant);
                    break;
            }
            using var ends = new EditorGUILayout.HorizontalScope();
            GUILayout.Space(122);
            GUILayout.Label("sinks in", EditorStyles.centeredGreyMiniLabel, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.Label("on top", EditorStyles.centeredGreyMiniLabel, GUILayout.ExpandWidth(false));
            GUILayout.Space(94);
        }

        // Fur that covers the shown fit, and what it was found for.
        PressedFur covering;
        CordFitPreview furFit;
        // Fur is only told apart from the body on an avatar with a neck.
        bool nearFur;

        PressedFur PressedNow => fitter.PressesFur ? covering : null;
        // The upload presses the fur before it checks the fit.
        bool ChecksPressed => fitter.PressesFur && NecklaceFitter.CanFitOnUpload;

        /// <summary>There is fur over the necklace that can be pressed under it.</summary>
        public bool CanPressFur => displayedFit != null && covering?.Coats.Count > 0;

        void FindCoveringFur()
        {
            furFit = displayedFit;
            covering = NecklaceFitter.CanFitOnUpload ? fitter.ReviewFur(displayedFit, NearNeck).Fur : null;
        }

        void DrawPressFur()
        {
            bool press = EditorGUILayout.ToggleLeft(new GUIContent("Press fur under the necklace",
                "Tips that cover the necklace go under it. This happens on the uploaded copy, so your avatar does not change. " +
                "A VRCFury toggle that hides the necklace also lets the fur spring back."), fitter.PressesFur);
            if (press != fitter.PressesFur)
            {
                fitter.SetPressFur(press);
                Refresh();
            }
            // Say what was found, so that nobody has to guess why nothing changes.
            if (Dragging) return;
            if (covering == null) Whisper("No fur covers the necklace right now.");
            else if (covering.Coats.Count == 0) Whisper("The fur over the necklace is too thick to press and stays as it is.");
            else if (covering.TooThick) Whisper("Some fur is too thick to press and stays as it is.");
        }

        void EndPanelDrag()
        {
            panelDrag = false;
            if (draggingFront != null) EndFrontDrag();
            EndShoulderDrag();
            EndCordClearanceDrag();
            EndFurDrag();
            Refresh();
        }

        static GUIContent resetIcon;

        static Edit Row(string label, string tip, ref float value, float min, float max, float start = 0, string unit = "mm")
        {
            var edit = Edit.None;
            using var row = new EditorGUILayout.HorizontalScope();
            GUILayout.Label(new GUIContent(label, tip), GUILayout.Width(118));
            EditorGUI.BeginChangeCheck();
            float slid = GUILayout.HorizontalSlider(value, min, max, GUILayout.MinWidth(50));
            if (EditorGUI.EndChangeCheck()) (value, edit) = (Mathf.Round(slid * 10) * .1f, Edit.Drag);
            EditorGUI.BeginChangeCheck();
            // Adding zero turns a negative zero into a plain one.
            float typed = EditorGUILayout.DelayedFloatField(Mathf.Round(value * 10) * .1f + 0f, GUILayout.Width(44));
            if (EditorGUI.EndChangeCheck()) (value, edit) = (typed, Edit.Commit);
            GUILayout.Label(unit, EditorStyles.miniLabel, GUILayout.Width(22));
            // Keep the place of the button, so that nothing moves when it appears.
            var rect = GUILayoutUtility.GetRect(18, 18, GUILayout.Width(18));
            bool changed = Mathf.Abs(value - start) > .001f;
            resetIcon ??= new GUIContent(EditorGUIUtility.IconContent("Refresh").image);
            resetIcon.tooltip = !changed ? "" : start < min ? "Follow the necklace again" : $"Back to {start:0.#} {unit}";
            using (new EditorGUI.DisabledScope(!changed))
            {
                if (changed) Hand(rect);
                if (GUI.Button(rect, changed ? resetIcon : GUIContent.none, GUIStyle.none))
                {
                    (value, edit) = (start, Edit.Commit);
                    // A field that is being typed in would keep its text.
                    GUI.FocusControl(null);
                }
            }
            return edit;
        }

        // Problems -----------------------------------------------------------

        void DrawIssue(FailedFitCheck issue)
        {
            int more = status.FailedChecks.Count - 1;
            using var box = new Box(Mood.Problem);
            Tell(Explain(issue) + (more > 0 ? $" ({more} more)" : ""), Mood.Problem);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Show")) Locate(issue);
                foreach (var (label, fix) in offered) if (GUILayout.Button(label)) Later(fix);
            }
        }

        static string Explain(FailedFitCheck issue)
        {
            if (issue.Check != "clearance") return issue.Message;
            string part = "The " + issue.Part.ToLowerInvariant();
            return issue.MeasuredMm < 0 ? $"{part} goes {-issue.MeasuredMm:0.0#} mm into the body."
                : $"{part} is {issue.MeasuredMm:0.0#} mm from the body. You asked for {issue.RequestedMm:0.##} mm.";
        }

        // Worked out together with the review. Asking again for every step of a drag would measure the whole cord each time.
        readonly List<(string label, System.Action fix)> offered = new();

        /// <summary>The red box offers to press the fur, because that is enough to solve the problem.</summary>
        public bool OffersToPressFur => offered.Exists(item => item.label == PressLabel);
        const string PressLabel = "Press the Fur";

        IEnumerable<(string label, System.Action fix)> FixesFor(FailedFitCheck issue)
        {
            if (issue.Check == "clearance" && NecklaceFitter.CanFitOnUpload && !fitter.PressesFur && fitter.PressingClears(displayedFit, issue.Part))
                yield return (PressLabel, () =>
                {
                    fitter.SetPressFur(true);
                    Refresh();
                });
            if (issue.Part == "Cord" && issue.Check == "clearance")
                foreach (var shoulder in new[] { CordLandmark.LeftShoulder, CordLandmark.RightShoulder })
                    if (ShoulderGap(displayedFit, shoulder) is ClearanceReading reading && reading.MeasuredMm <= issue.MeasuredMm + .001)
                    {
                        yield return (shoulder == CordLandmark.LeftShoulder ? "Lift Left Shoulder" : "Lift Right Shoulder", () => LiftUntilClear(shoulder));
                        yield break;
                    }
            if (fitter.HasAdjustments)
                yield return ("Reset Adjustments", () =>
                {
                    fitter.ResetAdjustments();
                    Refresh();
                });
        }

        ClearanceReading? ShoulderGap(CordFitPreview fit, CordLandmark shoulder) =>
            fit.ShoulderClearance(shoulder, fitter.GapsOf(fit, "Cord", ChecksPressed).First().Faces);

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
                var reading = ShoulderGap(baseline.WithCorrections(fitter, edits), shoulder);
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
            if (issue.Reading is ClearanceReading reading) Frame(reading.OutsidePoint);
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

        static readonly Color IssueColor = new(1f, .42f, .36f);
    }
}
