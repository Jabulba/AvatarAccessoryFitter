using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        // Reproduce only the transform chain and skinning inputs. A candidate
        // must not swap scene references, touch prefabs or create Undo entries.
        sealed partial class CandidatePose : IDisposable
        {
            readonly Dictionary<Transform, Transform> nodes = new();

            internal Transform Copy(Transform source)
            {
                if (!source) return null;
                if (nodes.TryGetValue(source, out var node)) return node;
                node = EditorUtility.CreateGameObjectWithHideFlags("Fit pose", HideFlags.HideAndDontSave).transform;
                nodes.Add(source, node);
                node.SetParent(Copy(source.parent), false);
                node.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
                node.localScale = source.localScale;
                return node;
            }

            SkinnedMeshRenderer CopySkin(SkinnedMeshRenderer skin, Mesh mesh)
            {
                var copy = Copy(skin.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
                copy.quality = skin.quality;
                copy.sharedMesh = mesh;
                copy.bones = skin.bones.Select(Copy).ToArray();
                copy.rootBone = Copy(skin.rootBone);
                for (int i = 0; i < mesh.blendShapeCount; i++) copy.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                return copy;
            }

            /// <summary>A hidden copy of a skinned mesh, posed like the original.</summary>
            internal SkinnedMeshRenderer Still(SkinnedMeshRenderer skin)
            {
                var copy = CopySkin(skin, skin.sharedMesh);
                copy.enabled = false;
                return copy;
            }

            internal Vector3[] Pose(Renderer renderer, Mesh mesh)
            {
                if (renderer is not SkinnedMeshRenderer skin) return mesh.vertices;
                var copy = CopySkin(skin, mesh);
                copy.enabled = false;
                return NecklacePiece.CapturePose(copy);
            }

            public void Dispose()
            {
                foreach (var node in nodes.Values)
                    if (node && !node.parent) DestroyImmediate(node.gameObject);
            }
        }

        /// <param name="pressed">The fur over the necklace gets pressed, see <see cref="PressesFur"/>.</param>
        internal BakeReview ReviewFit(CordFitPreview preview, bool pressed = false)
        {
            Mesh mesh = null;
            ShapedMesh[] others = null;
            try
            {
                mesh = Instantiate(SourceMesh(cord));
                var placed = PlaceCord(preview);
                ShapeCord(mesh, preview, placed);
                others = ShapeOthers(preview);
                using var candidate = new CandidatePose();
                PlaceParts(preview, candidate.Copy);
                Rebind(cord, mesh, placed, candidate.Copy);
                foreach (var shaped in others) Rebind(shaped.Renderer, shaped.Mesh, shaped.Placed, candidate.Copy);
                return MeasureOutput(preview, candidate.Pose(cord, mesh), candidate, others, pressed, out _);
            }
            catch (Exception error)
            {
                return new BakeReview { HardStop = "Cannot generate a usable mesh. " + error.Message };
            }
            finally
            {
                if (mesh) DestroyImmediate(mesh);
                Discard(others);
            }
        }

        // Measure the candidate before consent, then the live assignment
        // independently. Only the second report belongs to the saved version.
        BakeReview MeasureOutput(CordFitPreview preview, Vector3[] pose, CandidatePose candidate, ShapedMesh[] others, bool pressed, out double measuredMm)
        {
            BakeReview result = new(), review = result;
            Transform Node(Transform node) => candidate == null ? node : candidate.Copy(node);
            var world = preview.SourceIndices.Select(i => Node(cord.transform).TransformPoint(pose[i])).ToArray();
            CheckCordShape(preview, world, review);
            if (review.HardStop != null) throw new InvalidOperationException(review.HardStop);
            var charms = preview.Charms.SelectMany(charm => charm.Parts).ToArray();
            // Several parts can share one mesh.
            var poses = new Dictionary<Renderer, Vector3[]>();
            ClearanceSurface surface = preview.ClearanceIndex, under = (preview.Pendant ?? charms.FirstOrDefault())?.ClearanceIndex;
            bool sameBody = true;
            if (candidate == null)
            {
                var live = CaptureFittingSurface();
                if (!live.HasUsableSurface)
                {
                    var invalid = live.Selections.Where(s => s.Problem != null || s.Unresolved.Count > 0)
                        .Select(s => s.Label + " · " + (s.Problem ?? string.Join(" ", s.Unresolved)));
                    throw new InvalidOperationException("Check the fitting surface after placement. " +
                        string.Join(" ", invalid));
                }
                var (support, pendantSupport) = SupportFor(live);
                surface = support.ClearanceIndex;
                under = pendantSupport.ClearanceIndex;
                sameBody = preview.RestsOn(support) && (preview.Pendant ?? charms.FirstOrDefault())?.RestsOn(pendantSupport) != false;
            }
            // The result should be the preview up to rounding, on the same body. Then one measurement is enough for all of them.
            var reading = sameBody && Matches(world, preview.Vertices) ? Gap(preview.Clearance, preview.Vertices, preview.Triangles, () => preview.FaceClearances)
                : GapTo(world, preview.Triangles, preview.RequestedClearanceMm);
            measuredMm = reading.MeasuredMm;
            review.CheckClearance("Cord", reading);
            var path = preview.MeasuredPath(world);
            CheckPath(path, review);
            CheckPart("Clasp", preview.Clasp);
            CheckPart("Pendant", preview.Pendant);
            // Each charm can have the same problem. One message about the worst of them is enough.
            var problems = new BakeReview();
            foreach (var charm in charms) CheckPart("Charm", charm, problems);
            review = result;
            foreach (var same in problems.FailedChecks.GroupBy(failure => failure.Check))
                review.Fail(same.OrderByDescending(failure => Math.Abs(failure.MeasuredMm - failure.RequestedMm)).First());
            return review;

            ClearanceReading GapTo(IReadOnlyList<Vector3> points, IReadOnlyList<int> triangles, float requestedMm, bool hanging = false)
            {
                var measured = (hanging ? under : surface).Measure(points, triangles, requestedMm);
                return Gap(measured.Least, points, triangles, () => measured.Readings, hanging);
            }

            // Pressed fur only makes more room, so a gap that is large enough stays that way.
            ClearanceReading Gap(ClearanceReading least, IReadOnlyList<Vector3> points, IReadOnlyList<int> triangles, Func<IReadOnlyList<ClearanceReading>> faces, bool hanging = false) =>
                least.Passes || !pressed ? least : ReviewFur(preview).Measure(points, triangles, least.RequestedMm, faces(), hanging).OrderBy(face => face.MeasuredMm).First();

            Vector3[] PoseOf(Renderer renderer)
            {
                if (renderer == cord) return pose;
                if (others.FirstOrDefault(shaped => shaped.Renderer == renderer).Mesh is Mesh shape && shape)
                {
                    using var still = candidate == null ? new CandidatePose() : null;
                    return (candidate ?? still).Pose(renderer, shape);
                }
                return candidate != null ? candidate.Pose(renderer, SharedMesh(renderer)) : PosedVertices(renderer);
            }

            void CheckPart(string name, RigidFitPreview part, BakeReview problems = null)
            {
                if (part == null) return;
                review = problems ?? result;
                var renderer = part.Renderer;
                if (!poses.TryGetValue(renderer, out var local)) poses[renderer] = local = PoseOf(renderer);
                var node = Node(renderer.transform);
                var points = part.SourceIndices.Select(i => node.TransformPoint(local[i])).ToArray();
                if (points.Any(point => !float.IsFinite(point.sqrMagnitude)))
                    throw new InvalidOperationException($"Cannot generate usable {name} geometry. Check the scale and skinning.");
                CheckRigidShape(name, part, points, review);
                bool pendant = part == preview.Pendant || problems != null;
                review.CheckClearance(name, sameBody && Matches(points, part.Vertices) ? Gap(part.Clearance, part.Vertices, part.Triangles, () => part.FaceClearances, pendant)
                    : GapTo(points, part.Triangles, part.RequestedMm, pendant));

                // A charm keeps its distance to the cord by how it is placed.
                if (problems != null) return;
                var role = pendant ? PieceRole.Pendant : PieceRole.Clasp;
                var assembly = pieces.Where(piece => piece.Role == role).Select(piece => piece.Posed(local)).ToArray();
                CheckConnection(path, name, part, points, assembly, node.localToWorldMatrix,
                    pendant && preview.SwingPivot ? Node(preview.SwingPivot).localToWorldMatrix : null, review);
            }
        }

        /// <summary>No point is more than a ten-thousandth of a millimeter away.</summary>
        static bool Matches(Vector3[] output, IReadOnlyList<Vector3> preview)
        {
            for (int i = 0; i < output.Length; i++) if (!((output[i] - preview[i]).sqrMagnitude <= 1e-14f)) return false;
            return true;
        }

        void CheckConnection(CordFitPreview path, string name, RigidFitPreview part, Vector3[] points,
            NecklacePiece[] assembly, Matrix4x4 placement, Matrix4x4? pivot, BakeReview review)
        {
            bool twoEnds = path.OpenCord && (name == "Pendant" ? path.EndsAtPendant : !path.EndsAtPendant);
            var axis = twoEnds ? (path.Path[^1] - path.Path[0]).normalized : path.Right;
            var anchor = path.Front;
            if (name == "Clasp" && !twoEnds)
            {
                var center = placement.MultiplyPoint3x4(assembly[0].Bounds.center);
                var (a, b, t) = Polyline.Locate(path.Path, center, path.OpenCord, out _);
                anchor = Vector3.Lerp(path.Path[a], path.Path[b], t);
                axis = (path.Path[b] - path.Path[a]).normalized;
            }
            // The loop swings with its part, so the way through it stays the same. Only the place of the cord inside it changes.
            var direction = placement.inverse.MultiplyVector(axis).normalized;
            bool Connected(Matrix4x4 undoSwing)
            {
                var local = placement.inverse * undoSwing;
                bool Seated(Vector3 point)
                {
                    var center = local.MultiplyPoint3x4(point);
                    if (assembly.Any(piece => piece.ThreadsLoop(center, direction, assembly) ||
                        piece.Bounds.Contains(center) && CordTrace.Inside(center, piece.Vertices, piece.Triangles)))
                        return true;
                    // A solid connector may touch the cord without enclosing its center.
                    var atRest = undoSwing.MultiplyPoint3x4(point);
                    Vector3 Corner(int i) => points[part.Triangles[i]];
                    for (int i = 0; i < part.Triangles.Count; i += 3)
                    {
                        var face = new ClearanceSurface.Triangle(Corner(i), Corner(i + 1), Corner(i + 2));
                        if (Vector3.Distance(atRest, face.Closest(atRest).World) <= .0001f) return true;
                    }
                    return false;
                }
                return twoEnds ? Seated(path.Path[0]) && Seated(path.Path[^1]) : Seated(anchor);
            }

            bool attached = Connected(Matrix4x4.identity);
            string Where(Vector3 point) => (point * 1000).ToString("F3") + " mm";
            string location = $"{name} at {Where(placement.MultiplyPoint3x4(Vector3.zero))}";
            if (!attached)
            {
                var target = twoEnds ? $"cord ends at {Where(path.Path[0])} and {Where(path.Path[^1])}" :
                    name == "Clasp" ? $"tube at {Where(anchor)}" : $"front at {Where(anchor)}";
                review.Fail(name, "attachment", $"{location} misses the attachment to the {target}. The part may hang detached. Align the connector with the cord or correct the path marks.");
            }
            if (pivot is not Matrix4x4 swing) return;
            var position = swing.MultiplyPoint3x4(Vector3.zero);
            var intended = path.SwingPivotToWorld.Value;
            var (_, angle, axes) = FindSwing();
            bool SeatedAt(float degrees, Vector3 around) => Connected(swing *
                Matrix4x4.Rotate(Quaternion.AngleAxis(-degrees, around)) * swing.inverse);
            if (!attached || Vector3.Distance(position, intended.MultiplyPoint3x4(Vector3.zero)) > .0001f ||
                // A hundredth of a degree. Vector3.Angle cannot measure that, it gives twice as much for a rounding error.
                axes.Any(around => Vector3.Distance(swing.MultiplyVector(around).normalized, intended.MultiplyVector(around).normalized) > .00017f) ||
                angle > 0 && axes.Any(around => !SeatedAt(angle, around) || !SeatedAt(-angle, around)))
                review.Fail(name, "swing", $"{location} · swing pivot at {Where(position)}. Swing may separate from the cord or rotate off axis. Check the pivot offset, parent scale and hanging loop.");
        }

        static void CheckRigidShape(string name, RigidFitPreview part, Vector3[] points, BakeReview review)
        {
            float motion = 0;
            for (int i = 0; i < points.Length; i++)
                motion = Mathf.Max(motion, Vector3.Distance(points[i], part.Vertices[i]));
            if (motion > .0001f)
                review.Fail(name, "placement", $"{name} placement differs by {motion * 1000:0.###} mm. The connection may shift. Check parent scale and skinning.", motion * 1000, .1);
            // Only pairs with a combined position error above 0.1 mm
            // could have exceeded the dimension tolerance.
            if (motion <= .00005f) return;
            float change = 0;
            for (int i = 0; i < points.Length; ++i)
            for (int j = 0; j < i; ++j)
            {
                float before = Vector3.Distance(part.Vertices[i], part.Vertices[j]);
                change = Mathf.Max(change, Mathf.Abs(before - Vector3.Distance(points[i], points[j])));
            }
            if (change > .0001f)
                review.Fail(name, "shape", $"{name} shape changes by {change * 1000:0.###} mm. A nonuniform scale or skinning can distort the part. Use a uniformly scaled parent and check the weights.", change * 1000, .1);
        }
    }
}
