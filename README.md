# Avatar Accessory Fitter

Fit a necklace to your VRChat avatar in the Unity Editor. Choose the necklace and the avatar, and the tool shapes the cord around the neck, over the shoulders and down the chest. Adjust it if you like, then apply it.

![The same necklace before and after fitting](Documentation~/images/before-after.png)

The cord changes length to suit thin and thick necks. Its thickness, the pendant and the charms keep their size, and the pendant keeps its swing. Your original files are never changed.

## What you need

- **Unity 6** (6000.0) with the VRChat Avatars SDK for Unity 6.
- **An avatar.** A humanoid rig gives the best result.
- **A necklace with a cord that is a tube**: one closed loop, or two ends that meet at a clasp or pendant.

## Install

**With the VRChat Creator Companion:** open the [install page](https://jabulba.github.io/AvatarAccessoryFitter/) and press **Add to Creator Companion**. Then open your project in the Creator Companion, choose **Manage Project** and add **Avatar Accessory Fitter**. To try betas, turn on **Settings → Packages → Show Pre-Release Packages** first.

**Without it:** download the zip from the [latest release](https://github.com/Jabulba/AvatarAccessoryFitter/releases/latest) and unpack it anywhere outside your project’s `Assets` folder. In Unity, open **Window → Package Manager**, press **+**, choose **Install package from disk** and select the unpacked `package.json`.

## Fit a necklace

![The Necklace Fitter window next to a fitted necklace](Documentation~/images/window.png)

Drag the necklace and the avatar into the scene, select both and open **Tools → Avatar Accessory Fitter → Necklace**. The window leads you through four steps. Finished steps fold away, and you can click any of them to go back.

1. **Choose** the necklace and who wears it. If your avatar is not in the list, drag it from the Hierarchy into **Avatar**. The Scene view shows the necklace on your avatar. Then press **Fit It**. It doesn’t matter where the necklace was standing.
2. **Adjust** the fit if you want to. Drag the round dots in the Scene view, move the sliders or type a value. Undo works for every change. Press **Apply the Fit** to save your choices in a **Fitted Necklace** component on the necklace. The avatar and necklace keep their positions, rotations and meshes in the scene.
3. **Swing** is optional. It lets the pendant, the charms and the front of the cord move with a PhysBone. The step appears when the VRChat Avatars SDK is in your project.
4. **Attach** the necklace to your avatar, so that it is uploaded with it and moves with the body.

The window says **Your necklace is ready** when nothing is left to do. Save the scene and upload as usual.

### See the finished necklace

The fitter places and shapes the necklace on the copy of your avatar used for upload or Play mode. It also adds movement with the body and swing there. When you close the fitter, the necklace in your scene is still where you put it. You see the finished necklace

- in the Scene view while the Necklace Fitter window is open,
- in Play mode, if [VRCFury](https://vrcfury.com) or Modular Avatar is in your project,
- in VRChat.

The fit is made anew each time, so it also fits when you changed the body since. This makes uploading and starting Play mode a few seconds longer. If the new fit has a problem that you have not seen yet, the upload asks you first.

Everyone who uploads the avatar needs this tool in their project. If you want to share the avatar without it, see [Change the necklace for good](Documentation~/advanced.md#change-the-necklace-for-good).

### Adjust the fit

| Control | What it does |
| --- | --- |
| **Height** | Moves the front higher or lower on the chest. |
| **Width** | Spreads the front of the cord to the sides. |
| **Distance from body** | Sets the space between the necklace and the body. |
| **Lie on fur** | Lets the necklace sink into the fur, or lie on top of it. Only there if your avatar has fur near the necklace. |
| **Sideways** | Moves the front to the avatar’s left or right. |
| **Left Shoulder**, **Right Shoulder** | Lifts or lowers the cord on that shoulder. |

The last two rows are under **More**. The round arrow next to a changed value puts that one back, and **Start over** puts every control back. **Show the original** lets you compare with the necklace you started with, or with the applied one if there is one.

### Clothes

The window tells you when the necklace goes through a piece of clothing. Press **Lay It Over** to put the necklace on top of it, or **Leave It** if you like it that way. You can change your mind under **The necklace lies over**. Point at a name there to see in the Scene view what it is.

### Fur and hair

**Lie on fur** decides what happens to fur that is part of the body. It starts in the middle: small tufts end up under the necklace, higher ones may still poke through. Slide it to **on top** to rise above higher fur too, or to **sinks in** to stay close to the body.

Under **More** you find three extras:

- **Pendant on fur** is the same, but only for the pendant and the charms. They cannot bend, so on high fur they tilt or stand off the chest. It follows the first slider until you change it. Without a pendant it is called **Charms on fur**.
- **Press fur under the necklace** pushes tips that still cover the necklace under it. Only the copy that is uploaded or played changes. If a tuft is the reason for a red box, **Press the Fur** in that box does the same. The [advanced guide](Documentation~/advanced.md#press-fur-under-the-necklace) explains which fur it can press.
- **Also lie on fur at the back** puts the necklace on top of a mane behind the neck. Otherwise it goes under it.

Separate fur meshes, such as a mane or hair, do not hold the necklace. Tick one under **The necklace lies over**, behind **Show fur and hair**, to put the necklace on top. **Lie on it** then lets the necklace sink into it a little.

A big mane that is part of the body can still push the cord away. To let it clip instead:

1. Open **More** and press **Let Fur Clip Through**. The button is only there if your avatar has loose fur near the necklace.
2. Click the fur in the Scene view. What you can click is blue, and what you chose turns orange. Similar tufts are chosen together. Hold **Shift** to choose just one, or click again to undo.
3. Press **Done**.

![A mane being chosen, and the necklace resting under it](Documentation~/images/fur.png)

**Hide fur and hair near the neck** keeps the necklace in sight while you adjust it. It only affects the view during this step. Your avatar does not change.

### Follow body changes

Breathing, muscle sliders, flexing: many avatars change the shape of their body in game. The necklace moves along, so it doesn’t sink into the chest or float in front of it. This needs [VRCFury](https://vrcfury.com) and works by itself.

Open **Follow body changes** in the **Adjust** step to see everything that moves the skin under the necklace. The checkbox on the bar switches all of it on or off, and every line has its own. Press **Play** to watch one of them in the Scene view.

Changes that hide or shrink a part of the avatar are at the end of the list and switched off, because the necklace would follow them into the body.

The necklace follows blend shapes. A body that changes by moving or scaling bones only takes the necklace along if it moves the bone that the necklace is attached to.

### Let the necklace swing

The tool can add a PhysBone that is worked out for your avatar. The pendant and every hanging charm turn around the place where the cord passes through, and the front of the cord bends softly along with them. When you bend down, lie on your side or hang upside down, the necklace falls away from your chest. Everything stops before it goes into the body. The necklace needs no bones for this, and everything can be in one mesh.

First pick how the sides of the cord move. **With the front** uses fewer bones. With **Also on their own**, the left and right side also move by themselves, which adds three bones.

Move the slider between **Heavy** and **Light**. A heavy necklace moves little while you walk, and a light one swings easily. The Scene view shows how far the necklace can swing, which is the same for both. Press **Show** to see it again. **More** has separate sliders for **Pendant**, **Charms**, **Cord**, **Bounce** and **Gravity**, and lets you choose whether hands can push or grab the pendant and charms. **Cord** is how high the front can lift. It starts at 45°, and with more the pendant can come up to your face. **Swing ends at** is where the cord becomes still on its way to the back. 100 % is the shoulder. Then press **Add the Swing**, or **Skip this** if the necklace should stay still.

When you change the fit later, the swing is worked out again with the same settings. Click the **Swing** step to change or remove it.

If the necklace came with its own PhysBones, the step checks them on your avatar and recommends one of these:

- **Keep them as they are.** This is what happens if you choose nothing.
- **Only fix how far they swing.** Everything else about them stays.
- **Replace them.** For example when the pendant turns around the wrong place, or part of it follows another bone.

### Attach it to the avatar

A necklace beside the avatar is not uploaded with it, and one that only sits inside the avatar stays in place when the body moves. The last step takes care of both. Choose what the necklace should follow:

- **Chest** suits necklaces that hang down.
- **Neck** suits collars and chokers. It is suggested when the necklace sits that high.

**Attach** can change the parent in the Hierarchy. The necklace keeps its position and rotation in world space. With [VRCFury](https://vrcfury.com), it adds an Armature Link and puts the necklace under the avatar if needed. The necklace joins the bone on upload. Without VRCFury, Attach makes the necklace a child of the bone right away. **Other ways** lets you pick another bone or attach directly even with VRCFury. If you prefer to do it yourself, press **I’ll Attach It Myself** there and the window stops reminding you.

If you already use a Unity or VRChat Parent Constraint on the necklace, keep its offsets. The fitter shapes the necklace around the neck while the constraint keeps it attached.

## Change a fit later

Open the window again. It comes back with your last necklace. After restarting Unity, select the necklace first. **Change the Fit** continues from your saved settings. A copy of the necklace or avatar keeps those settings.

When copying just the necklace to another avatar, check the bones of a skinned pendant and the root of its PhysBone. If fitting would move a pivot on the first avatar, the upload stops. Point both at the new avatar or copy the whole avatar. For a permanent fit, the pivot must be inside the necklace so **Restore Original** can bring it back.

For a fit saved for upload, **Restore Original** removes **Fitted Necklace**. Your attachment and any changes you made by hand stay in place. If an earlier beta moved the necklace, the fitter asks before discarding its old placement record. It keeps the current position and rotation.

For a [permanent fit](Documentation~/advanced.md#change-the-necklace-for-good), choose **Change the Fit** and then **Restore Original and Fit on Upload** to bring back the original necklace in the scene and save your fit for upload.

## PC and mobile versions

Fit each version of the necklace on its own avatar. Each one keeps its own settings.

## If something goes wrong

| You see | Try this |
| --- | --- |
| **“The cord goes … mm into the body”** or **“… is … mm from the body”** | Press **Show** to look at the spot, then **Press the Fur**, **Lift Left Shoulder**, **Lift Right Shoulder** or **Reset Adjustments** if offered. **Apply Anyway** keeps the fit as it is. |
| **“The necklace goes through …”** | Press **Lay It Over** to put it on top of that clothing, or **Leave It**. |
| **“The cord bends sharply”** | This is only a hint. Press **Show** and check that you like how it looks. |
| **“This necklace needs a hand”** | The tool could not tell the cord, clasp and pendant apart, or lost the cord’s path. Choose each piece’s role, or see [Trace the cord yourself](Documentation~/advanced.md#trace-the-cord-yourself). |
| **The necklace sinks into the body when I use a slider in game** | Open **Follow body changes** in the **Adjust** step and check that the slider’s shape is switched on. If it is not in the list, it does not move the skin under the necklace with a blend shape. |
| **The pendant comes off its ring for a moment** | The pendant swings around the place where its ring was when you made the fit. If a body change moves it far away from there, a small gap can show while it swings. Set the body in the scene the way you wear it most, or let the pendant swing less. |
| **“add a VRCFury Blendshape Link”** | The link is missing, or this version of VRCFury could not be set up automatically. Add the component to the necklace and fill it in as the message says. |
| **“One step left”** | The necklace is not attached to your avatar yet. Choose **Chest** or **Neck** and press the green button. |
| **“Upload with this necklace?”** | Something changed since you applied the fit, and now it has the problem that the message names. Press **Stop** and open the window to look at it, or **Upload Anyway**. |
| **“The necklace could not be fitted”** | The upload stopped. The message says what is missing, such as the mesh that the necklace rests on. Open the window and choose the avatar again. |
| The necklace has its old shape in Play mode | Check in the **Tools** menu that VRCFury runs in Play mode, and that the necklace is inside the avatar. |

Most necklaces never need the **Advanced options**. The [advanced guide](Documentation~/advanced.md) explains what is in it.

## Report a problem

Press **Report a problem** at the end of the window, or open the [issue tracker](https://github.com/Jabulba/AvatarAccessoryFitter/issues) here. Add a screenshot of the window and the Scene view, and name the avatar and necklace.

Working on the tool itself? Start with [how to contribute](CONTRIBUTING.md).

## License

[MIT](LICENSE.md). You can use, change and share it, as long as you keep the license notice.
