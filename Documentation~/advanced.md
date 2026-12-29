# Advanced guide

Most necklaces only need the steps in the [README](../README.md). This page explains the **Advanced options** of the Necklace Fitter window, for the times when the tool needs your help or you want full control.

## Tell the pieces apart

**Advanced options → Necklace pieces** lists every separate part of the necklace and its role. If the tool cannot work out the roles, the same list appears in the first step under **This necklace needs a hand**.

| Role | Meaning |
| --- | --- |
| **Cord** | The one bendable strand. |
| **Clasp** | A rigid fastener. It moves with the cord and keeps its shape. |
| **Pendant** | The rigid ornament with its hanging loop. The front of the cord hangs from it. |
| **Charm** | Any other ornament on the cord, also a bead. It keeps its place along the cord. |
| **Ignore** | Anything that should stay as it is. |

Click a piece in the Scene view or in the list, then set its role. To change several at once, hold **Ctrl** to add pieces one by one, or **Shift** in the list to take a whole range. Double-click a piece in the list to see it up close. There can be only one **Cord** and one **Clasp**. A **Pendant** can have several pieces if they belong to the same mesh. Any number of pieces can be a **Charm**, and those that touch each other move as one. If the clasp is welded to the cord, separate them in Blender first.

The tool chooses these roles by itself. The biggest ornament that hangs at the front is the pendant, and the others on the cord are charms. The name of an object counts first, so everything in one called “Charms” becomes a charm. A charm hangs straight down and leans on the body where that is in the way. A bead or a gem that sits on the cord turns with it. A tassel with loose threads moves in one piece, and so does a hanging chain. A pendant made of several meshes becomes a charm, because only pieces of one mesh can be the **Pendant**. It hangs and swings all the same.

## Trace the cord yourself

The tool follows the middle of the cord from the front, over both shoulders, to the back. **Advanced options → Cord path** lets you correct that line.

1. Keep **Follow detected cord** ticked if you can. It follows the real bends between your marks.
2. Use **Move Front**, **Move Back**, **Move Left Shoulder** or **Move Right Shoulder** for a mark in the wrong place. Click near the cord in the Scene view, put the handle in the middle of the tube and press **Place point**.
3. If the line still leaves the cord, press **Add guide** and place an extra point there.

**Restore suggested path** goes back to what the tool found. **Clear marks and guides** starts over. Undo works for both.

The cord must be a single tube. It can be a closed loop, or have two ends that meet at the clasp or pendant.

## Choose exactly what the necklace lies over

The list **The necklace lies over** in the **Adjust** step shows the meshes near the neck. Ticked ones hold the necklace up. It may go through the others.

- Fur and hair are tucked away under **Show fur and hair**, because a necklace rarely lies on top of them. A ticked one has its own **Lie on it** slider. The tool knows fur by its name, such as “Mane” or “Fluff”. Any other mesh counts as clothing, which always stays whole.
- Drag a mesh into **Add clothing** if it is missing from the list.
- An avatar without a humanoid rig starts with its largest mesh ticked. Check the list, because the tool cannot tell where the neck is. Charms then hang straight down and do not lean on the body, so look for spots where they go in.
- If a mesh is gone since you saved the fit, the window asks for a replacement or lets you remove it.

**Let Fur Clip Through** leaves out separate parts of a mesh. Fur that is joined to the body without a gap cannot be chosen separately.

The necklace is fitted to the pose the avatar is in right now, so pose it first.

## Press fur under the necklace

**More → Press fur under the necklace** in the **Adjust** step takes care of tips that still cover the cord or pendant. The tool finds the fur and tells you if there is none, and the preview shows the result. Apply the fit again after you change this.

Only the copy that is uploaded or played gets the pressed fur, as one more blend shape on every mesh that is pressed. Your avatar does not change. That is why **Change the necklace for good** does not press any fur.

- A thick mane or ruff stays as it is, because pressing it would tear it open. Use **Lie on fur** for those, or tick the mane under **The necklace lies over**.
- Other fur meshes are pressed even if they are not ticked. Clothing and fur that you let clip through stay as they are.
- Fur behind the neck is pressed too, whether or not the necklace lies on top of it there.
- Pressed fur no longer counts as too close, so a necklace may sink into it. If fur is too thick to press, or the cord reaches the body underneath, the red box stays.
- If a VRCFury toggle hides the necklace, the fur springs back. If you hide the necklace in another way, the fur stays pressed. It also stays pressed if one toggle shows the necklace while another one hides the object around it.

