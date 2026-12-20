# Avatar Accessory Fitter

Review the path through a necklace cord in the **Unity 6000.0 Editor**. This package runs only in the Editor. Path edits belong to the fitting window and leave scene objects and mesh assets unchanged.

## Install and open

In **Window → Package Manager**, choose **Install package from disk** and select this repository’s `package.json`. In the Hierarchy, select the necklace root or the object with the cord renderer. Open **Tools → Avatar Accessory Fitter → Necklace**. The **Necklace** field switches the working selection. Each necklace keeps its own draft while the window is open. The root and cord renderer share that draft when they identify the same cord.

## Review a counterpart

Either necklace can be fitted on its own, including in a separate project. If the fitter finds a clear local variant, use **Locate suggestion** to inspect the instance and **Confirm suggestion** to associate it. The fitter looks for corresponding cord assets and renderer paths in matching PC and mobile asset folders, such as `PC` and `Mobile`. With duplicates or other asset layouts, choose the separate necklace in **Choose manually** and confirm it. **Switch to counterpart** opens that necklace’s own draft.

## Review the pieces

Select the necklace root to include the pendant and its hanging loop. Click a colored piece or its label in the Scene view, or use the numbered list in the fitter. Use **Selected role** to change one piece. The selected piece has brighter lines and a pointer beside its name. Red lines and an exclamation mark identify pieces needing attention.

- **Cord** (cyan) is the single flexible strand.
- **Clasp** (orange) marks a rigid fastener, including a barrel in the cord mesh.
- **Pendant** (violet) starts with all islands of the Pendant renderer or its Swing child. They form one assembly. To leave a detail fixed, separate it into its own renderer outside the moving pivot and mark it **Ignore**.
- **Ignore** (gray) leaves unrelated geometry alone.

Inspect the proposed roles before confirming. Pieces named Clasp or Ignore receive those roles initially. Other unidentified details need a choice. Assigning a second Cord, Clasp or Pendant blocks confirmation. Undo and Redo work on role assignments. Changing the role of a detail keeps the current path. Choosing a different strand as the only Cord traces that strand instead. If a fastener is welded into the cord, separate it in a mesh editor first.

## Review the cord

1. Look for the cyan tube and yellow centerline in the Scene view. Check the labeled front, back and shoulders. A red path needs correction.
2. To replace all four landmarks, choose **Clear marks and guides**. Leave **Follow detected cord** on to keep the bends between marks. Mark the front, both shoulders and back. Click near the tube in the Scene view, check the handle at the center, then choose **Place point**. You can also enter the world position in meters.
3. If the path leaves the cord, look for **Check path here** in the Scene view. Move a nearby mark or choose **Add guide** and place it at the tube center. If **Follow detected cord** is off, turning it on keeps your points and follows the detected curve between them. **Restore suggested path** replaces all marks and guides with the original proposal. You can undo these changes.
4. Choose **Confirm path** after inspecting the whole cord path. An incomplete, branched or mismatched path prevents confirmation. Any new path edit requires another confirmation.

Review one closed loop or a tube with two open rims or flat end caps. Both ends must meet the same Clasp or Pendant, including inside a hollow bore. Follow the path from one end to the other without drawing a span through empty space. It detects transverse rings from triangle edges, welding coincident positions for inspection. Turn off **Follow detected cord** to interpolate from landmarks and guides alone. This is also how the fitter works if it cannot detect a centerline. In that case clicks select surface vertices, so check each mark’s depth from another angle. Inspect unusual cross-sections carefully. The fitter checks the path against the local thickness of the tube. Replacing or editing the source geometry starts a new review. Closing the window discards its drafts and counterpart links.

## Choose the fitting surface

Pose the avatar, select the skin and clothing mesh objects together in the Hierarchy or Scene view, then click **Add selected surface meshes**. The green wireframe shows the combined selection, including any hidden meshes you explicitly added. Closing the fitting window removes the preview. Mesh visibility stays unchanged.

Expand **Pieces included** on the shirt. Use **Locate** to identify a piece in the Scene view. Uncheck the collar to expose the neck while keeping the shirt, and check it again to restore the outer layer. **Only** starts with just that piece. **Include whole mesh** resets that mesh’s piece choices.

Drag a replacement object onto the shirt field. Piece choices follow matching geometry in the original mesh, independently of the current pose. A missing, ambiguous or unusable choice blocks fitting. Use **Repair with…** to identify its replacement or **Remove choice** to drop that one decision. Removing the mesh drops all its piece choices.

