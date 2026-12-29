using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        [SerializeField] bool showMeasurements, hideCovering;
        readonly System.Collections.Generic.List<Renderer> hiddenCovering = new();
        bool showOriginal;
        NecklaceFitter.SolidPreview solid;
        CordFitPreview solidFit;
        BodyFollow solidFollow;
        PressedFur solidFur;
        bool solidHides;
        NecklaceFitter applied;
        CordFitPreview appliedFit;
        PressedFur appliedFur;

        /// <summary>Compare the draft with the applied fit, or the original necklace on a first fit.
        /// Returns the preview being drawn, or null when the necklace itself is visible.</summary>
        public CordFitPreview ShowOriginal(bool show)
        {
            showOriginal = show;
            Sync();
            UpdateSolidPreview();
            Repaint();
            SceneView.RepaintAll();
            return solid == null ? null : solidFit;
        }

        // A planned fit only moved the necklace in the scene. Read its saved choices without touching the draft.
        void ReadAppliedFit()
        {
            if (!showOriginal || shown != FitStep.Adjust || !fitter.FitsOnUpload)
            {
                ForgetAppliedFit();
                return;
            }
            if (!applied)
            {
                applied = CreateInstance<NecklaceFitter>();
                applied.hideFlags = HideFlags.HideAndDontSave;
            }
            applied.SelectNecklace(fitter.Necklace);
            appliedFit = applied.PathConfirmed ? applied.PreviewEditedFit() : null;
            appliedFur = appliedFit != null && applied.PressesFur ? applied.ReviewFur(appliedFit).Fur : null;
        }

        void ForgetAppliedFit()
        {
            if (!applied) return;
            Undo.ClearUndo(applied);
            DestroyImmediate(applied);
            appliedFit = null;
            appliedFur = null;
        }

        // Comparing two fits or explaining a measurement needs the technical overlay.
        bool ShowsMeasurements => showMeasurements || fitComparisonVisible;

        void UpdateSolidPreview()
        {
            // Only while adjusting. The later steps show the necklace as it will really look.
            bool hide = showAutomaticFit && hideCovering && !Playing && shown == FitStep.Adjust;
            CordFitPreview wanted = null;
            if (showAutomaticFit && !showOriginal && !Playing && !PlaysSwing && (PlaysFollow || Moving != null || !ShowsBakedResult || fitter.FitsOnUpload))
                wanted = Moving ?? displayedFit;
            else if (shown == FitStep.Choose && !Playing) wanted = triedOn;
            else if (showOriginal && !Playing && !PlaysSwing) wanted = appliedFit;
            var follow = wanted != null && playing?.Rest == wanted ? playing : null;
            bool comparing = wanted != null && wanted == appliedFit;
            var fur = comparing ? appliedFur : wanted != null && wanted == furFit ? PressedNow : null;
            // The copies belong to the scene that was open and can vanish with it. Hidden fur has no copy.
            bool keep = wanted == solidFit && follow == solidFollow && fur == solidFur && (fur == null || hide == solidHides) && (solid == null || solid.Alive);
            if (!keep) RemoveSolidPreview();
            // The whole body changes, including the parts that the necklace may pass through.
            UpdateTrimmed(hide && !clipping && follow == null, fur);
            UpdateCovering(hide);
            if (keep) return;
            solidFit = wanted;
            solidFollow = follow;
            solidFur = fur;
            solidHides = hide;
            if (wanted == null) return;
            try { solid = new NecklaceFitter.SolidPreview(comparing ? applied : fitter, wanted, follow, fur); }
            // The bake review explains a fit that cannot become a mesh. Keep the window usable.
            catch (InvalidOperationException) { solid = null; }
        }

        void UpdateCovering(bool hide)
        {
            var wanted = hide ? Covering().Select(source => source.GetComponent<Renderer>()).Where(covering => covering).ToArray()
                : Array.Empty<Renderer>();
            foreach (var covering in hiddenCovering)
                // A mesh the necklace has just been rested on may already be drawn by a trimmed copy.
                if (covering && !wanted.Contains(covering) && !trimmed.Any(mesh => mesh.Source == covering)) covering.forceRenderingOff = false;
            foreach (var covering in wanted) covering.forceRenderingOff = true;
            hiddenCovering.Clear();
            hiddenCovering.AddRange(wanted);
        }

        void RestoreScene()
        {
            StopFollow();
            StopSwing();
            StopClipping();
            UpdateCovering(false);
            UpdateTrimmed(false);
            RemoveSolidPreview();
            ForgetAppliedFit();
        }

        void RemoveSolidPreview()
        {
            solid?.Dispose();
            solid = null;
            solidFit = null;
            solidFollow = null;
            solidFur = null;
        }

        void OnBecameInvisible() => RestoreScene();

        void OnBecameVisible() => Refresh();

        void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) RestoreScene();
            Refresh();
        }

        void DrawFit()
        {
            var fit = Moving ?? displayedFit;
            // The handles mark the fit at rest.
            if (fit == null || showOriginal || PlaysFollow) return;
            using var draw = new Handles.DrawingScope(Color.white, Matrix4x4.identity);
            if (Event.current.type == EventType.Repaint && !Dragging && Moving == null) DrawProblems(fit);
            if (!clipping && shown == FitStep.Adjust) DrawGrips(fit);
        }

        // Mark only what needs attention.
        void DrawProblems(CordFitPreview fit)
        {
            var camera = SceneView.currentDrawingSceneView.camera.transform;
            Tint(fit);
            if (status != null)
                foreach (var issue in status.FailedChecks)
                {
                    if (issue.Reading is not ClearanceReading reading) continue;
                    Handles.color = IssueColor;
                    Callout(reading.OutsidePoint, $"!  {Math.Max(reading.ShortfallMm, .01):0.0#} mm too close");
                }
            foreach (var finding in fit.PathFindings)
            {
                if (!finding.IsFailure && finding.Section != selectedSection) continue;
                var point = fit.Path[finding.Section];
                Handles.color = finding.IsFailure ? IssueColor : new Color(1, .71f, .12f);
                Handles.DrawWireDisc(point, camera.forward, HandleUtility.GetHandleSize(point) * .1f, 3);
                Callout(point, finding.IsFailure ? "!  Cord folds here" : "Sharp bend");
            }

            if (shown == FitStep.Adjust)
                foreach (var (source, point) in inTheWay)
                    if (source)
                    {
                        Handles.color = new Color(1, .84f, .54f);
                        Callout(point, "Goes through " + source.name, .8f);
                    }

            void Callout(Vector3 point, string text, float away = .35f)
            {
                var label = point + (camera.up + camera.right) * (HandleUtility.GetHandleSize(point) * away);
                Handles.DrawAAPolyLine(2, point, label);
                SceneLabel(label, text, Handles.color);
            }
        }

        Mesh problemShape;
        CordFitPreview problemFit;
        BakeReview problemReview;

        // There can be hundreds of triangles. Keep them as one shape, because the camera redraws them all the time.
        void Tint(CordFitPreview fit)
        {
            if (problemFit != fit || problemReview != status)
            {
                (problemFit, problemReview) = (fit, status);
                var points = new List<Vector3>();
                foreach (var issue in status?.FailedChecks ?? Array.Empty<FailedFitCheck>())
                {
                    if (issue.Check != "clearance") continue;
                    foreach (var (vertices, triangles, faces) in fitter.GapsOf(fit, issue.Part, ChecksPressed)) Add(vertices, triangles, faces);
                }
                Shape(ref problemShape, points);

                void Add(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, IReadOnlyList<ClearanceReading> faces)
                {
                    for (int i = 0; i < faces.Count; i++)
                        if (!faces[i].Passes)
                            for (int corner = 0; corner < 3; corner++) points.Add(vertices[triangles[3 * i + corner]]);
                }
            }
            Paint(problemShape, new Color(IssueColor.r, IssueColor.g, IssueColor.b, .65f), true);
        }

        void DrawGrips(CordFitPreview fit)
        {
            Grip("Height", "Higher or lower", fit.Front, Vector3.up, -LiveFrontValue(FrontHandle.Drop), draggingFront == FrontHandle.Drop,
                () => BeginFrontDrag(FrontHandle.Drop), mm => UpdateFrontDrag(-mm), EndFrontDrag);
            if (fit.WidthHandle is Vector3 side)
                Grip("Width", "Wider or narrower", side, fit.Right, LiveFrontValue(FrontHandle.Width), draggingFront == FrontHandle.Width,
                    () => BeginFrontDrag(FrontHandle.Width), UpdateFrontDrag, EndFrontDrag);
            foreach (var shoulder in new[] { CordLandmark.LeftShoulder, CordLandmark.RightShoulder })
                Grip(ObjectNames.NicifyVariableName(shoulder.ToString()), "Lift this shoulder", fit.Path[fit.LandmarkSection(shoulder)], Vector3.up,
                    fitter.ShoulderLiftMm(shoulder), draggingShoulder == shoulder,
                    () => BeginShoulderDrag(shoulder), UpdateShoulderDrag, EndShoulderDrag);
        }

        // Dots that were dragged once explain themselves only when pointed at.
        [SerializeField] List<string> knownGrips = new();

        Vector3 gripOrigin;
        int hoveredGrip;

        void Grip(string label, string hint, Vector3 point, Vector3 axis, float valueMm, bool dragging, Action begin, Action<float> update, Action end)
        {
            int id = GUIUtility.GetControlID(label.GetHashCode(), FocusType.Passive);
            bool hot = GUIUtility.hotControl == id;
            bool hover = GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id;
            float size = HandleUtility.GetHandleSize(point);
            using var draw = new Handles.DrawingScope(hot || hover ? Color.white : new Color(.2f, .93f, .88f));
            EditorGUI.BeginChangeCheck();
            var moved = Handles.Slider(id, point, axis, size * .055f, Dot, 0);
            bool changed = EditorGUI.EndChangeCheck();
            if (!hot && GUIUtility.hotControl == id)
            {
                gripOrigin = point;
                if (!knownGrips.Contains(hint)) knownGrips.Add(hint);
                begin();
            }
            if (changed && dragging) update(Vector3.Dot(moved - gripOrigin, axis) * 1000);
            if (hot && GUIUtility.hotControl != id && dragging)
            {
                end();
                Refresh();
            }
            if (Event.current.type == EventType.MouseMove && hover != (hoveredGrip == id))
            {
                hoveredGrip = hover ? id : 0;
                HandleUtility.Repaint();
            }
            if (Event.current.type != EventType.Repaint) return;
            var camera = SceneView.currentDrawingSceneView.camera.transform;
            var beside = point + (camera.up + camera.right) * (size * .12f);
            if (hot || hover)
            {
                Handles.DrawLine(point - axis * size * .3f, point + axis * size * .3f, 2);
                SceneLabel(beside, $"{(hot ? label : hint)}  {valueMm:+0.#;-0.#;0} mm", Color.white);
            }
            else if (!Dragging && GUIUtility.hotControl == 0 && !knownGrips.Contains(hint) && label != "Right Shoulder") SceneLabel(beside, hint, Color.white);
        }

        static void Dot(int id, Vector3 position, Quaternion rotation, float size, EventType type)
        {
            if (type is EventType.Layout or EventType.MouseMove)
            {
                HandleUtility.AddControl(id, HandleUtility.DistanceToCircle(position, size));
                return;
            }
            if (type != EventType.Repaint) return;
            var facing = SceneView.currentDrawingSceneView.camera.transform.forward;
            var color = Handles.color;
            Handles.color = new Color(0, 0, 0, .7f);
            Handles.DrawSolidDisc(position, facing, size * 1.3f);
            Handles.color = color;
            Handles.DrawSolidDisc(position, facing, size);
        }

        static void SceneLabel(Vector3 position, string text, Color color)
        {
            var content = new GUIContent(text);
            var style = new GUIStyle(EditorStyles.boldLabel) { padding = new RectOffset(5, 5, 2, 2) };
            style.normal.textColor = style.hover.textColor = color;
            var size = style.CalcSize(content);
            var corner = HandleUtility.WorldToGUIPoint(position);
            Handles.BeginGUI();
            var rect = new Rect(corner.x, corner.y - size.y, size.x, size.y);
            EditorGUI.DrawRect(rect, new Color(.1f, .1f, .1f, .85f));
            GUI.Label(rect, content, style);
            Handles.EndGUI();
        }
    }
}
