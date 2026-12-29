using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Jabulba.AvatarAccessoryFitter
{
    // What the necklace lies over.
    public sealed partial class NecklaceFitterWindow
    {
        FittingSurfacePreview displayedSurface;
        IReadOnlyList<FittingSurfaceSelection> SurfaceChoices =>
            displayedSurface?.Selections ?? System.Array.Empty<FittingSurfaceSelection>();
        // A mesh can be replaced between checks. Its piece numbers may already mean something else.
        FittingSurfacePreview SurfaceNow => stale || displayedSurface == null || fitter.SceneChanged()
            ? fitter.CaptureFittingSurface() : displayedSurface;
        FittingSurfacePreview wiredSurface;
        Mesh surfaceWire;
        // The mesh under the mouse in this window is tinted in the Scene view.
        GameObject pointedMesh, pointedNow;
        Mesh pointedShape;
        bool showFur;

        public void ReplaceFittingSurface(int index, GameObject replacement)
        {
            fitter.ReplaceFittingSurface(index, replacement);
            Refresh();
        }

        void DrawInTheWay(GameObject clothing)
        {
            if (!clothing) return;
            using var box = new Box(Mood.Warning);
            Tell($"The necklace goes through {Plain(clothing.name)}.", Mood.Warning, true);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Lay It Over")) LayOver(clothing, true);
                if (GUILayout.Button("Leave It"))
                {
                    fitter.LeaveClothing(clothing);
                    Refresh();
                }
            }
            PointsAt(box.Rect, clothing);
        }

        void LayOver(GameObject clothing, bool over)
        {
            fitter.SetRestsOn(clothing, over);
            Refresh();
        }

        void DrawLiesOver()
        {
            using var box = new Box();
            GUILayout.Label("The necklace lies over", EditorStyles.boldLabel);
            var near = NearNeck.Where(mesh => mesh.Source).ToArray();
            // Fur is rarely what a necklace should lie over, and there can be a lot of it.
            bool Tucked(AvatarMesh mesh) => mesh.IsFur && !fitter.RestsOn(mesh.Source);
            foreach (var source in near.Where(mesh => !Tucked(mesh)).Concat(showFur ? near.Where(Tucked) : Enumerable.Empty<AvatarMesh>())
                .Select(mesh => mesh.Source).ToArray())
            {
                bool over = fitter.RestsOn(source);
                if (EditorGUILayout.ToggleLeft(source.name, over) != over) LayOver(source, !over);
                PointsAt(GUILayoutUtility.GetLastRect(), source);
                if (over && fitter.CanSinkInto(near.First(mesh => mesh.Source == source)))
                    FurRow("      Lie on it", "How much the necklace lies on top of this fur instead of sinking into it.", fitter.FurOn(source), 1, source);
                for (int i = 0; i < SurfaceChoices.Count; i++)
                    if (SurfaceChoices[i].Source == source) DrawSurfaceProblem(i);
            }
            // Clothing added by hand, or that is gone since the fit was saved.
            for (int i = 0; i < SurfaceChoices.Count; i++)
            {
                var choice = SurfaceChoices[i];
                if (choice.Source && near.Any(mesh => mesh.Source == choice.Source)) continue;
                if (choice.Source)
                {
                    if (!EditorGUILayout.ToggleLeft(choice.Label, true)) LayOver(choice.Source, false);
                    PointsAt(GUILayoutUtility.GetLastRect(), choice.Source);
                }
                DrawSurfaceProblem(i);
            }
            int fur = near.Count(Tucked);
            if (fur > 0 && Link(showFur ? "Hide fur and hair" : $"Show fur and hair ({fur})")) showFur = !showFur;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Add clothing", GUILayout.Width(100));
                EditorGUI.BeginChangeCheck();
                var added = (GameObject)EditorGUILayout.ObjectField(null, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck() && added) LayOver(added, true);
            }
        }

        void DrawSurfaceProblem(int index)
        {
            var choice = SurfaceChoices[index];
            if (choice.Problem == null && choice.Unresolved.Count == 0) return;
            using var box = new Box(Mood.Problem);
            // The numbers of the meshes can be different after the change that the window still works on.
            using var wait = new EditorGUI.DisabledScope(waiting);
            if (choice.Problem != null)
            {
                Tell($"{Plain(choice.Label)}: {choice.Problem}", Mood.Problem);
                using var row = new EditorGUILayout.HorizontalScope();
                var replacement = (GameObject)EditorGUILayout.ObjectField(choice.Source, typeof(GameObject), true);
                if (replacement && replacement != choice.Source) ReplaceFittingSurface(index, replacement);
                if (GUILayout.Button("Remove", GUILayout.Width(70)))
                {
                    fitter.RemoveFittingSurface(index);
                    Refresh();
                }
                return;
            }
            Tell($"{Plain(choice.Label)} changed, and some parts that the necklace may go through are gone.", Mood.Problem);
            if (GUILayout.Button("Forget Those Parts"))
            {
                for (int i = choice.Unresolved.Count - 1; i >= 0; i--) fitter.RemoveUnresolvedSurfacePiece(index, i);
                Refresh();
            }
        }

        void PointsAt(Rect rect, GameObject mesh)
        {
            if (Event.current.type == EventType.Repaint && rect.Contains(Event.current.mousePosition)) pointedNow = mesh;
        }

        void PointAtMesh()
        {
            var e = Event.current;
            if (e.type is EventType.MouseMove or EventType.MouseLeaveWindow) Repaint();
            if (e.type != EventType.Repaint) return;
            if (mouseOverWindow != this) pointedNow = null;
            if (pointedNow != pointedMesh)
            {
                pointedMesh = pointedNow;
                ShapePointed();
                SceneView.RepaintAll();
            }
            pointedNow = null;
        }

        void ShapePointed()
        {
            DestroyImmediate(pointedShape);
            if (!pointedMesh || !pointedMesh.TryGetComponent(out Renderer renderer) || NecklaceFitter.SharedMesh(renderer) is not Mesh mesh || !mesh) return;
            pointedShape = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            pointedShape.SetVertices(NecklaceFitter.WorldVertices(renderer));
            pointedShape.SetTriangles(mesh.triangles, 0);
        }

        // An avatar has around a hundred thousand triangles, so keep the lines between redraws.
        void DrawFittingSurface(FittingSurfacePreview preview)
        {
            if (preview == null) return;
            if (wiredSurface != preview || !surfaceWire)
            {
                wiredSurface = preview;
                var points = new List<Vector3>(preview.Triangles.Count * 6);
                foreach (var face in preview.Triangles)
                {
                    points.Add(face.A);
                    points.Add(face.B);
                    points.Add(face.B);
                    points.Add(face.C);
                    points.Add(face.C);
                    points.Add(face.A);
                }
                Shape(ref surfaceWire, points, MeshTopology.Lines);
            }
            Paint(surfaceWire, new Color(.35f, 1f, .65f, .4f), true);
        }
    }
}
