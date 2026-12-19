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

        void DrawFitControls()
        {
            var problem = fitter.AutomaticFitProblem;
            if (problem != null) EditorGUILayout.HelpBox(problem, MessageType.Info);
            bool ready = fitter.PathConfirmed && problem == null && hasSurface && placement == Placement.None;
            if (!ready) showAutomaticFit = false;
            using (new EditorGUI.DisabledScope(!ready))
            {
                if (GUILayout.Button(showAutomaticFit ? "Hide automatic fit" : "Preview automatic fit"))
                {
                    showAutomaticFit = !showAutomaticFit;
                    selectedSection = -1;
                    Refresh();
                }
            }
            if (!showAutomaticFit) return;
            EditorGUILayout.HelpBox("White clears the minimum. Amber permits overlap. Red needs more room. " +
                "The original necklace stays in place.", MessageType.Info);
            EditorGUI.BeginChangeCheck();
            float requested = EditorGUILayout.DelayedFloatField("Cord clearance (mm)", fitter.RequestedClearanceMm);
            if (EditorGUI.EndChangeCheck())
            {
                fitter.SetCordClearance(requested);
                Refresh();
            }
            EditorGUILayout.LabelField("Lock Horizontal Position", NecklaceFitter.LockHorizontalPosition ? "On" : "Off");
            if (displayedFit != null) DrawClearanceReview(displayedFit);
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
            var worst = fit.Clearance;
            var style = new GUIStyle(EditorStyles.whiteBoldLabel) { normal = { textColor = worst.Color } };
            Handles.color = worst.Color;
            Handles.Label(worst.OutsidePoint, "Cord  " + worst.Label, style);
            var selected = Inspect(fit, out _);
            Handles.color = selected.Color;
            Handles.DrawWireDisc(selected.OutsidePoint, SceneView.currentDrawingSceneView.camera.transform.forward,
                HandleUtility.GetHandleSize(selected.OutsidePoint) * .05f);
        }

        ClearanceReading Inspect(CordFitPreview fit, out int section)
        {
            if (selectedSection >= 0 && selectedSection < fit.Path.Count)
            {
                section = selectedSection;
                return fit.SectionClearance(section);
            }
            section = fit.NearestSection(fit.Clearance.OutsidePoint);
            return fit.Clearance;
        }

        void DrawClearanceReview(CordFitPreview fit)
        {
            EditorGUILayout.LabelField("Cord  " + fit.Clearance.Label, EditorStyles.wordWrappedLabel);
            var reading = Inspect(fit, out int section);
            EditorGUI.BeginChangeCheck();
            int choice = EditorGUILayout.IntSlider("Inspect section", section + 1, 1, fit.Path.Count);
            if (EditorGUI.EndChangeCheck())
            {
                selectedSection = choice - 1;
                Refresh();
            }
            if (GUILayout.Button("Show minimum")) { selectedSection = -1; Refresh(); }
            EditorGUILayout.LabelField(reading.Label, EditorStyles.wordWrappedLabel);
            var bounds = GUILayoutUtility.GetRect(100, 158, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return;

            // Slice the posed outside through the witness along the measured
            // gap. The two reference lines share the same millimetre scale.
            EditorGUI.DrawRect(bounds, new Color(.1f, .1f, .1f));
            GUI.BeginGroup(bounds);
            var across = reading.OutsidePoint - reading.SurfacePoint;
            var up = across.sqrMagnitude > 0 ? across / across.magnitude * Mathf.Sign(reading.MeasuredMm)
                : reading.SurfaceNormal;
            int count = fit.Path.Count;
            var tangent = fit.Path[(section + 1) % count] - fit.Path[(section + count - 1) % count];
            var right = Vector3.Cross(up, tangent).normalized;
            var normal = Vector3.Cross(right, up);
            float low = Mathf.Min(0, reading.MeasuredMm, reading.RequestedMm);
            float high = Mathf.Max(0, reading.MeasuredMm + 2.5f, reading.RequestedMm);
            float scale = 110 / (high - low);
            float Y(float mm) => 12 + (high - mm) * scale;
            Vector3 Plot(Vector3 point)
            {
                var relative = (point - reading.OutsidePoint) * 1000;
                return new Vector3(bounds.width * .5f + scale * Vector3.Dot(relative, right),
                    Y(reading.MeasuredMm + Vector3.Dot(relative, up)));
            }
            var green = new Color(.35f, 1, .65f);
            var blue = new Color(.35f, .7f, 1);
            EditorGUI.DrawRect(new Rect(0, Y(0) - 1, bounds.width, 2), green);
            for (int x = 0; x < bounds.width; x += 9)
                EditorGUI.DrawRect(new Rect(x, Y(reading.RequestedMm) - 1, 5, 2), blue);
            using var scope = new Handles.DrawingScope(reading.Color, Matrix4x4.identity);
            var plane = new Plane(normal, reading.OutsidePoint);
            for (int i = 0; i < fit.Triangles.Count; i += 3)
            {
                Vector3? start = null;
                for (int j = 0; j < 3; j++)
                {
                    var a = fit.Vertices[fit.Triangles[i + j]];
                    var b = fit.Vertices[fit.Triangles[i + (j + 1) % 3]];
                    float da = plane.GetDistanceToPoint(a), db = plane.GetDistanceToPoint(b);
                    if ((da >= 0) == (db >= 0)) continue;
                    var hit = Plot(Vector3.Lerp(a, b, da / (da - db)));
                    if (start.HasValue) Handles.DrawAAPolyLine(2, start.Value, hit);
                    start = hit;
                }
            }
            EditorGUI.DrawRect(new Rect(bounds.width * .5f - 3, Y(reading.MeasuredMm) - 3, 6, 6), reading.Color);
            void Key(float x, string text, Color color)
            {
                var style = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = color } };
                GUI.Label(new Rect(x, 134, 100, 18), text, style);
            }
            Key(4, "Cord outside", reading.Color);
            Key(bounds.width * .34f, "Surface", green);
            Key(bounds.width * .66f, "Minimum", blue);
            GUI.EndGroup();
        }
    }
}
