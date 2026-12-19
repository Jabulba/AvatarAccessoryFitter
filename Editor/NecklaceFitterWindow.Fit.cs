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

        public void SetAutomaticFitVisible(bool visible)
        {
            displayedFit = visible && placement == Placement.None ? fitter.PreviewAutomaticFit() : null;
            showAutomaticFit = displayedFit != null;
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
                var fit = showAutomaticFit ? fitter.PreviewAutomaticFit() : null;
                return fit == null ? null : Inspect(fit).Reading;
            }
        }

        /// <summary>World-space segments shown in green in the current magnified cut.</summary>
        public IEnumerable<(Vector3 Start, Vector3 End)> VisibleSurfaceCut
        {
            get
            {
                var fit = showAutomaticFit ? fitter.PreviewAutomaticFit() : null;
                if (fit == null) yield break;
                foreach (var edge in Inspect(fit).Surface) yield return (edge.Start, edge.End);
            }
        }

        void DrawFitControls()
        {
            var problem = fitter.AutomaticFitProblem;
            if (problem != null) EditorGUILayout.HelpBox(problem, MessageType.Info);
            bool ready = fitter.PathConfirmed && problem == null && hasSurface && placement == Placement.None;
            if (!ready) showAutomaticFit = false;
            using (new EditorGUI.DisabledScope(!ready))
            {
                if (GUILayout.Button(showAutomaticFit ? "Hide automatic fit" : "Preview automatic fit"))
                    SetAutomaticFitVisible(!showAutomaticFit);
            }
            if (!showAutomaticFit) return;
            EditorGUILayout.HelpBox("White clears the minimum. Amber permits overlap. Red needs more room. " +
                "The original necklace stays in place.", MessageType.Info);
            EditorGUI.BeginChangeCheck();
            float requested = EditorGUILayout.DelayedFloatField("Cord clearance (mm)", fitter.RequestedClearanceMm);
            if (EditorGUI.EndChangeCheck()) CommitCordClearance(requested);
            DrawFrontControls();
            EditorGUILayout.LabelField("Lock Horizontal Position", NecklaceFitter.LockHorizontalPosition ? "On" : "Off");
            if (displayedFit != null)
            {
                DrawClaspControls(displayedFit);
                DrawClearanceReview(displayedFit);
            }
        }

        void DrawFrontControls()
        {
            EditorGUI.BeginChangeCheck();
            float drop = EditorGUILayout.DelayedFloatField(
                new GUIContent("Front drop (mm)", "Positive lowers the front from its original height."), fitter.FrontDropMm);
            if (EditorGUI.EndChangeCheck())
            {
                fitter.SetFrontDrop(drop);
                Refresh();
            }
            var pendant = displayedFit?.Pendant;
            if (pendant == null) return;
            EditorGUI.BeginChangeCheck();
            bool custom = EditorGUILayout.Toggle("Override pendant clearance", fitter.OverridePendantClearance);
            using (new EditorGUI.DisabledScope(!custom))
            {
                float request = EditorGUILayout.DelayedFloatField("Pendant clearance (mm)", fitter.RequestedPendantClearanceMm);
                if (EditorGUI.EndChangeCheck())
                {
                    fitter.SetPendantClearance(custom ? request : null);
                    Refresh();
                }
            }
            EditorGUILayout.LabelField("Pendant  " + pendant.Clearance.Label, EditorStyles.wordWrappedLabel);
        }

        void DrawAutomaticFit(FittingSurfacePreview surface)
        {
            var fit = fitter.PreviewAutomaticFit(surface);
            if (fit == null) return;
            using var draw = new Handles.DrawingScope(Color.white, Matrix4x4.identity);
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
            DrawRigidPart("Pendant", fit.Pendant);
            if (fit.Pendant != null && fit.Pendant.Renderer.name == "Swing")
            {
                var pivot = fit.Pendant.RendererToWorld.MultiplyPoint3x4(Vector3.zero);
                Handles.color = new Color(.84f, .47f, 1);
                Handles.DrawWireDisc(pivot, SceneView.currentDrawingSceneView.camera.transform.forward,
                    HandleUtility.GetHandleSize(pivot) * .04f);
            }
            DrawClaspFit(fit);
            var section = Inspect(fit);
            if (section.Reading is not ClearanceReading reading) return;
            Handles.color = reading.Color;
            if (selectedSection == section.Index)
                foreach (var edge in section.Cord) Handles.DrawAAPolyLine(3, edge.Start, edge.End);
            string label = selectedSection == section.Index ? $"Cord section {section.Index + 1}" : "Cord";
            Handles.Label(reading.OutsidePoint, label + "  " + reading.Label,
                new GUIStyle(EditorStyles.whiteBoldLabel) { normal = { textColor = reading.Color } });
            Handles.DrawWireDisc(reading.OutsidePoint, SceneView.currentDrawingSceneView.camera.transform.forward,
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
            if (EditorGUI.EndChangeCheck()) SelectAutomaticFitSection(choice - 1);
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
