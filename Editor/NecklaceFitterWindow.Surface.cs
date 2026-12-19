using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        IReadOnlyList<FittingSurfaceSelection> displayedSurfaceChoices;
        readonly HashSet<GameObject> expandedSurfaces = new();
        GameObject inspectedSurface;
        int inspectedPiece;
        Vector3[] fittingSurfaceLines = {};

        NecklaceFitter SurfaceWorkflow => proposedSurfaces ? proposedSurfaces : fitter;

        public void ReplaceFittingSurface(int index, GameObject replacement)
        {
            SurfaceWorkflow.ReplaceFittingSurface(index, replacement);
            Refresh();
        }

        public void SetSurfacePieceIncluded(int surfaceIndex, int pieceIndex, bool included)
        {
            SurfaceWorkflow.SetSurfacePieceIncluded(surfaceIndex, pieceIndex, included);
            Refresh();
        }

        public void AddSelectedFittingSurfaces()
        {
            foreach (var selected in Selection.gameObjects)
                SurfaceWorkflow.AddFittingSurface(selected);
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
                var surface = SurfaceWorkflow.CaptureFittingSurface();
                displayedSurfaceChoices = surface.Selections;
                hasSurface = surface.HasUsableSurface;
                displayedFit = showAutomaticFit && !proposedSurfaces ? fitter.PreviewEditedFit(fitter.PreviewAutomaticFit(surface)) : null;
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
                    ReplaceFittingSurface(i, replacement);
                if (GUILayout.Button("Remove", GUILayout.ExpandWidth(false)))
                {
                    SurfaceWorkflow.RemoveFittingSurface(i);
                    Refresh();
                }
                EditorGUILayout.EndHorizontal();
                if (selection.Problem != null)
                    EditorGUILayout.HelpBox(selection.Problem, MessageType.Warning);
                for (int j = 0; j < selection.Unresolved.Count; j++)
                    DrawUnresolvedPiece(selection, i, j);
                if (selection.Pieces.Count != 0) DrawSurfacePieces(selection, i);
            }
        }

        void DrawUnresolvedPiece(FittingSurfaceSelection selection, int index, int issue)
        {
            EditorGUILayout.HelpBox(selection.Unresolved[issue] + " Repair or remove this choice before fitting.",
                MessageType.Error);
            using var row = new EditorGUILayout.HorizontalScope();
            var available = Enumerable.Range(0, selection.Pieces.Count)
                .Where(j => selection.Pieces[j].CanRepair).ToArray();
            if (available.Length > 0)
            {
                var labels = available.Select(j => $"Piece {j + 1}").Prepend("Repair with…").ToArray();
                int selected = EditorGUILayout.Popup(0, labels);
                if (selected > 0)
                {
                    SurfaceWorkflow.RepairSurfacePiece(index, issue, available[selected - 1]);
                    Refresh();
                }
            }
            if (GUILayout.Button("Remove choice", GUILayout.ExpandWidth(false)))
            {
                SurfaceWorkflow.RemoveUnresolvedSurfacePiece(index, issue);
                Refresh();
            }
        }

        void DrawSurfacePieces(FittingSurfaceSelection selection, int index)
        {
            int included = selection.Pieces.Count(piece => piece.Included);
            bool open = EditorGUILayout.Foldout(expandedSurfaces.Contains(selection.Source),
                $"Pieces included ({included}/{selection.Pieces.Count})", true);
            if (!open)
            {
                if (expandedSurfaces.Remove(selection.Source) && inspectedSurface == selection.Source)
                {
                    inspectedSurface = null;
                    Refresh();
                }
                return;
            }
            expandedSurfaces.Add(selection.Source);
            using (new EditorGUI.DisabledScope(selection.Unresolved.Count > 0))
                if (GUILayout.Button("Include whole mesh"))
                {
                    SurfaceWorkflow.IncludeWholeSurface(index);
                    Refresh();
                }
            for (int j = 0; j < selection.Pieces.Count; j++)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                var piece = selection.Pieces[j];
                using var disabled = new EditorGUI.DisabledScope(!piece.Usable);
                string label = $"Piece {j + 1}" + (piece.Usable ? "" : " (unusable)");
                bool include = EditorGUILayout.ToggleLeft(label, piece.Included);
                if (include != piece.Included) SetSurfacePieceIncluded(index, j, include);
                using (new EditorGUI.DisabledScope(selection.Unresolved.Count > 0))
                    if (GUILayout.Button("Only", GUILayout.Width(55)))
                    {
                        SurfaceWorkflow.UseOnlySurfacePiece(index, j);
                        Refresh();
                    }
                bool inspecting = inspectedSurface == selection.Source && inspectedPiece == j;
                if (GUILayout.Toggle(inspecting, "Locate", "Button", GUILayout.Width(60)) != inspecting)
                {
                    inspectedSurface = inspecting ? null : selection.Source;
                    inspectedPiece = j;
                    Refresh();
                }
            }
        }

        void DrawFittingSurface(FittingSurfacePreview preview, Matrix4x4? placement = null)
        {
            var triangles = preview.Triangles;
            if (inspectedSurface)
                foreach (var selected in preview.Selections)
                {
                    if (selected.Source != inspectedSurface || inspectedPiece >= selected.Pieces.Count) continue;
                    var piece = selected.Pieces[inspectedPiece];
                    if (!piece.Usable) continue;
                    var bounds = piece.Bounds;
                    using var locating = new Handles.DrawingScope(Color.yellow, placement ?? Matrix4x4.identity);
                    Handles.DrawWireCube(bounds.center, bounds.size);
                    Handles.Label(bounds.center, $"{selected.Label} · Piece {inspectedPiece + 1}" +
                        (piece.Included ? "" : " (excluded)"));
                }
            if (fittingSurfaceLines.Length != triangles.Count * 6)
                fittingSurfaceLines = new Vector3[triangles.Count * 6];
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
                using var drawing = new Handles.DrawingScope(new Color(.35f, 1f, .65f, .4f), placement ?? Matrix4x4.identity);
                if (fittingSurfaceLines.Length > 0) Handles.DrawLines(fittingSurfaceLines);
            }
            finally
            {
                Handles.zTest = previousDepthTest;
            }
        }
    }
}