## Preview the fit

Confirm the path and choose **Preview automatic fit**. The wireframe shows the outside of the fitted cord. The source mesh stays in place. Choose **Hide automatic fit** to return to the path and role overlays.

Check the front, side and back in the Scene view. On a plain cord, the rounded front keeps the marked height and horizontal position. The preview looks forward toward the chest, back toward the neck and upward near each shoulder. Inspect the support on each side, especially over a raised shoulder, and look for a smooth bridge over hollows. Move the pose or change the selected layers to try another fit.

At support, the cord aims for the requested clearance from its exterior. The default is **+1 mm**. The projection samples the selected surfaces near the marked loop. Thin features, steep slopes and geometry above the shoulders can affect support. Inspect the silhouette and gap before relying on the preview.

### Shape the front

Drag **Drop** at the attachment, or at the marked front of a plain cord. Positive values lower the front in 0.1 mm steps. The fitting surface sets depth. Drag **Width** sideways to widen or narrow both front spans. A width of **+8 mm** moves each side outward by 8 mm and leaves the attachment in place. Use **Compare** to check the change against the automatic drape.

**Lock Horizontal Position** starts on, including for an off-center front. Turn it off to drag **Horizontal** along the shoulder axis. Check **Actual lateral shift** relative to the original front. Turn the lock on again to keep the new position.

If a drop is blocked, compare the requested placement with the proposal beside it. The fitter checks each part’s minimum and the cord path. With the lock on it searches above and below the request. If that fails, **Unlock and accept placement** offers a sideways move. With the lock off, a sideways shift can retain the requested drop. When necessary, the proposal can combine a sideways shift with a change in drop. The search samples nearby placements within a shoulder span, including gaps between surface features and the previous drop. It can miss openings in complex geometry.

Choose **Keep previous placement** to cancel or **Accept placement** to use the proposal. The pendant, hanging loop and pivot move together. Undo restores the previous placement. If no nearby fit clears the checks, adjust the drop or the fitting surface and try again.

### Try another fitting surface

Choose **Project again** before changing the surface selection. Add or replace a shirt, or try a different set of pieces. Compare the current fit and proposed fit side by side in the Scene view. Each uses the original geometry, current front drop and horizontal lock. Changes you make to the avatar in the scene still affect both previews.

**Keep corrections** starts selected. Each shoulder lift and drape width adjustment applies once to the new automatic fit. Check the count, signed amounts and shoulder spans. **Clear corrections** previews the fit without those adjustments. **Cancel** leaves the current selection and fit intact. **Apply** commits the selection and corrections together in one Undo step.

Check **Remaining failures** separately. A reapplied +0.3 mm lift can still leave the cord 0.4 mm short if a raised seam changes its gap from −0.5 mm to −0.9 mm.

### Inspect the fitted clasp

Orbit the Scene view to check the front, side and back. Toggle **Path** in the clasp inspection to see the yellow fitted centerline under the barrel. **Join** follows the tube through it. **Split** marks both real ends and leaves the gap open. When the ends meet at a separate pendant, the path stays open there and passes through the clasp.

Check the clasp label separately from the cord section beside it. The barrel moves as one rigid piece, so it can fall short even when the thinner tube clears the surface. It inherits **Cord clearance (mm)**, including negative values. Enable **Override clasp clearance** to set its own signed minimum. Disable the override to resume following the cord request.

### Inspect cord clearance

**Cord clearance (mm)** starts at **+1 mm**. Enter a positive value for a gap, zero to allow contact or a negative value to permit overlap. Press Enter to recalculate the automatic fit. Undo restores the previous request. The test uses the actual posed triangle faces and edges, including gaps between vertices. The labels round for display only.

The Scene view marks the minimum on the cord. White **+** or **=** means a gap or contact meets the request. Amber **~** marks permitted overlap. Red **!** shows a shortfall. For example, a measured −0.8 mm at a −0.5 mm minimum is 0.3 mm short. A free span with more room than requested passes.

Use **Inspect section** to move the circle around the cord and measure the outside in that cross-section. The magnifier shows the fitted cord edge, the captured fitting surface where it crosses the cut in green and the requested offset in dashed blue. When the closest surface point lies outside the cut, the reading still gives the measured three-dimensional distance. **Show minimum** moves the circle and magnifier to the overall tightest point, including points between sections. Check open hems and overlapping layers in the Scene view. Distance signs follow the selected meshes’ outward winding, and an open edge has no enclosed volume beyond its rim.

