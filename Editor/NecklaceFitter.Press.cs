using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Fur that still covers the necklace can be pressed under it, on the copy of the avatar that is uploaded or played.
    public sealed partial class NecklaceFitter
    {
        [SerializeField] bool pressFur;

        /// <summary>Press fur that covers the necklace under it. The avatar in the scene does not change.</summary>
        public bool PressesFur => pressFur;

        public void SetPressFur(bool press)
        {
            if (pressFur == press) return;
            Record("Press fur under the necklace");
            pressFur = press;
        }

        /// <summary>The fur that covers this fit, whether or not it should be pressed. Null when nothing does.</summary>
        internal PressedFur FurOver(CordFitPreview fit, IEnumerable<AvatarMesh> near = null)
        {
            if (fit == null || Avatar is not GameObject root || !root) return null;
            var surface = CaptureFittingSurface();
            if (BodyFor(surface)?.Bare is not BodyVolume body) return null;
            var coats = new List<PressedFur.Coat>();
            void Add(GameObject source, IEnumerable<(int, int, int)> faces)
            {
                if (source && source.TryGetComponent(out SkinnedMeshRenderer skin) && skin.enabled && skin.sharedMesh)
                    coats.Add(new PressedFur.Coat { Skin = skin, Points = WorldVertices(skin), Faces = faces.ToArray() });
            }
            // With only a top ticked, that is the tallest mesh. The body is still taller.
            float Height(GameObject source) => source && source.TryGetComponent(out Renderer shown) ? shown.bounds.size.y : 0;
            bool IsBody(GameObject source) => source == lastBody.Body &&
                !(near ?? MeshesNearNeck(root)).Any(mesh => mesh.Supports && !RestsOn(mesh.Source) && Height(mesh.Source) > Height(source));
            foreach (var chosen in surface.Selections)
                // The rest is clothing. Parts that the necklace may pass through stay as they are.
                if (chosen.Source && (AvatarMesh.IsNamedLikeFur(chosen.Source.name) || IsBody(chosen.Source)))
                    Add(chosen.Source, chosen.Pieces.Where(piece => piece.Included && piece.Usable).SelectMany(piece => piece.SourceFaces));
            // Fur on the chest can be too low to be near the neck, but still cover the pendant.
            var around = new Bounds(fit.Vertices[0], Vector3.zero);
            foreach (var point in fit.Pendant == null ? fit.Vertices : fit.Vertices.Concat(fit.Pendant.Vertices)) around.Encapsulate(point);
            around.Expand(body.Frame.Shoulders);
            foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (AvatarMesh.IsNamedLikeFur(skin.name) && skin.sharedMesh && !RestsOn(skin.gameObject) && !skin.transform.IsChildOf(necklace.transform) &&
                    skin.bounds.Intersects(around)) Add(skin.gameObject, Faces(skin.sharedMesh.triangles));

            var pendant = fit.Pendant == null ? (Bounds?)null : GeometryUtility.CalculateBounds(fit.Pendant.Vertices.ToArray(), Matrix4x4.identity);
            float shoulders = body.Frame.Shoulders;
            // The pendant is seen from the front, and the cord from all around.
            Vector3 Outward(Vector3 point) => pendant is not Bounds hanging ? body.Outward(point) : Vector3.Slerp(body.Frame.Forward, body.Outward(point),
                Mathf.Sqrt(hanging.SqrDistance(point)) / (shoulders * .05f));
            var found = new PressedFur(fit, coats, shoulders, Outward, point => body.Holds(point, furAtBack) ? body.Distance(point) : 0);
            return found.Coats.Count > 0 || found.TooThick ? found : null;

            static IEnumerable<(int, int, int)> Faces(int[] triangles)
            {
                for (int i = 0; i < triangles.Length; i += 3) yield return (triangles[i], triangles[i + 1], triangles[i + 2]);
            }
        }

        sealed partial class CandidatePose
        {
            /// <summary>Show a mesh with its fur pressed. Only one that breathes needs all its blend shapes, and copying those is slow.</summary>
            internal (Renderer shown, Mesh mesh) Show(PressedFur.Coat coat, bool breathes = false)
            {
                Mesh mesh;
                if (breathes)
                {
                    mesh = Instantiate(coat.Skin.sharedMesh);
                    PressedFur.AddShape(mesh, coat, "Pressed");
                    var moving = (SkinnedMeshRenderer)Show(coat.Skin, mesh);
                    moving.SetBlendShapeWeight(mesh.blendShapeCount - 1, 100);
                    return (moving, mesh);
                }
                mesh = new Mesh();
                coat.Skin.BakeMesh(mesh, true);
                var points = mesh.vertices;
                var toLocal = coat.Skin.transform.worldToLocalMatrix;
                foreach (var (i, move) in coat.Moves) points[i] += toLocal.MultiplyVector(move);
                mesh.vertices = points;
                mesh.RecalculateBounds();
                var node = Copy(coat.Skin.transform).gameObject;
                node.AddComponent<MeshFilter>().sharedMesh = mesh;
                var still = node.AddComponent<MeshRenderer>();
                CopyLook(coat.Skin, still);
                return (still, mesh);
            }
        }

        /// <summary>Add the pressed shape to this copy of the avatar, and let the toggles of the necklace switch it.</summary>
        static void Press(GameObject avatar, GameObject necklace, PressedFur fur)
        {
            string shape = "Fur under " + necklace.name;
            // A toggle switches the shape on every mesh that has it, so two necklaces need two names.
            var meshes = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(skin => skin.sharedMesh).Where(mesh => mesh).ToArray();
            for (int i = 2; meshes.Any(mesh => mesh.GetBlendShapeIndex(shape) >= 0); i++) shape = $"Fur under {necklace.name} {i}";
            bool worn = true;
            try { worn = LinkToggles(avatar, necklace.transform, shape); }
            // Another version of VRCFury. The upload is still fine, but the fur does not spring back.
            catch (Exception error) { Debug.LogWarning($"The VRCFury toggle of “{necklace.name}” cannot switch the pressed fur. {error.Message}"); }
            foreach (var coat in fur.Coats)
            {
                var mesh = coat.Skin.sharedMesh;
                bool ours = AssetDatabase.GetAssetPath(mesh).StartsWith(Temporary);
                if (!ours)
                {
                    mesh = Instantiate(mesh);
                    mesh.name = coat.Skin.sharedMesh.name;
                }
                PressedFur.AddShape(mesh, coat, shape);
                if (ours) EditorUtility.SetDirty(mesh);
                else TemporaryMeshes.Save(mesh, Temporary);
                coat.Skin.sharedMesh = mesh;
                coat.Skin.SetBlendShapeWeight(mesh.GetBlendShapeIndex(shape), worn ? 100 : 0);
            }
        }

        static readonly Type FuryBlendShape = FindType("VF.Model.StateAction.BlendShapeAction");
        // Where an action of VRCFury applies.
        static readonly string[] Limits = { "desktopActive", "androidActive", "localOnly", "remoteOnly" };

        /// <summary>Let every VRCFury toggle that shows or hides the necklace do the same with this shape. Returns whether the necklace is worn at first.</summary>
        static bool LinkToggles(GameObject avatar, Transform necklace, string shape)
        {
            bool worn = true;
            if (FuryComponent == null || FuryBlendShape == null) return worn;
            foreach (var component in avatar.GetComponentsInChildren(FuryComponent, true))
            {
                using var data = new SerializedObject(component);
                var found = new List<(string list, bool on, bool[] limits)>();
                for (var property = data.GetIterator(); property.Next(true);)
                {
                    if (property.propertyType != SerializedPropertyType.ManagedReference || !property.propertyPath.EndsWith("]") ||
                        !property.managedReferenceFullTypename.EndsWith(".ObjectToggleAction")) continue;
                    if (property.FindPropertyRelative("obj")?.objectReferenceValue is not GameObject switched || !switched ||
                        !necklace.IsChildOf(switched.transform) || switched == avatar) continue;
                    var mode = property.FindPropertyRelative("mode");
                    // Toggles from before there was a mode flip the object. VRCFury updates them later.
                    bool flips = property.FindPropertyRelative("version")?.intValue < 1;
                    bool on = (flips ? "Toggle" : mode.enumNames[mode.enumValueIndex]) switch { "TurnOn" => true, "TurnOff" => false, _ => !switched.activeSelf };
                    var limits = Array.ConvertAll(Limits, limit => property.FindPropertyRelative(limit)?.boolValue == true);
                    found.Add((property.propertyPath[..property.propertyPath.LastIndexOf(".Array.data[")], on, limits));
                    // VRCFury starts with the opposite of what the toggle does, unless that is for another platform.
                    bool mobile = EditorUserBuildSettings.activeBuildTarget is BuildTarget.Android or BuildTarget.iOS;
                    if (!limits[0] && !limits[1] || limits[mobile ? 1 : 0]) worn &= !on;
                }
                foreach (var (list, on, limits) in found)
                {
                    var action = Activator.CreateInstance(FuryBlendShape, true);
                    FuryBlendShape.GetField("blendShape").SetValue(action, shape);
                    FuryBlendShape.GetField("blendShapeValue").SetValue(action, on ? 100f : 0f);
                    for (int i = 0; i < Limits.Length; i++) if (limits[i]) FuryBlendShape.GetField(Limits[i]).SetValue(action, true);
                    var actions = data.FindProperty(list);
                    actions.arraySize++;
                    actions.GetArrayElementAtIndex(actions.arraySize - 1).managedReferenceValue = action;
                }
                if (found.Count > 0) data.ApplyModifiedPropertiesWithoutUndo();
            }
            return worn;
        }
    }
}
