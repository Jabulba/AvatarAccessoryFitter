# Development notes

The package targets Unity 6000.0. The code is in `Editor`. `Runtime` only holds the component that remembers a fit in the scene, and VRChat removes that from the upload. The tests in `Tests/Editor` use only the public API.

## How a fit is made

1. `AvatarNeck` finds the neck, head, shoulders and hips from the humanoid rig.
2. `BodyVolume` turns the chosen meshes into a solid body around the neck. Thin loose geometry such as fur tufts is shaved off. `BodyVolume.With` puts fur back on up to the height that the user chose, less and less beside the neck, and reuses the shaved body for that. Separate fur meshes that the necklace sinks into are added there too.
3. `NecklaceDrape` lays a loop of cord over that body.
4. `NecklaceFitter.Hang` moves the necklace’s own cord, clasp, pendant and charms onto the loop. A charm keeps its place between two sections of the cord (`NecklaceFitter.Charms.cs`).
5. `NecklaceFitter.Follow` repeats the last step with each blend shape of the body that changes in game, once at 0 and once at 100, moving the loop with the skin under it. `ShapeValues` finds those shapes. The skin moves in small steps if one jump would leave the cord inside the body (`CordFitPreview.Way`). Several shapes are worked out side by side, but only the main thread can make the fits for them. The mesh itself has the necklace with all shapes at 0, and each shape has one more frame at the value that the body had during the fit, so that this value gives exactly the fit (`AddCordShapes`).

`NecklaceFitter.Bones.cs` moves the bones inside the necklace along with the part they belong to. The fitted mesh gets new bind poses for that, so the original mesh is always posed with those of the mesh in use, see `CordSkin.Binds`.

`NecklaceFitter.OwnSwing.cs` checks the PhysBones that the necklace came with. `NecklaceFitter.Swing.cs` adds movement to a fit. `PlanSwing` uses `NecklaceFitter.SwingSpace.cs` to find the limits in which the pendant and the charms stay off the body, and `BendingCord` in `NecklaceFitter.CordBones.cs` for the bones of the cord. Those can all lean in different directions at the same time, so `BendingCord` checks them together, and with the pendant. A cord that moves has square limits (`LimitShape`, `SquareOf`), and so does everything that hangs from it, because one PhysBone only has one type of limit. `WidestFalling` finds them. `SwingMeasure` keeps what does not depend on the sliders, so that they move smoothly. `SwingMesh` makes a copy of the mesh that hangs from the added bones. One PhysBone reads its limits at how deep a bone is, so every bone needs a level that fits its part. When the cord moves, the charms come first, then its upper and lower bone, the pendant, and the sides of the cord. A bone with several children stays still, which holds the levels in place and carries the sides of the cord (`WearSwing`). The radius is read one level further than the rest, and is 0 for the cord so that hands do not touch it. All of them share one end point, so each bone is turned and scaled to its part. The result is saved with the fit version, so switching between fits brings it back. Swings from before the cord could bend have `SwingSettings.bends` off and get their one stiff bone again. Those from before it could fall away from the chest have `falls` off and keep their cones. `SwingSettings.Update` turns both into a new swing. The package also works without the VRChat SDK: the PhysBone type is found by name and filled in through `SerializedObject`, and the code between `#if AAF_VRCHAT` is only compiled when the SDK is there.

`NecklaceFitter.Place` positions the whole necklace on a preview copy, on the build copy or during a permanent fit. The cord’s mesh, the pendant, the clasp and the charms only make up for what is left. A mesh besides the cord with parts that go to different places, such as beads in one object, is reshaped like the cord and drawn by a copy (`MeshesToShape`).

## How a fit gets into the upload

**Apply** adds or updates `FittedNecklace` on the necklace. Its `PlannedFit` stores choices with direct references so Unity can point them at the right objects when it copies the avatar (`NecklaceFitter.Plan.cs`). Applying or removing a plan leaves scene transforms and meshes alone. Only **Attach** can change the parent. On older plans that recorded a previous placement, **Restore Original** asks before discarding that record. The current placement survives either choice.

Selection and upload check for avatar bones, including joints used by a skinned mesh outside the necklace. This still lets the necklace have its own skeleton. A plan saved on an avatar bone stops the upload so the creator can move the fit to the necklace.

`NecklaceFitter.Build.cs` runs at -12000 in VRChat’s list of upload steps. NDMF (-11000) and VRCFury (-10000), which move the necklace into the avatar, and the optimizers come later. VRCFury and NDMF run the same list when Play mode starts. For every planned fit a new `NecklaceFitter` reads the choices and calls `Bake` on the copy. Two things are different there:

- The objects of a copy have no permanent ids. While `NecklaceHistory.Building` is on, ids name the live objects instead, and nothing is written to the history or to Undo (`SceneEdit`).
- The meshes go to `Assets/AvatarAccessoryFitter/Temporary`, because VRChat can only upload files. The folder is deleted afterwards.

`NecklaceFitter.Press.cs` finds the fur over each fit and presses it after the last one. `PressedFur` looks for faces above the necklace, as seen from outside, and moves their corners just far enough for the necklace to lie on top. Faces that touch each other are pressed together or not at all. The moves become a blend shape on a copy of the avatar’s mesh. Every VRCFury action that switches the necklace, or an object around it, gets a second action for that shape. This has to happen before VRCFury runs.

**Change the necklace for good** calls `Bake` on the necklace in the scene. This is also available without the VRChat SDK, where **Apply** cannot save an upload fit. **Restore Original and Fit on Upload** explicitly restores a permanent fit’s original meshes before saving a plan.

