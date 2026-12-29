using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class CordFitPreview
    {
        /// <summary>How the whole necklace gets to the avatar: its front, where that belongs, and the turn to face the same way.
        /// Null without a skeleton. Such a fit starts from where the necklace is, so moving it would change the next fit.</summary>
        internal (Vector3 from, Vector3 to, Quaternion turn)? Move =>
            layout.EndTurn.HasValue ? (layout.Source, Front, layout.Facing) : null;
    }

    // Place the whole necklace on a preview or build copy, or when fitting permanently.
    public sealed partial class NecklaceFitter
    {
        /// <summary>The original cord once the necklace has moved to the avatar. Fitted vertices are measured from here.</summary>
        sealed class PlacedCord
        {
            internal Matrix4x4 ToWorld, ToLocal;
            /// <summary>Maps each vertex of the mesh to its pose. Null for a cord without bones.</summary>
            internal Matrix4x4[] Skin;
            /// <summary>What each bone does to the mesh. This stays the same when a fit moves the bone.</summary>
            internal Matrix4x4[] Joints;
            /// <summary>From the cord to its root bone, where that was before any fit.</summary>
            internal Matrix4x4 ToRootBone;
            /// <summary>How the whole necklace turned on its way to the avatar.</summary>
            internal Quaternion Turn;
            internal Vector3[] Points;
        }

        sealed partial class CandidatePose
        {
            internal PlacedCord Placed(Renderer cord, Mesh mesh, Matrix4x4[] fitted = null)
            {
                var node = Copy(cord.transform);
                var result = new PlacedCord { ToWorld = node.localToWorldMatrix, ToLocal = node.worldToLocalMatrix };
                if (cord is SkinnedMeshRenderer skin)
                {
                    var original = Instantiate(mesh);
                    try
                    {
                        var binds = fitted ?? CordSkin.Binds(skin, mesh);
                        if (binds.Length > 0) original.bindposes = binds;
                        var copy = CopySkin(skin, original);
                        copy.enabled = false;
                        result.Skin = CordSkin.Matrices(copy, original);
                        result.Points = NecklacePiece.CapturePose(copy);
                        result.Joints = binds.Length > 0 ? CordSkin.Joints(copy, original) : null;
                        int root = skin.rootBone ? Array.IndexOf(skin.bones, skin.rootBone, 0, Mathf.Min(binds.Length, skin.bones.Length)) : -1;
                        result.ToRootBone = root >= 0 ? mesh.bindposes[root] * result.Joints[root].inverse
                            : (skin.rootBone ? Copy(skin.rootBone) : node).worldToLocalMatrix * node.localToWorldMatrix;
                        DestroyImmediate(copy);
                    }
                    finally { DestroyImmediate(original); }
                }
                else result.Points = mesh.vertices;
                return result;
            }
        }

        PlacedCord PlaceCord(CordFitPreview fit) => PlaceMesh(cord, fit);

        PlacedCord PlaceMesh(Renderer renderer, CordFitPreview fit)
        {
            var mesh = renderer == cord ? SourceMesh(cord) : SharedMesh(renderer);
            if (renderer is SkinnedMeshRenderer skin && mesh.bindposeCount > 0)
            {
                var bones = skin.bones;
                if (bones.Length < mesh.bindposeCount || bones.Take(mesh.bindposeCount).Any(b => !b))
                    throw new InvalidOperationException("Restore the missing bones of the necklace before fitting.");
            }
            // The cord's bones move along with the necklace.
            using var candidate = new CandidatePose();
            var (position, rotation) = RootPose(fit);
            // A mesh without bones goes where its object goes, which can be inside another part.
            if (renderer != cord && !HasBones(renderer)) PlaceParts(fit, candidate.Copy);
            else MoveRoot(candidate.Copy(necklace.transform), position, rotation);
            var placed = candidate.Placed(renderer, mesh, FittedBinds(renderer));
            placed.Turn = candidate.Copy(renderer.transform).rotation * Quaternion.Inverse(renderer.transform.rotation);
            return placed;
        }

        /// <summary>Where the necklace itself goes, in world space.</summary>
        (Vector3 position, Quaternion rotation) RootPose(CordFitPreview fit)
        {
            var root = necklace.transform;
            if (fit.Move is not var (from, to, turn) || PendantRoot(fit) == root || ClaspRoot(fit) == root || FollowsOtherBones)
                return (root.position, root.rotation);
            // A Parent Constraint would undo a move on its next evaluation.
            // Fit the mesh relative to the constrained root and keep its offsets.
            if (root.GetComponentsInChildren<Component>(true).Any(component => ParentSource(component) && CarriesCord(component.transform)))
                return (root.position, root.rotation);
            // A necklace that already faces the right way keeps its rotation. The parts can lean a little by themselves.
            if (Quaternion.Angle(turn, Quaternion.identity) < 5) turn = Quaternion.identity;
            var rotation = turn * root.rotation;
            // Keep one place for all fits on the same neck. Once the necklace is attached to a bone, its saved
            // position means nothing anymore, and another fit can only be shown from where the necklace is.
            float loop = Vector3.Distance(to, fit.Path[fit.LandmarkSection(CordLandmark.Back)]);
            var front = Quaternion.Inverse(root.rotation) * (from - root.position);
            foreach (var known in KnownPlaces())
                if (Vector3.Distance(known.position + known.rotation * front, to) < loop && Quaternion.Angle(known.rotation, rotation) < 30)
                    return known;
            return (to + turn * (root.position - from), rotation);
        }

        /// <summary>The cord follows bones outside the necklace, such as those of the avatar. Moving the necklace would only take the pendant away from it.</summary>
        bool FollowsOtherBones => cord is SkinnedMeshRenderer skin && skin.bones.Any(bone => bone && !bone.IsChildOf(necklace.transform));

        IEnumerable<(Vector3 position, Quaternion rotation)> KnownPlaces()
        {
            var root = necklace.transform;
            bool fitted = Histories.TryGetValue(cord, out var saved) && saved && saved.versions.Count > 0;
            // A new plan leaves the scene necklace wherever the creator put it.
            if (BakedVersion != null || Planned is { keepsPlacement: false }) yield return (root.position, root.rotation);
            if (FitsOnUpload || !fitted) yield break;
            string parent = NecklaceHistory.ParentId(root);
            foreach (var setup in saved.versions.Select(version => version.Setup).Reverse())
                if (setup.RootParentId != null && NecklaceHistory.Same(setup.RootParentId, parent))
                    yield return root.parent
                        ? (root.parent.TransformPoint(setup.RootPosition), root.parent.rotation * setup.RootRotation)
                        : (setup.RootPosition, setup.RootRotation);
            // The original is back, and it hangs from something else now.
            yield return (root.position, root.rotation);
        }

        static void MoveRoot(Transform root, Vector3 position, Quaternion rotation)
        {
            // Leave the rotation alone when it stays the same, so no override is recorded for it.
            if (rotation != root.rotation) root.rotation = rotation;
            root.position = position;
        }

        /// <summary>Move the necklace, its pendant, its clasp and its charms, or the copies that <paramref name="copy"/> returns for them.</summary>
        void PlaceParts(CordFitPreview fit, Func<Transform, Transform> copy = null)
        {
            const float still = 1e-12f;
            var root = necklace.transform;
            var pendant = PendantRoot(fit);
            // Read where everything goes before anything moves.
            var (position, rotation) = RootPose(fit);
            bool turns = rotation != root.rotation;
            var bones = BonePoses(fit);
            // The pendant can hang from a bone.
            bool carried = pendant && bones.Any(item => item.rotation != item.bone.rotation && pendant.IsChildOf(item.bone));
            var hang = fit.Pendant?.Displacement ?? Matrix4x4.identity;
            var hangAt = pendant ? hang.MultiplyPoint3x4(pendant.position) : default;
            var hangTurn = pendant ? hang.rotation * pendant.rotation : default;
            var charms = CharmRoots(fit).Reverse().Select(item => (item.node, at: item.part.Displacement.MultiplyPoint3x4(item.node.position),
                turn: item.part.Displacement.rotation * item.node.rotation)).ToArray();

            if (turns || position != root.position) Change(root, node => MoveRoot(node, position, rotation));
            foreach (var (bone, at, turn) in bones)
            {
                var now = copy == null ? bone : copy(bone);
                if ((now.position - at).sqrMagnitude > still || Quaternion.Angle(now.rotation, turn) > .001f)
                    Change(bone, node => node.SetPositionAndRotation(at, turn));
            }
            if (pendant)
            {
                bool swings = turns || carried || hang.rotation != Quaternion.identity;
                if (swings || ((copy == null ? pendant : copy(pendant)).position - hangAt).sqrMagnitude > still) Change(pendant, node =>
                {
                    if (swings) node.rotation = hangTurn;
                    node.position = hangAt;
                });
            }
            if (ClaspRoot(fit) is Transform clasp && clasp) Change(clasp, node =>
            {
                var pose = ClaspPose(node, fit.Clasp);
                node.SetLocalPositionAndRotation(pose.position, pose.rotation);
            });
            foreach (var (charm, at, turn) in charms) Change(charm, node => node.SetPositionAndRotation(at, turn));

            void Change(Transform node, Action<Transform> place)
            {
                if (copy != null)
                {
                    place(copy(node));
                    return;
                }
                SceneEdit.Record(node, "Apply necklace fit");
                place(node);
                KeepOverride(node);
            }
        }

        /// <summary>The space that the cord can take up, for Unity to know when it is in view.
        /// It keeps the room for movement that the creator left around the original.</summary>
        static Bounds CordBounds(SkinnedMeshRenderer renderer, Vector3[] pose, PlacedCord placed, Bounds original)
        {
            // Skinned culling uses root bone coordinates.
            var root = renderer.rootBone ? renderer.rootBone : renderer.transform;
            var toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            static Bounds Around(Vector3[] points, Matrix4x4 toRoot)
            {
                var bounds = new Bounds(toRoot.MultiplyPoint3x4(points[0]), Vector3.zero);
                foreach (var point in points) bounds.Encapsulate(toRoot.MultiplyPoint3x4(point));
                return bounds;
            }
            var source = Around(placed.Points, placed.ToRootBone);
            float most = Mathf.Max(source.size.x, source.size.y, source.size.z);
            Vector3 Room(Vector3 room) => Vector3.Min(Vector3.Max(room, Vector3.zero), Vector3.one * most);
            var fitted = Around(pose, toRoot);
            fitted.SetMinMax(fitted.min - Room(source.min - original.min), fitted.max + Room(original.max - source.max));
            fitted.Expand(.00002f);
            return fitted;
        }
    }
}
