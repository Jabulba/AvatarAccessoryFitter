using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        internal bool HasAssignedTube
        {
            get
            {
                RefreshCord();
                return cord && geometry.Tube && tracedPiece >= 0 &&
                    pieces[tracedPiece].Role == PieceRole.Cord &&
                    pieces.Count(piece => piece.Role == PieceRole.Cord) == 1;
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

        internal static (GameObject Root, Renderer Cord) Find(GameObject root, Renderer cord)
        {
            if (!root || !cord) return default;
            var mesh = AuthoredMesh(cord);
            if (!mesh) return default;
            var (path, platform) = VariantPath(mesh);
            if (platform == Platform.Unspecified) return default;

            (GameObject Root, Renderer Cord) match = default;
            var stage = StageUtility.GetStageHandle(root);
            foreach (var renderer in stage.FindComponentsOfType<Renderer>())
            {
                if (renderer == cord) continue;
                var otherMesh = AuthoredMesh(renderer);
                if (!otherMesh || otherMesh.name != mesh.name) continue;
                var (otherPath, otherPlatform) = VariantPath(otherMesh);
                if (otherPlatform == Platform.Unspecified || otherPath != path) continue;
                var candidate = CorrespondingRoot(root.transform, cord.transform, renderer.transform);
                if (!CanPair(root, candidate)) continue;
                if (otherPlatform == platform || match.Root) return default;
                match = (candidate, renderer);
            }
            return match;
        }

        static Mesh AuthoredMesh(Renderer renderer)
        {
            var assigned = NecklaceFitter.SharedMesh(renderer);
            if (!assigned || VariantPath(assigned).platform != Platform.Unspecified) return assigned;
            return NecklaceHistory.For(renderer)?.SourceFor(assigned) ?? assigned;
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
