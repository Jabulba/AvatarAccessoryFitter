using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        bool showAutomaticFit;
        bool hasSurface;
        CordFitPreview displayedFit;
        int selectedSection = -1;
        bool automaticOutlineVisible = true;
        bool fitComparisonVisible;
        CordLandmark? draggingShoulder;
        float shoulderDragStartMm, shoulderHandleStartY;
        bool shoulderDragUndoRecorded;

        public bool AutomaticOutlineVisible => automaticOutlineVisible;
        public bool FitComparisonVisible => fitComparisonVisible && !proposedSurfaces && VisibleCorrection == null && RequestedPlacement == null;

        public void SetAutomaticOutlineVisible(bool visible)
        {
            automaticOutlineVisible = visible;
            Refresh();
        }

        public void SetFitComparisonVisible(bool visible)
        {
            fitComparisonVisible = visible;
            Refresh();
        }

        public void CommitShoulderLift(CordLandmark shoulder, float millimeters)
        {
            fitter.SetShoulderLift(shoulder, millimeters);
            Refresh();
        }

        public void ResetShoulderLift(CordLandmark shoulder)
        {
            fitter.ResetShoulderLift(shoulder);
            Refresh();
        }

        public void StepShoulderLift(CordLandmark shoulder, int steps) =>
            CommitShoulderLift(shoulder, fitter.ShoulderLiftMm(shoulder) + steps * .1f);

        public void BeginShoulderDrag(CordLandmark shoulder)
        {
            shoulderDragStartMm = fitter.ShoulderLiftMm(shoulder);
            draggingShoulder = shoulder;
            shoulderDragUndoRecorded = false;
        }

        /// <summary>Apply a handle displacement in millimeters from the beginning of this drag.</summary>
        public void UpdateShoulderDrag(float displacementMm)
        {
            if (draggingShoulder is not CordLandmark shoulder || !float.IsFinite(displacementMm)) return;
            float lift = shoulderDragStartMm + Mathf.Round(displacementMm * 10) * .1f;
            if (!float.IsFinite(lift) || lift == fitter.ShoulderLiftMm(shoulder)) return;
            fitter.SetShoulderLift(shoulder, lift, !shoulderDragUndoRecorded);
            shoulderDragUndoRecorded = true;
            Refresh();
        }

        public void EndShoulderDrag() => draggingShoulder = null;

        public string SuggestedShoulderLift(CordLandmark shoulder) =>
            LiftActionLabel(fitter.PreviewEditedFit()?.ShoulderClearance(shoulder));

        public void ApplySuggestedShoulderLift(CordLandmark shoulder)
        {
            var reading = fitter.PreviewEditedFit()?.ShoulderClearance(shoulder);
            if (reading.HasValue && !reading.Value.Passes)
                CommitShoulderLift(shoulder, fitter.ShoulderLiftMm(shoulder) + (float)reading.Value.ShortfallMm);
        }

        static string LiftActionLabel(ClearanceReading? reading)
        {
            if (!reading.HasValue || reading.Value.Passes) return null;
            var shortfall = reading.Value.ShortfallMm;
            return shortfall < .001 ? "Lift <0.001 mm" : FormattableString.Invariant($"Lift {shortfall:0.###} mm");
        }

        public void SetAutomaticFitVisible(bool visible)
        {
            displayedFit = visible && placement == Placement.None ? fitter.PreviewEditedFit() : null;
            showAutomaticFit = displayedFit != null;
            if (!showAutomaticFit)
            {
                if (proposedSurfaces) CancelProjection();
                draggingFront = null;
                FrontDragPreview = null;
                DeclinePlacement();
                EndShoulderDrag();
                CancelCorrection();
            }
            selectedSection = -1;
            Refresh();
        }

        public void CommitCordClearance(float millimeters)
        {
            fitter.SetCordClearance(millimeters);
            Refresh();
        }

        public void SelectAutomaticFitSection(int section)
        {
            inspectProposal = false;
            selectedSection = section;
            Refresh();
        }

        public void ShowMinimumClearance()
        {
            selectedSection = -1;
            Refresh();
        }

        public ClearanceReading? VisibleSceneClearance
        {
            get
            {
                var fit = showAutomaticFit ? MagnifiedFit(fitter.PreviewEditedFit()) : null;
                return fit == null ? null : Inspect(fit).Reading;
            }
        }

        /// <summary>World-space segments shown in green in the current magnified cut.</summary>
        public IEnumerable<(Vector3 Start, Vector3 End)> VisibleSurfaceCut
        {
            get
            {
                var fit = showAutomaticFit ? MagnifiedFit(fitter.PreviewEditedFit()) : null;
                if (fit == null) yield break;
                foreach (var edge in Inspect(fit).Surface) yield return (edge.Start, edge.End);
            }
        }

        void DrawFitControls()
        {
            var problem = fitter.AutomaticFitProblem;
            bool ready = problem == null && hasSurface && placement == Placement.None;
            if (!ready) showAutomaticFit = false;
            using (new EditorGUI.DisabledScope(!ready))
            {
                if (GUILayout.Button(showAutomaticFit ? "Hide automatic fit" : "Preview automatic fit"))
                    SetAutomaticFitVisible(!showAutomaticFit);
            }
            if (!showAutomaticFit) return;
            if (CurrentRequest != null)
            {
                DrawPlacementChoice();
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                bool outline = EditorGUILayout.ToggleLeft("Automatic outline", automaticOutlineVisible);
                if (outline != automaticOutlineVisible) SetAutomaticOutlineVisible(outline);
                using (new EditorGUI.DisabledScope(correctionProposal != null))
                    if (GUILayout.Button(fitComparisonVisible ? "Close comparison" : "Compare"))
                        SetFitComparisonVisible(!fitComparisonVisible);
            }
            if (correctionProposal == null && GUILayout.Button("Project again")) ProjectAgain();
            if (displayedFit != null && displayedFit == appliedFit)
            {
                EditorGUILayout.HelpBox(projectionConfirmation, MessageType.Info);
                DrawRemainingFailures(projectionFailures);
            }
            EditorGUILayout.HelpBox("Drag the shoulders or front vertically and the width handle sideways. White clears the minimum. " +
                "Amber permits overlap. Red needs more room.", MessageType.Info);
            EditorGUI.BeginChangeCheck();
            float requested = EditorGUILayout.DelayedFloatField("Cord clearance (mm)", fitter.RequestedClearanceMm);
            if (EditorGUI.EndChangeCheck()) CommitCordClearance(requested);
            if (correctionProposal == null) DrawFrontControls();
            if (displayedFit != null)
            {
                DrawRigidControls("Pendant", displayedFit.Pendant, fitter.OverridePendantClearance,
                    fitter.RequestedPendantClearanceMm, CommitPendantClearance);
                DrawRigidControls("Clasp", displayedFit.Clasp, fitter.OverrideClaspClearance,
                    fitter.RequestedClaspClearanceMm, CommitClaspClearance);
                if (CorrectionFor(displayedFit) != null)
                    inspectProposal = GUILayout.Toolbar(inspectProposal ? 1 : 0, new[] { "Current gap", "Proposed gap" }) == 1;
                DrawClearanceReview(MagnifiedFit(displayedFit));
                DrawPathReview(displayedFit);
                if (correctionProposal == null)
                {
                    DrawShoulderControls(displayedFit, CordLandmark.LeftShoulder);
                    DrawShoulderControls(displayedFit, CordLandmark.RightShoulder);
                }
            }
        }

        void DrawShoulderControls(CordFitPreview fit, CordLandmark shoulder)
        {
            string label = ObjectNames.NicifyVariableName(shoulder.ToString());
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(label, GUILayout.Width(105)))
                    SelectAutomaticFitSection(fit.LandmarkSection(shoulder));
                if (GUILayout.Button("−0.1", GUILayout.Width(44))) StepShoulderLift(shoulder, -1);
                EditorGUI.BeginChangeCheck();
                float lift = fitter.ShoulderLiftMm(shoulder);
                float entered = EditorGUILayout.DelayedFloatField(lift, GUILayout.MinWidth(40));
                if (EditorGUI.EndChangeCheck()) CommitShoulderLift(shoulder, entered);
                EditorGUILayout.LabelField("mm", GUILayout.Width(22));
                if (GUILayout.Button("+0.1", GUILayout.Width(44))) StepShoulderLift(shoulder, 1);
                using (new EditorGUI.DisabledScope(lift == 0 && fitter.ShoulderSpan(shoulder) == LiftSpan.Local))
                    if (GUILayout.Button("Reset", GUILayout.Width(50))) ResetShoulderLift(shoulder);
            }
            DrawLiftSpan(shoulder);
            var reading = fit.ShoulderClearance(shoulder);
            if (LiftActionLabel(reading) is string action)
            {
                using var actions = new EditorGUILayout.HorizontalScope();
                EditorGUILayout.LabelField(reading.Value.Label, EditorStyles.wordWrappedLabel);
                if (GUILayout.Button(action, GUILayout.ExpandWidth(false))) ApplySuggestedShoulderLift(shoulder);
            }
        }

        void DrawFitPreview(FittingSurfacePreview surface)
        {
            var baseline = fitter.PreviewAutomaticFit(surface);
            if (baseline == null) return;
            var edited = fitter.PreviewEditedFit(baseline);
            bool choosing = requestedFront != null && placementSource == edited;
            var proposedSurface = proposedSurfaces ? proposedSurfaces.CaptureFittingSurface() : null;
            var proposed = proposedSurface != null ? ReviewProjection(edited, proposedSurface)?.Proposed :
                choosing ? proposedFront?.Fit : CorrectionFor(edited);
            edited = choosing ? requestedFront.Fit : FrontDragPreview ?? edited;
            using var draw = new Handles.DrawingScope(Color.white, Matrix4x4.identity);
            if (Event.current.type == EventType.Repaint)
            {
                var camera = SceneView.currentDrawingSceneView.camera;
                if (proposed != null || !proposedSurfaces && !choosing && fitComparisonVisible)
                {
                    var other = proposed ?? baseline;
                    var right = camera.transform.right;
                    float min = float.PositiveInfinity, max = float.NegativeInfinity;
                    foreach (var point in edited.Path) min = Mathf.Min(min, Vector3.Dot(point, right));
                    foreach (var point in other.Path) max = Mathf.Max(max, Vector3.Dot(point, right));
                    var top = other.Path[other.LandmarkSection(CordLandmark.Back)];
                    float margin = HandleUtility.GetHandleSize(top) * .28f;
                    var offset = -right * (max - min + margin);
                    using (new Handles.DrawingScope(Matrix4x4.Translate(offset)))
                    {
                        if (proposedSurface != null) DrawFittingSurface(proposedSurface, Handles.matrix);
                        DrawFitGeometry(other);
                        if (proposed != null)
                        {
                            DrawPathMarks(proposed, edited, camera);
                            DrawFitReading(proposed, camera.transform.forward);
                        }
                        Handles.color = Color.white;
                        Handles.Label(top, choosing ? "Proposed placement" : proposed == null ? "Automatic fit" : "Proposed fit");
                    }
                    Handles.color = Color.white;
                    Handles.Label(edited.Path[edited.LandmarkSection(CordLandmark.Back)],
                        choosing ? "Requested placement" : proposed == null ? "Edited fit" : "Current fit");
                }
                if (automaticOutlineVisible)
                {
                    Handles.color = new Color(.65f, .79f, 1f);
                    Handles.DrawDottedLines(OutlineSegments(baseline), 4);
                }
                DrawFitGeometry(edited);
                DrawPathMarks(edited, proposed ?? baseline, camera);
                DrawFitReading(edited, camera.transform.forward);
            }
            if (proposedSurfaces || choosing || proposed != null) return;
            DrawFrontHandles(edited);
            DrawShoulderHandle(edited, CordLandmark.LeftShoulder);
            DrawShoulderHandle(edited, CordLandmark.RightShoulder);
        }

        static Vector3[] OutlineSegments(CordFitPreview fit)
        {
            int count = fit.Path.Count - (fit.OpenCord ? 1 : 0);
            var points = new Vector3[count * 2];
            for (int i = 0; i < count; i++)
            {
                points[i * 2] = fit.Path[i];
                points[i * 2 + 1] = fit.Path[(i + 1) % fit.Path.Count];
            }
            return points;
        }

        void DrawShoulderHandle(CordFitPreview fit, CordLandmark shoulder)
        {
            int section = fit.LandmarkSection(shoulder);
            var point = fit.Path[section];
            bool selected = selectedSection == section;
            using var draw = new Handles.DrawingScope(selected ? Color.yellow : new Color(.35f, .7f, 1f));
            var size = HandleUtility.GetHandleSize(point);
            int previousControl = GUIUtility.hotControl;
            EditorGUI.BeginChangeCheck();
            var moved = Handles.Slider(point, Vector3.up, size * .42f, Handles.ArrowHandleCap, 0);
            bool changed = EditorGUI.EndChangeCheck();
            if (previousControl == 0 && GUIUtility.hotControl != 0)
            {
                shoulderHandleStartY = point.y;
                BeginShoulderDrag(shoulder);
                SelectAutomaticFitSection(section);
            }
            if (changed && draggingShoulder == shoulder)
                UpdateShoulderDrag((moved.y - shoulderHandleStartY) * 1000);
            if (previousControl != 0 && GUIUtility.hotControl == 0) EndShoulderDrag();
            Handles.Label(point + Vector3.up * size * .45f, ObjectNames.NicifyVariableName(shoulder.ToString()));
        }

        void DrawFrontControls()
        {
            EditorGUI.BeginChangeCheck();
            float width = EditorGUILayout.DelayedFloatField(
                new GUIContent("Drape width (mm)", "Positive moves each side outward by this distance."), fitter.DrapeWidthMm);
            if (EditorGUI.EndChangeCheck())
            {
                fitter.SetDrapeWidth(width);
                Refresh();
            }
            bool locked = EditorGUILayout.ToggleLeft("Lock Horizontal Position", fitter.LockHorizontalPosition);
            if (locked != fitter.LockHorizontalPosition)
            {
                fitter.SetLockHorizontalPosition(locked);
                Refresh();
            }
            if (!locked && displayedFit != null)
                EditorGUILayout.LabelField("Actual lateral shift", $"{displayedFit.HorizontalShiftMm:+0.###;-0.###;0} mm");
            EditorGUI.BeginChangeCheck();
            float drop = EditorGUILayout.DelayedFloatField(
                new GUIContent("Front drop (mm)", "Positive lowers the front from its original height."), fitter.FrontDropMm);
            if (EditorGUI.EndChangeCheck())
            {
                RequestFrontDrop(drop);
                Refresh();
            }
        }

        void DrawFitGeometry(CordFitPreview fit)
        {
            DrawRigidPart("Pendant", fit.Pendant);
            if (fit.SwingPivotToWorld is Matrix4x4 swing)
            {
                var pivot = swing.MultiplyPoint3x4(Vector3.zero);
                Handles.color = new Color(.84f, .47f, 1);
                Handles.DrawWireDisc(pivot, SceneView.currentDrawingSceneView.camera.transform.forward,
                    HandleUtility.GetHandleSize(pivot) * .04f);
            }
            DrawClaspFit(fit);
            for (int i = 0; i < fit.FaceClearances.Count; i++)
            {
                Handles.color = fit.FaceClearances[i].Color;
                for (int j = 0; j < 3; j++)
                {
                    var a = fit.Vertices[fit.Triangles[3 * i + j]];
                    var b = fit.Vertices[fit.Triangles[3 * i + (j + 1) % 3]];
                    Handles.DrawLine(a, b);
                }
            }
        }

        void DrawFitReading(CordFitPreview fit, Vector3 cameraForward)
        {
            var section = Inspect(fit);
            if (section.Reading is not ClearanceReading reading) return;
            Handles.color = reading.Color;
            if (selectedSection == section.Index)
                foreach (var edge in section.Cord) Handles.DrawAAPolyLine(3, edge.Start, edge.End);
            string label = selectedSection == section.Index ? $"Cord section {section.Index + 1}" : "Cord";
            Handles.Label(reading.OutsidePoint, label + "  " + reading.Label,
                new GUIStyle(EditorStyles.whiteBoldLabel) { normal = { textColor = reading.Color } });
            Handles.DrawWireDisc(reading.OutsidePoint, cameraForward,
                HandleUtility.GetHandleSize(reading.OutsidePoint) * .05f);
        }

        CordClearanceSection Inspect(CordFitPreview fit) =>
            fit.InspectSection(selectedSection >= 0 && selectedSection < fit.Path.Count ? selectedSection : -1);

        void DrawClearanceReview(CordFitPreview fit)
        {
            EditorGUILayout.LabelField("Cord  " + fit.Clearance.Label, EditorStyles.wordWrappedLabel);
            var section = Inspect(fit);
            EditorGUI.BeginChangeCheck();
            int choice = EditorGUILayout.IntSlider("Inspect section", section.Index + 1, 1, fit.Path.Count);
            if (EditorGUI.EndChangeCheck())
            {
                if (fit == correctionProposal) SelectCorrectionSection(choice - 1);
                else SelectAutomaticFitSection(choice - 1);
            }
            if (GUILayout.Button("Show minimum")) ShowMinimumClearance();

            section = Inspect(fit);
            string location = selectedSection == section.Index ? $"Section {section.Index + 1}" : "Overall minimum";
            string diagnostic = section.Reading?.Label ?? "No cord outside crosses this section.";
            EditorGUILayout.LabelField(location + "  " + diagnostic, EditorStyles.wordWrappedLabel);
            var bounds = GUILayoutUtility.GetRect(100, 158, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint && section.Reading is ClearanceReading reading)
                DrawClearanceMagnifier(bounds, section, reading);
        }

        static void DrawClearanceMagnifier(Rect bounds, CordClearanceSection section, ClearanceReading reading)
        {
            EditorGUI.DrawRect(bounds, new Color(.1f, .1f, .1f));
            using var group = new GUI.GroupScope(bounds);
            var plot = new Rect(4, 4, bounds.width - 8, 112);
            if (plot.width <= 0) return;

            var normal = section.Normal;
            var gap = reading.OutsidePoint - reading.SurfacePoint;
            var outward = reading.MeasuredMm == 0 ? reading.SurfaceNormal : (gap * 1000).normalized *
                (reading.MeasuredMm < 0 ? -1 : 1);
            var up = Vector3.ProjectOnPlane(outward, normal).normalized;
            if (up == Vector3.zero) up = Vector3.Cross(normal, Vector3.right).normalized;
            if (up == Vector3.zero) up = Vector3.up;
            var right = Vector3.Cross(up, normal).normalized;

            Vector2 Coordinates(Vector3 point)
            {
                var relative = (point - section.Origin) * 1000;
                return new Vector2(Vector3.Dot(relative, right), -Vector3.Dot(relative, up));
            }

            var low = new Vector2(-1, -1);
            var high = new Vector2(1, 1);
            foreach (var edge in section.Cord)
            {
                low = Vector2.Min(low, Vector2.Min(Coordinates(edge.Start), Coordinates(edge.End)));
                high = Vector2.Max(high, Vector2.Max(Coordinates(edge.Start), Coordinates(edge.End)));
            }
            var outside = Coordinates(reading.OutsidePoint);
            var witness = Coordinates(reading.SurfacePoint);
            bool inPlane = Mathf.Abs(Vector3.Dot(reading.SurfacePoint - section.Origin, normal)) < .000001f;
            if (inPlane)
            {
                var target = Coordinates(reading.SurfacePoint + outward * (reading.RequestedMm * .001f));
                low = Vector2.Min(low, Vector2.Min(witness, target));
                high = Vector2.Max(high, Vector2.Max(witness, target));
            }
            float scale = .92f * Mathf.Min(plot.height / (high.y - low.y), plot.width / (high.x - low.x));
            Vector2 Plot(Vector2 p) => plot.center + scale * (p - (high + low) * .5f);

            var green = new Color(.35f, 1, .65f);
            var blue = new Color(.35f, .7f, 1);
            using var scope = new Handles.DrawingScope(Color.white, Matrix4x4.identity);
            void Draw(Vector3 a, Vector3 b, Color color, bool dotted = false)
            {
                var start = Plot(Coordinates(a));
                var delta = Plot(Coordinates(b)) - start;
                float from = 0, to = 1;
                if (!Clip(start.x, delta.x, plot.xMin, plot.xMax, ref from, ref to) ||
                    !Clip(start.y, delta.y, plot.yMin, plot.yMax, ref from, ref to)) return;
                Handles.color = color;
                if (dotted) Handles.DrawDottedLine(start + delta * from, start + delta * to, 4);
                else Handles.DrawAAPolyLine(2, start + delta * from, start + delta * to);
            }

            foreach (var edge in section.Surface)
                Draw(edge.Start, edge.End, green);
            foreach (var edge in section.Surface)
            {
                var projected = Vector3.ProjectOnPlane(edge.FaceNormal, normal);
                // Intersect the parallel face at the requested signed
                // distance with this plane. Preserve the finite face ends.
                if (projected.sqrMagnitude < .000001f) continue;
                var shift = projected * (reading.RequestedMm * .001f / projected.sqrMagnitude);
                Draw(edge.Start + shift, edge.End + shift, blue, true);
            }
            foreach (var edge in section.Cord)
                Draw(edge.Start, edge.End, reading.Color);

            void Mark(Vector2 p, Color color)
            {
                var pixel = Plot(p);
                EditorGUI.DrawRect(new Rect(pixel.x - 2, pixel.y - 2, 4, 4), color);
            }

            Mark(outside, reading.Color);
            if (inPlane)
            {
                Mark(witness, green);
                var minimum = reading.SurfacePoint + outward * (reading.RequestedMm * .001f);
                var across = Vector3.Cross(normal, up) / (scale * 1000);
                Draw(minimum - across * 8, minimum + across * 8, blue, true);
            }
            else
                GUI.Label(new Rect(4, 116, bounds.width - 8, 18), "Closest surface point is outside this cut.",
                    EditorStyles.miniLabel);

            void Key(float x, string label, Color color)
            {
                var style = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = color } };
                GUI.Label(new Rect(x, 134, 100, 18), label, style);
            }
            Key(4, "Cord outside", reading.Color);
            Key(bounds.width * .34f, "Surface", green);
            Key(bounds.width * .66f, "Minimum", blue);
        }

        static bool Clip(float start, float delta, float low, float high, ref float from, ref float to)
        {
            if (delta == 0) return start >= low && start <= high;
            float a = (low - start) / delta, b = (high - start) / delta;
            from = Mathf.Max(from, Mathf.Min(a, b));
            to = Mathf.Min(to, Mathf.Max(a, b));
            return from <= to;
        }
    }
}