## Fits without a rig

Without a humanoid rig, `CordDrape` fits the marked path to the surface instead. It starts from where the necklace is, so applying such a fit does not move the necklace object.

## When the window works

Fitting and measuring take up to a few hundred milliseconds, so the window does it only after a change. `Sync` works everything out once, and `LookForChanges` asks twice a second whether the avatar or the necklace moved. This also holds when there is no fit or the fit has a problem. Drawing only shows what `Sync` left: marks made of many triangles are kept as one mesh. `FitChecks` counts the runs of `Sync`, and a test uses it to make sure that nothing repeats.

Unity stands still while a window redraws, so drawing calls `CatchUp` instead of `Sync` (`NecklaceFitterWindow.Work.cs`). When the body has to be measured first, that happens in the background and `Sync` follows by itself:

1. The window shows what was clicked right away. A strip at the bottom appears if the rest takes longer than half a second.
2. `NecklaceFitter.IsPreparing` reads new meshes a few milliseconds at a time, because only the main thread can (`SurfaceTopology.Reading`).
3. Another thread works out the body (`NecklaceFitter.Body.cs`). It gets everything it needs from Unity before it starts.
4. `BodyFor` uses the result only if its signature still matches. If the avatar, the necklace or a slider changed in the meantime, the result is thrown away and the work starts again. At the third start the window stops waiting and works out the fit at once, so an avatar that never stops moving cannot hold it up.

Work that has to stop the editor runs in a `Progress` scope and calls `Progress.Report`. That opens Unity’s progress window only when it takes longer than half a second, or clearly will. The window’s buttons use `Later` or `WhenReady`, which open the scope: Unity must not show a progress window or a dialog in the middle of a click or a redraw. Only following the body can be cancelled, because nothing has changed yet at that point.

## Keep the results the same

Every calculation gives exactly the same result whatever the number of threads, so a saved fit does not change with the computer. When you make one faster, compare the fitted vertices before and after, bit by bit. Avatars alone do not show every difference. Also measure thousands of random triangles with round coordinates, where many distances are equal:

- Unity keeps `float` calculations in double precision and only rounds when a value is stored in a field, an array or a vector, is returned, or is cast. Code that does without vectors needs `(float)` in the same places.
- `Hash128` signatures of mesh pieces are saved with each fit. They must not change either.
- Large temporary arrays come from `Scratch`, because every garbage collection stops Unity for about a tenth of a second.

## Run the tests

In a project you can throw away, with the Unity Test Framework installed, add the package to `testables` in `Packages/manifest.json`:

```json
"testables": ["com.jabulba.avatar-accessory-fitter"]
```

Then run the EditMode tests in **Window → General → Test Runner**.

Unity runs one test at a time. To finish sooner, start several editors, each with its own copy of the project and its own part of the tests (`-testFilter`). Android and iOS can take half of the tests each: the tests that depend on the platform need the VRChat SDK, and nothing else differs between the two.

Measuring an avatar and saving assets take most of the time. Check everything that needs the same avatar in one test, and use the necklace that `CordBakeTests` keeps for all its tests instead of making a new one.

The test necklaces in `Tests/Editor/Necklaces` are made in Blender with `Source~/make_necklaces.py` and checked with `Source~/check_necklaces.py`. The checks leave out the models with charms and the tassel.

Some tests skip themselves unless these files are present:

- **Gankyil v4 models:** `Assets/AAFTestFixtures/PC/Jabulba.fbx` and `Assets/AAFTestFixtures/Mobile/Jabulba.fbx`.
- **Swing and build checks:** the VRChat Avatars SDK, the shipped Pro and Mobile necklace packages, and the Rexouium and Quest Nardoragon avatars, each at its original import path.

To check that saved fits survive closing Unity, run the two `GankyilHistorySurvivesSourceReimportAndProtectsLaterHandEdits` cases with the environment variable `AAF_HISTORY_RESTART=save`, close Unity, then run them again with `AAF_HISTORY_RESTART=reopen`.

## Branches

Features go into `develop` through a pull request. For a release, `develop` goes into `main` with a merge commit, never a squash, so that the two do not drift apart. `main` is what people have installed.

Write `Closes #12` in the pull request into `develop`, once for each issue. The issue then shows by itself how far the fix has come: it gets the label `in develop` after the merge and `in beta` with the next beta, and is closed by the release.

GitHub only checks that the package can be zipped and that the `.meta` files are complete (`python3 .github/release.py check`). The Unity tests need avatars that cannot be published, so run them for Windows, Android and iOS on your own computer before merging into `develop` and before a release, and write the results in the pull request.

## Publish a beta or a release

`develop` holds the next version. After a release, raise `version` in `package.json` there. Leave beta numbers out.

- **Beta:** on GitHub, open **Actions → Release**, press **Run workflow** and choose **Beta**. This publishes `develop` as `1.2.3-beta.1`, then `-beta.2` and so on.
- **Release:** merge `develop` into `main`, then run the same workflow with **Release**.

The notes are written from the history:

- **Beta:** every commit since the last version, with its details.
- **Release:** the title of every pull request since the last release. To put an introduction above them, add a section with the version number to `CHANGELOG.md`. The first release has only that section.

Changes to nothing but tests, workflows and documentation are left out.

Leave **Use workflow from** on `main` for both. The workflow also refreshes the Creator Companion listing. If it fails halfway, run it again: it does not publish the same commit twice.

It needs a public repository with **Settings → Pages → Source** set to **GitHub Actions**. To see what goes into the zip, run `python3 .github/release.py pack /tmp/aaf-release`.
