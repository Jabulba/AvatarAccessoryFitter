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
            var parts = new[] { (part: fit.Pendant, role: PieceRole.Pendant), (part: fit.Clasp, role: PieceRole.Clasp) };
            var skin = HasBones(cord) ? (SkinnedMeshRenderer)cord : null;
            var source = SourceMesh(cord);
            Matrix4x4[] joints = null, binds = null;
            Vector3[] posed = null;
            var weight = new float[source.bindposeCount];
            var ornaments = new[] { new float[source.bindposeCount], new float[source.bindposeCount] };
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
                    if (parts[k].part?.Renderer == cord) ornaments[k] = Shares(skin, source, parts[k].part.SourceIndices);
            }
            float loop = Vector3.Distance(fit.Front, fit.Path[fit.LandmarkSection(CordLandmark.Back)]);
            foreach (var bone in bones)
            {
                // A pendant or clasp of its own has to move as one piece with its bones.
                var (part, _) = parts.FirstOrDefault(item => item.part != null && item.part.Renderer != cord && BonesOf(item.part.Renderer, item.role).Contains(bone));
                if (part != null)
                {
                    Go(bone, part.RendererToWorld * part.Renderer.transform.worldToLocalMatrix, bone.localToWorldMatrix);
                    continue;
                }
                int index = skin ? Array.IndexOf(skin.bones, bone, 0, joints.Length) : -1;
                if (index < 0) continue;
                // Where the bone was before any fit.
                var from = cord.transform.localToWorldMatrix * joints[index] * binds[index].inverse;
                int ornament = ornaments[0][index] >= ornaments[1][index] ? 0 : 1;
                // A bone that also moves the cord belongs there, however much of the pendant hangs on it.
                if (ornaments[ornament][index] > 0 && weight[index] < fit.SourceIndices.Count * .02f)
                {
                    Go(bone, parts[ornament].part.Displacement, from);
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

        /// <summary>Tie the fitted cord to its bones where they are now. Its shape stays the same.</summary>
        void Rebind(Mesh mesh, PlacedCord placed, Func<Transform, Transform> copy = null)
        {
            if (placed.Joints == null || BonesToFit() is not { Length: > 0 } moved) return;
            copy ??= node => node;
            var bones = ((SkinnedMeshRenderer)cord).bones;
            var binds = mesh.bindposes;
            var toWorld = copy(cord.transform).localToWorldMatrix;
            for (int i = 0; i < binds.Length; i++)
                if (moved.Contains(bones[i])) binds[i] = copy(bones[i]).worldToLocalMatrix * toWorld * placed.Joints[i];
            mesh.bindposes = binds;
        }
    }
}
