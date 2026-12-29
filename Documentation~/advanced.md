# Advanced guide

For a first fit, see [Fit a necklace](../README.md#fit-a-necklace).

| What do you want to do? | Where to start |
| --- | --- |
| Fix a pendant that bends with the cord | [Check the piece roles](#tell-the-pieces-apart) |
| Correct a line that cuts across the necklace | [Trace the cord](#trace-the-cord-yourself) |
| Fit over a shirt or under a mane | [Choose the meshes](#choose-exactly-what-the-necklace-lies-over) or [adjust the fur](#fur-and-hair) |
| Find where the cord touches the body | [Check the measurements](#measurements) |
| Keep the necklace on the chest during an animation | [Follow body changes](#how-the-necklace-follows-the-body) |
| Change how far the pendant moves | [Adjust the swing](#how-the-swing-works) |
| Share the avatar without installing the fitter | [Make the fit permanent](#change-the-necklace-for-good) |
| Recover a previous fit or move it to another avatar | [Open saved fits](#saved-fits) or [check a copy](#copy-a-necklace-to-another-avatar) |

## Tell the pieces apart

If you see **This necklace needs a hand**, check that you selected the whole necklace in the Hierarchy. The window lists the pieces it found. You can also open **Necklace pieces** under **Advanced options**.

Select a piece in the list or Scene view, then choose its role. Double-click a list entry to zoom in. Hold Ctrl to add or remove pieces. Hold Shift in the list to select a range.

| Role | Which pieces to select |
| --- | --- |
| **Cord** | The single strand that bends around the neck. |
| **Clasp** | The fastener that turns with the cord. Only one piece can be the clasp. |
| **Pendant** | The main ornament and its hanging loop. All its pieces must belong to one mesh. |
| **Charm** | Other ornaments and beads. Charms that touch move together. |
| **Ignore** | Details you want to leave unchanged. |

The fitter checks object names first. It treats every piece in an object named `Charms` as a charm, for example. Otherwise, it picks the largest ornament hanging at the front as the pendant.

If the pendant spans several meshes, assign its pieces to **Charm**. They can still hang and swing together. A hanging charm rests against the body. A bead sits on the cord and turns with it. A tassel or a hanging chain moves as one piece.

If the clasp and cord share welded vertices, separate them in a mesh editor such as Blender before fitting.

## Trace the cord yourself

Under **Advanced options**, open **Cord path**. Check that the line runs through the center of the tube, including around bends.

1. If **Follow detected cord** is available, leave it on. The fitter follows the tube between your marks. Turn it off to draw the path using your marks and guides alone.
2. Check the front, back and both shoulders. Use **Mark** for a missing point or **Move** to correct one. For example, click **Move Left Shoulder**.
3. Click near the cord in the Scene view. Drag the handle to the center of the tube and click **Place point**.
4. If the line cuts across a bend between marks, click **Add guide** and place a point on that bend.

**Restore suggested path** brings back the path the fitter detected. **Clear marks and guides** lets you start again. You can undo either action.

## Choose exactly what the necklace lies over

Pose the avatar before fitting. Under **The necklace lies over** in **Adjust**, check the body and any clothes you want the cord to rest on. The cord rests on the outermost checked layer. It can pass through unchecked layers.

If a shirt is missing, drag it from the Hierarchy into **Add clothing**. If you removed a mesh after saving the fit, choose a replacement or remove its entry when the window asks.

### Avatars without a humanoid rig

Place the necklace around the neck before fitting. The fitter starts with the necklace's current position and selects the largest visible mesh. Check that it picked the body. Charms hang straight down on these avatars, so look for places where they pass through the chest.

In **Attach**, drag the bone you want the necklace to follow from the Hierarchy into **Bone**.

## Fur and hair

Start with **Lie on fur** in **Adjust**. At the default setting, the cord rests on small tufts. Longer tufts can stick through it. Move the slider toward **on top** to lift the cord or toward **sinks in** to bring it closer to the skin.

### Fit the pendant or the back of the cord

Open **More** in **Adjust**. **Pendant on fur** controls the pendant and charms. It follows **Lie on fur** until you change it. On a necklace without a pendant, look for **Charms on fur**. A rigid ornament can tilt or sit farther out on thick fur.

The cord passes under a mane at the back of the neck by default. Turn on **Also lie on fur at the back** to raise it over the mane.

### Fit over a separate mane or hair mesh

Under **The necklace lies over**, click **Show fur and hair**. Check the mesh and adjust its **Lie on it** slider. The fitter recognizes fur by names such as `Mane` and `Fluff`. It treats other clothing meshes as solid.

### Let the cord pass through selected tufts

If one tuft pushes the whole cord away from the neck, let the cord pass through it. You can select loose tufts. The fitter can't separate a tuft that shares vertices with the skin.

1. In **Adjust**, open **More** and click **Let Fur Clip Through**. The button appears when the fitter finds loose fur near the necklace.
2. Click a blue tuft in the Scene view. Selected tufts turn orange. The fitter selects similar tufts together. Hold Shift to select just one, or click again to undo a selection.
3. Click **Done**. The fitter hides nearby fur so you can see the cord. Uncheck **Hide fur and hair near the neck** to see the result with the fur visible.

![The cord sits over the highlighted mane on the left. On the right, it follows the neck underneath the mane.](images/fur.png)

## Press fur under the necklace

If a few tips still cover the cord or pendant, open **More** in **Adjust** and turn on **Press fur under the necklace**. The warning panel offers **Press the Fur** when pressing would fix the problem. Check the preview and apply the fit again.

The fitter presses fur on the upload or Play mode copy. It adds a blend shape to each affected mesh. Your scene avatar keeps its original fur, even with a [permanent fit](#change-the-necklace-for-good).

- The fitter can press fur behind the neck and on separate fur meshes, even if you left them unchecked. It skips clothing and tufts you chose to let the cord pass through.
- A thick mane can split open if pressed. The fitter leaves it alone. Try **Lie on fur** or check the mane under **The necklace lies over**.
- The cord can sink into pressed fur. A warning remains if the cord reaches the skin or the fur is too thick to press.

The fur returns to its original shape when a VRCFury toggle hides the necklace. It stays pressed if you hide the necklace another way, or if one toggle shows it while another hides its parent.

## Measurements

Open **Measurements** under **Advanced options**. The gap between the outside of a part and the body or clothing is its *clearance*. A reading of 2 mm means a 2 mm gap. Zero means contact. A reading of -2 mm means the part goes 2 mm into the mesh.

1. Turn on **Show measurements in the Scene view** to see the outline and the closest point.
2. Click **Show minimum** to inspect the smallest gap. Move **Inspect section** to see a magnified cross section elsewhere along the cord.
3. Click **Compare with automatic fit** to see your adjustments beside the starting fit.

| Mark | Meaning |
| --- | --- |
| Red `!` | The necklace is too close to the body or the cord folds back on itself. |
| Red `X` | Two sections of cord pass through each other. |
| Amber `~` | The cord bends sharply or you allowed an overlap. Check the spot in the Scene view. |

### Change the gap for one part

**Distance from body** sets the gap for the whole necklace. Use **Override clasp clearance** or **Override pendant clearance** to give that part its own gap. A negative value allows that much overlap.

Charms use the pendant's setting. If there is no pendant, use **Override charm clearance**. The fitter may leave a larger gap under the pendant to keep the cord clear of the body.

### Smooth a shoulder adjustment

After you lift one shoulder, look for **Left Shoulder lift** or **Right Shoulder lift**. **Narrow** moves one spot. **Local** moves a few centimeters of cord around it. **Spread** moves a longer section for a gentler bend.

## How the necklace follows the body

A blend shape changes a mesh without moving its bones. If a body slider makes the necklace clip, open **Follow body changes** in **Adjust**. Click **Play** beside the slider's blend shape to preview it. Check the shape and apply the fit again.

The number beside each shape shows how far it moves the skin under the necklace. The checkbox in the heading controls the group.

Shapes that hide or shrink body parts start switched off. Following them can pull the necklace inside the body. The fitter puts a shape in this group if its name suggests hiding or it moves the skin more than 8 cm.

### If a shape is missing

Check that an animation, VRCFury toggle or slider uses the shape. It must move skin near the necklace and have a current value between 0 and 100. For animations that move or scale bones, check the attachment bone in **Attach**.

The necklace needs a VRCFury Blendshape Link to follow the body in VRChat. If the fitter asks you to add the link, put it on the necklace and use the mesh and shape names in the message.

### What changes on upload

The fitter calculates each selected shape at 0, at 100 and at the value you used while fitting. VRCFury copies the body's values to matching shapes on the necklace. The necklace's own sliders keep their settings.

Several shapes can act at once. If the gap shrinks, the preview tells you by how much. Turn off unused shapes to reduce mesh size and build time. An older fit that follows only a breathing animation keeps that choice until you edit the list.

Unity needs a skinned mesh to follow a blend shape. For a separate pendant, charm or clasp, the fitter creates a skinned copy under the original object and disables the original renderer. Each separate object adds a skinned mesh. See [how to find the copy](#which-renderer-to-animate).

### If the pendant separates from its ring

The ring follows the body, but the swing pivot stays where you fitted the necklace. A large change can leave a gap of a few millimeters. Fit the necklace with the body sliders at the values you use most, or reduce the pendant's swing angle.

## How the swing works

When adding a swing or changing its limits, click **Show** in **Swing** to see the range of motion in the Scene view. **Heavy** and **Light** use the same range. The fitter measures it in your chosen pose. A different pose can bring the chin or chest closer to the necklace.

### Adjust the movement

**With the front** uses fewer bones. **Also on their own** adds two moving bones and a helper so the sides can move separately. If the sides lack room, they move with the front.

Open **More** in **Swing** for these controls.

| Control | What it changes |
| --- | --- |
| **Pendant** and **Charms** | Set how far each can swing to either side. |
| **Cord** | Set how high the front can lift as you lean over. The default is 45°. Higher angles can bring the pendant up to your face. Set it to 0 to keep the cord still. |
| **Swing ends at** | Choose where the cord stops moving. At 100% it stops at the shoulder. |
| **Bounce** | Set how long the necklace keeps swinging. |
| **Gravity** | Set how far the necklace hangs down when you lean over or lie on your side. |
| **Hands can push** and **Hands can grab** | Choose whether hands can move the pendant and hanging charms. |

Click **Add the Swing** or **Update the Swing** to save your settings. Older fits keep their original movement until you update the swing. Some have a stiff front or lift very little off the chest.

### Keep or replace existing PhysBones

If the original swing looks right, choose **Keep them as they are**, then **Keep Them**. To change just the limits, choose **Only fix how far they swing**, then **Fix the Limits**.

To use the fitter's swing, select **Replace them** and click **Replace the PhysBones**. The fitter keeps the originals for **Restore Original**. PhysBones on details marked **Ignore** stay in place.

### Why a part stays still

- The cord stops moving before the clasp and the first hanging charm on either side. A charm near the center or an ignored detail on the moving section can keep the whole cord still.
- A cord lying flat against the chest may have no room to swing. The pendant and charms can still move if they have room.
- Each charm can swing up to half the gap to its neighbor. The charms share one limit. A charm in a tight spot may stay still so the others can move farther.

The fitter checks the front, sides and pendant together. It reduces the angles if the cord would bend too sharply or the pendant would hit the body.

When the cord moves, the PhysBone uses square **Polar** limits. These allow more sideways movement as the cord lifts away from the chest. If only the pendant or charms move, they swing inside cones that lean away from the body. Cones take less time to simulate.

### Edit the generated PhysBone

[Make the fit permanent](#change-the-necklace-for-good) before editing the generated PhysBone in Unity. For example, you can then give it a parameter.

One PhysBone controls the moving parts. **Cord Swing** and **Front Swing** move the upper and lower sections of the front. **Pendant Swing** controls the pendant. Each swinging charm has a **Charm Swing** bone. **Left Swing** and **Right Swing** control independent sides.

The fitter adds only the bones it needs, grouped under **Necklace Swing**. Keep the **Still** bones and the PhysBone curves. The curves set different limits and forces for each bone. If only a separate pendant swings and it already turns around the right point, the fitter can put the PhysBone on that object.

Check the avatar's PhysBone count before a mobile upload. VRChat can remove all PhysBones if the avatar exceeds the mobile limit.

### Which renderer to animate

The fitter turns off the original renderer when it creates a copy. Toggles that hide the whole object still work. For animations that change a renderer or material, target the copy. Look for these suffixes in the Hierarchy.

| Suffix | What the copy draws |
| --- | --- |
| `(moving)` | A part that follows body changes. |
| `(swinging)` | A part that swings. The same copy can also follow body changes. |
| `(fitted)` | Parts of one mesh that need different placements, such as several beads, when they neither swing nor follow the body. |

Parts you hid stay hidden. The fitter leaves the original model and prefab files alone.

## Change the necklace for good

Use a permanent fit if you want to edit the generated PhysBone, share the avatar with someone who doesn't have the fitter, or use another tool that needs the finished meshes in the scene.

1. Check the preview. If the pendant uses a swing pivot, make sure the pivot is inside the necklace in the Hierarchy.
2. Under **Advanced options**, open **Change the necklace for good**.
3. Click **Change the Necklace for Good**. The fitter saves the scene first if needed.

This command changes the necklace in your scene. It assigns the fitted meshes and adds any copies, links and PhysBones the fit needs. Keep the generated files in `Assets/AvatarAccessoryFitter`. The fitter has no more work to do on that necklace during upload. Pressed fur requires an upload fit.

Without the VRChat Avatars SDK, you can still choose this command. Install the SDK if you want to use **Apply the Fit** instead.

## Saved fits

Each permanent fit starts with the original mesh. Open **Saved fits** under **Advanced options** to see previous versions. To change or remove the current fit, use the buttons on the main screen.

| What you want | What to click |
| --- | --- |
| Put an earlier version back on the necklace | **Switch to fit** |
| Start with a version's settings and the original shape | **Refit** |
| Remove the permanent fit and bring back the original meshes and PhysBones | **Restore Original** |
| Preview changes without replacing the current fit | **Change the Fit** |
| Return to fitting on upload | **Change the Fit**, then **Restore Original and Fit on Upload** |

Switching back to fitting on upload restores the original necklace in your scene and saves your choices on **Fitted Necklace**. The permanent version stays in **Saved fits**.

If a new fit would overwrite a hand edit, the fitter asks first. This includes a moved clasp, custom bounds on a skinned cord and changes to the swing PhysBone. **Cancel** keeps your edit and the existing versions.

### Recover an old fit

If you deleted the mesh file for the current fit, use **Restore Original** to recover the original mesh.

An older beta could save a fit on an avatar bone. To protect the body, the fitter blocks **Switch to fit** and **Refit** for that version. If the bone has a **Fitted Necklace** component, remove it. Select the cord in the same window. If the cord still has a permanent fit, click **Restore Original**. Apply the new fit to the necklace.

## Copy a necklace to another avatar

Copying the whole avatar keeps the pendant's bone references together. If you copy just the necklace, check the skinned pendant's bones and the root of its PhysBone. Point them at the destination avatar. The upload stops if fitting would move a pivot outside that avatar.

An upload fit can use a pivot beside the necklace on the same avatar. A permanent fit needs the pivot inside the necklace so **Restore Original** can restore it.

Unpacking a prefab keeps its saved fits. When you copy a necklace, avatar or scene with a permanent fit in use, select the copy in the fitter. It gets its own version history. A copy that still has the original mesh starts with an empty history.
