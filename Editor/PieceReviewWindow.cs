using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        static string PieceLabel(NecklacePiece piece, int index) =>
            (piece.Problem != null ? "! " : "") + $"{index + 1}  {piece.Role}  ·  {piece.Renderer.name}";

        void OutlineIfSelected(int index, Rect rect, Color color)
        {
            if (Event.current.type != EventType.Repaint || !fitter.IsSelected(index)) return;
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0,
                EditorGUIUtility.isProSkin ? color : Color.Lerp(color, Color.black, .55f), 2, 3);
        }

        void DrawPieceControls()
        {
            var pieces = fitter.Pieces;
            if (pieces.Count == 0) return;
            EditorGUILayout.LabelField("Which pieces bend?", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Only Cord bends. Click a piece here or in the Scene view. Hold Ctrl or Shift to choose several.", EditorStyles.wordWrappedMiniLabel);
            for (int i = 0; i < pieces.Count; i++)
            {
                Color previous = GUI.backgroundColor;
                GUI.backgroundColor = pieces[i].Color;
                if (GUILayout.Button(PieceLabel(pieces[i], i)))
                {
                    ChoosePiece(i, Event.current.shift);
                    if (fitter.IsSelected(i)) FramePiece(pieces[i], Event.current.clickCount > 1);
                }
                GUI.backgroundColor = previous;
                OutlineIfSelected(i, GUILayoutUtility.GetLastRect(), pieces[i].Color);
            }
            var roles = fitter.SelectedPieces.Select(piece => piece.Role).ToArray();
            bool several = roles.Length > 1;
            for (int i = fitter.MissingRoles.Count - 1; i >= 0; i--)
            {
                var missing = fitter.MissingRoles[i];
                using var row = new EditorGUILayout.HorizontalScope();
                if (GUILayout.Button((several ? "Use selected pieces as " : "Use selected piece as ") + missing))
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
            bool mixed = roles.Distinct().Count() > 1;
            var current = mixed ? PieceRole.Unknown : roles[0];
            EditorGUI.showMixedValue = mixed;
            var role = (PieceRole)EditorGUILayout.EnumPopup(several ? $"Role of {roles.Length} pieces" : "Selected role", current);
            EditorGUI.showMixedValue = false;
            if (role != current)
            {
                fitter.AssignRole(role);
                Refresh();
            }
            EditorGUILayout.Space();
        }

        // Ctrl adds or removes one piece. Shift does the same in the Scene view and picks a range in the list.
        void ChoosePiece(int index, bool range = false)
        {
            var e = Event.current;
            if (range) fitter.SelectPiecesTo(index);
            else if (EditorGUI.actionKey || e.shift) fitter.TogglePiece(index);
            else fitter.SelectPiece(index);
            Refresh();
        }

        CordFitPreview VisibleFit => showAutomaticFit && !showOriginal ? displayedFit : null;

        // The fitted preview shows a rigid piece away from its place in the scene.
        Matrix4x4 PieceToWorld(NecklacePiece piece)
        {
            var part = piece.Role switch
            {
                PieceRole.Pendant => VisibleFit?.Pendant,
                PieceRole.Clasp => VisibleFit?.Clasp,
                PieceRole.Charm => VisibleFit?.Charms.Where(charm => charm.Source.Pieces.Contains(piece)).SelectMany(charm => charm.Parts).FirstOrDefault(part => part.Renderer == piece.Renderer),
                _ => null
            };
            return part?.RendererToWorld ?? piece.Renderer.transform.localToWorldMatrix;
        }

        void DrawSelectedPieces()
        {
            foreach (var piece in fitter.SelectedPieces)
                if (piece.Role == PieceRole.Cord && VisibleFit is CordFitPreview fit)
                {
                    using var drawing = new Handles.DrawingScope(piece.Color);
                    DrawCordPath(fit.Path, fit.OpenCord);
                }
                else DrawWire(piece, true);
        }

        // Leave the camera alone if the piece is already on screen.
        void FramePiece(NecklacePiece piece, bool always)
        {
            var view = SceneView.lastActiveSceneView;
            if (!view) return;
            var center = PieceToWorld(piece).MultiplyPoint3x4(piece.Bounds.center);
            if (piece.Role == PieceRole.Cord && VisibleFit is CordFitPreview fit)
                center = fit.Path.Aggregate(Vector3.zero, (sum, point) => sum + point) / fit.Path.Count;
            var spot = view.camera.WorldToViewportPoint(center);
            if (always || spot.z < 0 || spot.x < 0 || spot.x > 1 || spot.y < 0 || spot.y > 1)
                view.LookAt(center, view.rotation, Mathf.Max(.06f, piece.Size * .6f));
        }

        void DrawPieces()
        {
            Event e = Event.current;
            var pieces = fitter.Pieces;
            if (e.type == EventType.Repaint)
                for (int i = 0; i < pieces.Count; i++)
                    DrawWire(pieces[i], fitter.IsSelected(i));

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
                if (GUI.Button(rect, text)) ChoosePiece(i);
                GUI.backgroundColor = previous;
                OutlineIfSelected(i, rect, piece.Problem == null ? piece.Color : Color.red);
            }
            Handles.EndGUI();

            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type != EventType.Layout && e.type != EventType.MouseDown) return;
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (e.type == EventType.Layout)
            {
                if (fitter.PickPiece(ray) >= 0) HandleUtility.AddControl(id, 0);
            }
            else if (e.button == 0 && HandleUtility.nearestControl == id && fitter.PickPiece(ray) is var piece and >= 0)
            {
                ChoosePiece(piece);
                e.Use();
            }
        }

        void DrawWire(NecklacePiece piece, bool selected)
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
            using var drawing = new Handles.DrawingScope(color, PieceToWorld(piece));
            Handles.DrawLines(lines);
        }
    }
}
