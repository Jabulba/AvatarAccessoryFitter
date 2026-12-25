using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    internal static class CordSkin
    {
        internal static int InfluenceLimit(SkinnedMeshRenderer renderer) => renderer.quality == SkinQuality.Auto
            ? (int)QualitySettings.skinWeights : (int)renderer.quality;

        /// <summary>How the original mesh is tied to the bones where they are now. A fit moves the bones and ties its own mesh to their new places.</summary>
        internal static Matrix4x4[] Binds(SkinnedMeshRenderer renderer, Mesh mesh)
        {
            var worn = renderer.sharedMesh;
            return worn && worn != mesh && worn.bindposeCount == mesh.bindposeCount ? worn.bindposes : mesh.bindposes;
        }

        /// <summary>What each bone does to the mesh now, within the renderer.</summary>
        /// <param name="binds">How the mesh is tied to its bones, when that is not what the renderer holds. A copy can wear the fit instead.</param>
        internal static Matrix4x4[] Joints(SkinnedMeshRenderer renderer, Mesh mesh, Matrix4x4[] binds = null)
        {
            var bones = renderer.bones;
            var transforms = (Matrix4x4[])(binds ?? Binds(renderer, mesh)).Clone();
            var toLocal = renderer.transform.worldToLocalMatrix;
            for (int i = 0; i < transforms.Length; ++i)
                // A bone can be deleted after baking. The original must still be recoverable then.
                transforms[i] = i < bones.Length && bones[i] ? toLocal * bones[i].localToWorldMatrix * transforms[i] : Matrix4x4.identity;
            return transforms;
        }

        // Map a displacement in the editable base mesh to the posed renderer.
        // BakeMesh has already applied all active frames to the source pose.
        internal static Matrix4x4[] Matrices(SkinnedMeshRenderer renderer, Mesh mesh, Matrix4x4[] binds = null)
        {
            if (mesh.bindposeCount == 0) return null;
            var transforms = Joints(renderer, mesh, binds);
            using var counts = mesh.GetBonesPerVertex();
            using var weights = mesh.GetAllBoneWeights();
            var result = new Matrix4x4[mesh.vertexCount];
            int limit = InfluenceLimit(renderer);
            int index = 0;
            for (int v = 0; v < result.Length; ++v)
            {
                // Influences are ordered by descending weight. Unity
                // normalizes the surviving weights when it drops the rest.
                int count = Mathf.Min(counts[v], limit);
                if (count == 0) result[v] = Matrix4x4.identity;
                float sum = 0;
                for (int b = 0; b < count; ++b) sum += weights[index + b].weight;
                for (int b = 0; b < count; ++b)
                {
                    var weight = weights[index + b];
                    var joint = transforms[weight.boneIndex];
                    for (int k = 0; k < 16; ++k)
                        result[v][k] += joint[k] * (weight.weight / sum);
                }
                index += counts[v];
            }
            return result;
        }
    }
}
