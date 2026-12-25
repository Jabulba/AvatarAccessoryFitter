using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class CordFitPreview
    {
        /// <summary>A pendant pulls the cord to a point at its loop. That corner is expected.</summary>
        internal bool UnderLoad(int section) => layout.EndTurn.HasValue && Pendant != null &&
            Vector3.Distance(Path[section], Front) < .02f;
    }

    // Fitting on a humanoid avatar. The skeleton says where the neck is, so the
    // necklace can start anywhere and at any loop size. Without a skeleton, or
    // without a neck in the chosen surface, the fitter falls back to CordDrape, which starts from the necklace's position.
    public sealed partial class NecklaceFitter
    {
        sealed class BodyCache
        {
            /// <summary>The meshes this was made from, and with the chosen amounts of fur.</summary>
            internal Hash128 Meshes, Signature;
            internal BodyVolume Bare;
            internal IReadOnlyList<FittingSurfaceTriangle> Skin;
            internal BodyVolume.Fur Fur;
            internal readonly Dictionary<GameObject, BodyVolume.Fur> Sunk = new();
            internal GameObject Source;
            /// <summary>The tallest mesh, which is the body itself.</summary>
            internal GameObject Body;
            /// <summary>What holds the cord and the pendant. This is one and the same unless they are set to different amounts of fur.</summary>
            internal BodyVolume Volume, PendantVolume;
            internal FittingSurfacePreview Support, PendantSupport;
        }

        BodyCache lastBody;

        AvatarNeck? lastNeck;

        AvatarNeck? NeckFor(FittingSurfacePreview surface)
        {
            var neck = AvatarNeck.Find(surface.Selections.Select(s => s.Source).Append(necklace));
            return neck is AvatarNeck now && lastNeck is AvatarNeck last && now.SamePlace(last) ? last : lastNeck = neck;
        }

        /// <summary>The body around the avatar's neck, or null when the surface does not include one.</summary>
        BodyCache BodyFor(FittingSurfacePreview surface)
        {
            if (NeckFor(surface) is not AvatarNeck neck)
            {
                lastBody = null;
                return null;
            }
            var meshes = surface.Signature;
            neck.Append(ref meshes);
            foreach (var selection in surface.Selections) meshes.Append(FurOn(selection.Source) < 1 ? 1 : 0);
            var signature = meshes;
            AppendFur(ref signature, surface);
            var cached = lastBody;
            if (cached == null || cached.Meshes != meshes)
            {
                lastBody = cached = new BodyCache { Meshes = meshes, Source = surface.Selections.Where(s => s.Problem == null).Select(s => s.Source).FirstOrDefault() };
                var (main, skin, clothes, sunk) = Layers(surface);
                (cached.Body, cached.Skin) = (main, skin);
                var volume = new BodyVolume(neck, sunk.Count == 0 ? surface.Triangles : skin.Concat(clothes).ToList(), clothes, surface.Triangles);
                if (new NecklaceDrape(volume, false).HasNeck) cached.Bare = volume;
                if (cached.Bare != null)
                    foreach (var (source, faces) in sunk) cached.Sunk.Add(source, volume.Measure(faces));
            }
            if (cached.Bare == null) return null;
            if (cached.Volume == null || cached.Signature != signature)
            {
                cached.Signature = signature;
                (cached.Volume, cached.PendantVolume) = Furry(cached);
                cached.Support = FittingSurfacePreview.Layer(cached.Volume.Skin, cached.Source);
                cached.PendantSupport = cached.PendantVolume == cached.Volume ? cached.Support
                    : FittingSurfacePreview.Layer(cached.PendantVolume.Skin, cached.Source);
            }
            return cached.Support.Triangles.Count == 0 ? null : cached;
        }

        (BodyVolume cord, BodyVolume pendant) Furry(BodyCache cache)
        {
            float width = cache.Bare.Frame.Shoulders;
            var sunk = cache.Sunk.Select(item => (item.Value, FurOn(item.Key))).ToList();
            BodyVolume On(float amount) => cache.Bare.With(amount > 0 ? cache.Fur ??= cache.Bare.Measure(cache.Skin) : null,
                FurRise(amount) * width, FurAtBack, sunk);
            var cord = On(Fur);
            return (cord, PendantFur == Fur ? cord : On(PendantFur));
        }

        /// <summary>Split what was chosen into the body itself, which is the tallest mesh, clothing, and fur the necklace may sink into.
        /// Clothing is there on purpose, so it is never treated as fur.</summary>
        (GameObject main, List<FittingSurfaceTriangle> skin, List<FittingSurfaceTriangle> clothes, List<(GameObject, List<FittingSurfaceTriangle>)> sunk) Layers(FittingSurfacePreview surface)
        {
            static List<FittingSurfaceTriangle> Faces(IEnumerable<FittingSurfacePiece> pieces) => pieces.SelectMany(piece => piece.Faces).ToList();
            var meshes = surface.Selections.Select(selection => (selection.Source, Pieces: selection.Pieces.Where(piece => piece.Included && piece.Usable).ToList()))
                .Where(mesh => mesh.Pieces.Count > 0)
                .OrderByDescending(mesh => mesh.Pieces.Max(piece => piece.Bounds.max.y) - mesh.Pieces.Min(piece => piece.Bounds.min.y)).ToList();
            var worn = meshes.Skip(1).ToList();
            return (meshes.Select(mesh => mesh.Source).FirstOrDefault(), Faces(meshes.Take(1).SelectMany(mesh => mesh.Pieces)),
                Faces(worn.Where(mesh => FurOn(mesh.Source) >= 1).SelectMany(mesh => mesh.Pieces)),
                worn.Where(mesh => FurOn(mesh.Source) < 1).Select(mesh => (mesh.Source, Faces(mesh.Pieces))).ToList());
        }

        /// <summary>The surfaces that carry the cord and the pendant. On an avatar they leave out fur the necklace sinks into.</summary>
        (FittingSurfacePreview cord, FittingSurfacePreview pendant) SupportFor(FittingSurfacePreview surface) =>
            BodyFor(surface) is BodyCache body ? (body.Support, body.PendantSupport) : (surface, surface);

        CordFitPreview Hang(BodyVolume body, BodyVolume under, CordSections sections, FittingSurfacePreview support,
            IReadOnlyList<int> indices, IReadOnlyList<int> triangles, Vector3[] marks, PendantPlacement pendant,
            float dropMm, float shiftMm, Vector3[] points = null, bool rough = false, float nudge = 0, bool newFur = false, IReadOnlyList<Charm> charms = null)
        {
            var frame = body.Frame;
            var source = sections.SourcePath;
            var drape = new NecklaceDrape(body, pendant != null);
            var origin = marks[(int)CordLandmark.Front];
            var back = marks[(int)CordLandmark.Back];
            float radius = sections.Radii.Max() + RequestedClearanceMm * .001f;

            // Hang the pendant by its attachment, whatever pose the necklace was left in.
            points ??= pendant?.OriginalPoints(Samples);
            charms ??= SourceCharms(source);
            var up = Vector3.up;
            if (points != null)
            {
                var bounds = new Bounds(points[0], Vector3.zero);
                foreach (var p in points) bounds.Encapsulate(p);
                if ((origin - bounds.center).sqrMagnitude > 1e-8f) up = (origin - bounds.center).normalized;
            }
            else
            {
                // The marks lie on the loop. Its plane shows which way is up.
                var normal = Vector3.Cross(marks[(int)CordLandmark.RightShoulder] - marks[(int)CordLandmark.LeftShoulder], origin - back).normalized;
                if (normal != Vector3.zero) up = UpFrom(charms, normal.y < 0 ? -normal : normal);
            }
            var ahead = Vector3.ProjectOnPlane(origin - back, up);
            if (ahead == Vector3.zero) ahead = Vector3.ProjectOnPlane(frame.Forward, up);
            var facing = Quaternion.LookRotation(frame.Forward, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(ahead, up));

            foreach (var charm in charms) charm.Hangs = HangsDown(charm, Quaternion.Inverse(facing) * Vector3.down);

            float height = drape.NeckCenter.y - DefaultDrop(drape, source, facing) - dropMm * .001f;
            // Stay on the chest, even for an extreme request.
            height = Mathf.Max(height, Mathf.Lerp(frame.Neck.y, frame.Hips.y, .8f));
            var attachment = drape.Attachment(height, shiftMm * .001f, radius);
            var turn = facing;
            if (pendant != null) attachment = Lean(under, pendant, points, attachment, facing, rough, ref nudge, out turn);

            var barrel = ClaspPiece();
            var place = barrel == null ? default : ClaspSource(barrel);
            var arc = LoopCurve.Along(source);
            int front = Polyline.Nearest(source, origin);
            float gap = OpenCord ? arc[^1] - arc[^2] : 0;
            float sourceLength = arc[^1];
            // Distance from the attachment in section order. The ends of an
            // open front sit on either side of the attachment.
            float zero = EndsAtPendant ? -gap * .5f : arc[front];
            float claspAt = -1, claspHalf = 0, claspRadius = radius;
            if (barrel != null)
            {
                var middle = place.MultiplyPoint3x4(barrel.Bounds.center);
                var (a, b, t) = Polyline.Locate(source, middle, false, out _);
                claspAt = Mathf.Repeat(Mathf.Lerp(arc[a], arc[a] + Vector3.Distance(source[a], source[b]), t) - zero, sourceLength);
                var axis = (source[b] - source[a]).normalized;
                var center = Vector3.Lerp(source[a], source[b], t);
                foreach (var vertex in barrel.Vertices)
                {
                    var p = place.MultiplyPoint3x4(vertex) - center;
                    float along = Vector3.Dot(p, axis);
                    claspHalf = Mathf.Max(claspHalf, Mathf.Abs(along));
                    claspRadius = Mathf.Max(claspRadius, (p - axis * along).magnitude + RequestedClaspClearanceMm * .001f);
                }
            }

            // Sections run over either shoulder first, depending on how the cord was modelled.
            int quarter = (front + Mathf.Max(1, source.Length / 8)) % source.Length;
            bool rightFirst = Vector3.Dot(facing * (source[quarter] - source[front]), frame.Right) >= 0;

            float length = sourceLength;
            var extra = new float[0];
            float Offset(float fraction)
            {
                float more = extra.Length == 0 ? 0 : extra[Mathf.RoundToInt(fraction * extra.Length) % extra.Length];
                if (claspAt < 0) return radius + more;
                float distance = Mathf.Abs((rightFirst ? fraction : 1 - fraction) * length - Stretch(claspAt, length));
                return more + Mathf.Lerp(claspRadius, radius, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(claspHalf, claspHalf + .04f, distance)));
            }
            var loop = drape.Solve(attachment, Offset);
            // The clasp keeps its size while the loop grows, so its share of the loop depends on the result.
            length = new LoopCurve(loop).Length;
            if (claspAt >= 0) drape.Relax(loop, Offset, 100);

            // Every part of the cord stretches evenly. Only an opening keeps its length.
            float Stretch(float distance, float total)
            {
                if (gap == 0) return distance * total / sourceLength;
                float scale = (total - gap) / (sourceLength - gap);
                if (EndsAtPendant) return distance <= gap * .5f ? distance : gap * .5f + (distance - gap * .5f) * scale;
                float before = Mathf.Repeat(arc[^2] - zero, sourceLength);
                return distance <= before ? distance * scale :
                    distance <= before + gap ? before * scale + distance - before : (distance - gap) * scale + gap;
            }

            Quaternion? endTurn = turn;
            Vector3[] Follow()
            {
                var curve = new LoopCurve(loop);
                length = curve.Length;
                var path = new Vector3[source.Length];
                for (int i = 0; i < path.Length; i++)
                {
                    float distance = Stretch(Mathf.Repeat(arc[i] - zero, sourceLength), length);
                    path[i] = curve.At(rightFirst ? distance : length - distance);
                }
                if (EndsAtPendant)
                {
                    path[0] = attachment + turn * (source[0] - origin);
                    path[^1] = attachment + turn * (source[^1] - origin);
                }
                else if (pendant != null) path[front] = attachment;
                if (barrel != null && !OpenCord) Straighten(path, source, arc, Mathf.Repeat(claspAt + zero, sourceLength), claspHalf);
                return path;
            }
            var fitted = Follow();

            int Extreme(int side)
            {
                // The shoulder is where the cord crosses beside the neck.
                int best = -1;
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < fitted.Length; i++)
                {
                    var p = fitted[i] - drape.NeckCenter;
                    if (Vector3.Dot(p, frame.Right) * side <= 0) continue;
                    float off = Mathf.Abs(Vector3.Dot(p, frame.Forward));
                    if (off >= nearest) continue;
                    nearest = off;
                    best = i;
                }
                return best < 0 ? front : best;
            }
            int rear = Polyline.Nearest(source, back);
            var landmarks = new[] { front, Extreme(1), rear, Extreme(-1) };

            var layout = new CordFitPreview.Layout
            {
                Source = origin,
                Origin = attachment - frame.Right * Vector3.Dot(attachment - frame.Neck, frame.Right),
                Right = frame.Right,
                Forward = frame.Forward,
                Facing = facing,
                EndTurn = endTurn,
                Charms = charms,
                Under = under,
                CharmRoom = new float[charms.Count],
                UnderSurface = pendant?.Surface ?? lastBody?.PendantSupport ?? support,
                Drag = (drop, shift, fur) => Hang(fur?.cord ?? body, fur?.pendant ?? under, sections, support, indices, triangles, marks,
                    PendantAt(marks[(int)CordLandmark.Front], pendant?.Surface ?? support, FindSwingPivot()), drop, shift, points, true,
                    fur == null ? nudge : 0, fur != null, charms)
            };

            // The volume is accurate to a fraction of a cell. Measure the exact surface,
            // hold the cord farther out wherever it is short, and let it settle again.
            // While the amount of fur changes, only the volume is up to date.
            var index = newFur ? null : support.ClearanceIndex;
            var known = new KnownGaps();
            var knownCharms = charms.Select(_ => new KnownGaps()).ToArray();
            (Vector3[] vertices, ClearanceReading least, ClearanceReading[] faces)? measured = null;
            var edges = CordEdges(sections, triangles, fitted);
            var claspPoints = barrel == null ? null : Samples(barrel, place);
            for (int pass = 0; pass < (rough ? 1 : 14); pass++)
            {
                var missing = new float[fitted.Length];
                var vertices = sections.Bend(fitted, out _, EndsAtPendant ? turn : null, facing);
                var gaps = Gaps(body, index, edges.Select(e => Vector3.Lerp(vertices[e.a], vertices[e.b], e.t)).ToArray(), RequestedClearanceMm, known);
                for (int i = 0; i < gaps.Length; i++)
                {
                    float shortfall = RequestedClearanceMm + Margin - gaps[i];
                    if (shortfall <= 0) continue;
                    // Far from both ends, the edge only rises enough if both of them do.
                    if (edges[i].t < .75f) Miss(edges[i].a, shortfall);
                    if (edges[i].t > .25f) Miss(edges[i].b, shortfall);
                }
                if (barrel != null)
                {
                    var move = MoveClasp(barrel, place, source, (Vector3[])fitted.Clone(), front, facing);
                    float shortfall = RequestedClaspClearanceMm + Margin - Gaps(body, index, claspPoints.Select(move.MultiplyPoint3x4).ToArray(), RequestedClaspClearanceMm).Min();
                    var middle = move.MultiplyPoint3x4(place.MultiplyPoint3x4(barrel.Bounds.center));
                    float reach = claspHalf + .004f;
                    int count = fitted.Length;
                    for (int i = 0; shortfall > 0 && i < count; i++)
                    {
                        if (Vector3.Distance(fitted[i], middle) > reach) continue;
                        // The tube runs straight through the barrel, so the sections beside it decide where it sits.
                        foreach (int near in new[] { (i + count - 1) % count, i, (i + 1) % count })
                            missing[near] = Mathf.Max(missing[near], shortfall);
                    }
                }
                // A charm leans farther where the exact surface is closer than the volume. Only what leaning cannot solve pushes the cord.
                var held = new float[fitted.Length];
                bool leans = false;
                for (int c = 0; c < charms.Count; c++)
                {
                    var charm = charms[c];
                    var move = MoveCharm(charm, source, fitted, layout, c, out float stuck);
                    float shortfall = RequestedPendantClearanceMm + Margin - Gaps(under, newFur ? null : layout.UnderSurface.ClearanceIndex,
                        Array.ConvertAll(rough ? charm.Outline : charm.Points, move.MultiplyPoint3x4), RequestedPendantClearanceMm, knownCharms[c]).Min();
                    if (shortfall <= Margin * .5f) continue;
                    if (charm.Hangs && layout.CharmRoom[c] < under.Cell * 1000)
                    {
                        layout.CharmRoom[c] += shortfall;
                        leans = true;
                        shortfall = Mathf.Min(shortfall, stuck);
                    }
                    if (shortfall <= 0) continue;
                    var (anchor, _) = On(charm, fitted, OpenCord);
                    if (charm.At.t < 1) held[charm.At.a] = Mathf.Max(held[charm.At.a], shortfall);
                    if (charm.At.t > 0) held[charm.At.b] = Mathf.Max(held[charm.At.b], shortfall);
                    for (int i = 0; i < fitted.Length; i++)
                        if (Vector3.Distance(fitted[i], anchor) < .004f) held[i] = Mathf.Max(held[i], shortfall);
                }
                if (!leans && missing.All(m => m < Margin * .5f) && held.All(m => m < Margin * .5f))
                {
                    if (rough) break;
                    // A sharp ridge can still reach the middle of a face. Only the exact measurement sees that.
                    var least = index.Measure(vertices, triangles, RequestedClearanceMm, out var faces);
                    measured = (vertices, least, faces);
                    if (least.Passes) break;
                    for (int i = 0; i < faces.Length; i++)
                        for (int corner = 0; !faces[i].Passes && corner < 3; corner++)
                            Miss(triangles[3 * i + corner], (float)faces[i].ShortfallMm + Margin * .5f);
                }

                void Miss(int vertex, float shortfall)
                {
                    int section = sections.SectionOf(vertex);
                    missing[section] = Mathf.Max(missing[section], shortfall);
                }

                // The front of the cord is held by the pendant. If it stays short, only moving both out can help.
                if (pendant != null && pass > 2)
                {
                    float wedged = EndsAtPendant ? Mathf.Max(missing[0], missing[^1]) : missing[front];
                    attachment += frame.Forward * (wedged * .001f);
                    nudge += wedged * .001f;
                    loop[0] = attachment;
                }

                // Beside a sharp ridge the cord also slides along, so a push gains less than it asks for. Insist when a gap stays short.
                float effort = Mathf.Max(1, pass - 1) * .001f;
                if (extra.Length == 0) extra = new float[loop.Length];
                for (int j = 0; j < extra.Length; j++)
                {
                    const float ease = .03f;
                    float push = 0, share = 0;
                    for (int i = 0; i < missing.Length; i++)
                    {
                        float distance = missing[i] == 0 && held[i] == 0 ? ease : Vector3.Distance(loop[j], fitted[i]);
                        if (distance >= ease) continue;
                        float near = Mathf.SmoothStep(1, 0, distance / ease);
                        push = Mathf.Max(push, Mathf.Max(missing[i] * effort, held[i] * .001f) * near);
                        share = Mathf.Max(share, near);
                    }
                    if (share == 0) continue;
                    // Where the cord hangs free of the volume, start from the cord. A push below it would move nothing.
                    float slack = Mathf.Max(0, body.Distance(loop[j]) - Offset((float)j / extra.Length));
                    // The drape is already close. A long push means there is no way out here.
                    extra[j] = Mathf.Min(extra[j] + slack * share + push, body.Cell * 4);
                }
                drape.Relax(loop, Offset, 60);
                fitted = Follow();
            }
            var fit = new CordFitPreview(this, fitted, sections, landmarks, support, indices, triangles, pendant, layout);
            // Measuring takes long, and this shape was just measured.
            if (measured is { } last && last.vertices.AsSpan().SequenceEqual(fit.Vertices.ToArray())) fit.Measured(last.least, last.faces);
            return fit;
        }

        // Millimeters beyond the request, to cover what lies between the points checked while fitting.
        const float Margin = .1f;

        // Every cord edge, sampled finely enough that the body cannot poke through between samples.
        internal static List<(int a, int b, float t)> CordEdges(CordSections sections, IReadOnlyList<int> triangles, Vector3[] path)
        {
            var seen = new HashSet<(int, int)>();
            var points = new List<(int, int, float)>();
            for (int i = 0; i < triangles.Count; i++)
            {
                int a = triangles[i], b = triangles[i % 3 == 2 ? i - 2 : i + 1];
                if (!seen.Add(a < b ? (a, b) : (b, a))) continue;
                float length = Vector3.Distance(path[sections.SectionOf(a)], path[sections.SectionOf(b)]);
                int steps = Mathf.Clamp(Mathf.CeilToInt(length / Spacing), 1, 60);
                for (int j = 0; j < steps; j++) points.Add((a, b, (float)j / steps));
            }
            return points;
        }

        // A sharp point of the body between two samples looks farther away than it is.
        // At this spacing the error stays within the margin.
        const float Spacing = .0006f;

        sealed class KnownGaps
        {
            internal Vector3[] Points;
            internal float[] Mm;
        }

        /// <summary>Distance to the body in millimeters. Exact only for points that can be closer than the request.</summary>
        /// <remarks>A gap shrinks by no more than the point moved. With <paramref name="known"/>, a point that must still be
        /// far enough gets that lower bound instead of being measured again. Without <paramref name="index"/> all of it is approximate.</remarks>
        static float[] Gaps(BodyVolume body, ClearanceSurface index, Vector3[] points, float requestMm, KnownGaps known = null)
        {
            var result = new float[points.Length];
            var close = new List<int>();
            System.Threading.Tasks.Parallel.For(0, points.Length, i => result[i] = body.Distance(points[i]) * 1000);
            if (index == null) return result;
            if (known != null && known.Points == null)
            {
                known.Points = new Vector3[points.Length];
                known.Mm = new float[points.Length];
                Array.Fill(known.Mm, float.NegativeInfinity);
            }
            for (int i = 0; i < points.Length; i++)
            {
                if (result[i] >= requestMm + body.Cell * 3000) continue;
                float least = known == null ? 0 : known.Mm[i] - Vector3.Distance(points[i], known.Points[i]) * 1000;
                if (known != null && least > requestMm + Margin + .01f) result[i] = least;
                else close.Add(i);
            }
            var exact = index.Probe(close.Select(i => points[i]).ToArray());
            for (int i = 0; i < exact.Length; i++)
            {
                result[close[i]] = exact[i];
                if (known == null) continue;
                known.Points[close[i]] = points[close[i]];
                known.Mm[close[i]] = exact[i];
            }
            return result;
        }

        // Sampling an ornament takes longer than fitting it. Its shape does not change while dragging.
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<NecklacePiece, SampledPiece> samples = new();

        sealed class SampledPiece
        {
            internal Vector3 Scale;
            internal Vector3[] Points;
        }

        Vector3[] Samples(NecklacePiece piece, Matrix4x4 place)
        {
            var scale = place.lossyScale;
            if (!samples.TryGetValue(piece, out var sampled) || sampled.Scale != scale)
            {
                var inverse = place.inverse;
                sampled = new SampledPiece
                {
                    Scale = scale,
                    Points = System.Array.ConvertAll(Dense(piece.Vertices.Select(place.MultiplyPoint3x4).ToArray(), piece.Triangles), inverse.MultiplyPoint3x4)
                };
                samples.Remove(piece);
                samples.Add(piece, sampled);
            }
            return System.Array.ConvertAll(sampled.Points, place.MultiplyPoint3x4);
        }

        /// <summary>Points all over a rigid part.</summary>
        static Vector3[] Dense(Vector3[] vertices, IReadOnlyList<int> triangles)
        {
            var seen = new HashSet<Vector3Int>();
            var points = new List<Vector3>();
            void Add(Vector3 p) { if (seen.Add(Vector3Int.RoundToInt(p / (Spacing * .5f)))) points.Add(p); }
            foreach (var p in vertices) Add(p);
            for (int i = 0; i < triangles.Count; i += 3)
            {
                Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                float longest = Mathf.Max(Vector3.Distance(a, b), Mathf.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                int steps = Mathf.Min(80, Mathf.CeilToInt(longest / Spacing));
                for (int u = 0; u <= steps; u++)
                for (int v = 0; u + v <= steps; v++)
                    if (steps > 1) Add(a + (b - a) * ((float)u / steps) + (c - a) * ((float)v / steps));
            }
            return points.ToArray();
        }

        // Keep the necklace's own proportions on a thin or a thick neck, within a wearable range.
        static float DefaultDrop(NecklaceDrape drape, Vector3[] source, Quaternion facing)
        {
            float low = float.PositiveInfinity, high = float.NegativeInfinity, length = 0;
            for (int i = 0; i < source.Length; i++)
            {
                float y = (facing * source[i]).y;
                low = Mathf.Min(low, y);
                high = Mathf.Max(high, y);
                length += Vector3.Distance(source[i], source[(i + 1) % source.Length]);
            }
            float proportion = (high - low) / (length / (2 * Mathf.PI));
            return Mathf.Min(drape.NeckRadius * Mathf.Clamp(proportion, .8f, 2f), drape.Shoulders * .42f);
        }

        // Rest the pendant against the chest. It hangs straight down where there is
        // room and leans on the body where the chest slopes out below the attachment.
        static Vector3 Lean(BodyVolume body, PendantPlacement pendant, Vector3[] points, Vector3 attachment, Quaternion facing,
            bool rough, ref float nudge, out Quaternion turn)
        {
            var frame = body.Frame;
            float clearance = pendant.RequestMm * .001f;
            var offsets = points.Select(p => facing * (p - pendant.Source)).ToArray();
            // Leaning only needs the outline. The exact check below uses every point.
            var seen = new HashSet<Vector3Int>();
            var local = offsets.Where(p => seen.Add(Vector3Int.RoundToInt(p / .004f))).ToArray();

            float Room(float degrees, float ahead)
            {
                var lean = Quaternion.AngleAxis(-degrees, frame.Right);
                var at = attachment + frame.Forward * ahead;
                float room = float.PositiveInfinity;
                foreach (var p in local) room = Mathf.Min(room, body.Distance(at + lean * p));
                return room - clearance;
            }

            float Ahead(float degrees)
            {
                float ahead = 0;
                for (int i = 0; i < 12; i++)
                {
                    float room = Room(degrees, ahead);
                    if (room >= -.00005f) break;
                    ahead -= room;
                }
                return ahead;
            }

            // Standing off the chest looks worse than leaning on it.
            float Cost(float degrees) => Ahead(degrees) * 1000 + degrees * .08f;
            float best = 0, cost = Cost(0);
            var costs = new float[19];
            System.Threading.Tasks.Parallel.For(1, costs.Length, step => costs[step] = Cost(step * 5));
            for (int step = 1; step < costs.Length; step++)
                if (costs[step] < cost) (cost, best) = (costs[step], step * 5);
            for (float step = 2.5f; step > .3f; step *= .5f)
            {
                float middle = best;
                Try(middle - step);
                Try(middle + step);
            }
            void Try(float degrees)
            {
                if (degrees < 0) return;
                float candidate = Cost(degrees);
                if (candidate >= cost) return;
                cost = candidate;
                best = degrees;
            }

            turn = Quaternion.AngleAxis(-best, frame.Right) * facing;
            pendant.Face(turn);
            attachment += frame.Forward * Ahead(best);
            // While dragging, keep the last exact correction so that the pendant does not jump on release.
            if (rough) return attachment + frame.Forward * nudge;
            var settled = attachment;
            var rest = Quaternion.AngleAxis(-best, frame.Right);
            var placed = offsets.Select(p => rest * p).ToArray();
            for (int i = 0; i < 8; i++)
            {
                var gaps = Gaps(body, pendant.Surface.ClearanceIndex, placed.Select(p => attachment + p).ToArray(), pendant.RequestMm);
                float room = gaps.Min() - pendant.RequestMm - Margin;
                if (room >= 0) break;
                attachment += frame.Forward * (-room * .001f);
                // Moving away only opens the gap. Points this far off can no longer touch.
                if (i == 0) placed = placed.Where((_, j) => gaps[j] < pendant.RequestMm + body.Cell * 1000).ToArray();
            }
            nudge = Vector3.Dot(attachment - settled, frame.Forward);
            return attachment;
        }

        // A barrel cannot bend. Run the tube straight through it.
        static void Straighten(Vector3[] fitted, Vector3[] source, float[] arc, float at, float half)
        {
            int n = fitted.Length;
            float total = arc[^1];
            float Offset(int i) => Mathf.Repeat(arc[i] - at + total * .5f, total) - total * .5f;
            var inside = Enumerable.Range(0, n).Where(i => Mathf.Abs(Offset(i)) <= half).OrderBy(Offset).ToArray();
            if (inside.Length == 0) return;
            int before = (inside[0] + n - 1) % n, after = (inside[^1] + 1) % n;
            float start = Offset(before), end = Offset(after);
            foreach (int i in inside) fitted[i] = Vector3.Lerp(fitted[before], fitted[after], Mathf.InverseLerp(start, end, Offset(i)));
        }
    }
}
