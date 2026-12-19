# Avatar Accessory Fitter

Review the path through a necklace cord in the **Unity 6000.0 Editor**. This package runs only in the Editor. Path edits belong to the fitting window and leave scene objects and mesh assets unchanged.

## Install and open

In **Window → Package Manager**, choose **Install package from disk** and select this repository’s `package.json`. In the Hierarchy, select the necklace root or the object with the cord renderer. Open **Tools → Avatar Accessory Fitter → Necklace**. The **Necklace** field switches the working selection and starts a new draft. A counterpart is optional.

## Review the cord

1. Look for the cyan outline and yellow centerline in the Scene view. Check the labeled front, back and shoulders. A red path needs correction.
2. To replace an incorrect or missing proposal, choose **Clear path and mark from scratch**. Mark the front, both shoulders and back. Click near the tube in the Scene view, adjust the handle to the center, then choose **Place point**. You can also enter the world position in meters.
3. Choose **Add guide** between landmarks to correct a section that leaves the tube. Undo and Redo apply to each placed point. A dense mesh may lack a proposed centerline. In that case the click selects a surface vertex, so check the depth of each mark from another angle.
4. Choose **Confirm path** after inspecting the whole loop. An incomplete, branched or mismatched path prevents confirmation. Any new path edit requires another confirmation.

The initial path review supports a single closed tube. It detects transverse rings from triangle edges, welding coincident positions for inspection. Manual tracing interpolates between landmarks and guides. Inspect unusual cross-sections carefully. The geometry checks assume a tubular cord with roughly consistent thickness. Closing the window discards the draft.

## Editor tests

In a disposable test project with Unity Test Framework installed, include `com.jabulba.avatar-accessory-fitter` in the `testables` array in `Packages/manifest.json`. Run the EditMode tests in **Window → General → Test Runner** with each of Windows, Android and iOS selected as the active build target.

See the [fitting glossary](GLOSSARY.md) and [necklace fitting spec](https://github.com/Jabulba/AvatarAccessoryFitter/issues/18) for terminology and planned workflow.
