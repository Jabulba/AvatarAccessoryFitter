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
        bool clipping, hoversBody;
        Mesh clippedShape, hoveredShape;
        FittingSurfacePreview shapedSurface;
        static Material clipMaterial;
        readonly List<TrimmedMesh> trimmed = new();
        Hash128 trimmedSurface;
        PressedFur trimmedFur;

        int ClippedParts => SurfaceChoices.Sum(choice => choice.Pieces.Count(piece => !piece.Included));

        // Fur can only be in the way where the necklace is.
        const float FurReach = .03f;
        FittingSurfacePreview looseSurface;
        CordFitPreview looseFit;
        readonly List<FittingSurfacePiece> loose = new();
        Mesh looseShape;

        /// <summary>Parts near the necklace that it may be allowed to pass through.</summary>
        IReadOnlyList<FittingSurfacePiece> LooseParts()
        {
            if (looseSurface == displayedSurface && looseFit == displayedFit) return loose;
            looseSurface = displayedSurface;
            looseFit = displayedFit;
            loose.Clear();
            if (displayedSurface == null || displayedFit == null) return loose;
            var path = displayedFit.Path;
            bool Near(Vector3 point) => path.Any(spot => (spot - point).sqrMagnitude < FurReach * FurReach);
            for (int i = 0; i < displayedSurface.Selections.Count; i++)
                for (int j = 0; j < displayedSurface.Selections[i].Pieces.Count; j++)
                {
                    var piece = displayedSurface.Selections[i].Pieces[j];
                    if (!piece.Usable || displayedSurface.IsBody(i, j)) continue;
                    var around = piece.Bounds;
                    if (path.Any(spot => around.SqrDistance(spot) < FurReach * FurReach) &&
                        piece.Faces.Any(face => Near((face.A + face.B + face.C) / 3))) loose.Add(piece);
                }
            return loose;
        }

        /// <summary>There is something near the necklace that it can be allowed to pass through.</summary>
        public bool CanChooseFur => ClippedParts > 0 || LooseParts().Count > 0;

        void DrawClipping()
        {
            int parts = ClippedParts;
            if (!CanChooseFur)
            {
                Whisper(onFur || onFurAtBack ? "None of the fur next to the cord can be chosen to clip through."
                    : "Your avatar has no loose fur near the necklace.");
                return;
            }
            if (GUILayout.Button(new GUIContent("Let Fur Clip Through…" + (parts == 0 ? "" : $"  ({Parts(parts)})"),
                "Choose fur that the necklace may pass through."))) Later(StartClipping);
        }

        static string Parts(int count) => count == 1 ? "1 part" : count + " parts";

        // Choosing happens in the Scene view, so show nothing else here meanwhile.
        void DrawChoosingFur()
        {
            int parts = ClippedParts;
            Question("Click the fur in the Scene view");
            Say("The necklace passes through the fur you choose. You can click what is <b>blue</b>. What you chose turns <b>orange</b>.");
            Gap();
            using (new Box(parts > 0 ? Mood.Done : Mood.Plain))
                using (new EditorGUILayout.HorizontalScope())
                {
                    Tell(parts == 0 ? "Nothing chosen yet" : "✓  " + Parts(parts) + " chosen", parts > 0 ? Mood.Done : Mood.Plain, true);
                    GUILayout.FlexibleSpace();
                    if (parts > 0 && GUILayout.Button("Choose None")) Later(ClearClipping);
                }
            Whisper("Similar tufts are chosen together. Hold Shift to choose just one. Click again to undo.");
            if (GoButton("Done"))
                Later(() =>
                {
                    StopClipping();
                    // The necklace is now somewhere inside the fur. Keep it in sight.
                    if (parts > 0) hideCovering = true;
                });
        }

        public void StartClipping()
        {
            clipping = true;
            foreach (SceneView view in SceneView.sceneViews) view.wantsMouseMove = true;
            if (SceneView.lastActiveSceneView is SceneView scene && scene && displayedFit != null)
            {
                scene.Focus();
                if (!InView(displayedFit.Front)) ShowNecklace();
            }
            Refresh();
        }

        public void StopClipping()
        {
            if (!clipping) return;
            clipping = hoversBody = false;
            shapedSurface = null;
            DestroyImmediate(clippedShape);
            DestroyImmediate(hoveredShape);
            DestroyImmediate(looseShape);
            Refresh();
        }

        public void ClearClipping()
        {
            for (int i = 0; i < SurfaceChoices.Count; i++)
                if (SurfaceChoices[i].Unresolved.Count == 0) fitter.IncludeWholeSurface(i);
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
        void UpdateTrimmed(bool hide, PressedFur fur = null)
        {
            hide &= displayedSurface != null && ClippedParts > 0;
            if (hide && trimmed.Count > 0 && trimmedSurface == displayedSurface.Signature && trimmedFur == fur && trimmed.All(mesh => mesh.Alive)) return;
            foreach (var mesh in trimmed) mesh.Dispose();
            trimmed.Clear();
            if (!hide) return;
            trimmedSurface = displayedSurface.Signature;
            trimmedFur = fur;
            foreach (var choice in displayedSurface.Selections)
                if (choice.Source && choice.Pieces.Any(piece => !piece.Included)) trimmed.Add(new TrimmedMesh(choice, fur));
        }

        /// <summary>A hidden copy of a posed mesh without its excluded pieces. The original is not drawn meanwhile.</summary>
        sealed class TrimmedMesh : System.IDisposable
        {
            readonly Renderer source;
            internal Renderer Source => source;
            readonly GameObject copy;
            readonly Mesh mesh;

            internal bool Alive => source && copy && source.forceRenderingOff;

            internal TrimmedMesh(FittingSurfaceSelection choice, PressedFur fur)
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
                var points = System.Array.ConvertAll(mesh.vertices, vertex => world.MultiplyPoint3x4(vertex));
                if (fur?.Coats.Find(coat => coat.Skin == source) is PressedFur.Coat pressed)
                    foreach (var (i, move) in pressed.Moves) points[i] += move;
                mesh.vertices = points;
                mesh.normals = System.Array.ConvertAll(mesh.normals, normal => turn.MultiplyVector(normal).normalized);
                mesh.tangents = System.Array.ConvertAll(mesh.tangents, tangent =>
                {
                    var along = world.MultiplyVector(tangent).normalized;
                    return new Vector4(along.x, along.y, along.z, mirrored ? -tangent.w : tangent.w);
                });
                mesh.RecalculateBounds();

                copy = new GameObject("Avatar without clipped parts", typeof(MeshFilter), typeof(MeshRenderer))
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                copy.GetComponent<MeshFilter>().sharedMesh = mesh;
                NecklaceFitter.CopyLook(source, copy.GetComponent<MeshRenderer>());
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
                Shape(ref hoveredShape, Enumerable.Empty<FittingSurfacePiece>());
                Shape(ref clippedShape, displayedSurface.Selections.SelectMany(choice => choice.Pieces).Where(piece => !piece.Included));
                Shape(ref looseShape, LooseParts().Where(piece => piece.Included));
            }
            Paint(looseShape, new Color(.3f, .6f, 1, .35f));
            Paint(clippedShape, new Color(1, .55f, .15f, .4f));
            Paint(hoveredShape, new Color(.2f, .93f, .88f, .45f));
            if (hoversBody)
                SceneLabel(HandleUtility.GUIPointToWorldRay(e.mousePosition + new Vector2(14, 0)).GetPoint(1), "The necklace rests on this", Color.white);
            Handles.BeginGUI();
            var content = new GUIContent("Click the fur that the necklace may pass through");
            var style = Letters(EditorStyles.label, Color.white, 14, true, TextAnchor.MiddleCenter);
            style.wordWrap = false;
            float width = style.CalcSize(content).x + 28;
            var banner = new Rect((view.cameraViewport.width - width) * .5f, 12, width, 30);
            Fill(banner, new Color(.17f, .36f, .53f, .95f));
            GUI.Label(banner, content, style);
            Handles.EndGUI();
        }

        void Hover(Event e)
        {
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            bool hit = displayedSurface.TryPick(ray, out int selection, out int piece);
            hoversBody = hit && displayedSurface.IsBody(selection, piece);
            var pieces = !hit || hoversBody ? null : e.shift ? new[] { piece } : displayedSurface.LookAlikes(selection, piece);
            Shape(ref hoveredShape, pieces == null ? Enumerable.Empty<FittingSurfacePiece>()
                : pieces.Select(i => displayedSurface.Selections[selection].Pieces[i]));
            HandleUtility.Repaint();
        }

        static void Shape(ref Mesh mesh, IEnumerable<FittingSurfacePiece> pieces)
        {
            // Sit just outside the real surface so that the two do not flicker.
            const float lift = .0004f;
            var points = new List<Vector3>();
            foreach (var face in pieces.SelectMany(piece => piece.Faces))
            {
                points.Add(face.A + face.Normal * lift);
                points.Add(face.B + face.Normal * lift);
                points.Add(face.C + face.Normal * lift);
            }
            Shape(ref mesh, points);
        }

        /// <summary>Every three points are a triangle, or every two a line.</summary>
        static void Shape(ref Mesh mesh, List<Vector3> points, MeshTopology topology = MeshTopology.Triangles, List<Color> colors = null)
        {
            if (!mesh) mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            mesh.Clear();
            mesh.SetVertices(points);
            if (colors != null) mesh.SetColors(colors);
            mesh.SetIndices(Enumerable.Range(0, points.Count).ToArray(), topology, 0);
        }

        /// <summary>Marks that show through everything look like those drawn with Handles.</summary>
        static void Paint(Mesh mesh, Color color, bool throughEverything = false)
        {
            if (!mesh || mesh.vertexCount == 0) return;
            if (!clipMaterial)
            {
                clipMaterial = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                clipMaterial.SetInt("_Cull", (int)CullMode.Off);
                clipMaterial.SetInt("_ZWrite", 0);
                // Win over the mesh that lies in the same place.
                clipMaterial.SetFloat("_ZBias", -2);
            }
            clipMaterial.SetInt("_ZTest", (int)(throughEverything ? CompareFunction.Always : CompareFunction.LessEqual));
            // Unity converts the color of a material in a linear project, but not the color of Handles.
            clipMaterial.color = throughEverything && QualitySettings.activeColorSpace == ColorSpace.Linear ? color.gamma : color;
            clipMaterial.SetPass(0);
            Graphics.DrawMeshNow(mesh, Handles.matrix);
        }
    }
}
