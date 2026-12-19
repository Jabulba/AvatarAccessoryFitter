using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum ClaspPathChoice { Join, Split }

    public sealed class CordPathPreview
    {
        public IReadOnlyList<Vector3> Points { get; }
        public bool Closed { get; }
        readonly int breakBefore;

        internal static readonly CordPathPreview Empty = new(Array.Empty<Vector3>(), false);

        internal CordPathPreview(IReadOnlyList<Vector3> points, bool closed, int breakBefore = -1)
        {
            Points = points;
            Closed = closed;
            this.breakBefore = breakBefore;
        }

        public IEnumerable<(Vector3 start, Vector3 end)> Segments
        {
            get
            {
                for (int i = 1; i < Points.Count; i++)
                    if (i != breakBefore) yield return (Points[i - 1], Points[i]);
                if (Closed && Points.Count > 1) yield return (Points[^1], Points[0]);
            }
        }

        public IEnumerable<Vector3> Endpoints
        {
            get
            {
                if (Closed || Points.Count < 2) yield break;
                yield return Points[0];
                if (breakBefore > 0)
                {
                    yield return Points[breakBefore - 1];
                    yield return Points[breakBefore];
                }
                yield return Points[^1];
            }
        }
    }

    public sealed partial class NecklaceFitter
    {
        [SerializeField] ClaspPathChoice claspPath;
        [SerializeField] int roleCorrectionBarrel = -1;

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

        public CordPathPreview PreviewClaspPath(ClaspPathChoice choice)
        {
            RefreshCord();
            var barrel = InspectionBarrel();
            return BuildClaspPath(WorldPath(), choice, barrel, ConnectsCordEnds(barrel));
        }

        internal CordPathPreview SceneCordPath(bool showClaspPath)
        {
            RefreshCord();
            var barrel = InspectionBarrel();
            if (barrel != null && !showClaspPath) return CordPathPreview.Empty;
            return BuildClaspPath(WorldPath(), claspPath, barrel, ConnectsCordEnds(barrel));
        }

        Vector3[] WorldPath() => cord ? path.Select(cord.transform.TransformPoint).ToArray() : Array.Empty<Vector3>();

        NecklacePiece InspectionTube => tracedPiece < 0 ? null : pieces[tracedPiece];

        NecklacePiece InspectionBarrel()
        {
            int clasp = pieces.FindIndex(piece => piece.Role == PieceRole.Clasp && piece != InspectionTube);
            if (clasp >= 0) return pieces[clasp];
            return roleCorrectionBarrel >= 0 && roleCorrectionBarrel != tracedPiece &&
                pieces[roleCorrectionBarrel].Role == PieceRole.Cord ? pieces[roleCorrectionBarrel] : null;
        }

        ClaspPathChoice SuggestedClaspPath()
        {
            var barrel = InspectionBarrel();
            return geometry.OpenTube && (barrel == null || ConnectsCordEnds(barrel))
                ? ClaspPathChoice.Split : ClaspPathChoice.Join;
        }

        bool ConnectsCordEnds(NecklacePiece piece)
        {
            if (!geometry.OpenTube || piece == null) return false;
            var source = piece.Role == PieceRole.Clasp ? ClaspSource(piece) :
                Matrix4x4.Translate(-BakedPendantOffset()) * piece.Renderer.transform.localToWorldMatrix;
            var matrix = source.inverse * cord.transform.localToWorldMatrix;
            return piece.Connects(matrix.MultiplyPoint3x4(geometry.Start), matrix.MultiplyPoint3x4(geometry.End));
        }

        internal (NecklacePiece tube, NecklacePiece barrel, ClaspPathChoice choice,
            CordPathPreview join, CordPathPreview split) InspectClasp()
        {
            RefreshCord();
            var tube = InspectionTube;
            var barrel = InspectionBarrel();
            if (tube == null || barrel == null) return (tube, null, claspPath, CordPathPreview.Empty, CordPathPreview.Empty);
            var points = WorldPath();
            bool endsAtClasp = ConnectsCordEnds(barrel);
            return (tube, barrel, claspPath, BuildClaspPath(points, ClaspPathChoice.Join, barrel, endsAtClasp),
                BuildClaspPath(points, ClaspPathChoice.Split, barrel, endsAtClasp));
        }

        CordPathPreview BuildClaspPath(Vector3[] points, ClaspPathChoice choice, NecklacePiece barrel, bool endsAtClasp)
        {
            bool closed = !geometry.OpenTube;
            if (choice == ClaspPathChoice.Join) return new CordPathPreview(points, closed || endsAtClasp);
            if (barrel == null || endsAtClasp || points.Length < 3) return new CordPathPreview(points, closed);
            return SplitAtBarrel(points, barrel, closed);
        }

        // Both the inspection cut and rigid placement use the same
        // location on the confirmed tube. Omit the missing closing span.
        static (int a, int b, float t) BarrelLocation(Vector3 center, Vector3[] points, bool closed)
        {
            float distance = float.PositiveInfinity;
            (int, int, float) nearest = default;
            for (int i = 0; i < points.Length - (closed ? 0 : 1); i++)
            {
                int j = (i + 1) % points.Length;
                var span = points[j] - points[i];
                if (span.sqrMagnitude == 0) continue;
                float t = Mathf.Clamp01(Vector3.Dot(center - points[i], span) / span.sqrMagnitude);
                float squared = (center - Vector3.Lerp(points[i], points[j], t)).sqrMagnitude;
                if (squared >= distance) continue;
                nearest = (i, j, t);
                distance = squared;
            }
            return nearest;
        }

        static CordPathPreview SplitAtBarrel(Vector3[] points, NecklacePiece barrel, bool closed)
        {
            var center = barrel.Renderer.transform.TransformPoint(barrel.Bounds.center);
            int nearest = BarrelLocation(center, points, closed).a;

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
                    if (!closed && (outside + direction < 0 || outside + direction >= points.Length)) break;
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
                !FindEnd(1, right, nearest, out int first, out var start)) return CordPathPreview.Empty;

            if (!closed)
            {
                var before = points.Take(last + 1).Where(p => p != end).Append(end).ToArray();
                var after = points.Skip(first).Where(p => p != start).Prepend(start);
                return new CordPathPreview(before.Concat(after).ToArray(), false, before.Length);
            }

            var split = new List<Vector3> { start };
            for (int i = first; ; i = (i + 1) % points.Length)
            {
                if (points[i] != start && points[i] != end) split.Add(points[i]);
                if (i == last) break;
            }
            split.Add(end);
            return new CordPathPreview(split.ToArray(), false);
        }
    }
}
