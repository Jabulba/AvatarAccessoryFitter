using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        internal bool HasCord
        {
            get
            {
                RefreshCord();
                return cord && geometry.ClosedTube;
            }
        }
    }

    internal static class NecklaceCounterparts
    {
        enum Platform { Unspecified, Desktop, Mobile }

        internal static bool CanPair(GameObject root, GameObject other) =>
            root && other && root.scene.isLoaded && other.scene.isLoaded &&
            !EditorUtility.IsPersistent(other) &&
            !root.transform.IsChildOf(other.transform) && !other.transform.IsChildOf(root.transform) &&
            StageUtility.GetStageHandle(root) == StageUtility.GetStageHandle(other);

        internal static GameObject Find(GameObject root, Renderer cord)
        {
            if (!root || !cord) return null;
            var mesh = NecklaceFitter.SharedMesh(cord);
            if (!mesh) return null;
            var (path, platform) = VariantPath(mesh);
            if (platform == Platform.Unspecified) return null;

            GameObject match = null;
            var stage = StageUtility.GetStageHandle(root);
            foreach (var renderer in stage.FindComponentsOfType<Renderer>())
            {
                if (renderer == cord) continue;
                var otherMesh = NecklaceFitter.SharedMesh(renderer);
                if (!otherMesh || otherMesh.name != mesh.name) continue;
                var (otherPath, otherPlatform) = VariantPath(otherMesh);
                if (otherPlatform == Platform.Unspecified || otherPath != path) continue;
                var candidate = CorrespondingRoot(root.transform, cord.transform, renderer.transform);
                if (!CanPair(root, candidate)) continue;
                if (otherPlatform == platform || match) return null;
                match = candidate;
            }
            return match;
        }

        static GameObject CorrespondingRoot(Transform root, Transform source, Transform candidate)
        {
            while (source && source != root)
            {
                if (!candidate || candidate.name != source.name) return null;
                source = source.parent;
                candidate = candidate.parent;
            }
            return source && candidate ? candidate.gameObject : null;
        }

        static (string path, Platform platform) VariantPath(Mesh mesh)
        {
            var segments = AssetDatabase.GetAssetPath(mesh).Split('/');
            for (int i = segments.Length - 2; i > 0; --i)
            {
                var platform = segments[i].ToLowerInvariant() switch
                {
                    "pc" or "desktop" or "windows" => Platform.Desktop,
                    "mobile" or "android" or "ios" or "quest" => Platform.Mobile,
                    _ => Platform.Unspecified
                };
                if (platform == Platform.Unspecified) continue;
                segments[i] = "";
                return (string.Join("/", segments), platform);
            }
            return (null, Platform.Unspecified);
        }
    }
}
