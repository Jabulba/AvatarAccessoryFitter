using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        string PieceLabel(NecklacePiece piece, int index) =>
            (index == fitter.SelectedPiece ? "▶ " : "") + (piece.Problem != null ? "! " : "") +
            $"{index + 1}  {piece.Role}  ·  {piece.Renderer.name}";

        void DrawPieceControls()
        {
            var pieces = fitter.Pieces;
            if (pieces.Count == 0) return;
            EditorGUILayout.LabelField("Which pieces bend?", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Only Cord bends. Select a piece here or in the Scene view.", EditorStyles.wordWrappedMiniLabel);
            for (int i = 0; i < pieces.Count; i++)
            {
                Color previous = GUI.backgroundColor;
                GUI.backgroundColor = pieces[i].Color;
                if (GUILayout.Button(PieceLabel(pieces[i], i)))
                {
                    fitter.SelectPiece(i);
                    Refresh();
                }
                GUI.backgroundColor = previous;
            }
            for (int i = fitter.MissingRoles.Count - 1; i >= 0; i--)
            {
                var missing = fitter.MissingRoles[i];
                using var row = new EditorGUILayout.HorizontalScope();
                if (GUILayout.Button("Use selected piece as " + missing))
                {
                    fitter.AssignRole(missing);
                    fitter.RemoveMissingRole(missing);
                    Refresh();
                }
                if (GUILayout.Button("Remove missing " + missing))
                {
                    fitter.RemoveMissingRole(missing);
                    Refresh();
                }
            }
            var selected = pieces[fitter.SelectedPiece];
            var role = (PieceRole)EditorGUILayout.EnumPopup("Selected role", selected.Role);
            if (role != selected.Role)
            {
                fitter.AssignRole(role);
                Refresh();
            }
            EditorGUILayout.Space();
        }

        void DrawPieces()
        {
            Event e = Event.current;
            var pieces = fitter.Pieces;
            if (e.type == EventType.Repaint)
                for (int i = 0; i < pieces.Count; i++)
                    DrawWire(pieces[i], i == fitter.SelectedPiece);

            if (placement != Placement.None || e.alt) return;
            Handles.BeginGUI();
            var labels = new List<Rect>();
            for (int i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                var text = new GUIContent(PieceLabel(piece, i));
                var center = piece.Bounds.center + Vector3.right * piece.Bounds.extents.x;
                var point = HandleUtility.WorldToGUIPointWithDepth(piece.Renderer.transform.TransformPoint(center));
                if (point.z < 0) continue;
                var rect = new Rect(new Vector2(point.x + 10, point.y - 24), GUI.skin.button.CalcSize(text));
                while (labels.Exists(r => r.Overlaps(rect))) rect.y += rect.height + 2;
                labels.Add(rect);
                Color previous = GUI.backgroundColor;
                GUI.backgroundColor = piece.Problem == null ? piece.Color : Color.red;
                if (GUI.Button(rect, text))
                {
                    fitter.SelectPiece(i);
                    Refresh();
                }
                GUI.backgroundColor = previous;
            }
            Handles.EndGUI();

            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type != EventType.Layout && e.type != EventType.MouseDown) return;
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (e.type == EventType.Layout)
            {
                if (fitter.PickPiece(ray) >= 0) HandleUtility.AddControl(id, 0);
            }
            else if (e.button == 0 && HandleUtility.nearestControl == id && fitter.SelectPiece(ray))
            {
                e.Use();
                Refresh();
            }
        }

        static void DrawWire(NecklacePiece piece, bool selected)
        {
            var indices = piece.Triangles;
            var lines = new Vector3[indices.Count * 2];
            for (int i = 0; i < indices.Count; i++)
            {
                lines[i * 2] = piece.Vertices[indices[i]];
                lines[i * 2 + 1] = piece.Vertices[indices[i % 3 == 2 ? i - 2 : i + 1]];
            }
            Color color = piece.Problem == null ? piece.Color : Color.red;
            color.a = selected ? 1f : .42f;
            using var drawing = new Handles.DrawingScope(color, piece.Renderer.transform.localToWorldMatrix);
            Handles.DrawLines(lines);
        }
    }
}
