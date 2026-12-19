using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        IReadOnlyList<FittingSurfaceSelection> displayedSurfaceChoices;
        Vector3[] fittingSurfaceLines = {};

        public void AddSelectedFittingSurfaces()
        {
            foreach (var selected in Selection.gameObjects)
                fitter.AddFittingSurface(selected);
            Refresh();
        }

        void DrawFittingSurfaceControls()
        {
            EditorGUILayout.LabelField("Fitting surface", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Pose the avatar in the Scene view or preview a clip in the Animation window. " +
                "The fitting surface follows the current pose.", MessageType.Info);
            if (GUILayout.Button("Add selected surface meshes")) AddSelectedFittingSurfaces();

            if (Event.current.type == EventType.Layout || displayedSurfaceChoices == null)
            {
                var surface = fitter.CaptureFittingSurface();
                displayedSurfaceChoices = surface.Selections;
                hasSurface = surface.HasUsableSurface;
            }
            if (displayedSurfaceChoices.Count == 0)
                EditorGUILayout.HelpBox("Select the fitting mesh in the Scene view or Hierarchy and add it.",
                    MessageType.Warning);
            for (int i = 0; i < displayedSurfaceChoices.Count; i++)
            {
                var selection = displayedSurfaceChoices[i];
                EditorGUILayout.BeginHorizontal();
                string label = selection.Hidden ? selection.Label + " (hidden)" : selection.Label;
                var replacement = (GameObject)EditorGUILayout.ObjectField(label,
                    selection.Source, typeof(GameObject), true);
                if (replacement && replacement != selection.Source)
                {
                    fitter.ReplaceFittingSurface(i, replacement);
                    Refresh();
                }
                if (GUILayout.Button("Remove", GUILayout.ExpandWidth(false)))
                {
                    fitter.RemoveFittingSurface(i);
                    Refresh();
                }
                EditorGUILayout.EndHorizontal();
                if (selection.Problem != null)
                    EditorGUILayout.HelpBox(selection.Problem, MessageType.Warning);
            }
        }

        void DrawFittingSurface()
        {
            var preview = fitter.CaptureFittingSurface();
            var triangles = preview.Triangles;
            if (fittingSurfaceLines.Length != triangles.Count * 6)
                fittingSurfaceLines = new Vector3[triangles.Count * 6];
            if (triangles.Count == 0) return;

            for (int i = 0; i < triangles.Count; i++)
            {
                var triangle = triangles[i];
                int index = i * 6;
                fittingSurfaceLines[index] = triangle.A;
                fittingSurfaceLines[index + 1] = triangle.B;
                fittingSurfaceLines[index + 2] = triangle.B;
                fittingSurfaceLines[index + 3] = triangle.C;
                fittingSurfaceLines[index + 4] = triangle.C;
                fittingSurfaceLines[index + 5] = triangle.A;
            }
            var previousDepthTest = Handles.zTest;
            Handles.zTest = CompareFunction.Always;
            try
            {
                using var drawing = new Handles.DrawingScope(new Color(.35f, 1f, .65f, .4f), Matrix4x4.identity);
                Handles.DrawLines(fittingSurfaceLines);
                if (showAutomaticFit) DrawAutomaticFit(preview);
            }
            finally
            {
                Handles.zTest = previousDepthTest;
            }
        }
    }
}