### Review the fitted cord path

Check the path even when the signed clearance passes. The Scene view highlights changed spans in blue. Choose a section under **Cord path review** to inspect its magnified gap.

- A red **X** marks a self-intersection where separate sections pierce each other in 3D. A crossing from one viewing angle can be harmless.
- A red **!** marks a reversal where the cord doubles back, even if the sections stay apart. Both red findings block ordinary Bake.
- An amber **~** marks a new sharp bend. This advisory leaves the silhouette decision to you. Extra room over a hollow is fine.

For a concentrated edit, enter a shoulder lift and choose **Narrow**. Try **9 mm** on the split Gankyil. **Preview correction** places the proposed wider lift beside the current fit in the same pose. Switch between **Current gap** and **Proposed gap** in the magnifier. If the lift is already at the span limit, try reducing its height. Check the bend, height and clearance before choosing **Accept correction** or **Cancel**. Undo restores the previous span. Reset clears the lift and restores its default local span. **Compare** still compares the automatic fit with your edits.

The bend check samples the same distance along the fitted and original strands, normally 16 mm on each side. Samples stop at real ends. Its trial threshold is 40° with at least 30° added. A turn of 125° over the sampled distance or between consecutive segments suggests a reversal. Inspect unusual folds and near-contact in the Scene view. These thresholds are provisional.

### Preview a pendant

On a closed cord the fitter looks for a front section surrounded by the pendant. Check that the **Front** mark passes through the hanging loop and move the mark if needed. If the pendant joins two ends, their midpoint is the attachment. The preview starts at the original height, with a soft V for a hanging pendant and a rounded U for a plain cord. Enter a positive **Front drop (mm)** to lower it or a negative value to raise it. The attachment moves forward when the pendant needs room. Check the threading and silhouette from the front and side.

The pendant, loop and pivot move together from their original pose. A violet circle marks the fitted Gankyil Swing pivot. The preview measures the whole pendant at rest and leaves the existing swing settings alone. **Override pendant clearance** sets an independent minimum. Turn it off to inherit the current cord value, including permitted overlap. The preview checks up to a shoulder span ahead of the requested position. If the search finds no passing position, it keeps the requested placement and shows the shortfall in red.

## Bake the necklace

Save the scenes containing the necklace and its fitting surfaces. The original cord mesh must be a saved asset. In the preview, check each part’s clearance, the barrel alignment and the cord through the hanging loop. Choose **Bake** to save the fit. The fitter checks the assigned shape against the preview and measures clearance again without rounding.

If checks fail, review each affected part and the suggested correction. **Go Back** keeps your edits. To keep the result despite the listed consequences, choose **Bake Anyway** and confirm. The failures stay visible under **Retained fits**. Each failing bake needs its own confirmation, even on the same necklace. A new kink alone allows ordinary **Bake**.

Both actions require a valid, confirmed path, piece roles and a usable fitting surface. If the fitter cannot generate a usable mesh or preserve the original setup, fix the reported problem before baking.

On the split Gankyil, **Width**, **Depth** and **Rise** remain editable at their current values. The barrel follows the cord while the pendant and existing swing pivot move together. Check the fit again if you change a slider after baking.

Each bake creates a separate mesh under `Assets/AvatarAccessoryFitter` and assigns it only to the selected instance. Save the scene to keep the assignment. Use Undo or Redo to change the mesh, placements and affected prefab overrides in one step. Both actions keep the generated files and version settings.

Keep the `Assets/AvatarAccessoryFitter/Editor` folder with the project. It stores each cord’s original mesh reference, adjustments, existing overrides and fitting choices per version. Subsequent bakes start from the original geometry. A linked counterpart has its own history. If a plain cord history has no placement for a newly assigned rigid part, the fitter records the part’s current pose before its first rigid bake.

### Return to a saved fit

Select the same necklace in its saved scene. Under **Retained fits**, choose **Switch to fit** to apply that version’s mesh, placement, blend shapes and fitting choices. Open the preview to check the selected surfaces and clearances in the current pose. A missing mesh stays listed and cannot be selected.

Choose **Refit** next to a version to start a revision. The original mesh and pendant placement return with that version’s sliders, roles, path marks, surfaces, clearance requests, drop, horizontal lock and corrections. Check the preview in the current pose. For a replaced shirt, assign its replacement in **Fitting surface**, then repair or remove each unresolved inclusion or exclusion. The other choices stay in place. Bake to create a separate version. Each version keeps its own warnings.

