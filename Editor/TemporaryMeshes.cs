using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>A file for large meshes. Unity would write a mesh of its own file as text, which takes many seconds for an avatar with hundreds of blend shapes.</summary>
    [PreferBinarySerialization]
    internal sealed class TemporaryMeshes : ScriptableObject
    {
        internal static void Save(Mesh mesh, string folder)
        {
            var file = CreateInstance<TemporaryMeshes>();
            AssetDatabase.CreateAsset(file, AssetDatabase.GenerateUniqueAssetPath(folder + "/Fur.asset"));
            AssetDatabase.AddObjectToAsset(mesh, file);
            AssetDatabase.SaveAssetIfDirty(file);
        }
    }
}
