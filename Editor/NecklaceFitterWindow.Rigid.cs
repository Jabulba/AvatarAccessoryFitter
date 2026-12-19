using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        internal static void DrawRigidPart(string label, RigidFitPreview part)
        {
            if (part == null) return;
            using var draw = new Handles.DrawingScope(Color.white, Matrix4x4.identity);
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
