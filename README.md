# Avatar Accessory Fitter

Fit a necklace to your VRChat avatar in the Unity Editor. Choose the necklace and the avatar, and the tool shapes the cord around the neck, over the shoulders and down the chest. Adjust it if you like, then bake.

![The same necklace before and after fitting](Documentation~/images/before-after.png)

The cord changes length to suit thin and thick necks. Its thickness and the pendant keep their size, and the pendant keeps its swing. Your original files are never changed.

## What you need

- **Unity 6** (6000.0) with the VRChat Avatars SDK for Unity 6.
- **An avatar with a humanoid rig.**
- **A necklace with a cord that is a tube**: one closed loop, or two ends that meet at a clasp or pendant. If the pendant swings, keep it as a separate object, not merged into the cord.

## Install

**With the VRChat Creator Companion:** open the [install page](https://jabulba.github.io/AvatarAccessoryFitter/) and press **Add to Creator Companion**. Then open your project in the Creator Companion, choose **Manage Project** and add **Avatar Accessory Fitter**. To try betas, turn on **Settings → Packages → Show Pre-Release Packages** first.

**Without it:** download the zip from the [latest release](https://github.com/Jabulba/AvatarAccessoryFitter/releases/latest) and unpack it anywhere outside your project’s `Assets` folder. In Unity, open **Window → Package Manager**, press **+**, choose **Install package from disk** and select the unpacked `package.json`.

## Fit a necklace

![The Necklace Fitter window next to a fitted necklace](Documentation~/images/window.png)

1. **Drag the necklace and the avatar into the scene**, then open **Tools → Avatar Accessory Fitter → Necklace**.
2. **Choose both in the window.** Drag them in from the Hierarchy. If the necklace is already inside the avatar, the avatar is found for you. The fitted necklace appears right away, and it doesn’t matter where the original was standing.
3. **Adjust it if you want to.** Use the sliders, or drag the round dots in the Scene view. Undo works for every change.
4. **Press Bake.** The necklace in your scene is now the fitted one.

### Attach it to the avatar

After baking, the window offers two ways to make the necklace follow a bone, with the upper chest or chest suggested:

- **VRCFury Armature Link** keeps the necklace in the avatar’s root and joins it to the bone when you upload. This appears if VRCFury is installed.
- **Move Under Bone** puts the necklace inside the bone right away.

A necklace that is only placed inside the avatar does not follow the body. When the avatar moves, even into its standing pose, the necklace stays behind and can end up inside the chest.

You can also attach it your own way, before or after fitting. The necklace is never moved unless you press one of these buttons.

### Adjustments

| Slider | What it does |
| --- | --- |
| **Height** | Moves the front higher or lower on the chest. |
| **Width** | Spreads the front of the cord to the sides. |
| **Sideways** | Moves the front to the avatar’s left or right. |
| **Left Shoulder**, **Right Shoulder** | Lifts or lowers the cord on that shoulder. |
| **Gap to body** | Sets the space between the necklace and the body. |

**Fitted** and **Original** switch between the new shape and the one you started with. After a bake, **Original** becomes **Last Baked** and shows the necklace you baked. **↺** resets one slider and **Reset All** resets them all.

### Breathing

If your avatar has a breathing animation, the necklace can rise and fall with the chest. This needs [VRCFury](https://vrcfury.com).

The tool looks for the animation and shows it under **Breathing**. Press **Play** to watch it in the Scene view, then bake as usual. To use another animation, drag it into the field or press the arrow to pick from the ones found. Clear the field to keep the necklace still.

The necklace follows the same blend shapes as the body, so it stays in step however the breathing is switched on or mixed. Breathing that moves bones instead of blend shapes is not supported yet. The necklace still follows the bone it is attached to.

### Fur, hair and clothes

Small tufts and separate fur meshes never push the cord away. A big mane that is part of the body can, and then the necklace goes around it. To let it clip instead:

1. Press **Let Fur Clip Through**.
2. Click the fur in the Scene view. Similar tufts are chosen together. Hold **Shift** to choose just one, or click again to undo.
3. Press **Done**.

![A mane being chosen, and the necklace resting under it](Documentation~/images/fur.png)

**Hide fur and hair near the neck** keeps the necklace in sight while you adjust it. It only affects the view while the window is open.

To lay the necklace over a shirt or jacket, open **Rests on** and tick that piece of clothing.

## Change a fit later

Select the necklace and open the window again. **Adjust This Fit** continues from your saved settings. **Restore Original** brings back the necklace as it was before the first fit.

Fits are saved in `Assets/AvatarAccessoryFitter`. Keep that folder in your project.

## PC and mobile versions

Fit each version of the necklace on its own avatar. Each one keeps its own settings.

## If something goes wrong

| You see | Try this |
| --- | --- |
| **“The cord goes … mm into the body”** or **“… is … mm from the body”** | Press **Show** to look at the spot, then **Lift Left Shoulder**, **Lift Right Shoulder** or **Reset Adjustments** if offered. **Bake Anyway** keeps the fit as it is. |
| **“The cord bends sharply”** | This is only a hint. Press **Show** and check that you like how it looks. |
| **“This necklace needs a hand”** | The tool could not tell the cord, clasp and pendant apart, or lost the cord’s path. Choose each piece’s role, or see [Trace the cord yourself](Documentation~/advanced.md#trace-the-cord-yourself). |
| **“Which avatar is this necklace for?”** | Choose your avatar from the list, or drag it into **Avatar**. |
| **“This animation does not change the shape of the body under the necklace”** | The animation moves bones or another mesh. Choose another animation, or clear **Breathing**. |
| **“add a VRCFury Blendshape Link”** | The link is missing, or this version of VRCFury could not be set up automatically. Add the component to the necklace and fill it in as the message says. |
| **“Not attached to … yet”** | The necklace sits in the right place but does not follow the body, so it ends up inside the chest once the avatar moves. Press one of the two buttons below the message, or attach it your own way. |
| **“Save Scene and Bake”** | The scene has not been saved yet. This button does both. |

Most necklaces never need the **Advanced** section. The [advanced guide](Documentation~/advanced.md) explains what is in it.

## Report a problem

Open an [issue](https://github.com/Jabulba/AvatarAccessoryFitter/issues) with a screenshot of the window and the Scene view, and name the avatar and necklace.

Working on the tool itself? See [development notes](Documentation~/development.md) and the [glossary](GLOSSARY.md).

## License

[MIT](LICENSE.md). You can use, change and share it, as long as you keep the license notice.
