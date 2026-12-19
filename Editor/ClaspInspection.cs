using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum ClaspPathChoice { Join, Split }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] ClaspPathChoice claspPath;
        [SerializeField] int inspectedBarrel = -1;

        public ClaspPathChoice ClaspPath
        {
            get { RefreshCord(); return claspPath; }
        }

        public void ChooseClaspPath(ClaspPathChoice choice)
        {
            RefreshCord();
            if (!cord || choice == claspPath) return;
            BeginEdit(choice == ClaspPathChoice.Join ? "Join path through clasp" : "Split path at clasp");
            claspPath = choice;
        }

        public IReadOnlyList<Vector3> PreviewClaspPath(ClaspPathChoice choice)
        {
            RefreshCord();
            if (!cord) return Array.Empty<Vector3>();
            var points = path.Select(cord.transform.TransformPoint).ToArray();
            var barrel = InspectionBarrel;
            if (choice == ClaspPathChoice.Split && geometry.ClosedTube && barrel != null && points.Length > 2)
                return SplitAtBarrel(points, barrel);
            return points;
        }

        internal NecklacePiece InspectionTube => tracedPiece < 0 ? null : pieces[tracedPiece];

        internal NecklacePiece InspectionBarrel => inspectedBarrel < 0 ? null : pieces[inspectedBarrel];

        static Vector3[] SplitAtBarrel(Vector3[] points, NecklacePiece barrel)
        {
            var center = barrel.Renderer.transform.TransformPoint(barrel.Bounds.center);
            int nearest = 0;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < points.Length; i++)
            {
                var a = points[i];
                var span = points[(i + 1) % points.Length] - a;
                if (span.sqrMagnitude == 0) continue;
                var point = a + span * Mathf.Clamp01(Vector3.Dot(center - a, span) / span.sqrMagnitude);
                float squared = (point - center).sqrMagnitude;
                if (squared >= distance) continue;
                nearest = i;
                distance = squared;
            }

            // Cut the proposed loop at the projected ends of the barrel.
            // These are hypothetical ends and never become part of the mesh.
            var axis = (points[(nearest + 1) % points.Length] - points[nearest]).normalized;
            float Along(Vector3 point) => Vector3.Dot(point - center, axis);
            var extent = barrel.Vertices.Select(p => Along(barrel.Renderer.transform.TransformPoint(p)));
            float left = extent.Min(), right = extent.Max();
            bool FindEnd(int direction, float limit, int start, out int outside, out Vector3 end)
            {
                outside = start;
                end = default;
                for (int i = 0; i < points.Length; i++)
                {
                    int next = (outside + direction + points.Length) % points.Length;
                    float a = Along(points[outside]), b = Along(points[next]);
                    if (direction * (b - limit) >= 0 && direction * (a - limit) < 0)
                    {
                        end = Vector3.LerpUnclamped(points[outside], points[next], (limit - a) / (b - a));
                        outside = next;
                        return true;
                    }
                    outside = next;
                }
                return false;
            }
            if (!FindEnd(-1, left, (nearest + 1) % points.Length, out int last, out var end) ||
                !FindEnd(1, right, nearest, out int first, out var start)) return Array.Empty<Vector3>();

            var split = new List<Vector3> { start };
            for (int i = first; ; i = (i + 1) % points.Length)
            {
                if (points[i] != start && points[i] != end) split.Add(points[i]);
                if (i == last) break;
            }
            split.Add(end);
            return split.ToArray();
        }
    }
}
