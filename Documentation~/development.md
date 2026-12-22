# Development notes

The package is Editor-only and targets Unity 6000.0. All code is in `Editor`, and the tests in `Tests/Editor` use only the public API.

## How a fit is made

1. `AvatarNeck` finds the neck, head, shoulders and hips from the humanoid rig.
2. `BodyVolume` turns the chosen meshes into a solid body around the neck. Thin loose geometry such as fur tufts is shaved off.
3. `NecklaceDrape` lays a loop of cord over that body.
4. `NecklaceFitter.Hang` moves the necklace’s own cord, clasp and pendant onto the loop.

Without a humanoid rig, `CordDrape` fits the marked path to the surface instead.

## Run the tests

In a project you can throw away, with the Unity Test Framework installed, add the package to `testables` in `Packages/manifest.json`:

```json
"testables": ["com.jabulba.avatar-accessory-fitter"]
```

Then run the EditMode tests in **Window → General → Test Runner**.

Some tests skip themselves unless these files are present:

- **Gankyil models:** `Assets/AAFTestFixtures/PC/Jabulba.fbx` and `Assets/AAFTestFixtures/Mobile/Jabulba.fbx`.
- **Swing and build checks:** the VRChat Avatars SDK, the shipped Pro and Mobile necklace packages, and the Rexouium and Quest Nardoragon avatars, each at its original import path.

To check that saved fits survive closing Unity, run the two `GankyilHistorySurvivesSourceReimportAndProtectsLaterHandEdits` cases with the environment variable `AAF_HISTORY_RESTART=save`, close Unity, then run them again with `AAF_HISTORY_RESTART=reopen`.

## Release a version

1. Change `version` in `package.json` and add a section with the same number to `CHANGELOG.md`.
2. Merge to `main`.
3. On GitHub, open **Actions → Release** and press **Run workflow**.

The workflow creates the release and refreshes the Creator Companion listing. It needs a public repository with **Settings → Pages → Source** set to **GitHub Actions**. To see what goes into the zip, run `python3 .github/release.py pack /tmp/aaf-release`.
