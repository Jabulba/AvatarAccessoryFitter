using System.Collections.Generic;
using System.Linq;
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

        // The outlines of the measured triangles, kept between redraws.
        readonly Dictionary<IReadOnlyList<ClearanceReading>, Mesh> faceWires = new();
        readonly HashSet<IReadOnlyList<ClearanceReading>> usedWires = new();

        void DrawFaces(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, IReadOnlyList<ClearanceReading> readings)
        {
            usedWires.Add(readings);
            if (!faceWires.TryGetValue(readings, out var wire) || !wire)
            {
                var points = new List<Vector3>(readings.Count * 6);
                var colors = new List<Color>(readings.Count * 6);
                for (int face = 0; face < readings.Count; face++)
                    for (int corner = 0; corner < 6; corner++)
                    {
                        points.Add(vertices[triangles[3 * face + (corner + 1) / 2 % 3]]);
                        colors.Add(readings[face].Color);
                    }
                Shape(ref wire, points, MeshTopology.Lines, colors);
                faceWires[readings] = wire;
            }
            Paint(wire, Color.white, true);
        }

        void ForgetFaceWires()
        {
            foreach (var old in faceWires.Keys.Where(readings => !usedWires.Contains(readings)).ToArray())
            {
                DestroyImmediate(faceWires[old]);
                faceWires.Remove(old);
            }
            usedWires.Clear();
        }

        void DrawRigidPart(string label, RigidFitPreview part)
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
