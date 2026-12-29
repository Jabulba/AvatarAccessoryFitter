# Development notes

Avatar Accessory Fitter targets Unity 6000.0. The fitting code lives in `Editor`. The `FittedNecklace` component in `Runtime` stores the choices in the scene. The build removes that component from the upload copy. Tests in `Tests/Editor` use the public API.

[Run the tests](#run-the-tests) · [Prepare a pull request](https://github.com/Jabulba/AvatarAccessoryFitter/blob/main/CONTRIBUTING.md) · [Publish a build](#publish-a-beta-or-a-release)

## How a fit is made

1. `AvatarNeck` locates the neck, head, shoulders and hips on the humanoid rig.
2. `BodyVolume` builds a solid shape around the neck using the selected meshes. It excludes thin, loose pieces such as fur tufts. `BodyVolume.With` reuses that shape and adds fur up to the chosen height. It adds less fur beside the neck. It also accounts for separate fur meshes that the cord can sink into.
3. `NecklaceDrape` fits a loop over the body. `NecklaceFitter.Hang` maps the necklace's cord, clasp, pendant and charms onto that loop. `NecklaceFitter.Charms.cs` keeps each charm at the same relative position between two cord sections.
4. `NecklaceFitter.Place.cs` places the necklace as a whole. The meshes and individual parts account for the remaining differences. If a Parent Constraint controls the cord, the fitter preserves its offsets and fits the mesh relative to the constrained object.

Several parts in one mesh may need different placements. For example, beads along the cord move to different points on the loop. `MeshesToShape` identifies these meshes so the fitter can reshape a copy.

`NecklaceFitter.Bones.cs` moves each internal bone with its part and writes new bind poses to the fitted mesh. When posing the original mesh for another fit, use `CordSkin.Binds` to get the bind poses of the mesh the necklace currently wears.

### Body changes

`ShapeValues` finds the blend shapes that animations and VRCFury controls change. `NecklaceFitter.Follow.cs` calculates where the necklace sits at 0 and 100 for each shape that moves skin under the necklace. `CordFitPreview.Way` advances the skin in smaller steps if a single step would leave the cord inside the body.

Workers can calculate changes for several shapes in parallel. The main thread makes the fits. `AddCordShapes` stores the necklace mesh with the body shapes at zero. An extra frame at the value used during fitting reproduces the preview at that value.

### Swing limits

`NecklaceFitter.OwnSwing.cs` checks the original PhysBones. `PlanSwing` in `NecklaceFitter.Swing.cs` uses `SwingSpace` to measure room for the pendant and charms. `BendingCord` in `NecklaceFitter.CordBones.cs` checks combinations of cord and pendant angles. It checks ignored details in their fitted positions.

One PhysBone uses one type of limit. When the cord moves, `WidestFalling` finds square limits for the cord and the parts hanging from it. See `LimitShape` and `SquareOf`. `SwingMeasure` caches the measurements that stay the same as the user moves a slider.

### Swing bones and meshes

`SwingMesh` builds a skinned copy for the new bones. `WearSwing` arranges the bones by depth because the PhysBone reads its curves at each level.

- When the cord bends, the levels control the charms, upper cord, lower cord, pendant and sides in that order. Stationary branch bones keep the levels aligned and support the sides.
- The PhysBone reads the contact radius at the end of a bone, one level deeper. The cord uses a radius of zero so hands cannot touch it.
- All the bones share one endpoint. The fitter rotates and scales each bone to match its part.

A permanent fit stores its swing with the version. Earlier versions with `SwingSettings.bends` off keep a single stiff cord bone. Versions with `falls` off keep conical limits. `SwingSettings.Update` upgrades them when the user chooses **Update the Swing**.

## How a fit gets into the upload

### What the scene stores

**Apply the Fit** adds or updates `FittedNecklace` on the necklace. `PlannedFit` stores direct references so Unity can remap them when it copies the avatar. See `NecklaceFitter.Plan.cs`.

Applying or removing a plan leaves scene meshes and transforms alone. **Attach** can change the parent. Some older plans store a previous placement. If that record conflicts with the current placement, **Restore Original** asks before discarding it. Both choices preserve the current placement.

Selection, saved fits and upload all check for avatar bones. A joint that drives a skinned mesh outside the necklace can move the body even if the humanoid rig leaves it unmapped. The necklace can still have its own skeleton. A plan on a body joint blocks upload. A saved version on that joint cannot move it during a switch, refit or restore.

### What the build changes

`NecklaceFitter.Build.cs` registers a VRChat preprocessing callback. The order matters because the fitter needs the original hierarchy and must add links before VRCFury processes them.

| Order | Step |
| ---: | --- |
| -12000 | Avatar Accessory Fitter fits the necklaces on the avatar copy. |
| -11000 | NDMF processes the avatar. |
| -10000 | VRCFury processes links and actions. |

Optimizers run later. VRCFury and NDMF also run preprocessing when Play mode starts.

For each plan, a new `NecklaceFitter` reads the choices and calls `Bake` on the copy. The build stops if a required fitting mesh or pendant pivot still points outside that avatar.

While `NecklaceHistory.Building` is true, IDs refer to live objects. The build writes no permanent history. `SceneEdit` skips Undo. VRChat needs mesh assets on disk, so the fitter writes them to `Assets/AvatarAccessoryFitter/Temporary` and deletes them after upload or when Play mode ends.

### Pressing fur

`NecklaceFitter.Press.cs` collects fur for every fit before pressing any of it. Each necklace therefore fits against the same body.

`PressedFur` finds faces covering the necklace when viewed from outside. It moves their vertices just far enough to uncover the necklace. Connected faces move together or stay in place together. The fitter stores these offsets in a blend shape on a copy of the avatar mesh.

For each VRCFury action that hides or shows the necklace or a parent, the fitter adds an action for the blend shape. VRCFury processes both actions later in the build.

### Permanent fits and projects without the SDK

**Change the necklace for good** calls `Bake` on the scene necklace. Before replacing an existing fit, `CheckLaterEdits` compares the saved placement, current scene and proposed pose. It also checks skinned cord bounds and swing edits. **Restore Original and Fit on Upload** restores the original setup before saving a plan.

The permanent command works without the VRChat Avatars SDK. Saving an upload plan requires the SDK. The editor looks up the PhysBone type by name and sets its fields through `SerializedObject`. The `AAF_VRCHAT` compile symbol guards the SDK callbacks.

## Fits without a rig

Without a humanoid rig, `CordDrape` fits the marked path to the selected meshes. It starts at the necklace's current position. The necklace object stays there even when the fitter changes the mesh.

## How the window updates

A fit can take a few hundred milliseconds. `Sync` calculates it once after a change. `LookForChanges` checks the avatar and necklace twice a second, including when the window has no valid fit. Drawing reuses the last result and combines marks made of many triangles into one mesh. Tests use `FitChecks` to catch repeated calculations.

The window calls `CatchUp` during a redraw. If it needs a new body measurement, `NecklaceFitterWindow.Work.cs` schedules the work.

1. The window shows the user's input. After half a second, it shows a progress strip.
2. `NecklaceFitter.IsPreparing` reads new meshes on the main thread in short intervals. See `SurfaceTopology.Reading`.
3. A worker in `NecklaceFitter.Body.cs` builds the body using data the main thread collected from Unity.
4. `BodyFor` checks the input signature before using the result. If the avatar, necklace or a slider changed, the fitter discards the result and tries again. After three starts the window calls `Sync` so a moving avatar cannot keep it waiting.

Use `Later` or `WhenReady` for buttons that can open a dialog or a progress window. Opening one during a click or redraw disrupts Unity's layout. Wrap blocking work in a `Progress` scope and call `Progress.Report`. The progress window appears after half a second or sooner for work known to take longer. The user can cancel the body change calculation because it runs before the fitter writes anything.

## Keep the results the same

Changing the thread count must leave the fitted vertices and saved `Hash128` mesh signatures identical. When optimizing, compare the vertices bit for bit. Include thousands of random triangles with round coordinates. They produce ties that avatar meshes rarely exercise.

Preserve rounding points when rewriting `float` calculations. Intermediate values can retain extra precision until a field, array, vector, return value or cast rounds them. If you remove a vector operation, use an explicit `(float)` cast where the original rounded.

Use `Scratch` for large temporary arrays. Garbage collection can pause the editor for about a tenth of a second.

## Run the tests

Use a disposable Unity project with the Unity Test Framework installed. The tests create assets and open scenes.

1. Install a local checkout of the package. The release zip omits `Tests`.
2. In the project's `Packages/manifest.json`, add `com.jabulba.avatar-accessory-fitter` to the top-level `testables` array. Keep the existing dependencies and any other testable packages.
3. In Unity's **Window** menu, open **General**, then **Test Runner**. Run the **EditMode** tests.

This example shows the `testables` entry on its own. Add the property inside your existing manifest.

```json
{
  "testables": ["com.jabulba.avatar-accessory-fitter"]
}
```

### Test assets

Some tests skip when their fixtures are missing.

| Tests | Required files or packages |
| --- | --- |
| Gankyil v4 | `Assets/AAFTestFixtures/PC/Jabulba.fbx` and `Assets/AAFTestFixtures/Mobile/Jabulba.fbx` |
| Swing and build | The VRChat Avatars SDK, the shipped Pro and Mobile necklace packages, and the Rexouium and Quest Nardoragon avatars at their original import paths |

The Blender scripts in `Tests/Editor/Necklaces/Source~` generate and check the test necklaces. Run `make_necklaces.py` to generate them and `check_necklaces.py` to check them. The checker skips the charm and tassel models.

### Test a Unity restart

Run both `GankyilHistorySurvivesSourceReimportAndProtectsLaterHandEdits` cases with `AAF_HISTORY_RESTART=save`. Close Unity. Reopen the same project with `AAF_HISTORY_RESTART=reopen` and run both cases again.

### Keep test runs short

Measuring an avatar and saving assets take most of the time. Group checks that need the same avatar in one test. Reuse the necklace fixture in `CordBakeTests`.

Unity runs one test at a time per editor. To split a run, give each editor its own project copy and select disjoint groups with `-testFilter`. Android and iOS can share the mobile checks when splitting the suite. Platform-specific checks require the VRChat SDK.

## Branches

Open pull requests against `develop`. For a release, merge `develop` into `main`. Always use a merge commit. The release scripts read the merge history to find pull requests and issue numbers.

Write `Closes #12` in the pull request description once per issue, with the correct number. The workflow adds `in develop` after the merge, changes it to `in beta` at the next beta and closes the issue when the fix ships.

Before merging into `develop` and before a release, run the Unity tests for Windows, Android and iOS. Include the results in the pull request. GitHub cannot access the private avatars. Its package check runs `python3 .github/release.py check` to verify the zip and Unity metadata.

## Publish a beta or a release

After a release, raise `version` in `package.json` on `develop`. Use a number such as `1.2.3`. The workflow adds beta numbers.

1. For a stable release, merge `develop` into `main` first. A beta uses `develop` directly.
2. On GitHub, open **Actions**, choose **Release** and click **Run workflow**. Leave **Use workflow from** set to `main` for both kinds of build.
3. Choose **Beta** or **Release** and run the workflow. It publishes the package and updates the Creator Companion listing.

A beta of `1.2.3` starts at `1.2.3-beta.1`. Later betas increment the last number. If publication stops partway through, rerun the workflow on the same commit. It can repair the listing without publishing that version twice.

### Release notes

Beta notes use commit subjects and bodies since the last beta or release. Stable notes use pull request titles since the last stable release. The scripts skip changes confined to tests, documentation, workflows and package metadata.

For an introduction, add a heading such as `## 1.2.3` to `CHANGELOG.md`. The first stable release uses only that section. Use third-level headings within it so the release script keeps the whole section.

### Package and listing

The listing needs a public repository. In GitHub's **Settings**, open **Pages** and set **Source** to **GitHub Actions**.

To inspect the zip, manifest and notes locally, run the following command at the repository root.

```sh
python3 .github/release.py pack /tmp/aaf-release
```
