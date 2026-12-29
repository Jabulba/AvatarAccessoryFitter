using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
#if AAF_VRCHAT
using VRC.SDKBase.Editor.BuildPipeline;
#endif

namespace Jabulba.AvatarAccessoryFitter
{
    // Makes the fits on the copy of the avatar that is uploaded or played.
    public sealed partial class NecklaceFitter
    {
        /// <summary>VRChat can only upload meshes that are files. These are deleted afterwards.</summary>
        internal const string Temporary = NecklaceHistory.Output + "/Temporary";

        /// <summary>
        /// Fit every necklace on this copy of an avatar that waits for it. Returns false when the upload has to stop.
        /// <paramref name="goOn"/> gets a title and a problem, and decides whether to go on with a fit that is not as good as when it was applied.
        /// </summary>
        public static bool FitForUpload(GameObject avatar, Func<string, string, bool> goOn = null)
        {
            var waiting = avatar.GetComponentsInChildren<FittedNecklace>(true);
            // Every necklace is fitted to the avatar as it is, so the fur moves last.
            var pressed = new List<(GameObject necklace, PressedFur fur)>();
            for (int i = 0; i < waiting.Length; i++)
            {
                string name = waiting[i].name;
                try
                {
                    if (LeftOut(waiting[i].transform)) continue;
                    string stop, warning;
                    PressedFur fur;
                    using (Progress.Begin($"Fitting “{name}” to the avatar…")) (stop, warning) = Fit(avatar, waiting[i], out fur);
                    if (fur != null) pressed.Add((waiting[i].gameObject, fur));
                    if (stop != null)
                    {
                        string message = $"“{name}” could not be fitted. {stop}\n\nOpen Tools > Avatar Accessory Fitter > Necklace to fix it.";
                        if (Application.isPlaying)
                        {
                            Debug.LogError(message);
                            continue;
                        }
                        goOn ??= Ask;
                        goOn("The necklace could not be fitted", message);
                        return false;
                    }
                    if (warning == null) continue;
                    if (Application.isPlaying) Debug.LogWarning($"“{name}” does not fit as well as when you applied it. {warning}");
                    else if (!(goOn ?? Ask)("Upload with this necklace?", $"“{name}” does not fit as well as when you applied it.\n\n{warning}")) return false;
                }
                finally
                {
                    if (waiting[i]) DestroyImmediate(waiting[i]);
                }
            }
            foreach (var (necklace, fur) in pressed) TryPress(necklace.name, () => Press(avatar, necklace, fur));
            return true;

            static bool Ask(string title, string message)
            {
                // Nobody can answer there.
                if (Application.isBatchMode) Debug.LogError(title + "\n" + message);
                else if (title.EndsWith("?")) return EditorUtility.DisplayDialog(title, message, "Upload Anyway", "Stop");
                else EditorUtility.DisplayDialog(title, message, "OK");
                return false;
            }

            // VRChat removes these objects later.
            static bool LeftOut(Transform node)
            {
                for (; node; node = node.parent) if (node.CompareTag("EditorOnly")) return true;
                return false;
            }
        }

        // Fur over the necklace is no reason to stop an upload.
        static void TryPress(string necklace, Action press)
        {
            try { press(); }
            catch (Exception error)
            {
                Debug.LogException(error);
                Debug.LogWarning($"The fur over “{necklace}” could not be pressed under it.");
            }
        }

        static (string stop, string warning) Fit(GameObject avatar, FittedNecklace waiting, out PressedFur fur)
        {
            fur = null;
            if (waiting.plan is not PlannedFit plan) return ("Its saved fit cannot be read.", null);
            if (IsAvatarBone(waiting.transform, avatar)) return (BoneProblem, null);
            using var building = NecklaceHistory.BuildScope.Begin();
            var fitter = CreateInstance<NecklaceFitter>();
            fitter.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                fitter.SelectNecklace(waiting.gameObject);
                // Copying just the necklace leaves its fitting surface on the original avatar.
                if (fitter.UsesSurfaceOutside(avatar))
                    return ("The fit uses a mesh outside this avatar. Choose the avatar again and apply the fit.", null);
                Progress.Report(.1f);
                var review = fitter.ReviewBake(out var preview);
                Progress.Report(.4f);
                if (review.HardStop != null) return (review.HardStop, null);
                // A copied PhysBone can still point to the other avatar, even after the surface was replaced.
                var pivot = fitter.PendantRoot(preview);
                if (pivot && !pivot.IsChildOf(avatar.transform))
                    return ("The pendant's swing pivot is outside this avatar. Point the pendant's bones and PhysBone at this avatar before uploading.", null);
                var accepted = new BakeReview();
                foreach (var failure in plan.choices.FailedChecks) accepted.Fail(failure);
                string warning = accepted.Includes(review) ? null : review.Problem;
                var over = fitter.pressFur ? fitter.ReviewFur(preview).Fur : null;
                if (fitter.Bake(review.Failures.Count > 0 ? _ => true : null) == null) return (fitter.LastBakeError, null);
                fur = over;
                return (null, fitter.SwingError == null ? warning : $"{warning}\n{fitter.SwingError}".Trim());
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                return (error.Message, null);
            }
            finally
            {
                Undo.ClearUndo(fitter);
                DestroyImmediate(fitter);
            }
        }

        internal static void DeleteTemporaryFiles()
        {
            if (!AssetDatabase.IsValidFolder(Temporary)) return;
            AssetDatabase.DeleteAsset(Temporary);
            // The folder is only useful while it holds something else.
            if (!Directory.EnumerateFileSystemEntries(NecklaceHistory.Output).Any()) AssetDatabase.DeleteAsset(NecklaceHistory.Output);
        }

        [InitializeOnLoadMethod]
        static void CleanUpAfterPlaying() => EditorApplication.playModeStateChanged += change =>
        {
            if (change == PlayModeStateChange.EnteredEditMode) DeleteTemporaryFiles();
        };

#if AAF_VRCHAT
        /// <summary>VRChat calls this for an upload, and VRCFury and NDMF call it when Play mode starts.</summary>
        sealed class UploadHook : IVRCSDKPreprocessAvatarCallback, IVRCSDKPostprocessAvatarCallback
        {
            // Before NDMF at -11000 and VRCFury at -10000, which move the necklace into the avatar, and before every optimizer.
            public int callbackOrder => -12000;

            public bool OnPreprocessAvatar(GameObject avatar)
            {
                // Playing can start with several avatars.
                if (!Application.isPlaying) DeleteTemporaryFiles();
                return FitForUpload(avatar);
            }

            public void OnPostprocessAvatar()
            {
                if (!Application.isPlaying) DeleteTemporaryFiles();
            }
        }
#endif
    }
}
