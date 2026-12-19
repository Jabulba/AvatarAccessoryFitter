using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        public ClearanceReading? VisiblePendantClearance =>
            showAutomaticFit ? fitter.PreviewAutomaticFit()?.Pendant?.Clearance : null;

        public void CommitPendantClearance(float? millimeters)
        {
            fitter.SetPendantClearance(millimeters);
            Refresh();
        }

        public ClearanceReading? VisibleClaspClearance =>
            showAutomaticFit ? fitter.PreviewAutomaticFit()?.Clasp?.Clearance : null;

        public void CommitClaspClearance(float? millimeters)
        {
            fitter.SetClaspClearance(millimeters);
            Refresh();
        }

        void DrawRigidControls(string part, RigidFitPreview fit, bool useOverride, float requested,
            System.Action<float?> commit)
        {
            if (fit == null) return;
            bool custom = EditorGUILayout.ToggleLeft($"Override {part.ToLowerInvariant()} clearance", useOverride);
            if (custom != useOverride) commit(custom ? requested : null);
            if (custom)
            {
                EditorGUI.BeginChangeCheck();
                float mm = EditorGUILayout.DelayedFloatField($"{part} clearance (mm)", requested);
                if (EditorGUI.EndChangeCheck()) commit(mm);
            }
            EditorGUILayout.LabelField(part + "  " + fit.Clearance.Label, EditorStyles.wordWrappedLabel);
        }

        internal void DrawClaspFit(CordFitPreview fit)
        {
            DrawRigidPart("Clasp", fit.Clasp);
            if (fit.Clasp == null && !fit.OpenCord) return;
            var preview = FittedScenePath(fit);
            using var path = new Handles.DrawingScope(Color.yellow);
            foreach (var segment in preview.Segments)
                Handles.DrawLine(segment.start, segment.end);
            foreach (var end in preview.Endpoints)
                Handles.DotHandleCap(0, end, Quaternion.identity, HandleUtility.GetHandleSize(end) * .035f, EventType.Repaint);
        }

        internal static void DrawRigidPart(string label, RigidFitPreview part)
        {
            if (part == null) return;
            using var draw = new Handles.DrawingScope(Color.white);
            for (int face = 0; face < part.FaceClearances.Count; face++)
            {
                Handles.color = part.FaceClearances[face].Color;
                for (int j = 0; j < 3; j++)
                {
                    var a = part.Vertices[part.Triangles[3 * face + j]];
                    var b = part.Vertices[part.Triangles[3 * face + (j + 1) % 3]];
                    Handles.DrawLine(a, b);
                }
            }
            var reading = part.Clearance;
            Handles.color = reading.Color;
            Handles.DrawLine(reading.OutsidePoint, reading.SurfacePoint);
            var up = SceneView.currentDrawingSceneView.camera.transform.up;
            var position = reading.OutsidePoint + up * (HandleUtility.GetHandleSize(reading.OutsidePoint) * .28f);
            Handles.DrawLine(position, reading.OutsidePoint);
            Handles.Label(position, label + "  " + reading.Label,
                new GUIStyle(EditorStyles.whiteBoldLabel) { normal = { textColor = reading.Color } });
        }
    }
}
