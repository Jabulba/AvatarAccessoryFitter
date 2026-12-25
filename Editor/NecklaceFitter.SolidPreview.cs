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
            /// <summary>A part that moves with a breath needs a skinned copy.</summary>
            internal Renderer Show(Renderer source, Mesh mesh, bool moves = false)
            {
                Renderer shown;
                if (source is SkinnedMeshRenderer skin)
                {
                    var copy = CopySkin(skin, mesh);
                    copy.updateWhenOffscreen = true;
                    shown = copy;
                }
                else if (moves)
                {
                    var copy = Copy(source.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
                    copy.sharedMesh = mesh;
                    copy.updateWhenOffscreen = true;
                    shown = copy;
                }
                else
                {
                    var node = Copy(source.transform).gameObject;
                    node.AddComponent<MeshFilter>().sharedMesh = mesh;
                    shown = node.AddComponent<MeshRenderer>();
                }
                CopyLook(source, shown);
                return shown;
            }

            internal bool Alive => nodes.Values.All(node => node);
            internal IEnumerable<GameObject> Roots => nodes.Values.Where(node => node && !node.parent).Select(node => node.gameObject);
        }

        internal static void CopyLook(Renderer source, Renderer shown)
        {
            shown.gameObject.layer = source.gameObject.layer;
            shown.sharedMaterials = source.sharedMaterials;
            shown.shadowCastingMode = source.shadowCastingMode;
            var properties = new MaterialPropertyBlock();
            source.GetPropertyBlock(properties);
            shown.SetPropertyBlock(properties);
        }

        /// <summary>
        /// The fitted necklace with its own materials, drawn by hidden copies.
        /// The original is not drawn meanwhile. Nothing in the scene or its Undo history changes.
        /// </summary>
        internal sealed class SolidPreview : IDisposable
        {
            readonly CandidatePose pose = new();
            readonly List<Renderer> hidden = new();
            readonly List<Mesh> meshes = new();
            readonly List<(SkinnedMeshRenderer skin, int index, AnimationCurve curve)> moving = new();

            internal SolidPreview(NecklaceFitter fitter, CordFitPreview fit, BreathFit breath = null, PressedFur fur = null)
            {
                try
                {
                    var mesh = Keep(Instantiate(fitter.SourceMesh(fitter.cord)));
                    var placed = fitter.PlaceCord(fit);
                    fitter.ShapeCord(mesh, fit, placed);
                    var others = fitter.ShapeOthers(fit);
                    if (breath != null && fitter.cord is SkinnedMeshRenderer) fitter.AddCordShapes(mesh, breath, placed);
                    fitter.PlaceParts(fit, pose.Copy);
                    fitter.Rebind(fitter.cord, mesh, placed, pose.Copy);
                    foreach (var shaped in others) fitter.Rebind(shaped.Renderer, Keep(shaped.Mesh), shaped.Placed, pose.Copy);
                    var parts = breath == null ? Array.Empty<Renderer>() : fitter.BreathingParts(fit);
                    foreach (var renderer in RenderersOf(fitter.necklace).ToArray())
                    {
                        if (!Draws(renderer) || renderer.forceRenderingOff || !Shown(renderer.transform)) continue;
                        bool moves = parts.Contains(renderer);
                        var shape = renderer == fitter.cord ? mesh : ShapeOf(renderer, others);
                        var shown = pose.Show(renderer, shape, moves);
                        if (moves) ((SkinnedMeshRenderer)shown).sharedMesh = Keep(fitter.BreathMesh(renderer, shown, shape, breath, placed));
                        if (moves || breath != null && renderer == fitter.cord)
                        {
                            var skin = (SkinnedMeshRenderer)shown;
                            int first = skin.sharedMesh.blendShapeCount - breath.Channels.Count;
                            for (int i = 0; i < breath.Channels.Count; i++) moving.Add((skin, first + i, breath.Channels[i].Shape.Curve));
                        }
                        Hide(renderer);
                        if (BreathCopyOf(renderer) is SkinnedMeshRenderer baked && baked) Hide(baked);
                    }
                    // Press the fur of copies, and let them breathe too. The avatar itself does not change.
                    var bodies = new Dictionary<SkinnedMeshRenderer, SkinnedMeshRenderer>();
                    foreach (var coat in fur?.Coats ?? new())
                    {
                        if (!coat.Skin || coat.Skin.forceRenderingOff) continue;
                        var (shown, pressed) = pose.Show(coat, breath?.Clip.Shapes.Any(shape => shape.Skins.Contains(coat.Skin)) == true);
                        Keep(pressed);
                        if (shown is SkinnedMeshRenderer moves) bodies[coat.Skin] = moves;
                        Hide(coat.Skin);
                    }
                    foreach (var skin in breath?.Clip.Shapes.SelectMany(shape => shape.Skins).Distinct() ?? Array.Empty<SkinnedMeshRenderer>())
                    {
                        if (!bodies.TryGetValue(skin, out var copy))
                        {
                            if (!skin.enabled || skin.forceRenderingOff || !skin.gameObject.activeInHierarchy) continue;
                            copy = (SkinnedMeshRenderer)pose.Show(skin, skin.sharedMesh);
                            Hide(skin);
                        }
                        foreach (var shape in breath.Clip.Shapes)
                            if (shape.Skins.Contains(skin)) moving.Add((copy, skin.sharedMesh.GetBlendShapeIndex(shape.Name), shape.Curve));
                    }
                    foreach (var root in pose.Roots) SceneVisibilityManager.instance.DisablePicking(root, true);
                }
                catch
                {
                    Dispose();
                    throw;
                }

                Mesh Keep(Mesh made)
                {
                    made.hideFlags = HideFlags.HideAndDontSave;
                    meshes.Add(made);
                    return made;
                }

                void Hide(Renderer renderer)
                {
                    // Unlike disabling the renderer, this is never saved with the scene.
                    renderer.forceRenderingOff = true;
                    hidden.Add(renderer);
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

            /// <summary>Show this moment of the breath.</summary>
            internal void Breathe(float time)
            {
                foreach (var (skin, index, curve) in moving) if (skin) skin.SetBlendShapeWeight(index, curve.Evaluate(time));
            }

            public void Dispose()
            {
                foreach (var renderer in hidden) if (renderer) renderer.forceRenderingOff = false;
                hidden.Clear();
                pose.Dispose();
                foreach (var mesh in meshes) if (mesh) DestroyImmediate(mesh);
                meshes.Clear();
                moving.Clear();
            }
        }
    }
}
