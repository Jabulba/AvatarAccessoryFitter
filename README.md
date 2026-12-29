# Avatar Accessory Fitter

Fit a necklace to your VRChat avatar in Unity. The cord changes length to fit the neck and shoulders. It keeps its thickness, and the pendant and charms keep their size.

Preview the fit in the Scene view. **Apply the Fit** saves your settings on the necklace. Your scene keeps the original meshes. The fitter reshapes the necklace on the copy of the avatar you upload.

[Install](#install) · [Fit a necklace](#fit-a-necklace) · [Change a fit](#change-a-fit-later) · [Troubleshooting](#if-something-goes-wrong)

![Before fitting, the pendant sits high on the neck. After fitting, it hangs against the chest.](Documentation~/images/before-after.png)

## What you need

- Unity 6, version 6000.0, and the matching VRChat Avatars SDK.
- A VRChat avatar. The fitter finds the neck and shoulders on a humanoid rig. [Other rigs need a little setup.](Documentation~/advanced.md#avatars-without-a-humanoid-rig)
- A necklace with one tube-shaped cord. It can form a closed loop or have two ends that meet at a clasp or pendant.

## Install

### With VRChat Creator Companion

1. Open the [install page](https://jabulba.github.io/AvatarAccessoryFitter/) and click **Add to Creator Companion**.
2. In Creator Companion, find your Unity project and click **Manage Project**.
3. Add **Avatar Accessory Fitter** to the project.

To try a beta, open **Settings** in Creator Companion. Under **Packages**, turn on **Show Pre-Release Packages**.

### With Unity Package Manager

1. Download the package zip from the [latest release](https://github.com/Jabulba/AvatarAccessoryFitter/releases/latest). Unpack it outside your project's `Assets` folder. Unity uses the files there, so keep the folder after installation.
2. In Unity's **Window** menu, open **Package Manager**.
3. Click **+**, choose **Install package from disk** and select `package.json` in the unpacked folder.

## Fit a necklace

Drag the necklace into the scene beside your avatar. Select both in the Hierarchy. In Unity's **Tools** menu, choose **Avatar Accessory Fitter**, then **Necklace**.

1. In **Choose**, check that you selected the whole necklace and the right avatar. Drag missing objects into the empty fields from the Hierarchy. Click the **Fit It** button that names your avatar.
2. In **Adjust**, drag the front dot in the Scene view to raise or lower the pendant. When you like the fit, click **Apply the Fit**.
3. In **Swing**, if the necklace already has PhysBones, click **Keep Them** to keep its movement. Otherwise, click **Show** to preview the swing. Choose **Add the Swing** or **Skip this, the necklace stays still**.
4. If **Attach** opens, choose **Chest** for a hanging necklace or **Neck** for a collar or choker. Click **Attach to the Chest** or **Attach to the Neck**.

The fitter skips steps that don't apply. You can click a step's heading to go back. When you see **Your necklace is ready**, save the scene. If you chose to attach the necklace yourself, do that before uploading.

### See the finished necklace

When you close the window, the preview disappears. You'll see the original necklace where you put it. The **Fitted Necklace** component keeps your settings.

Reopen the fitter to see the preview. With [VRCFury](https://vrcfury.com) or Modular Avatar, you can also see the fit in Play mode. The fitter uses the avatar's current shape each time you upload or enter Play mode. This can add a few seconds.

Anyone who uploads the avatar needs the fitter installed unless you [make the fit permanent](Documentation~/advanced.md#change-the-necklace-for-good).

## Adjust the fit

![Blue dots on the cord control height, width and shoulder lift. The Adjust panel shows the same controls.](Documentation~/images/window.png)

*The screenshot shows an earlier version. In 0.1.0, Apply the Fit leaves the necklace in place in your scene.*

You can drag the dots, move a slider or type a value. Unity's Undo works for each change.

| What you want to change | Control |
| --- | --- |
| How low the necklace hangs | **Height** |
| How wide the cord spreads across the chest | **Width** |
| The gap between the necklace and the body | **Distance from body** |
| How deep the cord sits in fur | **Lie on fur**, when fur is nearby |
| How far the front sits to the left or right | **Sideways** under **More** |
| The height over one shoulder | **Left Shoulder** or **Right Shoulder** under **More** |

Click the curved arrow beside a value to reset it. **Start over** resets all the sliders. Compare your changes with **Show the original** or **Show the applied fit**. Click **Show the new fit** to return.

### Clothes

If the cord passes through a shirt, click **Lay It Over** to fit it over the shirt or **Leave It** to keep the current fit. You can change your choice under **The necklace lies over**. Hover over a name to see the part in the Scene view.

### Fur and hair

If fur covers the necklace, move **Lie on fur** toward **on top**. If the necklace floats above the chest, move it toward **sinks in**.

For a few stray tips, open **More** and try **Press fur under the necklace**. For a thick mane, [choose which tufts the cord can pass through](Documentation~/advanced.md#let-the-cord-pass-through-selected-tufts). **Hide fur and hair near the neck** only changes the preview.

### Follow body changes

With [VRCFury](https://vrcfury.com), the necklace can follow [blend shapes](Documentation~/advanced.md#how-the-necklace-follows-the-body), such as the chest expanding as the avatar breathes.

In **Adjust**, open **Follow body changes**. Click **Play** beside a change to preview it. Check the changes you want in VRChat. If an animation moves bones, the necklace follows the bone you attach it to.

## Let the necklace swing

The fitter can add a PhysBone so the pendant, hanging charms and front of the cord move as you walk or lean over. The necklace can be a single mesh with no bones.

Move the slider toward **Heavy** for a necklace that settles sooner or **Light** for a longer swing. To let each side of the cord move separately, choose **Also on their own**. [More swing settings](Documentation~/advanced.md#adjust-the-movement) control the angles and what hands can grab.

If the necklace came with PhysBones, start with **Keep them as they are**. If the pendant swings into the chest, try **Only fix how far they swing**. Choose **Replace them** if it turns around the wrong point. [See how to save each choice.](Documentation~/advanced.md#keep-or-replace-existing-physbones)

Reopen **Swing** to change or remove the swing. When you adjust the fit, the fitter recalculates the limits using your settings.

## Attach it to the avatar

VRChat uploads the necklace only if it's under the avatar in the Hierarchy. **Attach** makes it follow a bone while keeping its position and rotation in the scene.

- With VRCFury, the fitter adds an Armature Link and puts the necklace under the avatar if needed. VRCFury attaches it to the bone during upload.
- Without VRCFury, the fitter puts the necklace under the bone in the Hierarchy.

Open **Other ways** to pick a different bone, attach directly even with VRCFury, or choose **I'll Attach It Myself**. If you already use a Unity or VRChat Parent Constraint, keep its offsets.

## Change a fit later

Select the necklace in the Hierarchy and reopen the fitter. Click **Change the Fit**, adjust the preview and click **Apply the Fit** again.

**Restore Original** removes the **Fitted Necklace** component. Your attachment and hand edits stay in place. If an older beta recorded a different position, the fitter asks before discarding that record. It keeps the current position and rotation.

For a permanent fit, see [how to restore the original or switch back to fitting on upload](Documentation~/advanced.md#saved-fits).

### PC and mobile versions

Fit each necklace on its own avatar. Each copy keeps its own settings. If you copy just the necklace, [check the pendant bones](Documentation~/advanced.md#copy-a-necklace-to-another-avatar) before uploading.

## If something goes wrong

| What you see | What to try |
| --- | --- |
| "This necklace needs a hand" | Choose the whole necklace. Check the [piece roles](Documentation~/advanced.md#tell-the-pieces-apart), then [trace the cord](Documentation~/advanced.md#trace-the-cord-yourself) if needed. |
| The cord clips into the body or floats above it. | Click **Show** to find the spot. Try the suggested shoulder lift, **Press the Fur** or **Reset Adjustments**. **Apply Anyway** saves the fit with the warning. |
| "The cord bends sharply" | Click **Show**. You can keep the bend if it looks right. |
| There's no **Apply the Fit** button. | An unchanged fit shows **Done**. A [permanent fit](Documentation~/advanced.md#saved-fits) offers **Restore Original and Fit on Upload**. If the SDK is missing, install it to save a fit for upload. |
| "One step left" | [Attach the necklace](#attach-it-to-the-avatar) so it follows the avatar. |
| The necklace has its old shape in Play mode. | Check that the necklace is under the avatar. If you use VRCFury, check its Play mode setting in **Tools**. |
| A body slider makes the necklace clip. | [Check which blend shapes the necklace follows.](Documentation~/advanced.md#how-the-necklace-follows-the-body) |
| The pendant separates from its ring. | [Check the pose and the pendant's swing angle.](Documentation~/advanced.md#if-the-pendant-separates-from-its-ring) |
| The fitter asks for a VRCFury Blendshape Link. | [Add the link to the necklace.](Documentation~/advanced.md#if-a-shape-is-missing) |
| "Upload with this necklace?" | The fit has a new problem. Choose **Stop** to review it or **Upload Anyway** to accept it. |
| "The necklace could not be fitted" | The upload stopped. Read the message, then check the [avatar and its meshes](Documentation~/advanced.md#choose-exactly-what-the-necklace-lies-over) and the [pendant bones](Documentation~/advanced.md#copy-a-necklace-to-another-avatar). |

## Report a problem

Click **Report a problem** at the bottom of the window or [open an issue on GitHub](https://github.com/Jabulba/AvatarAccessoryFitter/issues). Include the avatar and necklace names, what you tried, and a screenshot of the fitter and the Scene view.

[Advanced guide](Documentation~/advanced.md) · [Glossary](GLOSSARY.md) · [Contributing](https://github.com/Jabulba/AvatarAccessoryFitter/blob/main/CONTRIBUTING.md)

## License

You can use, change and share the fitter under the [MIT license](LICENSE.md). Keep the license notice with your copy.
