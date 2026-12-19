using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        bool showAutomaticFit;
        bool hasSurface;
        Vector3[] cordLines = {};

        void DrawFitControls()
        {
            bool ready = fitter.PathConfirmed && hasSurface && placement == Placement.None;
            if (!ready) showAutomaticFit = false;
            using (new EditorGUI.DisabledScope(!ready))
            {
                if (GUILayout.Button(showAutomaticFit ? "Hide automatic fit" : "Preview automatic fit"))
                {
                    showAutomaticFit = !showAutomaticFit;
                    Refresh();
                }
            }
            if (!showAutomaticFit) return;
            EditorGUILayout.HelpBox("Orange shows the fitted cord. Inspect the front, back and both sides. " +
                "The original necklace stays in place.", MessageType.Info);
            EditorGUILayout.LabelField("Requested clearance", "+1 mm");
            EditorGUILayout.LabelField("Lock Horizontal Position", "On");
        }

        void DrawAutomaticFit(FittingSurfacePreview surface)
        {
            var fit = fitter.PreviewAutomaticFit(surface);
            if (fit == null) return;
            // Draw the actual outside, including the section edges. This
            // overlay never creates or changes scene geometry.
            if (cordLines.Length != fit.Triangles.Count * 2)
                cordLines = new Vector3[fit.Triangles.Count * 2];
            for (int i = 0; i < fit.Triangles.Count; i++)
            {
                int next = i % 3 == 2 ? i - 2 : i + 1;
                cordLines[2 * i] = fit.Vertices[fit.Triangles[i]];
                cordLines[2 * i + 1] = fit.Vertices[fit.Triangles[next]];
            }
            var previous = Handles.zTest;
            try
            {
                Handles.zTest = CompareFunction.Always;
                using var draw = new Handles.DrawingScope(new Color(1, .52f, .06f), Matrix4x4.identity);
                Handles.DrawLines(cordLines);
                Handles.Label(fit.Path[0], "Automatic fit");
            }
            finally
            {
                Handles.zTest = previous;
            }
        }
    }
}
