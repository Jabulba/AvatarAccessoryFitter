using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        public ClearanceReading? VisiblePendantClearance =>
            showAutomaticFit ? fitter.PreviewEditedFit()?.Pendant?.Clearance : null;

        public void CommitPendantClearance(float? millimeters)
        {
            fitter.SetPendantClearance(millimeters);
            Refresh();
        }

        public ClearanceReading? VisibleClaspClearance =>
            showAutomaticFit ? fitter.PreviewEditedFit()?.Clasp?.Clearance : null;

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

        void DrawClaspFit(CordFitPreview fit)
        {
            DrawRigidPart("Clasp", fit.Clasp);
            if (fit.Clasp == null && !fit.OpenCord) return;
            using var path = new Handles.DrawingScope(Color.yellow);
            DrawCordPath(fit.Path, fit.OpenCord);
        }

        static void DrawFaces(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, IReadOnlyList<ClearanceReading> readings)
        {
            for (int face = 0; face < readings.Count; face++)
            {
                Handles.color = readings[face].Color;
                for (int j = 0; j < 3; j++)
                    Handles.DrawLine(vertices[triangles[3 * face + j]], vertices[triangles[3 * face + (j + 1) % 3]]);
            }
        }

        static void DrawRigidPart(string label, RigidFitPreview part)
        {
            if (part == null) return;
            using var draw = new Handles.DrawingScope(Color.white);
            DrawFaces(part.Vertices, part.Triangles, part.FaceClearances);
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
