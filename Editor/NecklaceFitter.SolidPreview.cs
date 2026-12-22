using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        sealed partial class CandidatePose
        {
            internal void Show(Renderer source, Mesh mesh)
            {
                var node = Copy(source.transform).gameObject;
                Renderer shown;
                if (source is SkinnedMeshRenderer skin)
                {
                    var copy = node.AddComponent<SkinnedMeshRenderer>();
                    copy.quality = skin.quality;
                    copy.sharedMesh = mesh;
                    copy.bones = skin.bones.Select(Copy).ToArray();
                    copy.rootBone = Copy(skin.rootBone);
                    for (int i = 0; i < mesh.blendShapeCount; i++) copy.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                    copy.updateWhenOffscreen = true;
                    shown = copy;
                }
                else
                {
                    node.AddComponent<MeshFilter>().sharedMesh = mesh;
                    shown = node.AddComponent<MeshRenderer>();
                }
                node.layer = source.gameObject.layer;
                shown.sharedMaterials = source.sharedMaterials;
                shown.shadowCastingMode = source.shadowCastingMode;
                var properties = new MaterialPropertyBlock();
                source.GetPropertyBlock(properties);
                shown.SetPropertyBlock(properties);
            }

            internal bool Alive => nodes.Values.All(node => node);
            internal IEnumerable<GameObject> Roots => nodes.Values.Where(node => node && !node.parent).Select(node => node.gameObject);
        }

        /// <summary>
        /// The fitted necklace with its own materials, drawn by hidden copies.
        /// The original is not drawn meanwhile. Nothing in the scene or its Undo history changes.
        /// </summary>
        internal sealed class SolidPreview : IDisposable
        {
            readonly CandidatePose pose = new();
            readonly List<Renderer> hidden = new();
            Mesh mesh;

            internal SolidPreview(NecklaceFitter fitter, CordFitPreview fit)
            {
                try
                {
                    mesh = Instantiate(fitter.SourceMesh(fitter.cord));
                    mesh.hideFlags = HideFlags.HideAndDontSave;
                    fitter.ShapeCord(mesh, fit);
                    fitter.PlaceParts(pose, fit);
                    foreach (var renderer in fitter.necklace.GetComponentsInChildren<Renderer>(true))
                    {
                        if (!renderer.enabled || renderer.forceRenderingOff || !Shown(renderer.transform) || !SharedMesh(renderer)) continue;
                        pose.Show(renderer, renderer == fitter.cord ? mesh : SharedMesh(renderer));
                        // Unlike disabling the renderer, this is never saved with the scene.
                        renderer.forceRenderingOff = true;
                        hidden.Add(renderer);
                    }
                    foreach (var root in pose.Roots) SceneVisibilityManager.instance.DisablePicking(root, true);
                }
                catch
                {
                    Dispose();
                    throw;
                }

                // Preview a necklace that is switched off, but leave its hidden parts hidden.
                bool Shown(Transform node)
                {
                    for (; node != fitter.necklace.transform; node = node.parent)
                        if (!node.gameObject.activeSelf) return false;
                    return true;
                }
            }

            internal bool Alive => pose.Alive;

            public void Dispose()
            {
                foreach (var renderer in hidden) if (renderer) renderer.forceRenderingOff = false;
                hidden.Clear();
                pose.Dispose();
                if (mesh) DestroyImmediate(mesh);
            }
        }

        void PlaceParts(CandidatePose candidate, CordFitPreview preview)
        {
            var root = PendantRoot(preview);
            if (root) MovePendant(candidate.Copy(root), preview.Pendant.Displacement);
            var clasp = ClaspRoot(preview);
            if (!clasp) return;
            var pose = ClaspPose(clasp, preview.Clasp);
            candidate.Copy(clasp).SetLocalPositionAndRotation(pose.position, pose.rotation);
        }
    }
}