## How the necklace follows the body

The tool looks at every animation on your avatar and at every VRCFury toggle and slider, and lists the blend shapes that they change and that move the skin close to the necklace. For each of them it works out where the necklace goes with the shape at 0 and at 100, and gives the necklace a blend shape of the same name. Skin moves in a straight line between the two, and so does the necklace. A VRCFury Blendshape Link then copies the value of the body’s shape to the necklace when you upload. It links only these shapes, never the necklace’s own sliders.

- The body can have any value from 0 to 100 while you fit. With that value, the necklace looks exactly like the fit. A shape with a value outside of that range is not in the list.
- Several changes at the same time add up, like they do on the body.
- The necklace gets closer to the body than at rest only if it cannot be avoided. The window tells you by how much when you press **Play**.
- A shape counts as one that hides something if its name says so, or if it moves the skin by more than 8 cm. You can still switch it on.
- Every shape makes the necklace’s meshes a bit larger, and an upload takes a few seconds longer with many of them. Switch off what you never use.
- Necklaces that you fitted with an earlier version only follow the breathing animation that was chosen then, until you change something in the list.
- A pendant that is a separate object stays in one piece and keeps its swing. Unity can only move skinned meshes this way, so the pendant is drawn by a skinned copy named **(moving)** underneath it, and its own renderer is switched off. This adds one skinned mesh to the avatar.
- Toggles that switch the whole necklace or pendant on and off keep working. An animation that changes the pendant’s own renderer or material has to use the copy instead.
- Charms move with the cord in the same way. Each charm that is a separate object also gets a skinned copy.
- Several charms in one mesh go to different places, so the fit has to reshape that mesh. If it neither follows the body nor swings, a copy named **(fitted)** then draws it. Something that you had hidden stays hidden.
- A clasp that is a separate object moves and turns with the cord at the neck, and gets a skinned copy too.
- The bones of a swing stay where they are when the body changes. While the pendant swings, it can come off its ring by a few millimeters.

All of this is added to the copy that is uploaded or played.

## How the swing works

