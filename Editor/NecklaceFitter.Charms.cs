using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>A charm that hangs from the cord, or a bead that sits on it, in its place on a fit.</summary>
    public sealed class FittedCharm
    {
        /// <summary>One for each mesh, because a charm can be made of several.</summary>
        public IReadOnlyList<RigidFitPreview> Parts { get; }
        /// <summary>It hangs down and can swing. A bead turns with the cord instead.</summary>
        public bool Hangs => Source.Hangs;
        /// <summary>The place in the middle of the cord that holds it.</summary>
        public Vector3 Anchor { get; }
        internal NecklaceFitter.Charm Source { get; }
        /// <summary>From its original pose to this fit. The parts count from where they are now, which can be an earlier fit.</summary>
        internal Matrix4x4 Move { get; }

        internal FittedCharm(NecklaceFitter.Charm source, IReadOnlyList<RigidFitPreview> parts, Matrix4x4 move, Vector3 anchor) =>
            (Source, Parts, Move, Anchor) = (source, parts, move, anchor);
    }

    public sealed partial class CordFitPreview
    {
        public IReadOnlyList<FittedCharm> Charms { get; internal set; } = Array.Empty<FittedCharm>();

        /// <summary>Everything that keeps its shape.</summary>
        internal IEnumerable<RigidFitPreview> RigidParts => new[] { Clasp, Pendant }.Where(part => part != null).Concat(Charms.SelectMany(charm => charm.Parts));

        /// <summary>The part that a failed check is about. Of several charms, that is the one closest to the body.</summary>
        internal RigidFitPreview PartNamed(string name) => name switch
        {
            "Pendant" => Pendant,
            "Clasp" => Clasp,
            "Charm" => Charms.SelectMany(charm => charm.Parts).OrderBy(part => part.Clearance.MeasuredMm - part.RequestedMm).FirstOrDefault(),
            _ => null
        };
    }

    // Charms and beads keep their place along the cord. Everything on one place moves as one piece.
    public sealed partial class NecklaceFitter
    {
        /// <summary>Pieces that one place on the original cord holds.</summary>
        internal sealed class Charm
        {
            internal NecklacePiece[] Pieces;
            /// <summary>The original pose of each piece, and what takes it back there from an earlier fit.</summary>
            internal Matrix4x4[] Places, Undo;
            /// <summary>Between which sections of the cord it hangs, and how far from the first one.</summary>
            internal (int a, int b, float t) At;
            internal Vector3 Anchor, Center;
            internal bool Touches, Hangs;
            internal float Size;
            /// <summary>Points all over it, and a few that are enough to see how it lies.</summary>
            internal Vector3[] Points, Outline;
        }

        Matrix4x4 UndoBaked(NecklacePiece piece) => piece.Renderer == cord ? Matrix4x4.identity
            : UndoBaked(piece.Renderer, BonesOf(piece.Renderer, piece.SourceIndices).FirstOrDefault(bone => bone.IsChildOf(necklace.transform)) is Transform bone ? bone : piece.Renderer.transform);

        Matrix4x4 OriginalPlace(NecklacePiece piece) => UndoBaked(piece) * piece.Renderer.transform.localToWorldMatrix;

        /// <summary>Sort pieces by the place on the cord that holds them. A piece that does not touch the cord hangs from its nearest neighbor.</summary>
        /// <param name="all">Also keep pieces that are too far away to hang from the necklace.</param>
        List<Charm> CharmsOn(Vector3[] path, IReadOnlyList<NecklacePiece> parts, bool all)
        {
            var result = new List<Charm>();
            if (parts.Count == 0 || path.Length < 2) return result;
            // Measure along with the cord. Boxes in world space would change when the necklace turns, and the next fit with them.
            var space = Matrix4x4.TRS(cord.transform.position, cord.transform.rotation, Vector3.one);
            var into = space.inverse;
            var source = path.Select(into.MultiplyPoint3x4).ToArray();
            var tube = pieces[tracedPiece];
            var toSpace = into * cord.transform.localToWorldMatrix;
            float radius = Some(tube.Vertices, 200).Average(vertex => Off(toSpace.MultiplyPoint3x4(vertex)));
            var undo = parts.Select(UndoBaked).ToArray();
            var original = parts.Select((piece, i) => undo[i] * piece.Renderer.transform.localToWorldMatrix).ToArray();
            var places = original.Select(place => into * place).ToArray();
            var points = parts.Select((piece, i) => Some(piece.Vertices, 60).Select(places[i].MultiplyPoint3x4).ToArray()).ToArray();
            var bounds = points.Select(Around).ToArray();
            var arc = LoopCurve.Along(source);

            // Each group starts with a piece that touches the cord.
            var groups = new List<List<int>>();
            var anchors = new List<(int a, int b, float t)>();
            var left = Enumerable.Range(0, parts.Count).ToList();
            foreach (int i in left.ToArray())
            {
                var nearest = parts[i].Vertices.Select(places[i].MultiplyPoint3x4).OrderBy(Off).First();
                if (Off(nearest) <= radius * 2 || HoldsCord(i)) Start(i);
            }
            var pairs = new Dictionary<(int, int), float>();
            while (left.Count > 0)
            {
                if (groups.Count == 0)
                {
                    if (!all) break;
                    Start(left.OrderBy(i => points[i].Min(Off)).First());
                    continue;
                }
                var (part, group, gap) = left.SelectMany(i => groups.Select(items => (i, items, gap: items.Min(j => Gap(i, j))))).OrderBy(item => item.gap).First();
                if (!all && gap > Mathf.Max(radius * 4, bounds[part].size.magnitude * .25f)) break;
                group.Add(part);
                left.Remove(part);
            }
            foreach (var (items, at) in groups.Zip(anchors, (items, at) => (items, at)))
            {
                var body = Around(items.SelectMany(i => points[i]).ToArray());
                result.Add(new Charm
                {
                    Pieces = items.Select(i => parts[i]).ToArray(),
                    Places = items.Select(i => original[i]).ToArray(),
                    Undo = items.Select(i => undo[i]).ToArray(),
                    At = at,
                    Anchor = Vector3.Lerp(path[at.a], path[at.b], at.t),
                    Center = space.MultiplyPoint3x4(body.center),
                    Size = body.size.magnitude,
                    Touches = items.Any(i => points[i].Min(Off) <= radius * 4 || HoldsCord(i))
                });
            }
            return result;

            float Off(Vector3 point)
            {
                Polyline.Locate(source, point, OpenCord, out float squared);
                return Mathf.Sqrt(squared);
            }

            // The cord runs through it, even when none of its vertices are close.
            bool HoldsCord(int i)
            {
                if (source.Any(bounds[i].Contains)) return true;
                var toPiece = places[i].inverse;
                var (a, b, t) = Polyline.Locate(source, bounds[i].center, OpenCord, out _);
                return parts[i].ThreadsLoop(toPiece.MultiplyPoint3x4(Vector3.Lerp(source[a], source[b], t)), toPiece.MultiplyVector(source[b] - source[a]).normalized, new[] { parts[i] });
            }

            void Start(int i)
            {
                left.Remove(i);
                // The middle of what touches the cord. The rest of a charm can hang to one side.
                var close = parts[i].Vertices.Select(places[i].MultiplyPoint3x4).OrderBy(Off).ToArray();
                // A little more than that, because a whole ring of points can lie exactly at this distance.
                float reach = Mathf.Max(radius * 1.6f, Off(close[0]) * 1.2f) + .00002f;
                var touching = close.TakeWhile(point => Off(point) <= reach).DefaultIfEmpty(close[0]).ToArray();
                var at = Polyline.Locate(source, Around(touching).center, OpenCord, out _);
                // Inside a bend, two sections can be equally close. Settle on the corner between them, and not on the side that rounding picks.
                at.t = at.t < .05f ? 0 : at.t > .95f ? 1 : at.t;
                // Two halves of one loop hold on to the same place.
                float wide = Mathf.Min(bounds[i].size.x, Mathf.Min(bounds[i].size.y, bounds[i].size.z));
                int same = anchors.FindIndex(other => Along(other, at) < Mathf.Max(radius, wide * .25f));
                if (same >= 0)
                {
                    groups[same].Add(i);
                    return;
                }
                groups.Add(new List<int> { i });
                anchors.Add(at);
            }

            float Along((int a, int b, float t) one, (int a, int b, float t) other)
            {
                float Position((int a, int b, float t) at) => arc[at.a] + at.t * Vector3.Distance(source[at.a], source[at.b]);
                float distance = Mathf.Abs(Position(one) - Position(other));
                return OpenCord ? distance : Mathf.Min(distance, arc[^1] - distance);
            }

            float Gap(int i, int j)
            {
                if (pairs.TryGetValue((i, j), out float known)) return known;
                float gap = float.PositiveInfinity;
                foreach (var p in points[i])
                    foreach (var q in points[j]) gap = Mathf.Min(gap, (p - q).sqrMagnitude);
                return pairs[(i, j)] = Mathf.Sqrt(gap);
            }
        }

        internal static IEnumerable<T> Some<T>(IReadOnlyList<T> all, int most)
        {
            int step = Mathf.Max(1, all.Count / most);
            for (int i = 0; i < all.Count; i += step) yield return all[i];
        }

        static Bounds Around(IReadOnlyList<Vector3> points)
        {
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var point in points) bounds.Encapsulate(point);
            return bounds;
        }

        /// <summary>The charms of the original necklace, ready to be placed on a fit.</summary>
        internal List<Charm> SourceCharms(Vector3[] source)
        {
            var charms = CharmsOn(source, pieces.Where(piece => piece.Role == PieceRole.Charm).ToArray(), true);
            foreach (var charm in charms)
            {
                charm.Hangs = HangsDown(charm, Vector3.down);
                charm.Points = charm.Pieces.SelectMany((piece, i) => Samples(piece, charm.Places[i])).ToArray();
                // Choose the same points wherever the necklace is, or the next fit would come out a little different.
                var seen = new HashSet<Vector3Int>();
                var straight = Quaternion.Inverse(cord.transform.rotation);
                charm.Outline = charm.Points.Where(point => seen.Add(Vector3Int.RoundToInt(straight * (point - charm.Anchor) * 10 / charm.Size))).ToArray();
            }
            return charms;
        }

        // A bead has the cord in its middle, and a gem can sit in front of it.
        static bool HangsDown(Charm charm, Vector3 down) => OffCenter(charm) && Vector3.Angle(charm.Center - charm.Anchor, down) < 60;
        static bool OffCenter(Charm charm) => Vector3.Distance(charm.Center, charm.Anchor) > charm.Size * .2f;

        /// <summary>Which way is up on the original necklace. What hangs from it says so better than the loop, which is tilted.</summary>
        static Vector3 UpFrom(IEnumerable<Charm> charms, Vector3 loop)
        {
            var up = charms.Where(OffCenter).Aggregate(Vector3.zero, (sum, charm) => sum + charm.Anchor - charm.Center).normalized;
            return up != Vector3.zero && Vector3.Angle(up, loop) < 60 ? up : loop;
        }

        void AppendCharmSignature(ref Hash128 signature)
        {
            foreach (var piece in pieces.Where(piece => piece.Role == PieceRole.Charm))
            {
                var place = OriginalPlace(piece);
                signature.Append(ref place);
                signature.Append(piece.Renderer.GetInstanceID());
                signature.Append(piece.SourceIndices.ToArray());
                signature.Append(piece.Vertices.ToArray());
            }
        }

        /// <summary>Where the cord holds this charm, on another shape of the cord.</summary>
        static (Vector3 anchor, Vector3 along) On(Charm charm, Vector3[] path, bool open)
        {
            var (a, b, t) = charm.At;
            return (Vector3.Lerp(path[a], path[b], t),
                Vector3.Lerp(CordSections.Tangent(path, a, open), CordSections.Tangent(path, b, open), t).normalized);
        }

        /// <summary>Carry a charm to its place on the fitted cord. It hangs straight down, and leans on the body only where that is in the way.</summary>
        /// <param name="shortMm">Room it still lacks at its best lean, going by the volume.</param>
        Matrix4x4 MoveCharm(Charm charm, Vector3[] source, Vector3[] fitted, CordFitPreview.Layout layout, int index, out float shortMm)
        {
            shortMm = 0;
            var facing = layout.Facing;
            var (_, before) = On(charm, source, OpenCord);
            var (anchor, along) = On(charm, fitted, OpenCord);
            Matrix4x4 To(Quaternion turn) => Matrix4x4.TRS(anchor - turn * charm.Anchor, turn, Vector3.one);
            if (!charm.Hangs) return To(Quaternion.FromToRotation(facing * before, along) * facing);

            // It keeps facing away from the neck when the loop has another shape.
            static Vector3 FromMiddle(Vector3[] path, Vector3 point) => point - path.Aggregate(Vector3.zero, (sum, next) => sum + next) / path.Length;
            Vector3 from = Vector3.ProjectOnPlane(facing * FromMiddle(source, charm.Anchor), Vector3.up), to = Vector3.ProjectOnPlane(FromMiddle(fitted, anchor), Vector3.up);
            facing = Quaternion.AngleAxis(Vector3.SignedAngle(from, to, Vector3.up), Vector3.up) * facing;
            if (layout.Under is not BodyVolume body) return To(facing);

            var outward = Vector3.ProjectOnPlane(body.Outward(anchor), Vector3.up).normalized;
            var side = Vector3.Cross(outward, Vector3.up);
            if (Vector3.Dot(Quaternion.AngleAxis(10, side) * Vector3.down, outward) < 0) side = -side;
            var offsets = Array.ConvertAll(charm.Outline, point => facing * (point - charm.Anchor));
            float request = (RequestedPendantClearanceMm + layout.CharmRoom[index]) * .001f;
            // Leaning looks better than a cord that is pushed off the body, until the charm points away from it.
            static float Effort(float degrees) => degrees * .005f + Mathf.Max(0, degrees - 45) * .2f;
            float Cost(float degrees)
            {
                var lean = Quaternion.AngleAxis(degrees, side);
                float room = float.PositiveInfinity;
                foreach (var offset in offsets) room = Mathf.Min(room, body.Distance(anchor + lean * offset));
                return Mathf.Max(0, request - room) * 1000 + Effort(degrees);
            }
            var costs = new float[19];
            System.Threading.Tasks.Parallel.For(0, costs.Length, step => costs[step] = Cost(step * 5));
            int least = Array.IndexOf(costs, costs.Min());
            float best = least * 5, cost = costs[least];
            for (float step = 2.5f; step > .02f; step *= .5f)
                foreach (float degrees in new[] { best - step, best + step })
                    if (degrees >= 0 && Cost(degrees) is float next && next < cost) (cost, best) = (next, degrees);
            shortMm = cost - Effort(best);
            return To(Quaternion.AngleAxis(best, side) * facing);
        }

        /// <param name="rest">A change of the body only carries the charms along. They keep the turn they have in this fit.</param>
        internal void FitCharms(CordFitPreview preview, Vector3[] source, Vector3[] fitted, FittingSurfacePreview surface, CordFitPreview.Layout layout, CordFitPreview rest)
        {
            preview.Charms = layout.Charms.Select((charm, i) =>
            {
                var (anchor, _) = On(charm, fitted, OpenCord);
                var move = rest == null ? MoveCharm(charm, source, fitted, layout, i, out _)
                    : Matrix4x4.Translate(anchor - rest.Charms[i].Anchor) * rest.Charms[i].Move;
                var parts = charm.Pieces.Select((piece, k) => (piece, undo: charm.Undo[k])).GroupBy(item => item.piece.Renderer)
                    .Select(group => new RigidFitPreview(group.Select(item => item.piece), move * group.First().undo, surface, RequestedPendantClearanceMm)).ToArray();
                return new FittedCharm(charm, parts, move, anchor);
            }).ToArray();
        }

        // Putting them there ----------------------------------------------------

        /// <summary>Meshes besides the cord that hold parts going to different places. Moving their object is not enough, so the fit reshapes them.</summary>
        IEnumerable<Renderer> MeshesToShape(CordFitPreview fit)
        {
            if (fit.Charms.Count == 0) return Enumerable.Empty<Renderer>();
            var parts = fit.RigidParts.ToArray();
            // The meshes of one charm move together.
            var together = fit.Charms.SelectMany(charm => charm.Parts.Select(part => (part, meshes: charm.Parts.Select(other => other.Renderer).ToArray()))).ToDictionary(item => item.part, item => item.meshes);
            var moved = parts.SelectMany(part => BonesOf(part).Select(bone => (bone, part))).ToLookup(item => item.bone, item => item.part);
            bool Alone(RigidFitPreview part) => HasBones(part.Renderer)
                ? BonesOf(part) is { Length: > 0 } bones && bones.All(bone => moved[bone].All(other => other == part) && !BonesOf(cord, PieceRole.Cord).Contains(bone))
                : !pieces.Any(piece => piece.Role != PieceRole.Ignore && !together[part].Contains(piece.Renderer) && Follows(piece, part.Renderer.transform));
            bool Follows(NecklacePiece piece, Transform node) => piece.Renderer.transform.IsChildOf(node) || BonesOf(piece.Renderer, piece.SourceIndices).Any(bone => bone.IsChildOf(node));
            // Something else in the same mesh has to stay where it is.
            bool Whole(RigidFitPreview part) => pieces.Where(piece => piece.Renderer == part.Renderer).Sum(piece => piece.SourceIndices.Count) == part.SourceIndices.Count;
            return fit.Charms.SelectMany(charm => charm.Parts).Where(part => part.Renderer != cord && (!Whole(part) || !Alone(part))).Select(part => part.Renderer).Distinct();
        }

        /// <summary>A mesh that the fit reshapes, besides the cord.</summary>
        readonly struct ShapedMesh
        {
            internal readonly Renderer Renderer;
            internal readonly Mesh Mesh;
            internal readonly PlacedCord Placed;
            internal ShapedMesh(Renderer renderer, Mesh mesh, PlacedCord placed) => (Renderer, Mesh, Placed) = (renderer, mesh, placed);
        }

        /// <summary>Do this before anything moves, and <see cref="Rebind"/> each mesh afterwards.</summary>
        ShapedMesh[] ShapeOthers(CordFitPreview fit) => MeshesToShape(fit).ToArray().Select(renderer =>
        {
            var mesh = Instantiate(SharedMesh(renderer));
            var placed = PlaceMesh(renderer, fit);
            ShapeMesh(renderer, mesh, fit, placed);
            mesh.name = renderer.name;
            return new ShapedMesh(renderer, mesh, placed);
        }).ToArray();

        static Mesh ShapeOf(Renderer renderer, ShapedMesh[] others) =>
            others.FirstOrDefault(shaped => shaped.Renderer == renderer).Mesh is Mesh shape && shape ? shape : SharedMesh(renderer);

        static void Discard(IEnumerable<ShapedMesh> meshes)
        {
            foreach (var shaped in meshes ?? Array.Empty<ShapedMesh>()) if (shaped.Mesh && !UnityEditor.AssetDatabase.Contains(shaped.Mesh)) Object.DestroyImmediate(shaped.Mesh);
        }

        /// <summary>Objects of charms that move as a whole, the innermost first.</summary>
        IEnumerable<(Transform node, RigidFitPreview part)> CharmRoots(CordFitPreview fit)
        {
            if (fit.Charms.Count == 0) return Enumerable.Empty<(Transform, RigidFitPreview)>();
            var shaped = MeshesToShape(fit).ToHashSet();
            return fit.Charms.SelectMany(charm => charm.Parts).Where(part => part.Renderer != cord && !shaped.Contains(part.Renderer) && !HasBones(part.Renderer))
                .Select(part => (part.Renderer.transform, part)).OrderByDescending(item => Depth(item.transform));
        }
    }
}