**Restore Original** returns the necklace to its setup before the first bake, including its original mesh, adjustments, placement and prefab overrides. Later edits to unrelated properties remain in place. If a placement, scale, slider or explicit prefab override has changed, review the affected properties. A missing or unfamiliar mesh also requires confirmation. **Cancel** keeps your edits. **Proceed** restores the saved overrides and keeps inherited fields linked to the current prefab. If a part has changed parents, put it back under its saved parent first so the local coordinates apply correctly. Undo or redo the change in one step. Both actions keep the retained fits and generated files.

### Manage generated meshes

Choose **Manage Generated Meshes** for a project snapshot. Refresh it after changing assignments. Each row names the necklace and retained version. **Active** means the fitter verified that version on its own loaded renderer. Live assignments include inactive objects, unsaved scenes and the open Prefab Mode contents. Saved dependencies under `Assets` are listed separately. For example, a scene can still depend indirectly on a mesh through a prefab even if the instance overrides the mesh.

Choose **Select for deletion** on a verified generated mesh. **Cancel** keeps the file and references. **Delete Anyway** permanently removes the file, including when a necklace still wears it. Check other fields, packages, files outside the scan and code that loads assets. Even an empty report cannot rule out lost Undo or Redo. The fitter rechecks the selection before deleting. Original setups and files containing other assets are protected. Deletion also requires a match with the file fingerprint saved at Bake. Older versions without a fingerprint and changed files remain listed but cannot be deleted here. Even reserializing a mesh can change the file.

A deleted fit remains listed as missing. Check the reported broken references. The list of previous dependencies records files affected at deletion time. Open those scenes and prefabs to see which objects still need attention. Select the original necklace and choose **Restore Original** to recover its pre-fit setup. Review the missing assignment warning before proceeding. Other objects that shared the deleted mesh need their own repairs.

## Editor tests

In a disposable test project with Unity Test Framework installed, include `com.jabulba.avatar-accessory-fitter` in the `testables` array in `Packages/manifest.json`. Run the EditMode tests in **Window → General → Test Runner** with each of Windows, Android and iOS selected as the active build target.

The optional Gankyil tests use the split model imports at `Assets/AAFTestFixtures/PC/Jabulba.fbx` and `Assets/AAFTestFixtures/Mobile/Jabulba.fbx`. Check both shapes with Read/Write disabled. Select the barrel, assign Cord, then correct it to Clasp. Inspect the continuous tube under the barrel, the ornament and the bail. Undo and redo the correction and verify that the path stays put.

To verify the stock swing with the VRChat SDK, also import the shipped Pro and Mobile split packages at their original paths in the test project. The pendant tests check the prefab PhysBone settings and the fitted geometry at rest and at both 12° limits. With just the FBX fixtures they exercise an equivalent pivot hierarchy without the SDK.

To verify a full restart in a disposable project, run the two **GankyilHistorySurvivesSourceReimportAndProtectsLaterHandEdits** cases with `AAF_HISTORY_RESTART=save`. Close Unity, then run them in the same project with `AAF_HISTORY_RESTART=reopen`. The first pass deliberately retains the test scenes and generated assets. Without this variable the tests close and reopen the scene and unload the history within a single session.

The SDK build test mounts the shipped necklaces on the Rexouium and Quest Nardoragon rigs in the test project. It builds a temporary scene asset bundle for the active target and compares Unity’s build copy against the scene, including the posed cord, swing settings and hierarchy. The test skips when the rigs or shipped prefabs are absent. The project must supply these assets separately.

For a manual repair check, try a loop with a 4 mm rise halfway between the front and right shoulder. Turn off **Follow detected cord**, choose **Clear marks and guides** and mark the four level landmarks. The resulting proposal should miss the rise by 4 mm, appear red and prevent confirmation. Add a guide at the top of the rise. Inspect the corrected span and verify that Undo restores the flat proposal and Redo restores the rise. Check the back and the closing span as well.

For a manual clearance check, preview a loop over a sloped support with a finite rim and a free span. Enter **−0.5 mm**, then Undo and check the signed diagnostics and Scene colors. Move **Inspect section** from the rim to the free span and check that the Scene circle follows the cut. Compare the green slope and rim in the magnifier with the Scene mesh, then click **Show minimum** and check that the circle returns to the overall minimum.

See the [fitting glossary](GLOSSARY.md) and [necklace fitting spec](https://github.com/Jabulba/AvatarAccessoryFitter/issues/18) for terminology and planned workflow.
