using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Jabulba.AvatarAccessoryFitter
{
    // Click fur or other loose parts in the Scene view to let the cord pass through them.
    public sealed partial class NecklaceFitterWindow
    {
        FittingSurfacePreview displayedSurface;
        bool clipping, hoversBody;
        (int selection, IReadOnlyList<int> pieces)? hovered;
        Mesh clippedShape, hoveredShape;
        FittingSurfacePreview shapedSurface;
        static Material clipMaterial;
        readonly List<TrimmedMesh> trimmed = new();
        Hash128 trimmedSurface;

        int ClippedParts => displayedSurfaceChoices?.Sum(choice => choice.Pieces.Count(piece => !piece.Included)) ?? 0;

        void DrawClipping()
        {
            int parts = ClippedParts;
            string count = parts == 0 ? "" : parts == 1 ? "  (1 part)" : $"  ({parts} parts)";
            using (new EditorGUILayout.HorizontalScope())
            {
                bool wanted = GUILayout.Toggle(clipping, new GUIContent((clipping ? "Done" : "Let Fur Clip Through") + count,
                    "Choose fur or other loose parts of the body that the necklace may pass through."), "Button");
                if (wanted != clipping)
                {
                    if (wanted) StartClipping();
                    else
                    {
                        StopClipping();
                        // The necklace is now somewhere inside the fur. Keep it in sight.
                        if (parts > 0) hideCovering = true;
                    }
                }
                using (new EditorGUI.DisabledScope(parts == 0))
                    if (GUILayout.Button("Clear", GUILayout.Width(50))) ClearClipping();
            }
            if (clipping)
                EditorGUILayout.HelpBox("Click the parts in the Scene view that the necklace may pass through. Similar parts are chosen together. " +
                    "Hold Shift to choose just one. Click again to undo.", MessageType.Info);
        }

        public void StartClipping()
        {
            clipping = true;
            foreach (SceneView view in SceneView.sceneViews) view.wantsMouseMove = true;
            Refresh();
        }

        public void StopClipping()
        {
            if (!clipping) return;
            clipping = false;
            hovered = null;
            shapedSurface = null;
            DestroyImmediate(clippedShape);
            DestroyImmediate(hoveredShape);
            Refresh();
        }

        public void ClearClipping()
        {
            for (int i = 0; i < displayedSurfaceChoices.Count; i++)
                if (displayedSurfaceChoices[i].Unresolved.Count == 0) fitter.IncludeWholeSurface(i);
            Refresh();
        }

        /// <summary>Let the cord pass through the part under this ray, or stop it if it already may.</summary>
        public bool ToggleClipping(Ray ray, bool alone = false)
        {
            var surface = displayedSurface ?? fitter.CaptureFittingSurface();
            if (!surface.TryPick(ray, out int selection, out int piece) || surface.IsBody(selection, piece)) return false;
            var parts = alone ? new[] { piece } : surface.LookAlikes(selection, piece);
            fitter.SetSurfacePiecesIncluded(selection, parts, !surface.Selections[selection].Pieces[piece].Included);
            Refresh();
            return true;
        }

        // Show the body without the parts the necklace may pass through.
        void UpdateTrimmed(bool hide)
        {
            hide &= displayedSurface != null && ClippedParts > 0;
            if (hide && trimmed.Count > 0 && trimmedSurface == displayedSurface.Signature && trimmed.All(mesh => mesh.Alive)) return;
            foreach (var mesh in trimmed) mesh.Dispose();
            trimmed.Clear();
            if (!hide) return;
            trimmedSurface = displayedSurface.Signature;
            foreach (var choice in displayedSurface.Selections)
                if (choice.Source && choice.Pieces.Any(piece => !piece.Included)) trimmed.Add(new TrimmedMesh(choice));
        }

        /// <summary>A hidden copy of a posed mesh without its excluded pieces. The original is not drawn meanwhile.</summary>
        sealed class TrimmedMesh : System.IDisposable
        {
            readonly Renderer source;
            readonly GameObject copy;
            readonly Mesh mesh;

            internal bool Alive => source && copy && source.forceRenderingOff;

            internal TrimmedMesh(FittingSurfaceSelection choice)
            {
                source = choice.Source.GetComponent<Renderer>();
                if (source is SkinnedMeshRenderer skin)
                {
                    mesh = new Mesh();
                    skin.BakeMesh(mesh, true);
                }
                else mesh = Instantiate(source.GetComponent<MeshFilter>().sharedMesh);
                mesh.hideFlags = HideFlags.HideAndDontSave;

                var left = new HashSet<int>();
                foreach (var piece in choice.Pieces)
                    if (!piece.Included)
                        foreach (var (a, b, c) in piece.SourceFaces) left.UnionWith(new[] { a, b, c });
                bool mirrored = source.transform.localToWorldMatrix.determinant < 0;
                for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                {
                    if (mesh.GetTopology(submesh) != MeshTopology.Triangles) continue;
                    var all = mesh.GetTriangles(submesh);
                    var kept = new List<int>(all.Length);
                    for (int i = 0; i < all.Length; i += 3)
                    {
                        if (left.Contains(all[i])) continue;
                        kept.Add(all[i]);
                        kept.Add(all[i + (mirrored ? 2 : 1)]);
                        kept.Add(all[i + (mirrored ? 1 : 2)]);
                    }
                    mesh.SetTriangles(kept, submesh, false);
                }
                // A copy outside the avatar cannot always repeat its scale, so store world positions.
                var world = source.transform.localToWorldMatrix;
                var turn = world.inverse.transpose;
                mesh.vertices = System.Array.ConvertAll(mesh.vertices, vertex => world.MultiplyPoint3x4(vertex));
                mesh.normals = System.Array.ConvertAll(mesh.normals, normal => turn.MultiplyVector(normal).normalized);
                mesh.tangents = System.Array.ConvertAll(mesh.tangents, tangent =>
                {
                    var along = world.MultiplyVector(tangent).normalized;
                    return new Vector4(along.x, along.y, along.z, mirrored ? -tangent.w : tangent.w);
                });
                mesh.RecalculateBounds();

                copy = new GameObject("Avatar without clipped parts", typeof(MeshFilter), typeof(MeshRenderer))
                {
                    hideFlags = HideFlags.HideAndDontSave, layer = source.gameObject.layer
                };
                copy.GetComponent<MeshFilter>().sharedMesh = mesh;
                var shown = copy.GetComponent<MeshRenderer>();
                shown.sharedMaterials = source.sharedMaterials;
                shown.shadowCastingMode = source.shadowCastingMode;
                var properties = new MaterialPropertyBlock();
                source.GetPropertyBlock(properties);
                shown.SetPropertyBlock(properties);
                source.forceRenderingOff = true;
            }

            public void Dispose()
            {
                if (source) source.forceRenderingOff = false;
                DestroyImmediate(copy);
                DestroyImmediate(mesh);
            }
        }

        void ClipInScene(SceneView view)
        {
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                StopClipping();
                e.Use();
                return;
            }
            if (displayedSurface == null) return;
            // Orbiting and panning keep working.
            if (!e.alt)
            {
                HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
                if (e.type is EventType.MouseMove || e.type == EventType.MouseDown && e.button == 0) Hover(e);
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    ToggleClipping(HandleUtility.GUIPointToWorldRay(e.mousePosition), e.shift);
                    e.Use();
                }
            }
            if (e.type != EventType.Repaint) return;
            if (shapedSurface != displayedSurface)
            {
                shapedSurface = displayedSurface;
                hovered = null;
                Shape(ref hoveredShape, Enumerable.Empty<FittingSurfacePiece>());
                Shape(ref clippedShape, displayedSurface.Selections.SelectMany(choice => choice.Pieces).Where(piece => !piece.Included));
            }
            Paint(clippedShape, new Color(1, .55f, .15f, .4f));
            Paint(hoveredShape, new Color(.2f, .93f, .88f, .45f));
            if (hoversBody)
                SceneLabel(HandleUtility.GUIPointToWorldRay(e.mousePosition + new Vector2(14, 0)).GetPoint(1), "The necklace rests on this", Color.white);
        }

        void Hover(Event e)
        {
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            bool hit = displayedSurface.TryPick(ray, out int selection, out int piece);
            hoversBody = hit && displayedSurface.IsBody(selection, piece);
            var pieces = !hit || hoversBody ? null : e.shift ? new[] { piece } : displayedSurface.LookAlikes(selection, piece);
            hovered = pieces == null ? null : (selection, pieces);
            Shape(ref hoveredShape, pieces == null ? Enumerable.Empty<FittingSurfacePiece>()
                : pieces.Select(i => displayedSurface.Selections[selection].Pieces[i]));
            HandleUtility.Repaint();
        }

        static void Shape(ref Mesh mesh, IEnumerable<FittingSurfacePiece> pieces)
        {
            if (!mesh) mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            mesh.Clear();
            // Sit just outside the real surface so that the two do not flicker.
            const float lift = .0004f;
            var points = new List<Vector3>();
            foreach (var face in pieces.SelectMany(piece => piece.Faces))
            {
                points.Add(face.A + face.Normal * lift);
                points.Add(face.B + face.Normal * lift);
                points.Add(face.C + face.Normal * lift);
            }
            mesh.SetVertices(points);
            mesh.SetTriangles(Enumerable.Range(0, points.Count).ToArray(), 0);
        }

        static void Paint(Mesh mesh, Color color)
        {
            if (!mesh || mesh.vertexCount == 0) return;
            if (!clipMaterial)
            {
                clipMaterial = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                clipMaterial.SetInt("_Cull", (int)CullMode.Off);
                clipMaterial.SetInt("_ZWrite", 0);
                clipMaterial.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }
            clipMaterial.color = color;
            clipMaterial.SetPass(0);
            Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
        }
    }
}
