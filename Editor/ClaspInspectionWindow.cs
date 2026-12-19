using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum ClaspVisibility { XRay, Solid }

    public sealed partial class NecklaceFitterWindow
    {
        [SerializeField] ClaspVisibility claspVisibility;
        [SerializeField] bool showClaspPath = true;
        [SerializeField] bool explodeClasp;

        public (ClaspVisibility visibility, bool showPath, bool explode) ClaspView =>
            (claspVisibility, showClaspPath, explodeClasp);

        public void SetClaspView(ClaspVisibility visibility, bool showPath, bool explode)
        {
            claspVisibility = visibility;
            showClaspPath = showPath;
            explodeClasp = explode;
            Refresh();
        }

        public CordPathPreview VisibleSceneCordPath => showAutomaticFit
            ? FittedScenePath(fitter.PreviewAutomaticFit()) : fitter.SceneCordPath(showClaspPath);

        CordPathPreview FittedScenePath(CordFitPreview fit) =>
            fit == null || fit.Clasp != null && !showClaspPath ? CordPathPreview.Empty
                : new CordPathPreview(fit.Path, !fit.OpenCord);

        public ClaspPreview InspectClasp()
        {
            var (tube, barrel, choice, join, split) = fitter.InspectClasp();
            var path = !showClaspPath ? CordPathPreview.Empty : choice == ClaspPathChoice.Join ? join : split;
            var frame = barrel == null ? default : Frame(barrel, split);
            return new ClaspPreview(tube, barrel, choice, path, join, split, frame,
                claspVisibility == ClaspVisibility.XRay, explodeClasp);
        }

        void DrawClaspInspection()
        {
            var preview = InspectClasp();
            if (preview.Barrel == null) return;

            EditorGUILayout.LabelField("Clasp inspection", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                bool solid = GUILayout.Toggle(claspVisibility == ClaspVisibility.Solid, "Solid", EditorStyles.miniButtonLeft);
                bool xray = GUILayout.Toggle(claspVisibility == ClaspVisibility.XRay, "X-ray", EditorStyles.miniButtonRight);
                bool pathOn = GUILayout.Toggle(showClaspPath, "Path", EditorStyles.miniButton);
                bool explodeOn = GUILayout.Toggle(explodeClasp, "Explode", EditorStyles.miniButton);
                var visibility = solid && claspVisibility == ClaspVisibility.XRay ? ClaspVisibility.Solid :
                    xray && claspVisibility == ClaspVisibility.Solid ? ClaspVisibility.XRay : claspVisibility;
                if ((visibility, pathOn, explodeOn) != ClaspView) SetClaspView(visibility, pathOn, explodeOn);
            }

            var main = GUILayoutUtility.GetRect(0, 132, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                DrawClaspPreview(main, preview, preview.Path, preview.BarrelOpacity, preview.BarrelOffset);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && main.Contains(Event.current.mousePosition))
                PickInClaspPreview(main, preview);

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawClaspChoice(ClaspPathChoice.Join, "Join path through clasp", preview, preview.Join);
                DrawClaspChoice(ClaspPathChoice.Split, "Split path at clasp", preview, preview.Split);
            }
            EditorGUILayout.Space();
        }

        void PickInClaspPreview(Rect rect, ClaspPreview preview)
        {
            var frame = preview.Frame;
            if (frame.Radius <= 0) return;
            var point = (Event.current.mousePosition - rect.position - frame.Origin(rect)) / frame.Scale(rect);
            var origin = frame.Center + frame.Axis * point.x - frame.Up * point.y + frame.Depth * frame.Radius * 3;
            var tubeRay = new Ray(origin, -frame.Depth);
            var barrelRay = new Ray(origin - preview.BarrelOffset, -frame.Depth);
            float tubeDistance = preview.Tube.Distance(tubeRay), barrelDistance = preview.Barrel.Distance(barrelRay);
            if (float.IsInfinity(tubeDistance) && float.IsInfinity(barrelDistance)) return;
            var selected = barrelDistance <= tubeDistance ? preview.Barrel : preview.Tube;
            fitter.SelectPiece(fitter.Pieces.ToList().IndexOf(selected));
            Event.current.Use();
            Refresh();
        }

        void DrawClaspChoice(ClaspPathChoice choice, string label, ClaspPreview preview, CordPathPreview path)
        {
            using var column = new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.MinWidth(0));
            bool active = preview.Choice == choice;
            var style = new GUIStyle(EditorStyles.miniButton) { wordWrap = true };
            if (GUILayout.Toggle(active, active ? "✓ " + label : label, style, GUILayout.Height(34)) && !active)
            {
                fitter.ChooseClaspPath(choice);
                Refresh();
            }
            var rect = GUILayoutUtility.GetRect(0, 76, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                DrawClaspPreview(rect, preview, path, XRayOpacity, Vector3.zero);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && rect.Contains(Event.current.mousePosition))
            {
                fitter.ChooseClaspPath(choice);
                Event.current.Use();
                Refresh();
            }
        }

        static ClaspFrame Frame(NecklacePiece barrel, CordPathPreview split)
        {
            var tr = barrel.Renderer.transform;
            var center = tr.TransformPoint(barrel.Bounds.center);
            // The hypothetical cut at a clasp on an open cord has two extra
            // endpoints between the original ends at the pendant.
            var ends = split.Endpoints.ToArray();
            var axis = ends.Length >= 2 ? (ends[^2] - ends[1]).normalized : tr.right;
            if (axis.sqrMagnitude < .5f) axis = tr.right;
            if (Vector3.Dot(axis, tr.right) < 0) axis = -axis;
            var up = Vector3.ProjectOnPlane(tr.up, axis).normalized;
            if (up.sqrMagnitude < .5f) up = Vector3.ProjectOnPlane(tr.forward, axis).normalized;
            up = Quaternion.AngleAxis(-18f, axis) * up;
            var depth = Vector3.Cross(axis, up).normalized;
            float radius = barrel.Vertices.Max(p => Vector3.Distance(center, tr.TransformPoint(p)));
            return new ClaspFrame(center, axis, up, depth, radius);
        }

        const float XRayOpacity = .24f;

        public readonly struct ClaspPreview
        {
            public NecklacePiece Tube { get; }
            public NecklacePiece Barrel { get; }
            public ClaspPathChoice Choice { get; }
            public CordPathPreview Path { get; }
            public CordPathPreview Join { get; }
            public CordPathPreview Split { get; }
            public float BarrelOpacity { get; }
            public Vector3 BarrelOffset { get; }
            internal ClaspFrame Frame { get; }

            internal ClaspPreview(NecklacePiece tube, NecklacePiece barrel, ClaspPathChoice choice,
                CordPathPreview path, CordPathPreview join, CordPathPreview split, ClaspFrame frame, bool xray, bool explode)
            {
                Tube = tube;
                Barrel = barrel;
                Choice = choice;
                Path = path;
                Join = join;
                Split = split;
                Frame = frame;
                BarrelOpacity = xray ? XRayOpacity : 1f;
                BarrelOffset = explode ? frame.Lift : Vector3.zero;
            }
        }

        internal readonly struct ClaspFrame
        {
            public readonly Vector3 Center, Axis, Up, Depth;
            public readonly float Radius;
            public Vector3 Lift => Up * Radius * 1.2f;
            public float Scale(Rect viewport) => Mathf.Min(viewport.width / 4.6f, viewport.height / 3.6f) / Radius;
            public Vector2 Origin(Rect viewport) => new Vector2(viewport.width / 2, viewport.height * .65f);

            public ClaspFrame(Vector3 center, Vector3 axis, Vector3 up, Vector3 depth, float radius)
            {
                Center = center;
                Axis = axis;
                Up = up;
                Depth = depth;
                Radius = radius;
            }
        }

        void DrawClaspPreview(Rect rect, ClaspPreview preview, CordPathPreview path, float barrelOpacity, Vector3 lift)
        {
            var frame = preview.Frame;
            if (rect.width <= 0 || frame.Radius <= 0) return;
            EditorGUI.DrawRect(rect, new Color(.12f, .14f, .17f));
            GUI.BeginClip(rect);
            try
            {
                float scale = frame.Scale(rect);
                var origin = frame.Origin(rect);
                var selected = fitter.Pieces[fitter.SelectedPiece];
                Vector3 Project(Vector3 world)
                {
                    var p = world - frame.Center;
                    return new Vector3(origin.x + scale * Vector3.Dot(p, frame.Axis),
                        origin.y - scale * Vector3.Dot(p, frame.Up), Vector3.Dot(p, frame.Depth));
                }
                bool Near(Vector3 p) => Mathf.Abs(p.z) < frame.Radius * 3;
                void Paint(NecklacePiece piece, Vector3 offset, float opacity)
                {
                    var tr = piece.Renderer.transform;
                    var points = piece.Vertices.Select(p => Project(tr.TransformPoint(p) + offset)).ToArray();
                    var indices = piece.Triangles;
                    Color role = piece.Color;
                    if (piece == selected) role = Color.Lerp(role, Color.white, .28f);
                    var face = new Vector3[3];
                    var visible = Enumerable.Range(0, indices.Count / 3).Where(i =>
                        Near(points[indices[3 * i]]) || Near(points[indices[3 * i + 1]]) || Near(points[indices[3 * i + 2]]))
                        .OrderBy(i => points[indices[3 * i]].z + points[indices[3 * i + 1]].z + points[indices[3 * i + 2]].z);
                    foreach (int i in visible)
                    {
                        for (int j = 0; j < 3; j++) face[j] = points[indices[3 * i + j]];
                        // Shade the projected facets, including the shallow bevels on the barrel.
                        var a = face[1] - face[0];
                        var b = face[2] - face[0];
                        a.z *= scale;
                        b.z *= scale;
                        var normal = Vector3.Cross(a, b).normalized;
                        float light = .55f + .45f * Mathf.Abs(Vector3.Dot(normal, new Vector3(.25f, -.4f, .88f)));
                        for (int j = 0; j < 3; j++) face[j].z = 0;
                        Handles.color = new Color(role.r * light, role.g * light, role.b * light, opacity);
                        Handles.DrawAAConvexPolygon(face);
                    }
                }

                using var drawing = new Handles.DrawingScope(Color.white, Matrix4x4.identity);
                Paint(preview.Tube, Vector3.zero, 1f);
                if (barrelOpacity < 1) Paint(preview.Barrel, lift, barrelOpacity);
                Handles.color = new Color(1, .86f, .33f);
                foreach (var segment in path.Segments)
                {
                    var a = Project(segment.start);
                    var b = Project(segment.end);
                    if (Near(a) || Near(b)) Handles.DrawAAPolyLine(2.5f, (Vector2)a, (Vector2)b);
                }
                foreach (var end in path.Endpoints.Select(Project))
                    if (Near(end)) Handles.DrawWireDisc((Vector2)end, Vector3.forward, 4, 2f);
                if (barrelOpacity == 1) Paint(preview.Barrel, lift, barrelOpacity);
            }
            finally { GUI.EndClip(); }
        }
    }
}