- The tool adds bones to the necklace, and draws the cord and the pendant with skinned copies named **(swinging)**. **Cord Swing** moves the upper half of the cord’s front, and **Front Swing** inside it the lower half. **Pendant Swing** hangs from that. If only the cord or the pendant can move, only its bones are added. Charms each get a **Charm Swing**, and everything is then inside an object named **Necklace Swing**. Their own renderers are switched off. If a part also follows the body, one copy does both. Your model and prefab files do not change.
- If only the pendant swings and it is an object of its own that already turns around the right point, it gets the PhysBone itself and nothing else is added.
- With **Also on their own**, the cord also gets a **Left Swing** and a **Right Swing**. They bend the sides between the shoulder and the front, and hang from a few more bones named **Still**. If the sides have no room to move on their own, these bones are left out.
- Only the front of the cord moves. The movement fades out towards the shoulders, or towards the place you choose with **Swing ends at**. It always ends before the clasp and before the first hanging charm on each side, and the cord stays still if a charm hangs close to its middle. A cord that lies flat on the body stays still, and so does one with a detail on it that you set to **Ignore**, because the detail would stay behind.
- Each charm swings to the side up to half the gap to its neighbor, because nothing else stops two charms from passing through each other. All charms share one limit, because one PhysBone moves them. If some have less room than the others, they can stay still so that the others move more.
- When the cord moves, the limits are square (**Polar**). Close to the body they are narrow, and they get wider the farther the necklace lifts off it. That is why it can fall away from the chest without going into the body on its way. If only the pendant or the charms move, each limit is a cone that leans away from the body.
- If there is not enough room for the chosen angle, the limit gets smaller. The cord, its sides and the pendant are checked together, in every mix of positions. The cord also moves less where it would bend too sharply, and a little less when the pendant would otherwise have no room.
- VRChat needs a bit more time for square limits than for cones. One necklace has only a few of them.
- In older versions the whole front of the cord moved as one stiff piece, or it could hardly lift off the chest. A necklace that already swings keeps that until you press **Update the Swing**.
- The limits are measured in the pose you fitted in. When the avatar moves its head or body a lot, they can still come closer than that. For example, the cord can touch the chin when you bend down and also put your chin on your chest.
- Standing upright, the necklace hangs exactly as it was fitted. Gravity only moves it once the avatar leans.
- The swing adds one PhysBone that moves the cord, the pendant and all charms. Its curves hold the limits and forces of each bone, so do not flatten them. Some bones named **Still** only keep the others in order, so do not remove them. VRChat on mobile removes all PhysBones of an avatar that has too many.
- The PhysBone is made during the upload. To change it by hand, for example to give it a parameter, [change the necklace for good](#change-the-necklace-for-good) first.
- Bones and PhysBones that came with the necklace move along with the fit. **Replace them** removes the PhysBones that move the cord, the pendant or a charm and remembers them. PhysBones on details that you set to **Ignore** always stay.


## Measurements

**Advanced options → Measurements** shows how close each part is to the body.

- **Show measurements in the Scene view** draws the fitted shape as lines and marks the closest point.
- **Compare with automatic fit** puts your version beside the untouched one.
- **Override pendant clearance** and **Override clasp clearance** give that part its own gap. Otherwise it uses **Distance from body**. Charms use the gap of the pendant. Without a pendant it is called **Override charm clearance**. A negative gap lets the part sink in by that much. The pendant stays farther out if the cord it hangs on would otherwise come too close.
- **Inspect section** and **Show minimum** move the magnified cut along the cord.
- **Left Shoulder lift** and **Right Shoulder lift** appear once you lift a shoulder. **Narrow** moves only one spot, **Local** a few centimeters around it, and **Spread** the most, for the gentlest bend.

The symbols mean:

| Symbol | Meaning |
| --- | --- |
| Red **!** | Too close to the body, or the cord folds back on itself. |
| Red **X** | The cord passes through itself. |
| Amber **~** | An overlap you allowed, or a sharp bend. Check that you like how it looks. |

## Change the necklace for good

**Advanced options → Change the necklace for good** puts the finished fit on the necklace in your scene, with its new meshes, copies, link and PhysBone. The upload then has nothing left to do. Use it

- to change the added PhysBone or its copies by hand,
- to share the avatar with someone who does not have this tool,
- if another tool needs to see the finished necklace in the scene.

The meshes are saved in `Assets/AvatarAccessoryFitter`. Keep that folder in your project. **Restore Original** still brings the necklace back, together with the PhysBones it came with. If you change the added PhysBone, setting up the swing or applying a fit writes it again, and the tool asks before it replaces your changes.

You can open a permanent fit and preview changes without replacing its meshes or PhysBone. Choose **Restore Original and Fit on Upload** to bring the original necklace back into the scene and save your new choices on **Fitted Necklace**. The permanent version stays in **Saved fits**.

If the VRChat Avatars SDK is missing, install it to save a fit for upload. To fit permanently without the SDK, open **Advanced options → Change the necklace for good** and press **Change the Necklace for Good**.

## Saved fits

Every fit that changed the necklace for good is kept. Each one starts from the original necklace, so applying again never wears the shape down. **Advanced options → Saved fits** lists them.

- **Switch to fit** puts that version back on the necklace.
- **Refit** starts a new fit from its settings.
- **Restore Original** returns to the necklace from before the first fit.

If you changed the necklace by hand, the fitter asks before replacing your edits. This includes moving the clasp, changing the skinned cord’s bounds and adjusting the swing PhysBone. **Cancel** keeps your edit and leaves the list of saved fits alone.

An earlier beta could save a fit on a bone that moves the body. The fitter blocks **Switch to fit** and **Refit** for that version. Select the cord, choose **Restore Original** if it still wears the fit, then apply the fit to the necklace for upload.

Unpacking a prefab keeps the saved fits. A copy of a necklace, an avatar or a whole scene gets its own list when you choose the copy in the window, and changing one never changes the other. The copy must be wearing a fit at that moment. If it wears the original shape, it starts with an empty list.

Each fit is a mesh file in `Assets/AvatarAccessoryFitter`. If you delete one that a necklace is wearing, **Restore Original** repairs the necklace.
