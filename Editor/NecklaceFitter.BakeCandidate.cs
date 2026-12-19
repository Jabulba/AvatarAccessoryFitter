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
        sealed class CandidatePose : IDisposable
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

            internal Vector3[] Pose(Renderer renderer, Mesh mesh)
            {
                if (renderer is not SkinnedMeshRenderer skin) return mesh.vertices;
                var copy = Copy(renderer.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
                copy.enabled = false;
                copy.quality = skin.quality;
                copy.sharedMesh = mesh;
                copy.bones = skin.bones.Select(Copy).ToArray();
                copy.rootBone = Copy(skin.rootBone);
                for (int i = 0; i < mesh.blendShapeCount; i++) copy.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                return NecklacePiece.CapturePose(copy);
            }

            public void Dispose()
            {
                foreach (var node in nodes.Values)
                    if (node && !node.parent) DestroyImmediate(node.gameObject);
            }
        }

        internal BakeReview ReviewFit(CordFitPreview preview)
        {
            Mesh mesh = null;
            try
            {
                mesh = Instantiate(SourceMesh(cord));
                ShapeCord(mesh, preview);
                using var candidate = new CandidatePose();
                var root = PendantRoot(preview);
                if (root) candidate.Copy(root).position = preview.Pendant.Displacement.MultiplyPoint3x4(root.position);
                var clasp = ClaspRoot(preview);
                if (clasp)
                {
                    var pose = ClaspPose(clasp, preview.Clasp);
                    candidate.Copy(clasp).SetLocalPositionAndRotation(pose.position, pose.rotation);
                }
                return MeasureOutput(preview, candidate.Pose(cord, mesh), candidate, out _);
            }
            catch (Exception error)
            {
                return new BakeReview { HardStop = "Cannot generate a usable mesh. " + error.Message };
            }
            finally { if (mesh) DestroyImmediate(mesh); }
        }

        // Measure the candidate before consent, then the live assignment
        // independently. Only the second report belongs to the saved version.
        BakeReview MeasureOutput(CordFitPreview preview, Vector3[] pose, CandidatePose candidate, out double measuredMm)
        {
            var review = new BakeReview();
            Transform Node(Transform node) => candidate == null ? node : candidate.Copy(node);
            var world = preview.SourceIndices.Select(i => cord.transform.TransformPoint(pose[i])).ToArray();
            CheckCordShape(preview, world, review);
            if (review.HardStop != null) throw new InvalidOperationException(review.HardStop);
            var surface = candidate == null ? CaptureFittingSurface().ClearanceIndex : preview.ClearanceIndex;
            var reading = surface.Measure(world, preview.Triangles, preview.RequestedClearanceMm, out _);
            measuredMm = reading.MeasuredMm;
            review.CheckClearance("Cord", reading);
            CheckPath(preview, review);
            CheckPart("Clasp", preview.Clasp);
            CheckPart("Pendant", preview.Pendant);
            return review;

            void CheckPart(string name, RigidFitPreview part)
            {
                if (part == null) return;
                var renderer = part.Renderer;
                var local = renderer == cord ? pose : candidate != null ? candidate.Pose(renderer, SharedMesh(renderer)) :
                    renderer is SkinnedMeshRenderer skin ? NecklacePiece.CapturePose(skin) : SharedMesh(renderer).vertices;
                var node = Node(renderer.transform);
                var points = part.SourceIndices.Select(i => node.TransformPoint(local[i])).ToArray();
                if (points.Any(point => !float.IsFinite(point.sqrMagnitude)))
                    throw new InvalidOperationException($"Cannot generate usable {name} geometry. Check the scale and skinning.");
                CheckRigidShape(name, part, points, review);
                review.CheckClearance(name, surface.Measure(points, part.Triangles, part.Clearance.RequestedMm, out _));
                if (part == preview.Pendant)
                    CheckAttachment(preview, renderer == cord ? part.RendererToWorld : node.localToWorldMatrix,
                        preview.SwingPivot ? Node(preview.SwingPivot).localToWorldMatrix : null, review);
            }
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
