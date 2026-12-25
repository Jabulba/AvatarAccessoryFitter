using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Bones inside the necklace go where the part goes that they move, so that any movement on them still fits.
    public sealed partial class NecklaceFitter
    {
        readonly Dictionary<(Renderer, PieceRole), Transform[]> bonesByPart = new();

        /// <summary>The bones that move the pieces with this role, the strongest first.</summary>
        Transform[] BonesOf(Renderer renderer, PieceRole role)
        {
            if (!HasBones(renderer)) return Array.Empty<Transform>();
            if (bonesByPart.TryGetValue((renderer, role), out var known) && known.All(bone => bone)) return known;
            var skin = (SkinnedMeshRenderer)renderer;
            var shares = Shares(skin, SharedMesh(renderer), pieces.Where(piece => piece.Renderer == renderer && piece.Role == role).SelectMany(piece => piece.SourceIndices));
            var bones = skin.bones;
            return bonesByPart[(renderer, role)] = Enumerable.Range(0, Mathf.Min(shares.Length, bones.Length))
                .Where(i => bones[i] && shares[i] > 0).OrderByDescending(i => shares[i]).Select(i => bones[i]).ToArray();
        }

        readonly Dictionary<(Renderer, int first, int count), Transform[]> bonesByPiece = new();

        /// <summary>The bones that move this one part, the strongest first.</summary>
        Transform[] BonesOf(RigidFitPreview part) => BonesOf(part.Renderer, part.SourceIndices);

        Transform[] BonesOf(Renderer renderer, IReadOnlyList<int> vertices)
        {
            if (!HasBones(renderer)) return Array.Empty<Transform>();
            var key = (renderer, vertices[0], vertices.Count);
            if (bonesByPiece.TryGetValue(key, out var known) && known.All(bone => bone)) return known;
            var skin = (SkinnedMeshRenderer)renderer;
            var shares = Shares(skin, SharedMesh(skin), vertices);
            return bonesByPiece[key] = Enumerable.Range(0, Mathf.Min(shares.Length, skin.bones.Length))
                .Where(i => skin.bones[i] && shares[i] > 0).OrderByDescending(i => shares[i]).Select(i => skin.bones[i]).ToArray();
        }

        /// <summary>How much weight each bone has on these vertices.</summary>
        static float[] Shares(SkinnedMeshRenderer skin, Mesh mesh, IEnumerable<int> vertices)
        {
            var result = new float[mesh.bindposeCount];
            EachWeight(skin, mesh, vertices, (_, bone, weight) => result[bone] += weight);
            return result;
        }

        static void EachWeight(SkinnedMeshRenderer skin, Mesh mesh, IEnumerable<int> vertices, Action<int, int, float> see)
        {
            var wanted = vertices.ToHashSet();
            using var counts = mesh.GetBonesPerVertex();
            using var weights = mesh.GetAllBoneWeights();
            int limit = CordSkin.InfluenceLimit(skin);
            for (int i = 0, first = 0; i < counts.Length; first += counts[i++])
                for (int k = 0; k < Mathf.Min(counts[i], limit) && wanted.Contains(i); k++)
                    see(i, weights[first + k].boneIndex, weights[first + k].weight);
        }

        /// <summary>What carries a part: the bone that moves it most, or its own object.</summary>
        Transform CarrierOf(Renderer renderer, PieceRole role) =>
            BonesOf(renderer, role).FirstOrDefault(bone => bone.IsChildOf(necklace.transform)) is Transform bone ? bone : renderer.transform;

        /// <summary>Everything that this part follows is inside the given object.</summary>
        bool Carries(Transform node, Renderer renderer, PieceRole role) =>
            BonesOf(renderer, role) is { Length: > 0 } bones ? bones.All(bone => bone.IsChildOf(node)) : renderer.transform.IsChildOf(node);

        /// <summary>The bones that a fit moves, the outermost first. The whole necklace can already follow the avatar instead.</summary>
        Transform[] BonesToFit()
        {
            if (FollowsOtherBones) return Array.Empty<Transform>();
            var root = necklace.transform;
            return pieces.Select(piece => piece.Renderer).Distinct().Where(HasBones)
                .SelectMany(renderer => ((SkinnedMeshRenderer)renderer).bones.Take(SharedMesh(renderer).bindposeCount)).Distinct()
                .Where(bone => bone && bone != root && bone.IsChildOf(root) && !cord.transform.IsChildOf(bone))
                .OrderBy(Depth).ToArray();
        }

        static int Depth(Transform node)
        {
            int depth = 0;
            for (; node.parent; node = node.parent) depth++;
            return depth;
        }

        /// <summary>Where each bone goes, in world space. Read this before anything moves.</summary>
        List<(Transform bone, Vector3 position, Quaternion rotation)> BonePoses(CordFitPreview fit)
        {
            var result = new List<(Transform, Vector3, Quaternion)>();
            var bones = BonesToFit();
            if (bones.Length == 0) return result;
            void Go(Transform bone, Matrix4x4 move, Matrix4x4 from) =>
                result.Add((bone, move.MultiplyPoint3x4(from.GetColumn(3)), move.rotation * from.rotation));

            var (_, rootTurn) = RootPose(fit);
            rootTurn *= Quaternion.Inverse(necklace.transform.rotation);
            // The pendant decides first where a bone goes that several parts share.
            var parts = fit.RigidParts.OrderByDescending(part => part == fit.Pendant).ToArray();
            var skin = HasBones(cord) ? (SkinnedMeshRenderer)cord : null;
            var source = SourceMesh(cord);
            Matrix4x4[] joints = null, binds = null;
            Vector3[] posed = null;
            var weight = new float[source.bindposeCount];
            var ornaments = parts.Select(_ => new float[source.bindposeCount]).ToArray();
            Vector3[] before = new Vector3[source.bindposeCount], after = new Vector3[source.bindposeCount];
            if (skin)
            {
                joints = CordSkin.Joints(skin, source);
                binds = source.bindposes;
                var toWorld = cord.transform.localToWorldMatrix;
                posed = pieces[tracedPiece].Vertices.Select(toWorld.MultiplyPoint3x4).ToArray();
                var at = fit.SourceIndices.Select((index, i) => (index, i)).ToDictionary(pair => pair.index, pair => pair.i);
                EachWeight(skin, source, fit.SourceIndices, (vertex, bone, share) =>
                {
                    int i = at[vertex];
                    weight[bone] += share;
                    before[bone] += posed[i] * share;
                    after[bone] += fit.Vertices[i] * share;
                });
                for (int k = 0; k < parts.Length; k++)
                    if (parts[k].Renderer == cord) ornaments[k] = Shares(skin, source, parts[k].SourceIndices);
            }
            float loop = Vector3.Distance(fit.Front, fit.Path[fit.LandmarkSection(CordLandmark.Back)]);
            var shaped = MeshesToShape(fit).ToHashSet();
            var ofCord = BonesOf(cord, PieceRole.Cord);
            foreach (var bone in bones)
            {
                // A part with its own mesh has to move as one piece with its bones, unless the fit reshapes that mesh. Then the cord comes first.
                var part = parts.FirstOrDefault(item => item.Renderer != cord && BonesOf(item).Contains(bone) && !(shaped.Contains(item.Renderer) && ofCord.Contains(bone)));
                if (part != null)
                {
                    var own = (SkinnedMeshRenderer)part.Renderer;
                    int at = Array.IndexOf(own.bones, bone);
                    Go(bone, part.RendererToWorld * own.transform.worldToLocalMatrix, FittedBinds(own) is { } tied
                        ? own.transform.localToWorldMatrix * CordSkin.Joints(own, own.sharedMesh, tied)[at] * own.sharedMesh.bindposes[at].inverse : bone.localToWorldMatrix);
                    continue;
                }
                int index = skin ? Array.IndexOf(skin.bones, bone, 0, joints.Length) : -1;
                if (index < 0) continue;
                // Where the bone was before any fit.
                var from = cord.transform.localToWorldMatrix * joints[index] * binds[index].inverse;
                int ornament = -1;
                for (int k = 0; k < parts.Length; k++)
                    if (ornaments[k][index] > (ornament < 0 ? 0 : ornaments[ornament][index])) ornament = k;
                // A bone that also moves the cord belongs there, however much of the pendant hangs on it.
                if (ornament >= 0 && weight[index] < fit.SourceIndices.Count * .02f)
                {
                    Go(bone, parts[ornament].Displacement, from);
                    continue;
                }
                Vector3 position = from.GetColumn(3);
                int near = 0;
                for (int i = 1; i < posed.Length; i++)
                    if ((posed[i] - position).sqrMagnitude < (posed[near] - position).sqrMagnitude) near = i;
                if (Vector3.Distance(posed[near], position) < loop * .15f)
                    result.Add((bone, fit.Vertices[near] + fit.VertexTurns[near] * (position - posed[near]), fit.VertexTurns[near] * from.rotation));
                // A bone away from the cord keeps its place in the middle of what it moves.
                else if (weight[index] > 0)
                    result.Add((bone, after[index] / weight[index] + rootTurn * (position - before[index] / weight[index]), rootTurn * from.rotation));
            }
            return result;
        }

        /// <summary>How a mesh that the worn fit reshaped is tied to its bones where they are now. With this, the original is always seen in its original pose.
        /// Null for the cord, which wears its own fit, and for parts that simply go where their bones go.</summary>
        Matrix4x4[] FittedBinds(Renderer renderer)
        {
            if (renderer == cord || !HasBones(renderer) || !necklace) return null;
            // This is also needed before the cord is known.
            var carriers = Histories.Where(item => item.Key && item.Value).SelectMany(item => item.Value.versions.Where(version => version.Mesh && version.Mesh == SharedMesh(item.Key)))
                .SelectMany(version => version.breath?.carriers ?? Array.Empty<SavedBreath.Carrier>()).ToArray();
            if (carriers.Length == 0) return null;
            string id = NecklaceHistory.Id(renderer);
            var mesh = SharedMesh(renderer);
            var fitted = carriers.FirstOrDefault(carrier => carrier.rendererId == id).mesh;
            // A breathing copy of a part that was not reshaped still has the original ones.
            return fitted && fitted.bindposeCount == mesh.bindposeCount && !fitted.bindposes.SequenceEqual(mesh.bindposes) ? fitted.bindposes : null;
        }

        /// <summary>Tie a fitted mesh to its bones where they are now. Its shape stays the same.</summary>
        void Rebind(Renderer renderer, Mesh mesh, PlacedCord placed, Func<Transform, Transform> copy = null)
        {
            if (placed.Joints == null || BonesToFit() is not { Length: > 0 } moved) return;
            copy ??= node => node;
            var bones = ((SkinnedMeshRenderer)renderer).bones;
            var binds = mesh.bindposes;
            var toWorld = copy(renderer.transform).localToWorldMatrix;
            for (int i = 0; i < binds.Length; i++)
                if (moved.Contains(bones[i])) binds[i] = copy(bones[i]).worldToLocalMatrix * toWorld * placed.Joints[i];
            mesh.bindposes = binds;
        }
    }
}
