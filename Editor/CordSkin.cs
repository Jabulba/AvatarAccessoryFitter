using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    internal static class CordSkin
    {
        // Map a displacement in the editable base mesh to the posed renderer.
        // BakeMesh has already applied all active frames to the source pose.
        internal static Matrix4x4[] Matrices(SkinnedMeshRenderer renderer, Mesh mesh)
        {
            if (mesh.bindposeCount == 0) return null;
            var bones = renderer.bones;
            var transforms = mesh.bindposes;
            var toLocal = renderer.transform.worldToLocalMatrix;
            for (int i = 0; i < transforms.Length; ++i)
                transforms[i] = toLocal * bones[i].localToWorldMatrix * transforms[i];
            using var counts = mesh.GetBonesPerVertex();
            using var weights = mesh.GetAllBoneWeights();
            var result = new Matrix4x4[mesh.vertexCount];
            int index = 0;
            for (int v = 0; v < result.Length; ++v)
            {
                if (counts[v] == 0) result[v] = Matrix4x4.identity;
                for (int b = 0; b < counts[v]; ++b)
                {
                    var weight = weights[index++];
                    var joint = transforms[weight.boneIndex];
                    for (int k = 0; k < 16; ++k)
                        result[v][k] += joint[k] * weight.weight;
                }
            }
            return result;
        }
    }
}
